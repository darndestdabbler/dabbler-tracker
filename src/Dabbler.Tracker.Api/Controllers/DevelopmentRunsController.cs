using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using DevelopmentRunOutcome = Dabbler.Tracker.Domain.WorkItems.DevelopmentRunOutcome;
using SharedDevelopmentRunOutcome = Dabbler.Tracker.Shared.WorkItems.DevelopmentRunOutcome;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// The dabbler runs that developed a work item. Every member sees them, and a
/// PM, BA or developer imports them. Nothing changes or removes one.
/// </summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/items/{number:int}/development-runs")]
public class DevelopmentRunsController(TrackerDbContext db) : ControllerBase
{
    /// <summary>The item's runs, in the order they were imported.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<DevelopmentRunDto>>> List(
        int projectId, int number, CancellationToken ct)
    {
        if (await db.FindMembershipAsync(projectId, User, ct) is null
            || await FindItemAsync(projectId, number, ct) is not { } item)
        {
            return NotFound();
        }

        var runs = await db.DevelopmentRuns.AsNoTracking()
            .Where(r => r.WorkItemId == item.Id)
            .OrderBy(r => r.Id)
            .ToListAsync(ct);
        return runs.Select(run => ToDto(run, item)).ToList();
    }

    [HttpPost]
    public async Task<ActionResult<DevelopmentRunDto>> Import(
        int projectId, int number, ImportDevelopmentRunRequest request, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmBaOrDeveloperAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        if (await FindItemAsync(projectId, number, ct) is not { } item)
        {
            return NotFound();
        }

        if (DevelopmentRun.ReasonToRefuse(item) is { } reason)
        {
            return Conflict(reason);
        }

        var run = DevelopmentRun.Import(
            item,
            request.CorrelationId,
            ToResults(request),
            User.UserId(),
            DateTime.UtcNow,
            out var error);
        if (run is null)
        {
            ModelState.AddModelError("", error!);
            return ValidationProblem();
        }

        const string alreadyImported = "This run was already imported for this item.";
        if (await db.DevelopmentRuns.AnyAsync(r => r.WorkItemId == item.Id && r.RunId == run.RunId, ct))
        {
            return Conflict(alreadyImported);
        }

        db.Add(run);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The same run was imported between the check above and this save.
            return Conflict(alreadyImported);
        }

        return ToDto(run, item);
    }

    private Task<WorkItem?> FindItemAsync(int projectId, int number, CancellationToken ct) =>
        db.WorkItems.Include(i => i.Revisions)
            .SingleOrDefaultAsync(i => i.ProjectId == projectId && i.Number == number, ct);

    internal static DevelopmentRunResults ToResults(ImportDevelopmentRunRequest request) => new(
        request.RunId,
        request.Repository,
        request.SessionNumbers,
        Enum.Parse<DevelopmentRunOutcome>(request.Outcome!.Value.ToString()),
        request.VerdictSummary,
        request.Branch,
        request.CommitShas.Select(sha => sha ?? "").ToList(),
        request.ChangeSummary);

    /// <summary>Needs the item's revisions loaded.</summary>
    internal static DevelopmentRunDto ToDto(DevelopmentRun run, WorkItem item) => new(
        run.RunId,
        item.Revisions.Single(r => r.Id == run.WorkItemRevisionId).RevisionNumber,
        run.Repository,
        run.SessionNumbers,
        Enum.Parse<SharedDevelopmentRunOutcome>(run.Outcome.ToString()),
        run.VerdictSummary,
        run.Branch,
        run.CommitShas,
        run.ChangeSummary,
        run.ImportedAtUtc);

    private ObjectResult Conflict(string reason) => Problem(reason, statusCode: StatusCodes.Status409Conflict);
}
