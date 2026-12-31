using System.Security.Claims;
using Dabbler.Security.Authorization;
using Dabbler.Security.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;

namespace Dabbler.Tracker.Web.Data;

/// <summary>
/// Ends the session of a SystemAdmin who was deactivated or lost the role.
/// The Api asks the database who someone is on every call, but the library's
/// pages of users and roles do not go through the Api, and a session carries
/// the roles that the person had when they signed in.
/// </summary>
public static class SystemAdminSession
{
    /// <summary>For each request that carries the session's cookie.</summary>
    public static async Task ValidateCookieAsync(CookieValidatePrincipalContext context)
    {
        var sessions = context.HttpContext.RequestServices.GetRequiredService<IUserSessionContextService>();
        if (await IsOverAsync(context.Principal!, sessions, context.HttpContext.RequestAborted))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(context.Scheme.Name);
        }
    }

    public static async Task<bool> IsOverAsync(
        ClaimsPrincipal user, IUserSessionContextService sessions, CancellationToken ct) =>
        user.IsInRole(BakedInRoles.SystemAdmin)
        && !(int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            && await sessions.BuildAsync(userId, ct: ct) is { } session
            && session.EffectiveRoles.Contains(BakedInRoles.SystemAdmin));
}

/// <summary>Asks the same every minute for a page that stays open, which sends no more requests.</summary>
public sealed class SystemAdminStateProvider(ILoggerFactory loggerFactory, IServiceScopeFactory scopes)
    : RevalidatingServerAuthenticationStateProvider(loggerFactory)
{
    protected override TimeSpan RevalidationInterval => TimeSpan.FromMinutes(1);

    protected override async Task<bool> ValidateAuthenticationStateAsync(
        AuthenticationState authenticationState, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var sessions = scope.ServiceProvider.GetRequiredService<IUserSessionContextService>();
        return !await SystemAdminSession.IsOverAsync(authenticationState.User, sessions, cancellationToken);
    }
}
