using System.ComponentModel.DataAnnotations;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>
/// A new comment on an item. Text is Markdown. AddressedToUserId, a member of
/// the project, makes it a question; ReplyToCommentId makes it a reply to one.
/// </summary>
public record AddCommentRequest(
    [Required, StringLength(10000)] string Text,
    int? AddressedToUserId = null,
    int? ReplyToCommentId = null);

/// <summary>A comment that was just added. Its files go to /{Id}/attachments below the item's comments.</summary>
public record AddedCommentDto(int Id);

/// <summary>The new text of one's own comment.</summary>
public record EditCommentRequest([Required, StringLength(10000)] string Text);
