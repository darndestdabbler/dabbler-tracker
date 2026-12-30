using Dabbler.Security.Data;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Forms;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FormPurpose = Dabbler.Tracker.Domain.Forms.FormPurpose;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// Everyone's assignments on one project, for its PMs and for a SystemAdmin to
/// read. The person whom one asks has it from <see cref="FormAssignmentsController"/>.
/// </summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/assignments")]
public class ProjectAssignmentsController(
    TrackerDbContext db, DabblerSecurityDbContext security, WalkthroughMedia media) : ControllerBase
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
            AssignmentState.NotOpened => matching.Where(a => a.Response == null),
            AssignmentState.Draft => matching.Where(a => a.Response != null && a.Response.SubmittedAtUtc == null),
            AssignmentState.Submitted => matching.Where(a => a.Response != null && a.Response.SubmittedAtUtc != null),
            _ => matching
        };

        return new ProjectAssignmentsDto(
            await db.Projects.Where(p => p.Id == projectId).Select(p => p.Name).SingleAsync(ct),
            people,
            await ReadAsync(matching, people, ct));
    }

    /// <summary>
    /// One assignment of the project, with its form as its person saved or
    /// submitted it. Its files are at /attachments/{id} below it, which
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
                ResponseId = a.Response == null ? (int?)null : a.Response.Id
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
        return new ProjectAssignmentAnswersDto(
            (await ReadAsync(matching, [person], ct)).Single(),
            await media.LinkAsync(projectId, form.DefinitionJson, ct),
            form.AnswersJson,
            files.Select(AttachmentsController.ToDto).ToList());
    }

    /// <summary>The assignments, last sent first. The people are those whom they ask, or more.</summary>
    private static async Task<List<ProjectAssignmentDto>> ReadAsync(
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
            row.Response is null ? AssignmentState.NotOpened
                : row.Response.SubmittedAtUtc is null ? AssignmentState.Draft
                : AssignmentState.Submitted,
            row.Response)).ToList();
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
