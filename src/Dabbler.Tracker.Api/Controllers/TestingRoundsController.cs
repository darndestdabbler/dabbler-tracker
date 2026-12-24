using Dabbler.Security.Data;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Drafting;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FormPurpose = Dabbler.Tracker.Domain.Forms.FormPurpose;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// The rounds of testing a work item, each about one deployment. Every member
/// of the project sees them, and a PM or BA asks for one.
/// </summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/items/{number:int}/testing-rounds")]
public class TestingRoundsController(
    TrackerDbContext db, DabblerSecurityDbContext security, RoundFormSender sender) : ControllerBase
{
    /// <summary>The item's testing rounds, first to last.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TestingRoundDto>>> List(
        int projectId, int number, CancellationToken ct)
    {
        if (await db.FindMembershipAsync(projectId, User, ct) is null
            || await FindItemAsync(projectId, number, ct) is not { } item)
        {
            return NotFound();
        }

        var rounds = await TestingRoundsOf(item).AsNoTracking()
            .Include(r => r.Assignments)
            .OrderBy(r => r.RoundNumber)
            .ToListAsync(ct);
        var assignments = rounds.SelectMany(r => r.Assignments).ToList();

        var deploymentIds = assignments.Select(a => a.DeploymentId).ToList();
        var deployments = await db.Deployments.AsNoTracking()
            .Where(d => deploymentIds.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, ct);
        var assignmentIds = assignments.Select(a => a.Id).ToList();
        var answeredAt = await db.FormResponses
            .Where(r => assignmentIds.Contains(r.FormAssignmentId) && r.SubmittedAtUtc != null)
            .ToDictionaryAsync(r => r.FormAssignmentId, r => r.SubmittedAtUtc, ct);
        var userIds = assignments.SelectMany(a => new[] { a.UserId, a.AssignedByUserId }).Distinct().ToList();
        var names = await security.AppUsers.AsNoTracking()
            .Where(user => userIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.DisplayName, ct);

        return rounds.Select(round =>
        {
            // All assignments of a round are pinned to the same deployment.
            var deployment = deployments[round.Assignments[0].DeploymentId!.Value];
            return new TestingRoundDto(
                round.RoundNumber,
                item.Revisions.Single(r => r.Id == round.BaseRevisionId).RevisionNumber,
                deployment.Id,
                deployment.BuildVersion,
                deployment.Url,
                names[round.RequestedByUserId],
                round.RequestedAtUtc,
                round.Assignments.Select(a => new RoundRecipientDto(
                    names[a.UserId], a.AssignedAtUtc, answeredAt.GetValueOrDefault(a.Id))).ToList());
        }).ToList();
    }

    /// <summary>
    /// Drafts the testing form, asks each recipient to fill it in about the
    /// item's latest test deployment, and mails them their links. A mail that
    /// fails does not undo it.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<List<SentFormDto>>> RequestTesting(
        int projectId, int number, RequestTestingRequest request, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmOrBaAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        if (await FindItemAsync(projectId, number, ct) is not { } item)
        {
            return NotFound();
        }

        var recipients = request.RecipientUserIds.Distinct().ToList();
        if (await db.ProjectMembers.CountAsync(
            m => m.ProjectId == projectId && recipients.Contains(m.UserId), ct) < recipients.Count)
        {
            ModelState.AddModelError(
                nameof(request.RecipientUserIds), "Only members of the project can be asked.");
            return ValidationProblem();
        }

        var evidence = new GateEvidence
        {
            Runs = await db.DevelopmentRuns.Where(r => r.WorkItemId == item.Id).ToListAsync(ct),
            Deployments = await db.Deployments.Where(d => d.Items.Any(i => i.Id == item.Id)).ToListAsync(ct)
        };
        if (Pipeline.FindBuildToTest(item, evidence, out var error) is not { } build)
        {
            return Problem(error, statusCode: StatusCodes.Status409Conflict);
        }

        var form = TestingFormDrafter.Draft(item, build.Revision, build.Run.ChangeSummary, build.Deployment);
        var roundNumber = await TestingRoundsOf(item).CountAsync(ct) + 1;
        RefinementRound round = null!;
        FormVersion version;
        try
        {
            version = await sender.PublishAsync(item, FormPurpose.Verify, form, User.UserId(), published =>
            {
                round = RefinementRound.RequestTesting(
                    item, build, roundNumber, recipients, published, User.UserId(), DateTime.UtcNow);
                db.Add(round);
            }, ct);
        }
        catch (DbUpdateException)
        {
            // Another round took the number between the count above and this save.
            return Problem(
                "Testing was requested by someone else at the same moment. Reload the item to see it.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return await sender.MailAsync(round, version);
    }

    private Task<WorkItem?> FindItemAsync(int projectId, int number, CancellationToken ct) =>
        db.WorkItems.Include(i => i.Revisions).Include(i => i.Events).AsSplitQuery()
            .SingleOrDefaultAsync(i => i.ProjectId == projectId && i.Number == number, ct);

    private IQueryable<RefinementRound> TestingRoundsOf(WorkItem item) =>
        db.RefinementRounds.Where(r => r.WorkItemId == item.Id && r.Kind == RefinementKind.Verify);
}
