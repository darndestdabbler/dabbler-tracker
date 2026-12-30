namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>Where an item is in the pipeline. <see cref="Pipeline"/> says which moves there are.</summary>
public enum WorkItemStage
{
    Backlog,
    Clarify,
    Develop,
    Verify,
    Deploy,
    Done,

    /// <summary>Ended without being done. The item's resolution says why.</summary>
    Closed
}
