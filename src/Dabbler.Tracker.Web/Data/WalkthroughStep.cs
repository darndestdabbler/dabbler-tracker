using System.Text.Json.Nodes;

namespace Dabbler.Tracker.Web.Data;

/// <summary>A step of a walkthrough in a draft form, which a question can be about. Label is what people read.</summary>
public sealed record WalkthroughStep(string FieldId, string StepId, string Label)
{
    /// <summary>Names the step in the whole form: a stepId is unique in its walkthrough only.</summary>
    public string Name => $"{FieldId}/{StepId}";

    /// <summary>The <see cref="Name"/> of the step that a question's aboutStep says; null when it has none.</summary>
    public static string? NameIn(JsonObject question) =>
        question["aboutStep"] is JsonObject step ? $"{step["fieldId"]}/{step["stepId"]}" : null;
}
