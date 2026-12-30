using Dabbler.Tracker.Api.Attachments;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// The comments on a work item, some of them questions to one member and the
/// replies to those. Every member of the project adds one, and
/// only the person who wrote a comment changes it. None of this changes the
/// item.
/// </summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/items/{number:int}/comments")]
public class CommentsController(TrackerDbContext db, IAttachmentStore store, WalkthroughMedia media) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<AddedCommentDto>> Add(
        int projectId, int number, AddCommentRequest request, CancellationToken ct)
    {
        if (await db.FindMembershipAsync(projectId, User, ct) is null
            || await db.WorkItems.SingleOrDefaultAsync(
                i => i.ProjectId == projectId && i.Number == number, ct) is not { } item)
        {
            return NotFound();
        }

        if (request.ReplyToCommentId is { } questionId)
        {
            return await ReplyAsync(projectId, number, questionId, request, ct);
        }

        if (request.AddressedToUserId is { } asked
            && !await db.ProjectMembers.AnyAsync(m => m.ProjectId == projectId && m.UserId == asked, ct))
        {
            return Invalid(nameof(request.AddressedToUserId), "Only a member of the project can be asked.");
        }

        var comment = Comment.Create(
            item, request.Text, request.AddressedToUserId, User.UserId(), DateTime.UtcNow);
        db.Add(comment);
        await db.SaveChangesAsync(ct);
        return new AddedCommentDto(comment.Id);
    }

    private async Task<ActionResult<AddedCommentDto>> ReplyAsync(
        int projectId, int number, int questionId, AddCommentRequest request, CancellationToken ct)
    {
        if (request.AddressedToUserId is not null)
        {
            return Invalid(nameof(request.AddressedToUserId), "A reply is not addressed to anyone.");
        }

        if (await FindAsync(projectId, number, questionId, ct) is not { } question)
        {
            return Invalid(nameof(request.ReplyToCommentId), "The item has no such question.");
        }

        var reply = question.Reply(request.Text, User.UserId(), DateTime.UtcNow, out var error);
        if (reply is null)
        {
            return Invalid(nameof(request.ReplyToCommentId), error!);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The question was answered or deleted between the read above and this save.
            return ChangedElsewhere();
        }

        return new AddedCommentDto(reply.Id);
    }

    [HttpPut("{id:int}")]
    public Task<ActionResult> Edit(
        int projectId, int number, int id, EditCommentRequest request, CancellationToken ct) =>
        ChangeOwnAsync(projectId, number, id, comment => comment.Edit(request.Text, DateTime.UtcNow), ct);

    /// <summary>Deletes the comment and its files, unless a published form shows one of them.</summary>
    [HttpDelete("{id:int}")]
    public async Task<ActionResult> Delete(int projectId, int number, int id, CancellationToken ct)
    {
        var attachments = await db.Attachments.Where(a => a.CommentId == id).ToListAsync(ct);
        var isPublished = await media.IsPublishedAsync(projectId, [.. attachments.Select(a => a.Id)], ct);
        var result = await ChangeOwnAsync(
            projectId,
            number,
            id,
            comment =>
            {
                if (comment.ReasonToKeep is { } reason)
                {
                    return reason;
                }

                if (isPublished)
                {
                    return "A published form shows a file of this comment, so the comment cannot be deleted.";
                }

                db.RemoveRange(attachments);
                db.Remove(comment);
                return null;
            },
            ct);
        if (result is NoContentResult)
        {
            attachments.ForEach(attachment => store.Delete(attachment.StoragePath));
        }

        return result;
    }

    /// <summary>Changes the caller's own comment. The change returns why it cannot be made, or null.</summary>
    private async Task<ActionResult> ChangeOwnAsync(
        int projectId, int number, int id, Func<Comment, string?> change, CancellationToken ct)
    {
        if (await FindAsync(projectId, number, id, ct) is not { } comment)
        {
            return NotFound();
        }

        if (comment.UserId != User.UserId())
        {
            return Problem(
                "Only the person who wrote a comment can change it.", statusCode: StatusCodes.Status403Forbidden);
        }

        if (change(comment) is { } reason)
        {
            return Problem(reason, statusCode: StatusCodes.Status409Conflict);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A reply came between the read above and this save.
            return ChangedElsewhere();
        }

        return NoContent();
    }

    /// <summary>The comment with its replies; null when the caller is not on the project, or the item has no such comment.</summary>
    private async Task<Comment?> FindAsync(int projectId, int number, int id, CancellationToken ct) =>
        await db.FindMembershipAsync(projectId, User, ct) is null
            ? null
            : await db.Comments.Include(c => c.Replies).SingleOrDefaultAsync(
                c => c.Id == id && db.WorkItems.Any(
                    i => i.Id == c.WorkItemId && i.ProjectId == projectId && i.Number == number),
                ct);

    private ActionResult Invalid(string field, string error)
    {
        ModelState.AddModelError(field, error);
        return ValidationProblem();
    }

    private ObjectResult ChangedElsewhere() => Problem(
        "This comment was changed since you opened it. Reload the item to continue from there.",
        statusCode: StatusCodes.Status409Conflict);
}
