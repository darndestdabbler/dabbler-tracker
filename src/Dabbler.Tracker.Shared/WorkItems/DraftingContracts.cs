using System.Text.Json;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>
/// The draft form of a round. Definition is the content of its .form.json file,
/// or null while the round has no draft.
/// </summary>
public record FormDraftDto(JsonElement? Definition);

/// <summary>
/// A draft written outside the app: 3 to 7 questions in standard sections,
/// with requiresHumanReview on each question that has a guess for its answer.
/// </summary>
public record SubmitFormDraftRequest(JsonElement Definition);
