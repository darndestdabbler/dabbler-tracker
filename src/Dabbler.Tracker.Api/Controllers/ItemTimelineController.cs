using Dabbler.Security.Data;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Attachments;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SharedWorkItemStage = Dabbler.Tracker.Shared.WorkItems.WorkItemStage;
using WorkItemStage = Dabbler.Tracker.Domain.WorkItems.WorkItemStage;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>What happened to a work item and what was said about it, for every member of its project.</summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/items/{number:int}/timeline")]
public class ItemTimelineController(TrackerDbContext db, DabblerSecurityDbContext security) : ControllerBase
{
    /// <summary>The item's events and comments, and the corrections of forms about it, as one list, first to last.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TimelineEntryDto>>> List(
        int projectId, int number, CancellationToken ct)
    {
        if (await db.FindMembershipAsync(projectId, User, ct) is null
            || await db.WorkItems.Include(i => i.Events)
                .SingleOrDefaultAsync(i => i.ProjectId == projectId && i.Number == number, ct) is not { } item)
        {
            return NotFound();
        }

        // Tracked, so that each question gets its replies.
        var comments = await db.Comments.Where(c => c.WorkItemId == item.Id).ToDictionaryAsync(c => c.Id, ct);
        var attachments = (await db.Attachments
                .Where(a => db.Comments.Any(c => c.Id == a.CommentId && c.WorkItemId == item.Id))
                .OrderBy(a => a.Id)
                .ToListAsync(ct))
            .ToLookup(
                a => a.CommentId!.Value,
                a => new AttachmentDto(a.Id, a.FileName, a.ContentType, a.ByteSize, a.Sha256));

        var corrected = await (
            from assignment in db.FormAssignments
            join version in db.FormVersions on assignment.FormVersionId equals version.Id
            join form in db.FormDefinitions on version.FormDefinitionId equals form.Id
            join response in db.FormResponses.Include(r => r.Corrections) on assignment.Id equals response.FormAssignmentId
            where assignment.WorkItemId == item.Id && response.Corrections.Any()
            select new { form.Name, version.DefinitionJson, Response = response })
            .AsNoTracking()
            .ToListAsync(ct);

        var userIds = item.Events.Select(e => e.UserId)
            .Concat(item.Events.Select(e => e.AssigneeUserId).OfType<int>())
            .Concat(comments.Values.Select(c => c.UserId))
            .Concat(comments.Values.Select(c => c.AddressedToUserId).OfType<int>())
            .Concat(corrected.SelectMany(c => c.Response.Corrections.Select(made => made.UserId).Append(c.Response.UserId)))
            .Distinct()
            .ToList();
        var names = await security.AppUsers.AsNoTracking()
            .Where(user => userIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.DisplayName, ct);

        var events = item.Events.OrderBy(e => e.Id).Select(e => new TimelineEntryDto(
            Enum.Parse<TimelineEntryKind>(e.Kind.ToString()),
            e.UserId,
            names[e.UserId],
            e.AtUtc,
            e.Reason,
            ToShared(e.FromStage),
            ToShared(e.ToStage),
            null,
            AssigneeName: e.AssigneeUserId is { } assignee ? names[assignee] : null));
        var said = comments.Values.OrderBy(c => c.Id).Select(c => new TimelineEntryDto(
            KindOf(c, comments),
            c.UserId,
            names[c.UserId],
            c.AtUtc,
            null,
            null,
            null,
            new CommentDto(
                c.Id,
                c.Text,
                c.EditedAtUtc,
                c.AddressedToUserId is { } asked ? names[asked] : null,
                c.AnsweredAtUtc,
                c.ReplyToCommentId,
                c.UserId == User.UserId() && c.ReasonToKeep is null,
                attachments[c.Id].ToList())));
        var corrections =
            from form in corrected
            let made = form.Response.Corrections
            from correction in made
            let before = made.LastOrDefault(earlier => earlier.Number < correction.Number)?.DataJson ?? form.Response.DataJson
            select new TimelineEntryDto(
                TimelineEntryKind.AnswersCorrected,
                correction.UserId,
                names[correction.UserId],
                correction.CorrectedAtUtc,
                correction.Reason,
                null,
                null,
                null,
                new AnswersCorrectionDto(
                    form.Name,
                    names[form.Response.UserId],
                    AnswerReader.Compare(form.DefinitionJson, before, correction.DataJson)
                        .Select(a => new CorrectedAnswerDto(a.Question, a.Step, a.Before, a.After)).ToList()));
        return events.Concat(said).Concat(corrections).OrderBy(entry => entry.AtUtc).ToList();
    }

    private static TimelineEntryKind KindOf(Comment comment, Dictionary<int, Comment> comments) =>
        comment.AddressedToUserId is not null ? TimelineEntryKind.Question
        : comment.ReplyToCommentId is { } question && comments[question].IsAnsweredBy(comment) ? TimelineEntryKind.Answer
        : TimelineEntryKind.Comment;

    private static SharedWorkItemStage? ToShared(WorkItemStage? stage) =>
        stage is null ? null : Enum.Parse<SharedWorkItemStage>(stage.Value.ToString());
}
