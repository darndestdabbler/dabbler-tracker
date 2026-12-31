using System.Security.Claims;
using Dabbler.Security.Data;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Api.Notifications;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.Signing;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Forms;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FormPurpose = Dabbler.Tracker.Domain.Forms.FormPurpose;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// Everyone's assignments on one project, for its PMs and for a SystemAdmin to
/// read and, once submitted, to correct. A PM cancels one that is not submitted. The person whom one asks has it from <see cref="FormAssignmentsController"/>.
/// </summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/assignments")]
public class ProjectAssignmentsController(
    TrackerDbContext db,
    DabblerSecurityDbContext security,
    WalkthroughMedia media,
    SubmissionRules rules,
    ISignatureService signatures,
    Notifier notifier) : ControllerBase
{
    /// <summary>The project's assignments that match the query, last sent first.</summary>
    [HttpGet]
    public async Task<ActionResult<ProjectAssignmentsDto>> List(
        int projectId, [FromQuery] ProjectAssignmentQuery query, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmOrSystemAdminAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        var all = AssignmentsOf(projectId);
        var askedIds = await all.Select(a => a.Assignment.UserId).Distinct().ToListAsync(ct);
        var people = await security.AppUsers.AsNoTracking()
            .Where(user => askedIds.Contains(user.Id))
            .OrderBy(user => user.DisplayName)
            .Select(user => new AssigneeDto(user.Id, user.DisplayName))
            .ToListAsync(ct);

        var matching = all;
        if (query.UserId is { } userId)
        {
            matching = matching.Where(a => a.Assignment.UserId == userId);
        }

        matching = query.State switch
        {
            AssignmentState.Cancelled => matching.Where(a => a.Assignment.CancelledAtUtc != null),
            AssignmentState.NotOpened => matching.Where(
                a => a.Assignment.CancelledAtUtc == null && a.Response == null),
            AssignmentState.Draft => matching.Where(a => a.Assignment.CancelledAtUtc == null
                && a.Response != null && a.Response.SubmittedAtUtc == null),
            AssignmentState.Submitted => matching.Where(a => a.Response != null && a.Response.SubmittedAtUtc != null),
            _ => matching
        };

        return new ProjectAssignmentsDto(
            await db.Projects.Where(p => p.Id == projectId).Select(p => p.Name).SingleAsync(ct),
            people,
            await ReadAsync(matching, people, ct),
            CanCancel: (await db.FindActingRolesAsync(projectId, User, ct))?.Contains(ProjectRole.PM) == true);
    }

    /// <summary>
    /// One assignment of the project, with its form as its person saved or
    /// submitted it, or as it was corrected since. Its files are at /attachments/{id} below it, which
    /// <see cref="AttachmentsController"/> has.
    /// </summary>
    [HttpGet("{assignmentId:int}")]
    public async Task<ActionResult<ProjectAssignmentAnswersDto>> Get(
        int projectId, int assignmentId, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmOrSystemAdminAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        var matching = AssignmentsOf(projectId).Where(a => a.Assignment.Id == assignmentId);
        var form = await matching
            .Select(a => new
            {
                a.Assignment.UserId,
                a.DefinitionJson,
                AnswersJson = a.Response == null ? null : a.Response.DataJson,
                ResponseId = a.Response == null ? (int?)null : a.Response.Id,
                CanCorrect = a.Response != null && a.Response.SubmittedAtUtc != null
                    && (a.Round == null || a.Round.Outcome == null)
            })
            .SingleOrDefaultAsync(ct);
        if (form is null)
        {
            return NotFound();
        }

        var person = await security.AppUsers.AsNoTracking()
            .Where(user => user.Id == form.UserId)
            .Select(user => new AssigneeDto(user.Id, user.DisplayName))
            .SingleAsync(ct);
        var files = await db.Attachments.AsNoTracking()
            .Where(a => a.FormResponseId != null && a.FormResponseId == form.ResponseId)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);
        var corrected = await db.FindLastCorrectionAsync(security, assignmentId, ct);
        return new ProjectAssignmentAnswersDto(
            (await ReadAsync(matching, [person], ct)).Single(),
            await media.LinkAsync(projectId, form.DefinitionJson, ct),
            corrected?.AnswersJson ?? form.AnswersJson,
            files.Select(AttachmentsController.ToDto).ToList(),
            form.CanCorrect,
            corrected?.Correction);
    }

    /// <summary>
    /// Stores the corrected answers of a submitted form beside the person's own,
    /// signed by the caller, until the form's round is decided. A proposal that
    /// was made from the answers before is dropped. The person is mailed.
    /// </summary>
    [HttpPost("{assignmentId:int}/corrections")]
    public async Task<ActionResult> Correct(
        int projectId, int assignmentId, CorrectFormRequest request, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmOrSystemAdminAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        var assigned = await (
            from assignment in db.FormAssignments
            join version in db.FormVersions on assignment.FormVersionId equals version.Id
            join form in db.FormDefinitions on version.FormDefinitionId equals form.Id
            where assignment.Id == assignmentId && form.ProjectId == projectId
            select new { assignment, version, FormName = form.Name }).SingleOrDefaultAsync(ct);
        if (assigned is null)
        {
            return NotFound();
        }

        var response = await db.FormResponses.Include(r => r.Corrections)
            .SingleOrDefaultAsync(r => r.FormAssignmentId == assignmentId, ct);
        if (response?.Status != FormResponseStatus.Submitted)
        {
            return Conflict("Only a submitted form can be corrected.");
        }

        var round = await db.RefinementRounds.SingleOrDefaultAsync(r => r.Id == assigned.assignment.RefinementRoundId, ct);
        if (round?.CorrectAnswers() is { } decided)
        {
            return Conflict(decided);
        }

        if (response.Corrections.LastOrDefault()?.Number != request.LastCorrectionNumber)
        {
            return ChangedElsewhere();
        }

        foreach (var (key, message) in await rules.CheckAsync(
            assigned.assignment, assigned.version, response.Id, request.Data, ct))
        {
            ModelState.AddModelError(key, message);
        }

        if (ModelState.IsValid
            && response.Correct(
                request.Data,
                request.Reason,
                User.UserId(),
                User.FindFirstValue(ClaimTypes.Email)!,
                DateTime.UtcNow,
                signatures) is { } reason)
        {
            ModelState.AddModelError(nameof(request.Data), reason);
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem();
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another correction, or a decision on the round, came between the reads above and this save.
            return ChangedElsewhere();
        }

        await notifier.AnswersCorrectedAsync(response, assigned.FormName);
        return NoContent();
    }

    /// <summary>
    /// Cancels a form that is not submitted, which then takes no answers. The
    /// person is mailed.
    /// </summary>
    [HttpPost("{assignmentId:int}/cancel")]
    public async Task<ActionResult> Cancel(
        int projectId, int assignmentId, CancelAssignmentRequest request, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        var assigned = await (
            from assignment in db.FormAssignments
            join version in db.FormVersions on assignment.FormVersionId equals version.Id
            join form in db.FormDefinitions on version.FormDefinitionId equals form.Id
            where assignment.Id == assignmentId && form.ProjectId == projectId
            select new { assignment, form }).SingleOrDefaultAsync(ct);
        if (assigned is null)
        {
            return NotFound();
        }

        var response = await db.FormResponses.SingleOrDefaultAsync(r => r.FormAssignmentId == assignmentId, ct);
        if (assigned.assignment.Cancel(response, request.Reason, User.UserId(), DateTime.UtcNow) is { } reason)
        {
            return Conflict(reason);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // It was submitted, or cancelled, between the reads above and this save.
            return Conflict("This form was submitted or cancelled since you opened the page. Reload it to see.");
        }

        await notifier.FormCancelledAsync(assigned.assignment, assigned.form);
        return NoContent();
    }

    private ObjectResult Conflict(string reason) => Problem(reason, statusCode: StatusCodes.Status409Conflict);

    private ObjectResult ChangedElsewhere() => Conflict(
        "This form was corrected, or its round decided, since you opened it. Reload the page to continue from there.");

    /// <summary>The assignments, last sent first. The people are those whom they ask, or more.</summary>
    private async Task<List<ProjectAssignmentDto>> ReadAsync(
        IQueryable<AssignmentRow> assignments, List<AssigneeDto> people, CancellationToken ct)
    {
        var rows = await assignments
            .OrderByDescending(a => a.Assignment.AssignedAtUtc).ThenByDescending(a => a.Assignment.Id)
            .Select(a => new
            {
                a.Assignment,
                a.FormName,
                a.Purpose,
                a.Item,
                RoundKind = a.Round == null ? (RefinementKind?)null : a.Round.Kind,
                RoundNumber = a.Round == null ? 0 : a.Round.RoundNumber,
                Response = a.Response == null
                    ? null
                    : new FormResponseDto(a.Response.SavedAtUtc, a.Response.SubmittedAtUtc)
            })
            .ToListAsync(ct);
        var cancellations = await security.FindCancellationsAsync(rows.Select(row => row.Assignment), ct);

        return rows.Select(row => new ProjectAssignmentDto(
            row.Assignment.Id,
            row.FormName,
            // An analyst's check has a testing form too, and tests no deployment.
            row.Purpose == FormPurpose.Verify && row.RoundKind != RefinementKind.Check,
            row.Item is { } item ? new AssignmentItemDto(item.Number, item.Key, item.Title) : null,
            row.RoundKind is { } kind
                ? new AssignmentRoundDto(Enum.Parse<RoundKind>(kind.ToString()), row.RoundNumber)
                : null,
            people.Single(person => person.UserId == row.Assignment.UserId),
            row.Assignment.AssignedAtUtc,
            AssignmentStates.Of(row.Response, isCancelled: row.Assignment.CancelledAtUtc is not null),
            row.Response,
            cancellations.GetValueOrDefault(row.Assignment.Id))).ToList();
    }

    private IQueryable<AssignmentRow> AssignmentsOf(int projectId) =>
        from assignment in db.FormAssignments.AsNoTracking()
        join version in db.FormVersions on assignment.FormVersionId equals version.Id
        join form in db.FormDefinitions on version.FormDefinitionId equals form.Id
        where form.ProjectId == projectId
        from item in db.WorkItems.Where(i => i.Id == assignment.WorkItemId).DefaultIfEmpty()
        from round in db.RefinementRounds.Where(r => r.Id == assignment.RefinementRoundId).DefaultIfEmpty()
        from response in db.FormResponses.Where(r => r.FormAssignmentId == assignment.Id).DefaultIfEmpty()
        select new AssignmentRow
        {
            Assignment = assignment,
            FormName = form.Name,
            Purpose = version.Purpose,
            DefinitionJson = version.DefinitionJson,
            Item = item,
            Round = round,
            Response = response
        };

    private sealed class AssignmentRow
    {
        public required FormAssignment Assignment { get; init; }

        public required string FormName { get; init; }

        public required FormPurpose Purpose { get; init; }

        public required string DefinitionJson { get; init; }

        public required WorkItem? Item { get; init; }

        public required RefinementRound? Round { get; init; }

        public required FormResponse? Response { get; init; }
    }
}
