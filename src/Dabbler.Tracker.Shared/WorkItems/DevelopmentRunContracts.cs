using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Dabbler.Tracker.Shared.Attachments;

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

/// <summary>
/// A screenshot or a recording of what a run built, sent as form fields beside
/// its file. Key is dabbler's own name for it, which a run takes once, and Order
/// its place among the run's evidence, from 1. Caption says what it shows, and is
/// read to people who cannot see it. CriterionId is the acceptance criterion of
/// the spec pack that it shows, if it shows one.
/// </summary>
public record PostRunEvidenceRequest(
    [Required, StringLength(100)] string RunId,
    [Required, StringLength(100)] string Key,
    [Required, Range(1, int.MaxValue)] int? Order,
    [Required, StringLength(200)] string Title,
    [Required, StringLength(1000)] string Caption,
    Guid? CriterionId = null);

/// <summary>Recorded evidence. Attachment is its file, among those of the run's item.</summary>
public record RunEvidenceDto(
    string Key, int Order, string Title, string Caption, Guid? CriterionId, AttachmentDto Attachment);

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
