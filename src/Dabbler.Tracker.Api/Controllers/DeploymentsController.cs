using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using DeploymentEnvironment = Dabbler.Tracker.Domain.WorkItems.DeploymentEnvironment;
using SharedDeploymentEnvironment = Dabbler.Tracker.Shared.WorkItems.DeploymentEnvironment;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// The deployments of a project's builds. Every member sees them, and a PM,
/// BA or developer records them. Nothing changes or removes one.
/// </summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/deployments")]
public class DeploymentsController(TrackerDbContext db) : ControllerBase
{
    /// <summary>The project's deployments, the latest first.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<DeploymentDto>>> List(int projectId, CancellationToken ct)
    {
        if (await db.FindMembershipAsync(projectId, User, ct) is null)
        {
            return NotFound();
        }

        var deployments = await db.Deployments.AsNoTracking()
            .Include(d => d.Items)
            .Where(d => d.ProjectId == projectId)
            .OrderByDescending(d => d.DeployedAtUtc).ThenByDescending(d => d.Id)
            .ToListAsync(ct);
        return deployments.Select(ToDto).ToList();
    }

    [HttpPost]
    public async Task<ActionResult<DeploymentDto>> Record(
        int projectId, RecordDeploymentRequest request, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmBaOrDeveloperAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        var items = await db.WorkItems
            .Where(i => i.ProjectId == projectId && request.ItemNumbers.Contains(i.Number))
            .ToListAsync(ct);
        var unknown = request.ItemNumbers.Except(items.Select(i => i.Number)).ToList();
        if (unknown.Count > 0)
        {
            ModelState.AddModelError(
                nameof(request.ItemNumbers), $"The project has no item with this number: {string.Join(", ", unknown)}.");
            return ValidationProblem();
        }

        var deployment = Deployment.Record(
            await db.Projects.SingleAsync(p => p.Id == projectId, ct),
            new DeploymentDetails(
                Enum.Parse<DeploymentEnvironment>(request.Environment!.Value.ToString()),
                request.Url,
                request.BuildVersion,
                request.CommitSha,
                request.DeployedAt!.Value.UtcDateTime),
            items,
            User.UserId(),
            DateTime.UtcNow,
            out var error);
        if (deployment is null)
        {
            ModelState.AddModelError("", error!);
            return ValidationProblem();
        }

        db.Add(deployment);
        await db.SaveChangesAsync(ct);
        return ToDto(deployment);
    }

    private static DeploymentDto ToDto(Deployment deployment) => new(
        deployment.Id,
        Enum.Parse<SharedDeploymentEnvironment>(deployment.Environment.ToString()),
        deployment.Url,
        deployment.BuildVersion,
        deployment.CommitSha,
        deployment.DeployedAtUtc,
        deployment.Items.Select(i => i.Number).Order().ToList());
}
