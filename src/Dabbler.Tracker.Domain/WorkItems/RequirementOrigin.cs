namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>Where a requirement comes from.</summary>
public enum RequirementOrigin
{
    /// <summary>Someone asked for it.</summary>
    Stated,

    /// <summary>It was read from an application that already does it.</summary>
    Inferred
}
