using Dabbler.Security.Data;
using Dabbler.Tracker.Api.Attachments;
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
using SharedRefinementOutcome = Dabbler.Tracker.Shared.WorkItems.RefinementOutcome;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// The rounds of testing a work item, each about one deployment. Every member
/// of the project sees them, and a PM or BA asks for one.
/// </summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/items/{number:int}/testing-rounds")]
public class TestingRoundsController(
    TrackerDbContext db,
    DabblerSecurityDbContext security,
    RoundFormSender sender,
    AttachmentLinks links) : ControllerBase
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
        var userIds = assignments.SelectMany(a => new[] { a.UserId, a.AssignedByUserId })
            .Concat(rounds.Select(r => r.DecidedByUserId).OfType<int>())
            .Distinct()
            .ToList();
        var names = await security.AppUsers.AsNoTracking()
            .Where(user => userIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.DisplayName, ct);

        var images = await (
            from response in db.FormResponses
            join attachment in db.Attachments on response.Id equals attachment.FormResponseId
            where assignmentIds.Contains(response.FormAssignmentId) && attachment.ContentType.StartsWith("image/")
            select new { response.FormAssignmentId, attachment.Id, attachment.FileName }).ToListAsync(ct);
        var linksExpireAtUtc = DateTime.UtcNow + AttachmentLinks.ValidFor;

        var listed = new List<TestingRoundDto>();
        foreach (var round in rounds)
        {
            var deployment = deployments[round.DeploymentId!.Value];
            var revision = item.Revisions.Single(r => r.Id == round.BaseRevisionId);
            var findings = TestFindings.Read(await db.ReadAnswersAsync(round, ct), revision);
            listed.Add(new TestingRoundDto(
                round.RoundNumber,
                revision.RevisionNumber,
                deployment.Id,
                deployment.BuildVersion,
                deployment.Url,
                names[round.RequestedByUserId],
                round.RequestedAtUtc,
                round.Assignments.Select(a => new RoundRecipientDto(
                    names[a.UserId], a.AssignedAtUtc, answeredAt.GetValueOrDefault(a.Id), a.CancelledAtUtc)).ToList(),
                findings.Select(f => new TestFindingDto(
                    f.Criterion.Text, f.IsChangeRequest, names[f.UserId], f.Notes, LinkTo(f))).ToList(),
                round.Outcome is { } outcome ? Enum.Parse<SharedRefinementOutcome>(outcome.ToString()) : null,
                round.DecidedByUserId is { } decidedBy ? names[decidedBy] : null,
                round.DecidedAtUtc));
        }

        return listed;

        // Submitting checked that the image is there.
        string LinkTo(TestFinding finding) => links.Create(
            images.First(image => image.FormAssignmentId == finding.AssignmentId
                && image.FileName.Equals(finding.Screenshot, StringComparison.OrdinalIgnoreCase)).Id,
            linksExpireAtUtc);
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

        var evidence = await db.FindGateEvidenceAsync(item.Id, ct);
        if (Pipeline.FindBuildToTest(item, evidence, out var error) is not { } build)
        {
            return Problem(error, statusCode: StatusCodes.Status409Conflict);
        }

        var form = TestingFormDrafter.Draft(item, build.Revision, build.Run.ChangeSummary, build.Deployment);
        var roundNumber = evidence.TestingRounds.Count + 1;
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
