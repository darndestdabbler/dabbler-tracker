using System.Text.Json;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;

namespace Dabbler.Tracker.Drafting;

/// <summary>Drafts the form that asks people about a work item, for a person to review.</summary>
public interface IFormDrafter
{
    /// <summary>
    /// A draft that passes FormDefinitionValidator.ValidateClarifyDraft, or
    /// why there is none.
    /// </summary>
    Task<FormDraft> DraftAsync(FormDraftRequest request, CancellationToken ct);
}

/// <summary>
/// What a draft is made from. BaseRevision is the revision the questions are
/// about, Reason is why the round was opened, and RecipientRoles has the
/// project roles of each person to ask. Walkthroughs are the walkthrough fields
/// that a form of the item has already, as they are in its <c>.form.json</c>:
/// the draft keeps them, and may ask about their steps.
/// </summary>
public sealed record FormDraftRequest(
    WorkItem Item,
    WorkItemRevision BaseRevision,
    string? Reason,
    IReadOnlyList<IReadOnlyList<ProjectRole>> RecipientRoles,
    IReadOnlyList<EarlierRound> EarlierRounds,
    IReadOnlyList<DraftingFile> Files,
    IReadOnlyList<JsonElement> Walkthroughs);

/// <summary>A round before this one. Each of its answers is the sections of one filled-in form.</summary>
public sealed record EarlierRound(
    int RoundNumber, string? Reason, RefinementOutcome? Outcome, IReadOnlyList<JsonElement> Answers);

/// <summary>A file of the item or of an earlier answer: an image, or the JSON of a form.</summary>
public sealed record DraftingFile(string FileName, string ContentType, byte[] Content);

/// <summary>The drafted <c>.form.json</c> definition; or, when it is null, why there is none.</summary>
public sealed record FormDraft(JsonElement? Definition, string? Failure);
