namespace Dabbler.Tracker.Domain.WorkItems;

public enum WorkItemType
{
    Requirement,
    Issue,

    /// <summary>A piece of the work on a requirement or an issue, which is its parent.</summary>
    Task
}
