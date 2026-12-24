using System.Net.Mail;
using Dabbler.Security.Data;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FormPurpose = Dabbler.Tracker.Domain.Forms.FormPurpose;
using SharedRefinementOutcome = Dabbler.Tracker.Shared.WorkItems.RefinementOutcome;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// The rounds of clarifying a work item. Every member of the project sees
/// them, and a PM or BA opens one and sends its form. A round does not change the item.
/// </summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/items/{number:int}/rounds")]
public class RefinementRoundsController(
    TrackerDbContext db,
    DabblerSecurityDbContext security,
    FormLinkService links,
    ILogger<RefinementRoundsController> logger) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<RefinementRoundsDto>> List(int projectId, int number, CancellationToken ct)
    {
        if (await db.FindMembershipAsync(projectId, User, ct) is null
            || await FindItemAsync(projectId, number, ct) is not { } item)
        {
            return NotFound();
        }

        var rounds = await ClarifyRoundsOf(item).AsNoTracking()
            .Include(r => r.Assignments)
            .OrderBy(r => r.RoundNumber)
            .ToListAsync(ct);

        var assignmentIds = rounds.SelectMany(r => r.Assignments).Select(a => a.Id).ToList();
        var answeredAt = await db.FormResponses
            .Where(r => assignmentIds.Contains(r.FormAssignmentId) && r.SubmittedAtUtc != null)
            .ToDictionaryAsync(r => r.FormAssignmentId, r => r.SubmittedAtUtc, ct);

        var userIds = rounds.SelectMany(r => r.RecipientUserIds)
            .Concat(rounds.Select(r => r.RequestedByUserId))
            .Concat(rounds.Select(r => r.DecidedByUserId).OfType<int>())
            .Distinct()
            .ToList();
        var names = await NamesOfAsync(userIds, ct);

        return new RefinementRoundsDto(
            rounds.Select(round => new RefinementRoundDto(
                round.RoundNumber,
                item.Revisions.Single(r => r.Id == round.BaseRevisionId).RevisionNumber,
                round.Reason,
                names[round.RequestedByUserId],
                round.RequestedAtUtc,
                round.RecipientUserIds.Select(userId =>
                {
                    var assignment = round.Assignments.SingleOrDefault(a => a.UserId == userId);
                    return new RoundRecipientDto(
                        names[userId],
                        assignment?.AssignedAtUtc,
                        assignment is null ? null : answeredAt.GetValueOrDefault(assignment.Id));
                }).ToList(),
                round.Outcome is { } outcome ? Enum.Parse<SharedRefinementOutcome>(outcome.ToString()) : null,
                round.DecidedByUserId is { } decidedBy ? names[decidedBy] : null,
                round.DecidedAtUtc)).ToList(),
            RefinementRound.NeedsReason(rounds.Count + 1));
    }

    /// <summary>
    /// Requests clarification: opens a round on the item's current revision
    /// and records whom to ask. Nothing is sent to them yet.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult> RequestClarification(
        int projectId, int number, RequestClarificationRequest request, CancellationToken ct)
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

        var earlier = await ClarifyRoundsOf(item).CountAsync(ct);
        var round = RefinementRound.RequestClarification(
            item, earlier + 1, recipients, request.Reason, User.UserId(), DateTime.UtcNow, out var error);
        if (round is null)
        {
            return Problem(error, statusCode: StatusCodes.Status409Conflict);
        }

        db.Add(round);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another round took the number between the count above and this save.
            return Problem(
                "Another round was opened at the same moment. Reload the item to see it.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return NoContent();
    }

    /// <summary>
    /// Publishes the reviewed form, asks each recipient of the round to fill it
    /// in, and mails them their links. It is sent once: a mail that fails does
    /// not undo it.
    /// </summary>
    [HttpPost("{roundNumber:int}/send")]
    public async Task<ActionResult<List<SentFormDto>>> Send(
        int projectId, int number, int roundNumber, SendRoundRequest request, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmOrBaAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        if (await FindItemAsync(projectId, number, ct) is not { } item
            || await ClarifyRoundsOf(item).Include(r => r.Assignments)
                .SingleOrDefaultAsync(r => r.RoundNumber == roundNumber, ct) is not { } round)
        {
            return NotFound();
        }

        if (round.ReasonToRefuseSending(item) is { } reason)
        {
            return Problem(reason, statusCode: StatusCodes.Status409Conflict);
        }

        foreach (var error in FormDefinitionValidator.ValidateClarifyDraft(request.Definition))
        {
            ModelState.AddModelError(nameof(request.Definition), error);
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem();
        }

        FormVersion version;
        try
        {
            version = await PublishAndAssignAsync(projectId, item, round, request, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problem(
                "The round changed while the form was being sent. Reload the page to see it.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var names = await NamesOfAsync(round.RecipientUserIds, CancellationToken.None);
        var sent = new List<SentFormDto>();
        foreach (var assignment in round.Assignments)
        {
            sent.Add(new SentFormDto(
                names[assignment.UserId],
                new FormAssignmentDto(
                    assignment.Id, version.FormDefinitionId, version.VersionNumber, assignment.UserId),
                await MailAsync(assignment)));
        }

        return sent;
    }

    /// <summary>All of it or nothing. Several saves, because each part needs the id of the one before.</summary>
    private async Task<FormVersion> PublishAndAssignAsync(
        int projectId, WorkItem item, RefinementRound round, SendRoundRequest request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // The form's name is what the mail and the recipient's page call it.
        var title = FormDefinitionValidator.Validate(request.Definition).Title!;
        var form = new FormDefinition
        {
            OrganizationId = item.OrganizationId,
            ProjectId = projectId,
            Name = title.Length <= FormDefinition.MaxNameLength ? title : title[..FormDefinition.MaxNameLength]
        };
        db.Add(form);
        await db.SaveChangesAsync(ct);

        var now = DateTime.UtcNow;
        var version = FormVersion.Publish(
            form, 1, FormPurpose.Clarify, request.Definition, User.UserId(), now, out _)!;
        db.Add(version);
        await db.SaveChangesAsync(ct);

        round.Send(item, version, User.UserId(), now);
        await db.SaveChangesAsync(ct);

        await transaction.CommitAsync(ct);
        return version;
    }

    /// <summary>
    /// Whether the link was mailed. The caller going away does not stop it: the
    /// form is sent already, and cannot be sent again.
    /// </summary>
    private async Task<bool> MailAsync(FormAssignment assignment)
    {
        try
        {
            return await links.SendAsync(assignment, CancellationToken.None) == FormLinkOutcome.Done;
        }
        catch (SmtpException ex)
        {
            logger.LogWarning(ex, "The form link of assignment {AssignmentId} was not mailed.", assignment.Id);
            return false;
        }
    }

    private Task<Dictionary<int, string>> NamesOfAsync(List<int> userIds, CancellationToken ct) =>
        security.AppUsers.AsNoTracking()
            .Where(user => userIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.DisplayName, ct);

    private Task<WorkItem?> FindItemAsync(int projectId, int number, CancellationToken ct) =>
        db.WorkItems.Include(i => i.Revisions)
            .SingleOrDefaultAsync(i => i.ProjectId == projectId && i.Number == number, ct);

    private IQueryable<RefinementRound> ClarifyRoundsOf(WorkItem item) =>
        db.RefinementRounds.Where(r => r.WorkItemId == item.Id && r.Kind == RefinementKind.Clarify);
}
