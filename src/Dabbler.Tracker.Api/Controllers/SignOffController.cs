using Dabbler.Security.Data;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Api.Notifications;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ItemLinkType = Dabbler.Tracker.Domain.WorkItems.ItemLinkType;
using SharedRefinementOutcome = Dabbler.Tracker.Shared.WorkItems.RefinementOutcome;
using SharedWorkItemStage = Dabbler.Tracker.Shared.WorkItems.WorkItemStage;
using WorkItemStage = Dabbler.Tracker.Domain.WorkItems.WorkItemStage;
using WorkItemType = Dabbler.Tracker.Domain.WorkItems.WorkItemType;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>Where a PM or BA decides what follows from the answers of a testing round.</summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/items/{number:int}/testing-rounds/{roundNumber:int}/sign-off")]
public class SignOffController(
    TrackerDbContext db, DabblerSecurityDbContext security, Notifier notifier) : ControllerBase
{
    private const int MaxTitleLength = 200;

    /// <summary>
    /// Signs the round off, once everyone it asked has answered, but for those whose form was cancelled. A change
    /// request sends the item to Clarify, with a round that asks who made it;
    /// a failed criterion sends it to Develop, or becomes an issue of its own.
    /// Without either, or with every failure in an issue, the build is accepted.
    /// When the item is sent back, the people who work on it are mailed.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<SignedOffDto>> SignOff(
        int projectId, int number, int roundNumber, SignOffRequest request, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmOrBaAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        var item = await db.WorkItems.Include(i => i.Revisions).Include(i => i.Events).AsSplitQuery()
            .SingleOrDefaultAsync(i => i.ProjectId == projectId && i.Number == number, ct);
        if (item is null)
        {
            return NotFound();
        }

        var evidence = await db.FindGateEvidenceAsync(item.Id, ct);
        if (evidence.TestingRounds.SingleOrDefault(r => r.RoundNumber == roundNumber) is not { } round)
        {
            return NotFound();
        }

        if (item.RowVersion != request.RowVersion)
        {
            return ChangedElsewhere();
        }

        if (Pipeline.FindBuildToTest(item, evidence, out var error) is not { } build)
        {
            return Conflict(error!);
        }

        if (round.AsksNobody)
        {
            return Conflict("Every form of this round was cancelled. Ask someone to test the build again.");
        }

        var answers = await db.ReadAnswersAsync(round, ct);
        if (answers.Select(a => a.Reference.AssignmentId).Distinct().Count()
            < round.Assignments.Count(a => a.CancelledAtUtc is null))
        {
            return Conflict("Not everyone who was asked has answered this round yet.");
        }

        var findings = TestFindings.Read(answers, build.Revision);
        var failures = findings.Where(f => !f.IsChangeRequest).ToList();
        if (failures.Count > 0 && request.FailuresGoTo is null)
        {
            ModelState.AddModelError(
                nameof(request.FailuresGoTo), "A criterion failed. Say whether it goes back to Develop or to a linked issue.");
            return ValidationProblem();
        }

        var toIssues = request.FailuresGoTo == FailureDestination.LinkedIssues ? failures : [];
        var toChange = findings.Except(toIssues).ToList();
        var now = DateTime.UtcNow;
        if (round.SignOff(build, isAccepted: toChange.Count == 0, User.UserId(), now) is { } reason)
        {
            return Conflict(reason);
        }

        var why = TestFindings.Describe($"Testing build {build.Deployment.BuildVersion}.", "Failed", toChange);
        RefinementRound? clarify = null;
        if (toChange.Count > 0)
        {
            (var refused, clarify) = await db.SendBackAsync(item, toChange, why, User.UserId(), now, ct);
            if (refused is not null)
            {
                return Conflict(refused);
            }
        }

        var issues = await SplitAsync(item, build, toIssues, now, ct);
        db.AddRange(issues);
        try
        {
            // In two saves, because a link needs the id of its issue.
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.SaveChangesAsync(ct);
            db.AddRange(issues.Select(
                issue => ItemLink.Create(issue, item, ItemLinkType.RelatesTo, User.UserId(), now, out _)!));
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The item or the round changed since it was read, or another item
            // or round took a number.
            return ChangedElsewhere();
        }

        if (toChange.Count > 0)
        {
            await notifier.SentBackAsync(item, "testing", why, User.UserId());
        }

        return new SignedOffDto(
            Enum.Parse<SharedRefinementOutcome>(round.Outcome!.Value.ToString()),
            Enum.Parse<SharedWorkItemStage>(item.Stage.ToString()),
            issues.Select(i => i.Number).ToList(),
            clarify?.RoundNumber);
    }

    /// <summary>One new issue for each failed criterion, with what everyone wrote about it.</summary>
    private async Task<List<WorkItem>> SplitAsync(
        WorkItem item, BuildToTest build, List<TestFinding> failures, DateTime now, CancellationToken ct)
    {
        if (failures.Count == 0)
        {
            return [];
        }

        var userIds = failures.Select(f => f.UserId).ToList();
        var names = await security.AppUsers.AsNoTracking()
            .Where(user => userIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.DisplayName, ct);
        var project = await db.Projects.SingleAsync(p => p.Id == item.ProjectId, ct);
        var next = await db.FindNextPlaceAsync(item.ProjectId, WorkItemType.Issue, ct);
        return failures.GroupBy(f => f.Criterion).Select((failed, index) => WorkItem.Create(
            project,
            WorkItemType.Issue,
            next.Number + index,
            next.PriorityRank + index,
            parent: null,
            new WorkItemContent(
                TestFindings.Shorten($"{item.Key} fails: {failed.Key.Text.ReplaceLineEndings(" ")}", MaxTitleLength),
                $"Found when build {build.Deployment.BuildVersion} of {item.Key} was tested.",
                string.Join("\n\n", failed.Select(f =>
                    $"{names[f.UserId]}, with the screenshot {f.Screenshot}:\n\n{Quote(f.Notes)}")),
                [(null, failed.Key.Text)]),
            User.UserId(),
            now,
            out _)!).ToList();
    }

    private static string Quote(string text) =>
        string.Join('\n', text.ReplaceLineEndings("\n").Split('\n').Select(line => $"> {line}"));

    private ObjectResult Conflict(string reason) => Problem(reason, statusCode: StatusCodes.Status409Conflict);

    private ObjectResult ChangedElsewhere() =>
        Conflict("This item was changed since you opened it. Reload it to continue from there.");
}
