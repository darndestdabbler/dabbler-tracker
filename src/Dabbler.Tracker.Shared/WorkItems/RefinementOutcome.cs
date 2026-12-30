using System.Text.Json.Serialization;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>What was decided in a refinement round. Domain has the same outcomes, by the same names.</summary>
[JsonConverter(typeof(RefinementOutcomeJsonConverter))]
public enum RefinementOutcome
{
    Accepted,
    AcceptedWithEdits,
    NoChangeNeeded,
    Abandoned,
    SentBack
}

/// <summary>Writes an outcome as its name, and refuses a number, which might name none.</summary>
public sealed class RefinementOutcomeJsonConverter()
    : JsonStringEnumConverter<RefinementOutcome>(namingPolicy: null, allowIntegerValues: false);
