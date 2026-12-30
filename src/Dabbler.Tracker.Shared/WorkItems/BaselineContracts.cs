using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>What an outside program read from an application that already does it.</summary>
public record ImportBaselineRequest([Required] IReadOnlyList<InferredRequirementInput?> Requirements);

/// <summary>
/// One requirement. InferenceKey is the program's own name for it, such as
/// export/csv-header, and stays the same each time it is imported. Evidence
/// says where the requirement was read from.
/// </summary>
public record InferredRequirementInput(
    [Required, StringLength(200)]
    [RegularExpression("[a-z0-9][a-z0-9._/-]*", ErrorMessage =
        "An inference key has lower-case letters, digits, '.', '_', '/' and '-' only, and starts with a letter or a digit.")]
    string InferenceKey,
    [Required, StringLength(200)] string Title,
    [Required(AllowEmptyStrings = true)] string Summary,
    [Required(AllowEmptyStrings = true)] string SpecificationMarkdown,
    [Required] IReadOnlyList<string?> AcceptanceCriteria,
    [Required, MinLength(1)] IReadOnlyList<RequirementEvidenceInput?> Evidence);

/// <summary>A file, by its path in the application's repository, and what is there.</summary>
public record RequirementEvidenceInput(
    [Required] string SourcePath, [Required(AllowEmptyStrings = true)] string Note);

/// <summary>What became of one requirement of an import. Reason says why it was skipped, and is null otherwise.</summary>
public record ImportedRequirementDto(
    string InferenceKey, int Number, string Key, BaselineImportOutcome Outcome, string? Reason);

[JsonConverter(typeof(BaselineImportOutcomeJsonConverter))]
public enum BaselineImportOutcome
{
    Created,
    Updated,
    Unchanged,

    /// <summary>It is closed, or a PM or BA has verified it, so an import does not touch it.</summary>
    Skipped
}

/// <summary>Writes an outcome as its name, and refuses a number, which might name none.</summary>
public sealed class BaselineImportOutcomeJsonConverter()
    : JsonStringEnumConverter<BaselineImportOutcome>(namingPolicy: null, allowIntegerValues: false);
