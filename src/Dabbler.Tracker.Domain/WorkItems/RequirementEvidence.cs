namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>One place that an inferred requirement was read from, and what is there.</summary>
public record RequirementEvidence(string SourcePath, string Note);
