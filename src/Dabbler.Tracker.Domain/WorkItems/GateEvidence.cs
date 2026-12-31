namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>What the pipeline's gates look at beside the item itself. Left out, there is none.</summary>
public record GateEvidence
{
    public static readonly GateEvidence None = new();

    /// <summary>Whether a form of one of the item's undecided Clarify rounds is not submitted yet, and not cancelled.</summary>
    public bool AwaitsAnswers { get; init; }

    /// <summary>The item's development runs.</summary>
    public IReadOnlyList<DevelopmentRun> Runs { get; init; } = [];

    /// <summary>The deployments that carry the item.</summary>
    public IReadOnlyList<Deployment> Deployments { get; init; } = [];

    /// <summary>The item's Verify rounds, with their assignments.</summary>
    public IReadOnlyList<RefinementRound> TestingRounds { get; init; } = [];
}
