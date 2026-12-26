using System.ComponentModel.DataAnnotations;
using Dabbler.Tracker.Api.Attachments;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Api.Notifications;
using Dabbler.Tracker.Api.SpecPacks;
using Dabbler.Tracker.Domain.Attachments;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WorkItemStage = Dabbler.Tracker.Domain.WorkItems.WorkItemStage;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// What dabbler does with an item of its API token's project: it pulls the
/// spec pack, posts what came of developing it and what shows it, and raises the questions that
/// the pack does not settle.
/// </summary>
[ApiController]
[Route(ApiRoutes.Dabbler + "/items/{number:int}")]
public class DabblerController(
    TrackerDbContext db,
    SpecPackExporter exporter,
    RoundDrafter drafter,
    Notifier notifier,
    IAttachmentStore store,
    IOptions<AttachmentOptions> attachmentOptions) : ControllerBase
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
            return Outdated("The results are of", item);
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

    /// <summary>
    /// Records a screenshot or a recording of what a run built, once for its
    /// key, with the file as an attachment of the item. As with a run, posting
    /// it again is answered with what was recorded.
    /// </summary>
    [HttpPost("runs/evidence")]
    public async Task<ActionResult<RunEvidenceDto>> PostEvidence(
        int number, [FromForm] PostRunEvidenceRequest request, IFormFile file, CancellationToken ct)
    {
        if (await FindItemAsync(number, ct) is not { } item)
        {
            return NotFound();
        }

        if (await FindRunAsync(item, request.RunId, ct) is not { } run)
        {
            return Problem(
                $"{item.Key} has no run {request.RunId}. Post its results first.",
                statusCode: StatusCodes.Status404NotFound);
        }

        if (await FindEvidenceAsync(run, request.Key, ct) is { } recorded)
        {
            return ToDto(recorded);
        }

        if (DevelopmentRun.ReasonToRefuse(item) is { } reason)
        {
            return Conflict(reason);
        }

        if (run.WorkItemRevisionId != item.RevisionToDevelop.Id)
        {
            return Outdated("The evidence is of", item);
        }

        await using var content = file.OpenReadStream();
        if (attachmentOptions.Value.ReasonTooLarge(content) is { } tooLarge)
        {
            return Problem(tooLarge, statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        var attachment = Attachment.ForWorkItem(
            item, file.FileName, content, User.TokenIssuedByUserId(), DateTime.UtcNow, out var error);
        var evidence = attachment is null
            ? null
            : RunEvidence.Record(
                run,
                item.RevisionToDevelop,
                new RunEvidenceDetails(request.Key, request.Order!.Value, request.Title, request.Caption, request.CriterionId),
                attachment,
                out error);
        if (evidence is null)
        {
            ModelState.AddModelError("", error!);
            return ValidationProblem();
        }

        db.Add(evidence);
        try
        {
            await store.SaveWithRowAsync(attachment!, content, db, ct);
        }
        catch (DbUpdateException)
        {
            // The same evidence was posted between the check above and this save.
            if (await FindEvidenceAsync(run, evidence.Key, ct) is { } first)
            {
                return ToDto(first);
            }

            throw;
        }

        return ToDto(evidence);
    }

    /// <summary>
    /// Raises a question that the session cannot settle: the item is blocked
    /// with it, and a Clarify round is opened, with a drafted form for a PM or
    /// BA to review, who are mailed about it. The item stays in Develop.
    /// </summary>
    [HttpPost("clarification-requests")]
    public async Task<ActionResult<RaisedClarificationDto>> RaiseClarification(
        int number, RaiseClarificationRequest request, CancellationToken ct)
    {
        if (await FindItemAsync(number, ct) is not { } item)
        {
            return NotFound();
        }

        var earlier = await db.RefinementRounds
            .CountAsync(r => r.WorkItemId == item.Id && r.Kind == RefinementKind.Clarify, ct);
        var round = RefinementRound.RequestClarificationInDevelop(
            item,
            earlier + 1,
            await FindRecipientsAsync(item, ct),
            request.Question,
            User.TokenIssuedByUserId(),
            DateTime.UtcNow,
            out var error);
        if (round is null)
        {
            return Conflict(error!);
        }

        if (request.CorrelationId != item.CorrelationIdOf(item.RevisionToDevelop))
        {
            return Outdated("The question is about", item);
        }

        db.Add(round);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The item changed since it was read, or another round took the number.
            return Conflict("The item was changed at the same moment. Pull its spec pack, and ask again if you still need to.");
        }

        // The request is saved, and would be refused a second time, so the
        // caller going away does not stop the rest.
        var isDrafted = await DraftAsync(item, round);
        await notifier.ClarificationRequestedAsync(item, round);
        return new RaisedClarificationDto(round.RoundNumber, isDrafted);
    }

    /// <summary>Has the round's form drafted. Returns whether it has a draft.</summary>
    private async Task<bool> DraftAsync(WorkItem item, RefinementRound round)
    {
        var draft = await drafter.DraftAsync(item, round, CancellationToken.None);
        if (draft.Definition is not { } definition || round.SaveDraft(definition).Count > 0)
        {
            return false;
        }

        try
        {
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A PM or BA drafted the form in the meantime, and theirs stays.
        }

        return true;
    }

    /// <summary>
    /// Whom the form asks: the person who reported the item, or the project's
    /// PMs and BAs, or the developers who serve as PM, when that person is not
    /// on the project any more.
    /// </summary>
    private async Task<List<int>> FindRecipientsAsync(WorkItem item, CancellationToken ct)
    {
        var members = await db.ProjectMembers.AsNoTracking()
            .Where(m => m.ProjectId == item.ProjectId)
            .OrderBy(m => m.UserId)
            .ToListAsync(ct);
        return members.Any(m => m.UserId == item.ReporterUserId)
            ? [item.ReporterUserId]
            : members.Where(m => m.ActingRoles(members).Any(role => role is ProjectRole.PM or ProjectRole.BA))
                .Select(m => m.UserId)
                .ToList();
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

    private Task<RunEvidence?> FindEvidenceAsync(DevelopmentRun run, string key, CancellationToken ct)
    {
        var name = key.Trim();
        return db.RunEvidence.AsNoTracking().Include(e => e.Attachment)
            .SingleOrDefaultAsync(e => e.DevelopmentRunId == run.Id && e.Key == name, ct);
    }

    private static RunEvidenceDto ToDto(RunEvidence evidence) => new(
        evidence.Key,
        evidence.Order,
        evidence.Title,
        evidence.Caption,
        evidence.CriterionId,
        AttachmentsController.ToDto(evidence.Attachment));

    private ObjectResult Outdated(string what, WorkItem item) => Conflict(
        $"{what} an outdated revision. Revision {item.RevisionToDevelop.RevisionNumber} "
        + $"of {item.Key} is the one to develop: pull its spec pack.");

    private ObjectResult Conflict(string reason) => Problem(reason, statusCode: StatusCodes.Status409Conflict);
}
