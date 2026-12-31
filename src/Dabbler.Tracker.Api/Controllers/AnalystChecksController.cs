using Dabbler.Security.Data;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Api.Notifications;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Drafting;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SharedRefinementOutcome = Dabbler.Tracker.Shared.WorkItems.RefinementOutcome;
using SharedWorkItemStage = Dabbler.Tracker.Shared.WorkItems.WorkItemStage;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// Where a PM or BA looks at what a run built before anyone is asked to test
/// it. A check is of images and recordings and not of the application, so no
/// gate of the pipeline looks at it.
/// </summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/items/{number:int}/analyst-checks")]
public class AnalystChecksController(
    TrackerDbContext db,
    DabblerSecurityDbContext security,
    RoundFormSender sender,
    WalkthroughMedia media,
    Notifier notifier) : ControllerBase
{
    /// <summary>The item's checks, first to last.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AnalystCheckDto>>> List(
        int projectId, int number, CancellationToken ct)
    {
        if (await db.FindMembershipAsync(projectId, User, ct) is null
            || await FindItemAsync(projectId, number, ct) is not { } item)
        {
            return NotFound();
        }

        var rounds = await ChecksOf(item).AsNoTracking()
            .Include(r => r.Assignments)
            .OrderBy(r => r.RoundNumber)
            .ToListAsync(ct);
        var runIds = await db.DevelopmentRuns
            .Where(r => r.WorkItemId == item.Id)
            .ToDictionaryAsync(r => r.Id, r => r.RunId, ct);
        var userIds = rounds.SelectMany(r => r.RecipientUserIds)
            .Concat(rounds.Select(r => r.RequestedByUserId))
            .Concat(rounds.Select(r => r.DecidedByUserId).OfType<int>())
            .Distinct()
            .ToList();
        var names = await security.AppUsers.AsNoTracking()
            .Where(user => userIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.DisplayName, ct);

        var listed = new List<AnalystCheckDto>();
        foreach (var round in rounds)
        {
            var revision = item.Revisions.Single(r => r.Id == round.BaseRevisionId);
            var answers = await db.ReadAnswersAsync(round, ct);
            var assignment = round.Assignments.Single();
            listed.Add(new AnalystCheckDto(
                round.RoundNumber,
                revision.RevisionNumber,
                runIds[round.DevelopmentRunId!.Value],
                names[round.RequestedByUserId],
                round.RequestedAtUtc,
                new RoundRecipientDto(
                    names[assignment.UserId],
                    assignment.AssignedAtUtc,
                    answers.FirstOrDefault()?.SubmittedAtUtc,
                    assignment.CancelledAtUtc),
                TestFindings.Read(answers, revision)
                    .Select(f => new CheckFindingDto(f.Criterion.Text, f.IsChangeRequest, f.Notes)).ToList(),
                round.Outcome is { } outcome ? Enum.Parse<SharedRefinementOutcome>(outcome.ToString()) : null,
                round.DecidedByUserId is { } decidedBy ? names[decidedBy] : null,
                round.DecidedAtUtc));
        }

        return listed;
    }

    /// <summary>
    /// Drafts the check of the evidence of the item's latest passed run, and
    /// mails the analyst their link. A mail that fails does not undo it.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<SentFormDto>> RequestCheck(
        int projectId, int number, RequestAnalystCheckRequest request, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmOrBaAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        if (await FindItemAsync(projectId, number, ct) is not { } item)
        {
            return NotFound();
        }

        var analystId = request.AnalystUserId!.Value;
        var members = await db.ProjectMembers.AsNoTracking().Where(m => m.ProjectId == projectId).ToListAsync(ct);
        if (members.SingleOrDefault(m => m.UserId == analystId)?.ActingRoles(members)
            .Any(role => role is ProjectRole.PM or ProjectRole.BA) != true)
        {
            ModelState.AddModelError(nameof(request.AnalystUserId), "Only a PM or BA of the project can be asked.");
            return ValidationProblem();
        }

        if (Pipeline.FindRunToCheck(item, await db.FindGateEvidenceAsync(item.Id, ct), out var error) is not { } run)
        {
            return Conflict(error!);
        }

        var evidence = await db.RunEvidence.AsNoTracking().Include(e => e.Attachment)
            .Where(e => e.DevelopmentRunId == run.Id)
            .ToListAsync(ct);
        if (!evidence.Any(e => e.Attachment.IsImage))
        {
            return Conflict($"Run {run.RunId}, the latest that passed, has no screenshot to check.");
        }

        var revision = item.Revisions.Single(r => r.Id == run.WorkItemRevisionId);
        var (form, mediaErrors) = await media.StampAsync(
            projectId, TestingFormDrafter.DraftCheck(item, revision, run, evidence), ct);
        if (mediaErrors.Count > 0)
        {
            return Conflict(string.Join(' ', mediaErrors));
        }

        var roundNumber = await ChecksOf(item).CountAsync(ct) + 1;
        RefinementRound round = null!;
        FormVersion version;
        try
        {
            version = await sender.PublishAsync(item, FormPurpose.Verify, form, User.UserId(), published =>
            {
                round = RefinementRound.RequestCheck(
                    item, run, roundNumber, analystId, published, User.UserId(), DateTime.UtcNow);
                db.Add(round);
            }, ct);
        }
        catch (DbUpdateException)
        {
            // Another check took the number between the count above and this save.
            return Conflict("A check was requested by someone else at the same moment. Reload the item to see it.");
        }

        return (await sender.MailAsync(round, version)).Single();
    }

    /// <summary>
    /// Closes a check that was answered. A change request sends the item to
    /// Clarify, with a round that asks the analyst, and otherwise a criterion
    /// that is wrong sends it to Develop, each with the notes as the reason.
    /// When everything looks right, the item stays as it is.
    /// </summary>
    [HttpPost("{roundNumber:int}/close")]
    public async Task<ActionResult<ClosedAnalystCheckDto>> Close(
        int projectId, int number, int roundNumber, CloseAnalystCheckRequest request, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmOrBaAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        if (await FindItemAsync(projectId, number, ct) is not { } item
            || await ChecksOf(item).SingleOrDefaultAsync(r => r.RoundNumber == roundNumber, ct) is not { } round)
        {
            return NotFound();
        }

        if (item.RowVersion != request.RowVersion)
        {
            return ChangedElsewhere();
        }

        if (Pipeline.FindRunToCheck(item, await db.FindGateEvidenceAsync(item.Id, ct), out var error) is not { } run)
        {
            return Conflict(error!);
        }

        var answers = await db.ReadAnswersAsync(round, ct);
        if (answers.Count == 0)
        {
            return Conflict("This check is not answered yet.");
        }

        var findings = TestFindings.Read(answers, item.Revisions.Single(r => r.Id == round.BaseRevisionId));
        var now = DateTime.UtcNow;
        if (round.CloseCheck(run, looksRight: findings.Count == 0, User.UserId(), now) is { } reason)
        {
            return Conflict(reason);
        }

        var why = TestFindings.Describe($"Analyst's check of run {run.RunId}.", TestingFormDrafter.Wrong, findings);
        RefinementRound? clarify = null;
        if (findings.Count > 0)
        {
            (var refused, clarify) = await db.SendBackAsync(item, findings, why, User.UserId(), now, ct);
            if (refused is not null)
            {
                return Conflict(refused);
            }
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The item or the check changed since it was read, or another round took the number.
            return ChangedElsewhere();
        }

        if (findings.Count > 0)
        {
            await notifier.SentBackAsync(item, "the analyst's check", why, User.UserId());
        }

        return new ClosedAnalystCheckDto(
            Enum.Parse<SharedRefinementOutcome>(round.Outcome!.Value.ToString()),
            Enum.Parse<SharedWorkItemStage>(item.Stage.ToString()),
            clarify?.RoundNumber);
    }

    private Task<WorkItem?> FindItemAsync(int projectId, int number, CancellationToken ct) =>
        db.WorkItems.Include(i => i.Revisions).Include(i => i.Events).AsSplitQuery()
            .SingleOrDefaultAsync(i => i.ProjectId == projectId && i.Number == number, ct);

    private IQueryable<RefinementRound> ChecksOf(WorkItem item) =>
        db.RefinementRounds.Where(r => r.WorkItemId == item.Id && r.Kind == RefinementKind.Check);

    private ObjectResult Conflict(string reason) => Problem(reason, statusCode: StatusCodes.Status409Conflict);

    private ObjectResult ChangedElsewhere() =>
        Conflict("This item was changed since you opened it. Reload it to continue from there.");
}
