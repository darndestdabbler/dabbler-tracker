using Dabbler.Tracker.Domain.Attachments;

namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>
/// A screenshot or a recording of what a run built. The file is an attachment
/// of the run's item. Nothing changes it once it is recorded.
/// </summary>
public class RunEvidence
{
    public const int MaxKeyLength = 100;
    public const int MaxTitleLength = 200;
    public const int MaxCaptionLength = 1000;

    private RunEvidence()
    {
    }

    public int Id { get; private init; }

    /// <summary>The item's organization.</summary>
    public int OrganizationId { get; private init; }

    public int DevelopmentRunId { get; private init; }

    /// <summary>Dabbler's own name for it. A run has each one once.</summary>
    public string Key { get; private init; } = "";

    /// <summary>Its place among the run's evidence, with the lowest first.</summary>
    public int Order { get; private init; }

    public string Title { get; private init; } = "";

    /// <summary>What it shows. This is also its text for people who cannot see it.</summary>
    public string Caption { get; private init; } = "";

    /// <summary>The acceptance criterion of the run's revision that it shows; null when nobody said.</summary>
    public Guid? CriterionId { get; private init; }

    public int AttachmentId { get; private init; }

    /// <summary>As <see cref="AttachmentId"/>, when it was loaded with it.</summary>
    public Attachment Attachment { get; private init; } = null!;

    /// <summary>
    /// The evidence of the run, which developed <paramref name="revision"/>.
    /// Null and the reason when it is refused.
    /// </summary>
    public static RunEvidence? Record(
        DevelopmentRun run,
        WorkItemRevision revision,
        RunEvidenceDetails details,
        Attachment attachment,
        out string? error)
    {
        error =
            !IsText(details.Key, MaxKeyLength) ? $"Evidence needs a key of at most {MaxKeyLength} characters."
            : details.Order < 1 ? "The order of evidence starts at 1."
            : !IsText(details.Title, MaxTitleLength) ? $"Evidence needs a title of at most {MaxTitleLength} characters."
            : !IsText(details.Caption, MaxCaptionLength) ? $"Evidence needs a caption of at most {MaxCaptionLength} characters."
            : details.CriterionId is { } id && revision.AcceptanceCriteria.All(c => c.Id != id)
                ? $"Revision {revision.RevisionNumber} has no acceptance criterion with the id {id}."
            : !attachment.IsImage && !attachment.IsVideo ? "Evidence is an image or a recording."
            : null;
        return error is not null
            ? null
            : new RunEvidence
            {
                OrganizationId = run.OrganizationId,
                DevelopmentRunId = run.Id,
                Key = details.Key.Trim(),
                Order = details.Order,
                Title = details.Title.Trim(),
                Caption = details.Caption.Trim(),
                CriterionId = details.CriterionId,
                Attachment = attachment
            };
    }

    private static bool IsText(string text, int maxLength) => 
        !string.IsNullOrWhiteSpace(text) && text.Trim().Length <= maxLength;
}

/// <summary>What dabbler says about a piece of evidence.</summary>
public record RunEvidenceDetails(string Key, int Order, string Title, string Caption, Guid? CriterionId = null);
