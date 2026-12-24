namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>Why an item was closed without being done.</summary>
public enum WorkItemResolution
{
    Rejected,
    WontDo,
    Duplicate,
    CannotReproduce
}
