using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Dabbler.Security.Extensions;
using Dabbler.Security.Middleware;
using Dabbler.Tracker.Api;
using Dabbler.Tracker.Api.ApiTokens;
using Dabbler.Tracker.Api.Attachments;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Api.Notifications;
using Dabbler.Tracker.Api.SpecPacks;
using Dabbler.Tracker.Api.Users;
using Dabbler.Tracker.Domain.Signing;
using Dabbler.Tracker.Drafting;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Projects;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("DefaultConnection connection string is required.");
var internalApiKey = builder.Configuration["DabblerSecurity:InternalApiKey"]
    ?? throw new InvalidOperationException("DabblerSecurity:InternalApiKey is required.");

builder.Services.AddDabblerSecurity(options =>
{
    options.ConnectionString = connectionString;
    options.InternalApiKey = internalApiKey;
    // Sender, SMTP host and port, for form links and notifications.
    builder.Configuration.GetSection("DabblerSecurity:Email").Bind(options.Email);
});

// The store Dabbler.Security resolves roles and restrictions from. The Api
// enforces no restrictions yet, and an absent file reads as an empty one.
builder.Services.UseJsonFileStore(
    Path.Combine(builder.Environment.ContentRootPath, "security-config.json"));

builder.Services.AddDbContext<TrackerDbContext>(options => options.UseSqlServer(connectionString));

builder.Services.AddScoped<ApiTokenService>();
builder.Services.AddAuthentication()
    .AddScheme<AuthenticationSchemeOptions, ApiTokenAuthenticationHandler>(
        ApiTokenAuthenticationHandler.SchemeName, configureOptions: null);

builder.Services.AddOptions<FormLinkOptions>()
    .BindConfiguration("FormLinks")
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton<IMailer, SmtpMailer>();
builder.Services.AddScoped<Notifier>();
builder.Services.AddSingleton<IFormLinkMailer, FormLinkMailer>();
builder.Services.AddScoped<FormLinkService>();
builder.Services.AddScoped<RoundFormSender>();
builder.Services.AddScoped<WalkthroughMedia>();
builder.Services.AddScoped<RoundDrafter>();

builder.Services.AddOptions<SigningOptions>()
    .BindConfiguration(SigningOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton<ISignatureService, SignatureService>();

builder.Services.AddSingleton<FormValidator>();
builder.Services.AddScoped<SubmissionRules>();

builder.Services.AddOptions<DraftOptions>()
    .BindConfiguration("Drafts")
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddHostedService<DraftPurgeJob>();

builder.Services.AddOptions<AttachmentOptions>()
    .BindConfiguration("Attachments")
    .ValidateDataAnnotations()
    .ValidateOnStart();

// A request may be as large as the largest file, with some room for the rest
// of the form it is in. The controller then tells which files are too large.
const int MultipartOverhead = 1024 * 1024;
builder.Services.AddOptions<FormOptions>().Configure<IOptions<AttachmentOptions>>((form, attachments) =>
    form.MultipartBodyLengthLimit = LargestFile(attachments.Value) + MultipartOverhead);
builder.Services.AddOptions<KestrelServerOptions>().Configure<IOptions<AttachmentOptions>>((kestrel, attachments) =>
    kestrel.Limits.MaxRequestBodySize = LargestFile(attachments.Value) + MultipartOverhead);
builder.Services.AddSingleton<IAttachmentStore, FileSystemAttachmentStore>();
builder.Services.AddSingleton<AttachmentLinks>();
builder.Services.AddScoped<SpecPackExporter>();

builder.Services.AddScoped<PiiDeletionService>();

// Read from the environment and not from the configuration, which a file could
// set. The SDK has its own time limit, longer than HttpClient's.
builder.Services
    .AddHttpClient<IFormDrafter, ClaudeFormDrafter>(http =>
        new ClaudeFormDrafter(http, Environment.GetEnvironmentVariable("DABBLER_ANTHROPIC_API_KEY")))
    .ConfigureHttpClient(http => http.Timeout = Timeout.InfiniteTimeSpan);
builder.Services
    .AddHttpClient<IRevisionSynthesizer, ClaudeRevisionSynthesizer>(http =>
        new ClaudeRevisionSynthesizer(http, Environment.GetEnvironmentVariable("DABBLER_ANTHROPIC_API_KEY")))
    .ConfigureHttpClient(http => http.Timeout = Timeout.InfiniteTimeSpan);

builder.Services.AddControllers(options => options.Filters.Add<ArchivedProjectFilter>());
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseHttpsRedirection();

// Web's calls carry X-Internal-Api-Key and X-App-User-Id; the middleware
// signs that user in, and only when both are valid.
app.UseMiddleware<InternalUserMiddleware>(internalApiKey);

// Every other request is refused, but for the health probe, and for the links
// that work without signing in, to a form and to a file: those need the key
// alone, whoever is signed in when the link is opened. So does the size of the
// largest file, which a session that a form link opened asks for too.
app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    if (path.StartsWithSegments("/_health")
        || ((path.StartsWithSegments("/" + ApiRoutes.FormLinks)
                || path.StartsWithSegments("/" + ApiRoutes.AttachmentLinks)
                || path.StartsWithSegments("/" + ApiRoutes.AttachmentLimits))
            && HasInternalApiKey(context.Request)))
    {
        await next(context);
        return;
    }

    // A project's API token opens these addresses only, and nothing else opens
    // them: every other action expects a person.
    if (path.StartsWithSegments("/" + ApiRoutes.Dabbler))
    {
        var result = await context.AuthenticateAsync(ApiTokenAuthenticationHandler.SchemeName);
        if (!result.Succeeded)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        context.User = result.Principal;
        await next(context);
        return;
    }

    if (context.User.Identity?.IsAuthenticated != true)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return;
    }

    // A session that a form link opened reaches its one assignment only.
    if (context.Request.Headers.TryGetValue(ApiHeaders.FormAssignmentId, out var assignmentId)
        && !(int.TryParse(assignmentId, out var id)
            && path.StartsWithSegments($"/{ApiRoutes.FormAssignments}/{id}")))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }

    await next(context);
});

app.MapGet("/_health", () => Results.Ok(new { status = "healthy" }));

app.MapGet("/api/me", (ClaimsPrincipal user) => new CurrentUser(
    user.UserId(),
    user.FindFirstValue(ClaimTypes.Email)!));

app.MapGet("/" + ApiRoutes.Dabbler + "/project", async (
    ClaimsPrincipal caller, TrackerDbContext db, CancellationToken ct) =>
{
    var projectId = caller.TokenProjectId();
    return await db.Projects
        .Where(project => project.Id == projectId)
        .Select(project => new TokenProjectDto(project.Id, project.Name))
        .SingleAsync(ct);
});

app.MapControllers();

app.Run();

long LargestFile(AttachmentOptions options) => Math.Max(options.MaxImageBytes, options.MaxRecordingBytes);

bool HasInternalApiKey(HttpRequest request) => CryptographicOperations.FixedTimeEquals(
    Encoding.UTF8.GetBytes(request.Headers["X-Internal-Api-Key"].ToString()),
    Encoding.UTF8.GetBytes(internalApiKey));

namespace Dabbler.Tracker.Api
{
    /// <summary>The signed-in user, as the Api sees the user Web forwards.</summary>
    public record CurrentUser(int Id, string Email);
}
