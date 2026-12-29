using Dabbler.Tracker.Shared.Attachments;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>
/// One entry of an item's timeline. Comment is set for a comment, a question
/// and an answer; Reason is for what happened to the item, and the stages for
/// a move.
/// </summary>
public record TimelineEntryDto(
    TimelineEntryKind Kind,
    int UserId,
    string UserName,
    DateTime AtUtc,
    string? Reason,
    WorkItemStage? FromStage,
    WorkItemStage? ToStage,
    CommentDto? Comment);

/// <summary>
/// A comment as the person who asks sees it. Text is Markdown. AddressedToName
/// is set for a question, AnsweredAtUtc once it is answered, and
/// ReplyToCommentId for a reply to one. CanChange says whether this person can
/// edit and delete it. Its files are downloaded where the item's are.
/// </summary>
public record CommentDto(
    int Id,
    string Text,
    DateTime? EditedAtUtc,
    string? AddressedToName,
    DateTime? AnsweredAtUtc,
    int? ReplyToCommentId,
    bool CanChange,
    IReadOnlyList<AttachmentDto> Attachments);
