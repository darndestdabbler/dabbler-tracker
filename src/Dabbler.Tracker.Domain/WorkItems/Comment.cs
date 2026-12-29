namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>
/// What a person wrote about an item. Addressed to one member of the item's
/// project it is a question, which that person's first reply answers. It
/// changes nothing on the item.
/// </summary>
public class Comment
{
    private readonly List<Comment> _replies = [];

    private Comment()
    {
    }

    public int Id { get; private init; }

    /// <summary>The item's organization.</summary>
    public int OrganizationId { get; private init; }

    public int WorkItemId { get; private init; }

    /// <summary>The Dabbler.Security user who wrote it.</summary>
    public int UserId { get; private init; }

    public DateTime AtUtc { get; private init; }

    /// <summary>Markdown.</summary>
    public string Text { get; private set; } = "";

    /// <summary>When the text last changed; null when it never did.</summary>
    public DateTime? EditedAtUtc { get; private set; }

    /// <summary>The Dabbler.Security user who is asked; null when this is not a question.</summary>
    public int? AddressedToUserId { get; private init; }

    /// <summary>When the person who is asked first replied; null until then.</summary>
    public DateTime? AnsweredAtUtc { get; private set; }

    /// <summary>The question this replies to; null when it is not a reply.</summary>
    public int? ReplyToCommentId { get; private init; }

    /// <summary>All of them, when the comment was loaded with them.</summary>
    public IReadOnlyList<Comment> Replies => _replies.AsReadOnly();

    /// <summary>
    /// Why the comment can no longer be edited or deleted, which needs its
    /// replies loaded; null when it can.
    /// </summary>
    public string? ReasonToKeep =>
        ReplyToCommentId is not null || _replies.Count > 0
            ? "A question that has a reply, and the reply itself, stay as they are."
            : null;

    /// <summary>A new comment, or a question when it is addressed to someone.</summary>
    public static Comment Create(WorkItem item, string text, int? addressedToUserId, int userId, DateTime atUtc) => new()
    {
        OrganizationId = item.OrganizationId,
        WorkItemId = item.Id,
        UserId = userId,
        AtUtc = atUtc,
        Text = text,
        AddressedToUserId = addressedToUserId
    };

    /// <summary>
    /// Adds a reply to this question. The first one by the person who is
    /// asked answers it. Null and the reason when this is not a question.
    /// </summary>
    public Comment? Reply(string text, int userId, DateTime atUtc, out string? error)
    {
        error = AddressedToUserId is null ? "Only a question can be replied to." : null;
        if (error is not null)
        {
            return null;
        }

        var reply = new Comment
        {
            OrganizationId = OrganizationId,
            WorkItemId = WorkItemId,
            UserId = userId,
            AtUtc = atUtc,
            Text = text,
            ReplyToCommentId = Id
        };
        _replies.Add(reply);
        if (userId == AddressedToUserId)
        {
            AnsweredAtUtc ??= atUtc;
        }

        return reply;
    }

    /// <summary>Whether this reply to the question is the one that answered it.</summary>
    public bool IsAnsweredBy(Comment reply) =>
        AnsweredAtUtc is not null && reply.UserId == AddressedToUserId && reply.AtUtc == AnsweredAtUtc;

    /// <summary>Replaces the text. Returns why not, or null when it did.</summary>
    public string? Edit(string text, DateTime editedAtUtc)
    {
        if (ReasonToKeep is { } reason)
        {
            return reason;
        }

        Text = text;
        EditedAtUtc = editedAtUtc;
        return null;
    }
}
