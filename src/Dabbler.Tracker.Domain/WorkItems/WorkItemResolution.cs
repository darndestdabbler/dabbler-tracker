namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>Why an item was closed without being done.</summary>
public enum WorkItemResolution
{
    Rejected,
    WontDo,
    Duplicate,
    CannotReproduce,

    /// <summary>
    /// The application does what an inferred requirement says, and should not.
    /// Only <see cref="WorkItem.MarkNotIntended"/> closes an item with it.
    /// </summary>
    NotIntended
}
