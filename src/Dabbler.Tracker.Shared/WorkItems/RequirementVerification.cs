using System.Text.Json.Serialization;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>Whether a PM or BA has verified that an inferred requirement says what the application does.</summary>
[JsonConverter(typeof(RequirementVerificationJsonConverter))]
public enum RequirementVerification
{
    NotYetVerified,

    /// <summary>It was verified, and a later edit, or a requirement that changes it, made that stale.</summary>
    ToRevise,

    Verified
}

/// <summary>Writes a verification as its name, and refuses a number, which might name none.</summary>
public sealed class RequirementVerificationJsonConverter()
    : JsonStringEnumConverter<RequirementVerification>(namingPolicy: null, allowIntegerValues: false);
