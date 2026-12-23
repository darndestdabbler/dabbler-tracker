using System.Security.Claims;
using Dabbler.Security.Extensions;
using Dabbler.Security.Middleware;
using Dabbler.Tracker.Api;
using Dabbler.Tracker.Api.Data;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("DefaultConnection connection string is required.");
var internalApiKey = builder.Configuration["DabblerSecurity:InternalApiKey"]
    ?? throw new InvalidOperationException("DabblerSecurity:InternalApiKey is required.");

builder.Services.AddDabblerSecurity(options =>
{
    options.ConnectionString = connectionString;
    options.InternalApiKey = internalApiKey;
});

// The store Dabbler.Security resolves roles and restrictions from. The Api
// enforces no restrictions yet, and an absent file reads as an empty one.
builder.Services.UseJsonFileStore(
    Path.Combine(builder.Environment.ContentRootPath, "security-config.json"));

builder.Services.AddDbContext<TrackerDbContext>(options => options.UseSqlServer(connectionString));

builder.Services.AddControllers();
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseHttpsRedirection();

// Web's calls carry X-Internal-Api-Key and X-App-User-Id; the middleware
// signs that user in, and only when both are valid.
app.UseMiddleware<InternalUserMiddleware>(internalApiKey);

// Every other request is refused, but for the health probe.
app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated != true
        && !context.Request.Path.StartsWithSegments("/_health"))
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return;
    }

    await next(context);
});

app.MapGet("/_health", () => Results.Ok(new { status = "healthy" }));

app.MapGet("/api/me", (ClaimsPrincipal user) => new CurrentUser(
    user.UserId(),
    user.FindFirstValue(ClaimTypes.Email)!));

app.MapControllers();

app.Run();

namespace Dabbler.Tracker.Api
{
    /// <summary>The signed-in user, as the Api sees the user Web forwards.</summary>
    public record CurrentUser(int Id, string Email);
}
