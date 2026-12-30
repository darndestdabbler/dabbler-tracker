using System.Security.Claims;
using System.Security.Cryptography;
using Dabbler.Security.Services;
using Dabbler.Tracker.Shared;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Caching.Memory;

namespace Dabbler.Tracker.Web.Data;

/// <summary>Someone who opened a form link and typed the code mailed to its address.</summary>
public sealed record FormLinkSignIn(int UserId, int OrganizationId, int AssignmentId);

/// <summary>
/// The session a form link opens. It names the person but carries none of
/// their roles, so every page that asks for one refuses it, and it carries
/// the one assignment the Api lets it reach.
/// </summary>
public static class FormLinkSession
{
    public const string AssignmentClaimType = "tracker:form-assignment-id";

    /// <summary>
    /// Where the browser goes to get the session's cookie, which a Blazor
    /// circuit cannot set. The address works once, for a minute.
    /// </summary>
    public static string Prepare(IMemoryCache cache, FormLinkSignIn signIn)
    {
        var ticket = RandomNumberGenerator.GetHexString(64);
        cache.Set(CacheKey(ticket), signIn, TimeSpan.FromMinutes(1));
        return $"/form-link/complete?ticket={ticket}";
    }

    /// <summary>Signs the person in for their assignment, and sends them to it.</summary>
    public static async Task<IResult> CompleteAsync(
        string? ticket, HttpContext http, IMemoryCache cache, IUserSessionContextService sessions)
    {
        if (!cache.TryGetValue<FormLinkSignIn>(CacheKey(ticket), out var signIn) || signIn is null)
        {
            return Results.Redirect("/form-link");
        }

        cache.Remove(CacheKey(ticket));
        var principal = await sessions.CreatePrincipalAsync(
            signIn.UserId,
            CookieAuthenticationDefaults.AuthenticationScheme,
            signIn.OrganizationId,
            overrideRoles: []);
        if (principal is null)
        {
            return Results.Redirect("/form-link");
        }

        ((ClaimsIdentity)principal.Identity!).AddClaim(
            new Claim(AssignmentClaimType, signIn.AssignmentId.ToString()));

        // Not renewed by use, so that it cannot long outlive the link.
        await http.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            new AuthenticationProperties { AllowRefresh = false });
        return Results.Redirect($"/assignments/{signIn.AssignmentId}");
    }

    private static string CacheKey(string? ticket) => $"form-link:{ticket}";
}

/// <summary>Tells the Api which assignment the session is limited to, if it is.</summary>
public sealed class FormLinkSessionHandler(IHttpContextAccessor httpContextAccessor) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (httpContextAccessor.HttpContext?.User.FindFirstValue(FormLinkSession.AssignmentClaimType) is { } id)
        {
            request.Headers.Add(ApiHeaders.FormAssignmentId, id);
        }

        return base.SendAsync(request, cancellationToken);
    }
}
