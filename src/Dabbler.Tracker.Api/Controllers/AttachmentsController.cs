using Dabbler.Tracker.Api.Attachments;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Attachments;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Attachments;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// The files of a work item and of its comments, for every member of its
/// project, and those of a form response, for the person who answers, and for a
/// PM of the project or a SystemAdmin to read. A signed link opens one file for whoever holds it.
/// </summary>
[ApiController]
public class AttachmentsController(
    TrackerDbContext db, IAttachmentStore store, AttachmentLinks links, IOptions<AttachmentOptions> options)
    : ControllerBase
{
    private const string ItemAttachments =
        ApiRoutes.Projects + "/{projectId:int}/items/{number:int}/attachments";

    private const string CommentAttachments =
        ApiRoutes.Projects + "/{projectId:int}/items/{number:int}/comments/{commentId:int}/attachments";

    private const string ResponseAttachments =
        ApiRoutes.FormAssignments + "/{assignmentId:int}/response/attachments";

    /// <summary>How large a file may be, for Web to say before anyone sends one.</summary>
    [HttpGet(ApiRoutes.AttachmentLimits)]
    public AttachmentLimitsDto Limits() => new(options.Value.MaxImageBytes, options.Value.MaxRecordingBytes);

    /// <summary>The item's own files, first to last, without those of its comments.</summary>
    [HttpGet(ItemAttachments)]
    public async Task<ActionResult<IReadOnlyList<AttachmentDto>>> ListForItem(
        int projectId, int number, CancellationToken ct)
    {
        if (await FindItemAsync(projectId, number, ct) is not { } item)
        {
            return NotFound();
        }

        var attachments = await db.Attachments.AsNoTracking()
            .Where(a => a.WorkItemId == item.Id)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);
        return attachments.Select(ToDto).ToList();
    }

    [HttpPost(ItemAttachments)]
    public async Task<ActionResult<AttachmentDto>> AddToItem(
        int projectId, int number, IFormFile file, CancellationToken ct)
    {
        if (await FindItemAsync(projectId, number, ct) is not { } item)
        {
            return NotFound();
        }

        await using var content = file.OpenReadStream();
        if (RefuseIfTooLarge(content) is { } refusal)
        {
            return refusal;
        }

        var attachment = Attachment.ForWorkItem(
            item, file.FileName, content, User.UserId(), DateTime.UtcNow, out var error);
        return await StoreAsync(attachment, content, error, ct);
    }

    /// <summary>A file of the item or of one of its comments.</summary>
    [HttpGet(ItemAttachments + "/{id:int}")]
    public async Task<ActionResult> DownloadFromItem(int projectId, int number, int id, CancellationToken ct) =>
        await FindItemAsync(projectId, number, ct) is { } item
            ? Download(await db.Attachments.SingleOrDefaultAsync(
                a => a.Id == id && (a.WorkItemId == item.Id
                    || db.Comments.Any(c => c.Id == a.CommentId && c.WorkItemId == item.Id)),
                ct))
            : NotFound();

    /// <summary>Adds a file to the caller's own comment.</summary>
    [HttpPost(CommentAttachments)]
    public async Task<ActionResult<AttachmentDto>> AddToComment(
        int projectId, int number, int commentId, IFormFile file, CancellationToken ct)
    {
        if (await FindItemAsync(projectId, number, ct) is not { } item
            || await db.Comments.SingleOrDefaultAsync(
                c => c.Id == commentId && c.WorkItemId == item.Id, ct) is not { } comment)
        {
            return NotFound();
        }

        if (comment.UserId != User.UserId())
        {
            return Problem(
                "Only the person who wrote a comment can add a file to it.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        await using var content = file.OpenReadStream();
        if (RefuseIfTooLarge(content) is { } refusal)
        {
            return refusal;
        }

        var attachment = Attachment.ForComment(
            comment, file.FileName, content, User.UserId(), DateTime.UtcNow, out var error);
        return await StoreAsync(attachment, content, error, ct);
    }

    /// <summary>Adds a file to the answers, once they are saved and until they are submitted.</summary>
    [HttpPost(ResponseAttachments)]
    public async Task<ActionResult<AttachmentDto>> AddToResponse(
        int assignmentId, IFormFile file, CancellationToken ct)
    {
        if (await FindResponseAsync(assignmentId, ct) is not { } response)
        {
            return NotFound();
        }

        if (response.Status == FormResponseStatus.Submitted)
        {
            return Problem("This form was already submitted.", statusCode: StatusCodes.Status409Conflict);
        }

        var assignment = await db.FormAssignments.AsNoTracking().SingleAsync(a => a.Id == assignmentId, ct);
        if (assignment.ReasonToRefuseAnswers is { } cancelled)
        {
            return Problem(cancelled, statusCode: StatusCodes.Status409Conflict);
        }

        await using var content = file.OpenReadStream();
        if (RefuseIfTooLarge(content) is { } refusal)
        {
            return refusal;
        }

        var attachment = Attachment.ForFormResponse(
            response, file.FileName, content, User.UserId(), DateTime.UtcNow, out var error);
        return await StoreAsync(attachment, content, error, ct);
    }

    [HttpGet(ResponseAttachments + "/{id:int}")]
    public async Task<ActionResult> DownloadFromResponse(int assignmentId, int id, CancellationToken ct) =>
        await FindResponseAsync(assignmentId, ct) is { } response
            ? Download(await db.Attachments.SingleOrDefaultAsync(a => a.Id == id && a.FormResponseId == response.Id, ct))
            : NotFound();

    /// <summary>A file of anyone's answers, for those who may read all the project's assignments.</summary>
    [HttpGet(ApiRoutes.Projects + "/{projectId:int}/assignments/{assignmentId:int}/attachments/{id:int}")]
    public async Task<ActionResult> DownloadFromAssignment(
        int projectId, int assignmentId, int id, CancellationToken ct) =>
        await this.RefuseUnlessPmOrSystemAdminAsync(db, projectId, ct)
            ?? Download(await db.Attachments.SingleOrDefaultAsync(
                a => a.Id == id && db.FormResponses.Any(r => r.Id == a.FormResponseId
                    && r.FormAssignmentId == assignmentId && r.ProjectId == projectId),
                ct));

    /// <summary>
    /// The file of a link that <see cref="AttachmentLinks"/> made. Nobody is
    /// signed in, so the query ignores the organization filter: the signature
    /// decides which file is meant.
    /// </summary>
    [HttpGet(ApiRoutes.AttachmentLinks + "/{id:int}")]
    public async Task<ActionResult> DownloadFromLink(
        int id, CancellationToken ct, long expires = 0, string key = "", string signature = "") =>
        links.IsValid(id, expires, key, signature)
            ? Download(await db.Attachments.IgnoreQueryFilters().SingleOrDefaultAsync(a => a.Id == id, ct))
            : NotFound();

    /// <summary>Null when the caller is not on the project, or it has no such item.</summary>
    private async Task<WorkItem?> FindItemAsync(int projectId, int number, CancellationToken ct) =>
        await db.FindMembershipAsync(projectId, User, ct) is null
            ? null
            : await db.WorkItems.SingleOrDefaultAsync(i => i.ProjectId == projectId && i.Number == number, ct);

    /// <summary>The caller's own response, while they are on its project.</summary>
    private Task<FormResponse?> FindResponseAsync(int assignmentId, CancellationToken ct)
    {
        var userId = User.UserId();
        return db.FormResponses.SingleOrDefaultAsync(
            r => r.FormAssignmentId == assignmentId && r.UserId == userId
                && db.ProjectMembers.Any(m => m.ProjectId == r.ProjectId && m.UserId == userId),
            ct);
    }

    private ObjectResult? RefuseIfTooLarge(Stream content) =>
        options.Value.ReasonTooLarge(content) is { } reason
            ? Problem(reason, statusCode: StatusCodes.Status413PayloadTooLarge)
            : null;

    private async Task<ActionResult<AttachmentDto>> StoreAsync(
        Attachment? attachment, Stream content, string? error, CancellationToken ct)
    {
        if (attachment is null)
        {
            ModelState.AddModelError("file", error!);
            return ValidationProblem();
        }

        db.Add(attachment);
        await store.SaveWithRowAsync(attachment, content, db, ct);
        return ToDto(attachment);
    }

    private ActionResult Download(Attachment? attachment) =>
        attachment is null
            ? NotFound()
            : File(
                store.OpenRead(attachment.StoragePath),
                attachment.ContentType,
                attachment.FileName,
                // A player asks for the part of a recording that it moves to.
                enableRangeProcessing: true);

    internal static AttachmentDto ToDto(Attachment attachment) => new(
        attachment.Id, attachment.FileName, attachment.ContentType, attachment.ByteSize, attachment.Sha256);
}
