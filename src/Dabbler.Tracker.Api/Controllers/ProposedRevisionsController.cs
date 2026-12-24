using Dabbler.Security.Data;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Drafting;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// What the answers of a Clarify round make of the item, for the project's PMs
/// and BAs to decide on. Only their decision changes the item.
/// </summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/items/{number:int}/rounds/{roundNumber:int}")]
public class ProposedRevisionsController(
    TrackerDbContext db, DabblerSecurityDbContext security, IRevisionSynthesizer synthesizer) : ControllerBase
{
    /// <summary>The round's proposal, also once the round is decided.</summary>
    [HttpGet("proposal")]
    public async Task<ActionResult<RoundProposalDto>> Get(
        int projectId, int number, int roundNumber, CancellationToken ct)
    {
        var (item, round, refusal) = await FindRoundAsync(projectId, number, roundNumber, ct);
        if (refusal is not null)
        {
            return refusal;
        }

        if (round!.Proposal is not { } proposal)
        {
            return new RoundProposalDto(null);
        }

        var userIds = round.Assignments.Select(a => a.UserId).ToList();
        var names = await security.AppUsers.AsNoTracking()
            .Where(user => userIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.DisplayName, ct);
        var answers = (await ReadAnswersAsync(round, ct)).ToDictionary(
            a => a.Reference,
            a => new ProposalAnswerDto(names[a.UserId], a.Answered.Question, a.Answered.Answer));

        return new RoundProposalDto(new RevisionProposalDto(
            proposal.RevisionNumber,
            round.Outcome is null && proposal.RevisionNumber != item!.CurrentRevisionNumber,
            proposal.Note,
            ToDto(proposal.Specification),
            ToDto(proposal.AcceptanceCriteria),
            proposal.ApplyTo(item!).SpecificationMarkdown));

        List<ProposedPartDto> ToDto(IReadOnlyList<ProposedPart> parts) => parts
            .Select(part => new ProposedPartDto(
                part.Before, part.After, part.Answers.Select(a => answers[a]).ToList(), part.CriterionId))
            .ToList();
    }

    /// <summary>
    /// Has the app's AI make a proposal from the answers submitted so far, on
    /// the item's current revision, in place of the one before.
    /// </summary>
    [HttpPost("proposal")]
    public async Task<ActionResult> Propose(int projectId, int number, int roundNumber, CancellationToken ct)
    {
        var (item, round, refusal) = await FindRoundAsync(projectId, number, roundNumber, ct);
        if (refusal is not null)
        {
            return refusal;
        }

        if (round!.ReasonToRefuseDecision(item!) is { } reason)
        {
            return Conflict(reason);
        }

        var answers = await ReadAnswersAsync(round, ct);
        if (answers.Count == 0)
        {
            return Conflict("Nobody has answered this round yet.");
        }

        var userIds = round.Assignments.Select(a => a.UserId).ToList();
        var roles = await db.ProjectMembers.AsNoTracking()
            .Where(m => m.ProjectId == projectId && userIds.Contains(m.UserId))
            .ToDictionaryAsync(m => m.UserId, m => m.Roles, ct);
        var synthesis = await synthesizer.SynthesizeAsync(
            new RevisionRequest(
                item!,
                item!.Revisions.Single(r => r.Id == round.BaseRevisionId),
                round.Reason,
                answers.Select(a => new RoundAnswer(
                    a.Reference, roles.GetValueOrDefault(a.UserId) ?? [], a.Answered.Question, a.Answered.Answer))
                    .ToList()),
            ct);
        if (synthesis.Proposal is not { } proposal)
        {
            return Problem(synthesis.Failure, statusCode: StatusCodes.Status502BadGateway);
        }

        round.Propose(item, proposal);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict("The round changed while the revision was being proposed. Reload the page to see it.");
        }

        return NoContent();
    }

    /// <summary>
    /// Makes what the person saw, with their edits if they made any, the item's
    /// approved revision, and closes the round.
    /// </summary>
    [HttpPost("approve")]
    public Task<ActionResult> Approve(
        int projectId, int number, int roundNumber, ApproveRevisionRequest request, CancellationToken ct) =>
        DecideAsync(
            projectId,
            number,
            roundNumber,
            request.RowVersion,
            (item, round) =>
            {
                if (round.ReasonToRefuseApproval(item) is { } reason)
                {
                    return Conflict(reason);
                }

                var content = new WorkItemContent(
                    item.Title,
                    item.CurrentRevision.Summary,
                    request.SpecificationMarkdown,
                    request.AcceptanceCriteria.Select(c => (c.Id, c.Text)).ToList());
                if (round.Approve(item, content, User.UserId(), DateTime.UtcNow) is { } error)
                {
                    ModelState.AddModelError(nameof(request.AcceptanceCriteria), error);
                    return ValidationProblem();
                }

                return null;
            },
            ct);

    /// <summary>Approves the item's current revision as it is, and closes the round.</summary>
    [HttpPost("no-change-needed")]
    public Task<ActionResult> ApproveWithoutChange(
        int projectId, int number, int roundNumber, NoChangeNeededRequest request, CancellationToken ct) =>
        DecideAsync(
            projectId,
            number,
            roundNumber,
            request.RowVersion,
            (item, round) => round.ApproveWithoutChange(item, User.UserId(), DateTime.UtcNow) is { } reason
                ? Conflict(reason)
                : null,
            ct);

    /// <summary>Makes the decision, which returns its refusal, or null when it was made.</summary>
    private async Task<ActionResult> DecideAsync(
        int projectId,
        int number,
        int roundNumber,
        int rowVersion,
        Func<WorkItem, RefinementRound, ActionResult?> decide,
        CancellationToken ct)
    {
        const string changedElsewhere =
            "This item was changed since you opened it. Reload the page to continue from there.";
        var (item, round, refusal) = await FindRoundAsync(projectId, number, roundNumber, ct);
        if (refusal is not null)
        {
            return refusal;
        }

        if (item!.RowVersion != rowVersion)
        {
            return Conflict(changedElsewhere);
        }

        if (decide(item, round!) is { } reason)
        {
            return reason;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another change came between the read above and this save.
            return Conflict(changedElsewhere);
        }

        return NoContent();
    }

    /// <summary>The item with its revisions and the round, or why the caller has no say in it.</summary>
    private async Task<(WorkItem? Item, RefinementRound? Round, ActionResult? Refusal)> FindRoundAsync(
        int projectId, int number, int roundNumber, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmOrBaAsync(db, projectId, ct) is { } refusal)
        {
            return (null, null, refusal);
        }

        var item = await db.WorkItems.Include(i => i.Revisions)
            .SingleOrDefaultAsync(i => i.ProjectId == projectId && i.Number == number, ct);
        var round = item is null
            ? null
            : await db.RefinementRounds.Include(r => r.Assignments).SingleOrDefaultAsync(
                r => r.WorkItemId == item.Id && r.Kind == RefinementKind.Clarify && r.RoundNumber == roundNumber, ct);
        return round is null ? (null, null, NotFound()) : (item, round, null);
    }

    /// <summary>What was submitted for the round, person by person.</summary>
    private async Task<List<(AnswerReference Reference, int UserId, AnsweredQuestion Answered)>> ReadAnswersAsync(
        RefinementRound round, CancellationToken ct)
    {
        var submitted = await (
            from assignment in db.FormAssignments
            join version in db.FormVersions on assignment.FormVersionId equals version.Id
            join response in db.FormResponses on assignment.Id equals response.FormAssignmentId
            where assignment.RefinementRoundId == round.Id && response.SubmittedAtUtc != null
            orderby assignment.Id
            select new { assignment.Id, assignment.UserId, version.DefinitionJson, response.DataJson })
            .ToListAsync(ct);
        return submitted
            .SelectMany(s => AnswerReader.Read(s.DefinitionJson, s.DataJson)
                .Select(answered => (new AnswerReference(s.Id, answered.FieldId), s.UserId, answered)))
            .ToList();
    }

    private ObjectResult Conflict(string reason) => Problem(reason, statusCode: StatusCodes.Status409Conflict);
}
