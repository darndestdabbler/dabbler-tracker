using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Dabbler.Security.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Dabbler.Tracker.Api.ApiTokens;

/// <summary>
/// Signs a request in by the project's API token in its Authorization header.
/// The caller it makes is the project, working in its organization, and no
/// person: it has no user id and no roles.
/// </summary>
public sealed class ApiTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    ApiTokenService tokens) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiToken";

    /// <summary>The claim with the id of the token's project.</summary>
    public const string ProjectIdClaimType = "tracker:project_id";

    /// <summary>
    /// The claim with the id of the PM who issued the token, in whose name it
    /// writes. It does not make the caller that PM.
    /// </summary>
    public const string IssuedByUserIdClaimType = "tracker:token_issued_by_user_id";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var header)
            || !header.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrEmpty(header.Parameter))
        {
            return AuthenticateResult.NoResult();
        }

        if (await tokens.FindActiveAsync(header.Parameter, Context.RequestAborted) is not { } token)
        {
            return AuthenticateResult.Fail("The API token is not valid.");
        }

        var identity = new ClaimsIdentity(
            [
                new Claim(ProjectIdClaimType, token.ProjectId.ToString()),
                new Claim(IssuedByUserIdClaimType, token.IssuedByUserId.ToString()),
                new Claim(
                    UserSessionContextConstants.ActiveOrganizationIdClaimType, token.OrganizationId.ToString())
            ],
            SchemeName);
        return AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}
