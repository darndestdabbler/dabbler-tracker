using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>
/// The results of a dabbler run. CorrelationId is the one of the spec pack,
/// and says which revision was developed. RunId is dabbler's own name for the
/// run, which an item takes once. CommitShas is empty when nothing was
/// committed. ChangeSummary is for the people who will test the change.
/// </summary>
public record ImportDevelopmentRunRequest(
    [Required] string CorrelationId,
    [Required, StringLength(100)] string RunId,
    [Required, StringLength(200)] string Repository,
    [Required] IReadOnlyList<int> SessionNumbers,
    [Required] DevelopmentRunOutcome? Outcome,
    [Required] string VerdictSummary,
    [Required, StringLength(200)] string Branch,
    [Required] IReadOnlyList<string?> CommitShas,
    [Required] string ChangeSummary);

/// <summary>An imported run. RevisionNumber is the item's revision that was developed.</summary>
public record DevelopmentRunDto(
    string RunId,
    int RevisionNumber,
    string Repository,
    IReadOnlyList<int> SessionNumbers,
    DevelopmentRunOutcome Outcome,
    string VerdictSummary,
    string Branch,
    IReadOnlyList<string> CommitShas,
    string ChangeSummary,
    DateTime ImportedAtUtc);

/// <summary>Whether dabbler's checks and review passed. Domain has the same outcomes, by the same names.</summary>
[JsonConverter(typeof(DevelopmentRunOutcomeJsonConverter))]
public enum DevelopmentRunOutcome
{
    Passed,
    Failed
}

/// <summary>Writes an outcome as its name, and refuses a number, which might name none.</summary>
public sealed class DevelopmentRunOutcomeJsonConverter()
    : JsonStringEnumConverter<DevelopmentRunOutcome>(namingPolicy: null, allowIntegerValues: false);
