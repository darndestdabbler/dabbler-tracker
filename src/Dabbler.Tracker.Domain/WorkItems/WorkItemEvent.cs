namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>
/// One thing that happened to an item. Events are only ever added: nothing
/// changes or removes one.
/// </summary>
public class WorkItemEvent
{
    public const int MaxReasonLength = 1000;

    internal WorkItemEvent()
    {
    }

    public int Id { get; private init; }

    /// <summary>The item's organization.</summary>
    public int OrganizationId { get; internal init; }

    public int WorkItemId { get; private init; }

    public WorkItemEventKind Kind { get; internal init; }

    /// <summary>The Dabbler.Security user who did it.</summary>
    public int UserId { get; internal init; }

    public DateTime AtUtc { get; internal init; }

    public string? Reason { get; internal init; }

    /// <summary>The stage a move left; null for every other kind.</summary>
    public WorkItemStage? FromStage { get; internal init; }

    /// <summary>The stage a move went to; null for every other kind.</summary>
    public WorkItemStage? ToStage { get; internal init; }

    /// <summary>Who became the assignee, or no longer is; null for every other kind.</summary>
    public int? AssigneeUserId { get; internal init; }
}

public enum WorkItemEventKind
{
    Created,
    Transitioned,
    Blocked,
    Unblocked,
    Deferred,
    Resumed,

    /// <summary>A PM or BA approved a revision, which the reason names.</summary>
    Approved,

    /// <summary>Someone imported a development run, which the reason names.</summary>
    Imported,

    /// <summary>Someone recorded a deployment that carries the item, which the reason names.</summary>
    Deployed,

    /// <summary>The item was created as what the application already does.</summary>
    Baselined,

    /// <summary>A PM or BA verified a revision as it was, which the reason names.</summary>
    Confirmed,

    /// <summary>A PM or BA wrote a revision and verified it, which the reason names.</summary>
    Corrected,

    /// <summary>A PM or BA said the application should not do this. The reason names the issue about it.</summary>
    NotIntended,

    /// <summary>A requirement that changes this one was done, so its verification is stale. The reason names it.</summary>
    VerificationStale,

    /// <summary>Someone became the item's assignee.</summary>
    Assigned,

    /// <summary>The item has no assignee any more.</summary>
    Unassigned,

    /// <summary>The due date was set or taken away; the reason says what it is now.</summary>
    DueDateChanged
}
