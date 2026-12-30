using Dabbler.Tracker.Shared.Attachments;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>
/// One entry of an item's timeline. Comment is set for a comment, a question
/// and an answer; Reason is for what happened to the item and for a correction,
/// the stages for a move, Correction for a correction, and AssigneeName for who
/// became the assignee or no longer is.
/// </summary>
public record TimelineEntryDto(
    TimelineEntryKind Kind,
    int UserId,
    string UserName,
    DateTime AtUtc,
    string? Reason,
    WorkItemStage? FromStage,
    WorkItemStage? ToStage,
    CommentDto? Comment,
    AnswersCorrectionDto? Correction = null,
    string? AssigneeName = null);

/// <summary>
/// What a correction changed in a form that this person had submitted. Answers
/// has every question that was answered before or after it, in form order.
/// </summary>
public record AnswersCorrectionDto(string FormName, string PersonName, IReadOnlyList<CorrectedAnswerDto> Answers);

/// <summary>
/// One question before and after a correction; null where it had no answer. Step
/// is the title of the walkthrough step that it is about; null when it is about none.
/// </summary>
public record CorrectedAnswerDto(string Question, string? Step, string? Before, string? After);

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
