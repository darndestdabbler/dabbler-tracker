using System.Buffers.Text;
using System.Security.Cryptography;
using Dabbler.Security.Services;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Projects;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.ApiTokens;

/// <summary>Issues, lists, revokes and finds the API tokens of projects.</summary>
public sealed class ApiTokenService(TrackerDbContext db, IHashingService hashing)
{
    /// <summary>Returns the token's text, which is not stored and cannot be read again.</summary>
    public async Task<string> IssueAsync(Project project, string name, int issuedByUserId, CancellationToken ct)
    {
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        db.Add(new ApiToken
        {
            OrganizationId = project.OrganizationId,
            ProjectId = project.Id,
            Name = name.Trim(),
            TokenHash = hashing.Sha256(token),
            IssuedByUserId = issuedByUserId,
            IssuedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);
        return token;
    }

    /// <summary>The project's tokens, the revoked ones too, the latest first.</summary>
    public Task<List<ApiToken>> ListAsync(int projectId, CancellationToken ct) =>
        db.ApiTokens.AsNoTracking()
            .Where(token => token.ProjectId == projectId)
            .OrderByDescending(token => token.Id)
            .ToListAsync(ct);

    /// <summary>
    /// False when the project has no such token. Revoking one again changes
    /// nothing: who revoked it first, and when, stays.
    /// </summary>
    public async Task<bool> RevokeAsync(int projectId, int tokenId, int revokedByUserId, CancellationToken ct)
    {
        var token = await db.ApiTokens.SingleOrDefaultAsync(
            t => t.Id == tokenId && t.ProjectId == projectId, ct);
        if (token is null)
        {
            return false;
        }

        if (token.RevokedAtUtc is null)
        {
            token.RevokedAtUtc = DateTime.UtcNow;
            token.RevokedByUserId = revokedByUserId;
            await db.SaveChangesAsync(ct);
        }

        return true;
    }

    /// <summary>
    /// The token with this text, or null when there is none or it was revoked.
    /// It runs before the request is signed in, so it ignores the organization
    /// filter: the token decides which organization is meant.
    /// </summary>
    public Task<ApiToken?> FindActiveAsync(string token, CancellationToken ct)
    {
        var hash = hashing.Sha256(token);
        return db.ApiTokens.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(t => t.TokenHash == hash && t.RevokedAtUtc == null, ct);
    }
}
