namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>
/// One thing that must hold for the item to be accepted. A criterion keeps
/// its id from one revision to the next, even when it is reworded.
/// </summary>
public record AcceptanceCriterion(Guid Id, string Text);
