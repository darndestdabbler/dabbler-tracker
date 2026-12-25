using Dabbler.Tracker.Shared.WorkItems;

namespace Dabbler.Tracker.Web.Data;

/// <summary>Where a requirement comes from, and whether it is verified, as people read them.</summary>
public static class RequirementLabels
{
    public static string Label(this RequirementVerification verification) => verification switch
    {
        RequirementVerification.NotYetVerified => "Not yet verified",
        RequirementVerification.ToRevise => "To revise",
        _ => "Verified"
    };

    /// <summary>Both in one, such as "Inferred, not yet verified"; null for an item that is not a requirement.</summary>
    public static string? Describe(RequirementOrigin? origin, RequirementVerification? verification) =>
        verification is { } known ? $"{origin}, {known.Label().ToLowerInvariant()}" : origin?.ToString();
}
