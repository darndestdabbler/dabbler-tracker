using System.ComponentModel.DataAnnotations;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.SpecPacks;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WorkItemStage = Dabbler.Tracker.Domain.WorkItems.WorkItemStage;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// What dabbler does with an item of its API token's project: it pulls the
/// spec pack, and posts what came of developing it.
/// </summary>
[ApiController]
[Route(ApiRoutes.Dabbler + "/items/{number:int}")]
public class DabblerController(TrackerDbContext db, SpecPackExporter exporter) : ControllerBase
{
    [HttpGet("spec-pack")]
    public async Task<ActionResult<SpecPackDto>> PullSpecPack(
        int number, [Required, StringLength(200)] string repository, CancellationToken ct)
    {
        if (await FindItemAsync(number, ct) is not { } item)
        {
            return NotFound();
        }

        return item.Stage == WorkItemStage.Develop
            ? await exporter.ExportAsync(item, repository, ct)
            : Conflict("A spec pack is pulled only for an item that is in Develop.");
    }

    /// <summary>
    /// Records a run once. Posting it again, because the answer was lost, is
    /// answered with the run as it was recorded, whatever became of the item
    /// since.
    /// </summary>
    [HttpPost("runs")]
    public async Task<ActionResult<DevelopmentRunDto>> PostRun(
        int number, ImportDevelopmentRunRequest request, CancellationToken ct)
    {
        if (await FindItemAsync(number, ct) is not { } item)
        {
            return NotFound();
        }

        if (await FindRunAsync(item, request.RunId, ct) is { } recorded)
        {
            return DevelopmentRunsController.ToDto(recorded, item);
        }

        if (DevelopmentRun.ReasonToRefuse(item) is { } reason)
        {
            return Conflict(reason);
        }

        var run = DevelopmentRun.Import(
            item,
            request.CorrelationId,
            DevelopmentRunsController.ToResults(request),
            User.TokenIssuedByUserId(),
            DateTime.UtcNow,
            out var error);
        if (run is null)
        {
            ModelState.AddModelError("", error!);
            return ValidationProblem();
        }

        if (run.WorkItemRevisionId != item.RevisionToDevelop.Id)
        {
            return Conflict(
                $"The results are of an outdated revision. Revision {item.RevisionToDevelop.RevisionNumber} "
                + $"of {item.Key} is the one to develop: pull its spec pack.");
        }

        db.Add(run);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The same run was posted between the check above and this save.
            if (await FindRunAsync(item, run.RunId, ct) is { } first)
            {
                return DevelopmentRunsController.ToDto(first, item);
            }

            throw;
        }

        return DevelopmentRunsController.ToDto(run, item);
    }

    private Task<WorkItem?> FindItemAsync(int number, CancellationToken ct)
    {
        var projectId = User.TokenProjectId();
        return db.WorkItems.Include(i => i.Revisions)
            .SingleOrDefaultAsync(i => i.ProjectId == projectId && i.Number == number, ct);
    }

    private Task<DevelopmentRun?> FindRunAsync(WorkItem item, string runId, CancellationToken ct)
    {
        var name = runId.Trim();
        return db.DevelopmentRuns.AsNoTracking()
            .SingleOrDefaultAsync(r => r.WorkItemId == item.Id && r.RunId == name, ct);
    }

    private ObjectResult Conflict(string reason) => Problem(reason, statusCode: StatusCodes.Status409Conflict);
}
