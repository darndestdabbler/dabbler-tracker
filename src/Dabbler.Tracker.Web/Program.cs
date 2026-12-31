using System.Globalization;
using Dabbler.Tracker.Web.Data;
using Dabbler.Tracker.Web.Services;
using Dabbler.Security.Abstractions;
using Dabbler.Security.Extensions;
using Dabbler.Security.Blazor.Extensions;
using Dabbler.Security.Data;
using Dabbler.Security.Options;
using Dabbler.Security.Services;
using Dabbler.Testing.Blazor.Hosting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    // RendererHost receives a whole saved form in one message; the default
    // limit of 32 KB would drop the circuit on a larger one.
    .AddHubOptions(options => options.MaximumReceiveMessageSize = 1024 * 1024);
builder.Services.AddCascadingAuthenticationState();

// ── Dabbler.Security ─────────────────────────────────────────────────────────
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("DefaultConnection connection string is required.");
var internalApiKey = builder.Configuration["DabblerSecurity:InternalApiKey"]
    ?? throw new InvalidOperationException("DabblerSecurity:InternalApiKey is required.");

builder.Services.AddDabblerSecurity(options =>
{
    options.ConnectionString = connectionString;
    options.InternalApiKey = internalApiKey;
    options.MagicLinkExpiry = TimeSpan.FromMinutes(15);
    options.RequireMfa = false;
    options.UnregisteredResourcePolicy = UnregisteredResourcePolicy.FailOpen;
    // Sender, SMTP host and port: Mailpit in Development and the compose stack.
    builder.Configuration.GetSection("DabblerSecurity:Email").Bind(options.Email);
    options.Mfa.EncryptionKey = builder.Configuration["DabblerSecurity:MfaEncryptionKey"]
        ?? Convert.ToBase64String(new byte[32]);

    options.RegisterPages(pages =>
    {
        pages.Add("/", "Home", "Landing page");
        pages.Add("/projects", "Projects", "Projects and their members");
    });
});

builder.Services.UseJsonFileStore(
    Path.Combine(builder.Environment.ContentRootPath, "security-config.json"));

// Cookie security policy
builder.Services.PostConfigure<CookieAuthenticationOptions>(
    CookieAuthenticationDefaults.AuthenticationScheme,
    options =>
    {
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.Events.OnValidatePrincipal = SystemAdminSession.ValidateCookieAsync;
    });

// ── Dabbler.Security.Blazor ──────────────────────────────────────────────────
builder.Services.AddMemoryCache();
builder.Services.AddTrackedActions(builder.Configuration);
builder.Services.AddDabblerSecurityBlazor();
builder.Services.AddScoped<AuthenticationStateProvider, SystemAdminStateProvider>();
builder.Services.AddScoped<IUserService, OrganizationUserService>();
builder.Services.AddScoped<IAuditService, AuditService>();
builder.Services.ConfigureDbContext<DabblerSecurityDbContext>(options =>
    options.AddInterceptors(new RemovedRoleInterceptor()));

// HTTP client factory (used by Login page for magic-link flow)
builder.Services.AddHttpClient();

// The Api: every call carries the internal key, and UserIdentityHandler
// forwards the signed-in user, and FormLinkSessionHandler the one assignment
// their session is limited to, if a form link opened it.
builder.Services.AddHttpContextAccessor();
builder.Services.AddTransient<FormLinkSessionHandler>();
builder.Services.AddHttpClient("TrackerApi", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["TrackerApi:BaseUrl"]
        ?? throw new InvalidOperationException("TrackerApi:BaseUrl is required."));
    client.DefaultRequestHeaders.Add("X-Internal-Api-Key", internalApiKey);
    // Drafting a form with AI takes minutes, more so when the Api has to try again.
    client.Timeout = TimeSpan.FromMinutes(10);
}).AddHttpMessageHandler<UserIdentityHandler>()
  .AddHttpMessageHandler<FormLinkSessionHandler>();
builder.Services.AddScoped<TrackerApiClient>();
builder.Services.AddSingleton<MarkdownService>();

var app = builder.Build();

// Pin culture for consistent formatting
var culture = CultureInfo.GetCultureInfo("en-US");
CultureInfo.DefaultThreadCurrentCulture = culture;
CultureInfo.DefaultThreadCurrentUICulture = culture;
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new Microsoft.AspNetCore.Localization.RequestCulture(culture),
    SupportedCultures = [culture],
    SupportedUICultures = [culture]
});

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

// Health probe — anonymous, used by Docker compose healthcheck and integration tests
app.MapGet("/_health", () => Results.Ok(new { status = "healthy" }))
   .AllowAnonymous();

// Auth endpoints (magic-link flow)
app.MapPost("/auth/send-magic-link", async (
    MagicLinkRequest req,
    HttpContext ctx,
    Dabbler.Security.Services.IMagicLinkService svc,
    CancellationToken ct) =>
{
    var baseUrl = $"{ctx.Request.Scheme}://{ctx.Request.Host}/login";
    var result = await svc.IssueAsync(req.Email, baseUrl, ctx.Connection.RemoteIpAddress?.ToString(), ct);
    return Results.Ok(result);
});

app.MapPost("/auth/verify", async (
    VerifyRequest req,
    Dabbler.Security.Services.IMagicLinkService svc,
    Dabbler.Security.Data.DabblerSecurityDbContext db,
    IMemoryCache cache,
    CancellationToken ct) =>
{
    var result = !string.IsNullOrWhiteSpace(req.Token)
        ? await svc.VerifyByTokenAsync(req.Token, ct)
        : await svc.VerifyByCodeAsync(req.Email ?? string.Empty, req.Code ?? string.Empty, ct);

    if (!result.Success || result.UserId is null)
        return Results.BadRequest(result);

    var user = await db.AppUsers
        .Include(u => u.Roles).ThenInclude(r => r.Role)
        .FirstAsync(u => u.Id == result.UserId.Value, ct);

    var exchangeToken = Guid.NewGuid().ToString("N");
    cache.Set(exchangeToken, new ExchangeInfo(user.Id, user.Email, user.DisplayName,
        user.Roles.Select(r => r.Role!.Name).ToArray()), TimeSpan.FromSeconds(60));

    return Results.Ok(new { result.Success, user.Id, user.Email, ExchangeToken = exchangeToken });
});

app.MapGet("/auth/complete", async (
    string token,
    string? returnUrl,
    HttpContext http,
    IMemoryCache cache,
    Dabbler.Security.Services.IUserSessionContextService sessionContextService) =>
{
    if (!cache.TryGetValue<ExchangeInfo>(token, out var info) || info is null)
        return Results.Redirect("/login?error=expired");

    cache.Remove(token);
    var principal = await sessionContextService.CreatePrincipalAsync(
        info.UserId, CookieAuthenticationDefaults.AuthenticationScheme);
    if (principal is null)
        return Results.Redirect("/login?error=expired");

    await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
    return Results.Redirect(string.IsNullOrWhiteSpace(returnUrl) ? "/" : returnUrl);
});

app.MapGet("/auth/logout", async (HttpContext http) =>
{
    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/login");
});

// Where the form-link page goes once the 6-digit code is right.
app.MapGet("/form-link/complete", FormLinkSession.CompleteAsync);

// The files that the item page links to.
app.MapGet(AttachmentDownload.Route, AttachmentDownload.GetAsync)
   .RequireAuthorization();

// The files that the page of someone's answers links to.
app.MapGet(AttachmentDownload.AssignmentRoute, AttachmentDownload.GetFromAssignmentAsync)
   .RequireAuthorization();

// The files that a spec pack links to: the signature is the authorization.
app.MapGet(AttachmentDownload.LinkRoute, AttachmentDownload.GetFromLinkAsync)
   .AllowAnonymous();

app.MapStaticAssets();
app.MapRazorComponents<Dabbler.Tracker.Web.Components.App>()
    .AddInteractiveServerRenderMode();

// ── Seed: admin@local.test (A12) ─────────────────────────────────────────────
await AppDbInitializer.InitializeAsync(app.Services);

app.Run();

public record MagicLinkRequest(string Email);
public record VerifyRequest(string? Token, string? Email, string? Code);
public record ExchangeInfo(int UserId, string Email, string DisplayName, string[] Roles);
