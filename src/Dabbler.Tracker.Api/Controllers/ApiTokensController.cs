using Dabbler.Tracker.Api.ApiTokens;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Projects;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>The API tokens of one project, for its PMs.</summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/api-tokens")]
public class ApiTokensController(TrackerDbContext db, ApiTokenService tokens) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ApiTokenDto>>> List(int projectId, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        return (await tokens.ListAsync(projectId, ct))
            .Select(token => new ApiTokenDto(token.Id, token.Name, token.IssuedAtUtc, token.RevokedAtUtc))
            .ToList();
    }

    [HttpPost]
    public async Task<ActionResult<IssuedApiTokenDto>> Issue(
        int projectId, IssueApiTokenRequest request, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        var project = await db.Projects.SingleAsync(p => p.Id == projectId, ct);
        return new IssuedApiTokenDto(await tokens.IssueAsync(project, request.Name, User.UserId(), ct));
    }

    [HttpPost("{tokenId:int}/revoke")]
    public async Task<ActionResult> Revoke(int projectId, int tokenId, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        return await tokens.RevokeAsync(projectId, tokenId, User.UserId(), ct) ? NoContent() : NotFound();
    }
}
