using Dabbler.Security.Data;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SharedWorkItemStage = Dabbler.Tracker.Shared.WorkItems.WorkItemStage;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>What is the caller's own, in all the projects that they are on.</summary>
[ApiController]
[Route(ApiRoutes.MyWork)]
public class MyWorkController(TrackerDbContext db, DabblerSecurityDbContext security) : ControllerBase
{
    [HttpGet]
    public async Task<MyWorkDto> Get(CancellationToken ct)
    {
        var userId = User.UserId();
        var projects = await db.Projects
            .Where(p => db.ProjectMembers.Any(m => m.ProjectId == p.Id && m.UserId == userId))
            .ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var projectIds = projects.Keys.ToList();

        var items = await db.WorkItems.AsNoTracking()
            .Where(i => projectIds.Contains(i.ProjectId)
                && (i.AssigneeUserId == userId || i.ReporterUserId == userId))
            .ToListAsync(ct);

        var questions = await (
            from comment in db.Comments
            join item in db.WorkItems on comment.WorkItemId equals item.Id
            where projectIds.Contains(item.ProjectId)
                && comment.AddressedToUserId == userId && comment.AnsweredAtUtc == null
            orderby comment.AtUtc, comment.Id
            select new { Item = item, comment.Text, comment.UserId, comment.AtUtc }).AsNoTracking().ToListAsync(ct);
        var askedByIds = questions.Select(q => q.UserId).Distinct().ToList();
        var names = await security.AppUsers.AsNoTracking()
            .Where(user => askedByIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.DisplayName, ct);

        var forms = await (
            from assignment in db.FormAssignments
            join version in db.FormVersions on assignment.FormVersionId equals version.Id
            join form in db.FormDefinitions on version.FormDefinitionId equals form.Id
            where assignment.UserId == userId && assignment.CancelledAtUtc == null
                && projectIds.Contains(form.ProjectId)
            from item in db.WorkItems.Where(i => i.Id == assignment.WorkItemId).DefaultIfEmpty()
            from response in db.FormResponses.Where(r => r.FormAssignmentId == assignment.Id).DefaultIfEmpty()
            orderby assignment.AssignedAtUtc descending, assignment.Id descending
            select new
            {
                assignment.Id,
                assignment.AssignedAtUtc,
                form.Name,
                form.ProjectId,
                Item = item,
                Response = response == null ? null : new FormResponseDto(response.SavedAtUtc, response.SubmittedAtUtc)
            }).AsNoTracking().ToListAsync(ct);

        return new MyWorkDto(
            ToDtos(items.Where(i => i.AssigneeUserId == userId)),
            ToDtos(items.Where(i => i.ReporterUserId == userId)),
            questions.Select(q => new MyQuestionDto(ToDto(q.Item), q.Text, names[q.UserId], q.AtUtc)).ToList(),
            forms.Select(f => new MyFormDto(
                f.Id,
                f.Name,
                f.ProjectId,
                projects[f.ProjectId],
                f.Item is { } item ? new AssignmentItemDto(item.Number, item.Key, item.Title) : null,
                f.AssignedAtUtc,
                AssignmentStates.Of(f.Response, isCancelled: false),
                f.Response)).ToList());

        List<MyItemDto> ToDtos(IEnumerable<WorkItem> own) => own
            .OrderBy(i => i.DueDate ?? DateOnly.MaxValue)
            .ThenBy(i => projects[i.ProjectId]).ThenBy(i => i.ProjectId).ThenBy(i => i.Number)
            .Select(ToDto).ToList();

        MyItemDto ToDto(WorkItem item) => new(
            item.ProjectId,
            projects[item.ProjectId],
            item.Number,
            item.Key,
            item.Title,
            Enum.Parse<SharedWorkItemStage>(item.Stage.ToString()),
            item.DueDate,
            item.IsOverdueOn(DateOnly.FromDateTime(DateTime.UtcNow)));
    }
}
