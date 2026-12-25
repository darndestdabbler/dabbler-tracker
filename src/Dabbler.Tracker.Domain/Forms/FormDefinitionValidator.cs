using System.Text.Json;

namespace Dabbler.Tracker.Domain.Forms;

/// <summary>
/// Minimal structural validation against the
/// <c>html-json-form-app/schemas/form-schema.json</c> contract: enough to
/// confirm that the renderer can load it, without a full JSON-Schema
/// validator. The title, description and version come back out so the
/// caller can store them beside the definition.
/// </summary>
public static class FormDefinitionValidator
{
    public const int MinClarifyQuestions = 3;
    public const int MaxClarifyQuestions = 7;

    /// <summary>The renderer's field types that a person answers.</summary>
    private static readonly HashSet<string> QuestionTypes =
    [
        "text", "textarea", "number", "date", "checkbox", "checkbox-group", "dropdown",
        "email", "phone", "radio", "time", "datetime", "currency", "richtext"
    ];

    /// <summary>The question types whose answers are among the field's options.</summary>
    private static readonly HashSet<string> ChoiceTypes = ["checkbox-group", "dropdown", "radio"];

    /// <summary>The renderer's field types that only show something.</summary>
    private static readonly HashSet<string> DisplayTypes = ["label", "html-block", "walkthrough"];

    public sealed record Result(
        bool IsValid,
        string? Title,
        string? Description,
        string? Version,
        IReadOnlyList<string> Errors);

    public static Result Validate(JsonElement definition)
    {
        var errors = new List<string>();
        string? title = null;
        string? description = null;
        string? version = null;

        if (definition.ValueKind != JsonValueKind.Object)
        {
            errors.Add("definition must be a JSON object.");
            return new Result(false, null, null, null, errors);
        }

        if (!definition.TryGetProperty("formTitle", out var titleEl)
            || titleEl.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(titleEl.GetString()))
        {
            errors.Add("formTitle is required and must be a non-empty string.");
        }
        else
        {
            title = titleEl.GetString()!.Trim();
        }

        if (definition.TryGetProperty("formDescription", out var descEl)
            && descEl.ValueKind == JsonValueKind.String)
        {
            description = descEl.GetString();
        }

        if (definition.TryGetProperty("formVersion", out var verEl)
            && verEl.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(verEl.GetString()))
        {
            version = verEl.GetString()!.Trim();
        }

        if (!definition.TryGetProperty("sections", out var sectionsEl)
            || sectionsEl.ValueKind != JsonValueKind.Array
            || sectionsEl.GetArrayLength() == 0)
        {
            errors.Add("sections is required and must be a non-empty array.");
        }

        return new Result(
            errors.Count == 0,
            title,
            description,
            version,
            errors);
    }

    /// <summary>
    /// What is wrong with a drafted Clarify form; empty when nothing is. On top
    /// of <see cref="Validate"/> it has standard sections only, a few questions,
    /// options for each choice, each pre-filled answer flagged for the person to
    /// confirm, and walkthroughs that are complete, with each
    /// <c>aboutStep</c> naming a step that the form holds.
    /// </summary>
    public static IReadOnlyList<string> ValidateClarifyDraft(JsonElement definition)
    {
        var validation = Validate(definition);
        if (!validation.IsValid)
        {
            return validation.Errors;
        }

        var errors = new List<string>();
        var fieldIds = new HashSet<string>();
        var walkthroughSteps = new HashSet<(string? FieldId, string? StepId)>();
        var aboutSteps = new List<(string FieldId, JsonElement Step)>();
        var questions = 0;
        foreach (var section in definition.GetProperty("sections").EnumerateArray())
        {
            if (Text(section, "sectionType") != "standard"
                || !section.TryGetProperty("fields", out var fields)
                || fields.ValueKind != JsonValueKind.Array)
            {
                errors.Add("Each section must have the sectionType standard and an array of fields.");
                continue;
            }

            foreach (var field in fields.EnumerateArray())
            {
                var id = Text(field, "fieldId");
                var type = Text(field, "fieldType") ?? "";
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(Text(field, "fieldLabel")))
                {
                    errors.Add("Each field needs a fieldId and a fieldLabel.");
                    continue;
                }

                if (!fieldIds.Add(id))
                {
                    errors.Add($"The fieldId {id} is used more than once.");
                }

                if (QuestionTypes.Contains(type))
                {
                    questions++;
                    if (ChoiceTypes.Contains(type) && !HasContent(field, "options"))
                    {
                        errors.Add($"The question \"{Text(field, "fieldLabel")}\" needs options to choose from.");
                    }

                    if ((HasContent(field, "value") || HasContent(field, "defaultValue"))
                        && !(field.TryGetProperty("requiresHumanReview", out var flag)
                            && flag.ValueKind == JsonValueKind.True))
                    {
                        errors.Add($"The answer pre-filled in {id} must be flagged requiresHumanReview.");
                    }

                    if (field.TryGetProperty("aboutStep", out var aboutStep))
                    {
                        aboutSteps.Add((id, aboutStep));
                    }
                }
                else if (!DisplayTypes.Contains(type))
                {
                    errors.Add($"The field {id} has no fieldType that the renderer knows.");
                }
                else if (type == "walkthrough")
                {
                    CheckWalkthrough(id, field, walkthroughSteps, errors);
                }
            }
        }

        // Last, because a question may come before the walkthrough it is about.
        foreach (var (id, step) in aboutSteps)
        {
            if (!walkthroughSteps.Contains((Text(step, "fieldId"), Text(step, "stepId"))))
            {
                errors.Add($"The aboutStep of {id} must name a walkthrough in the form and one of its steps.");
            }
        }

        if (questions is < MinClarifyQuestions or > MaxClarifyQuestions)
        {
            errors.Add(
                $"The form must have {MinClarifyQuestions} to {MaxClarifyQuestions} questions, and has {questions}.");
        }

        return errors;
    }

    /// <summary>Adds the walkthrough's steps to <paramref name="found"/>, and what is wrong with them to <paramref name="errors"/>.</summary>
    private static void CheckWalkthrough(
        string fieldId, JsonElement field, HashSet<(string? FieldId, string? StepId)> found, List<string> errors)
    {
        if (!field.TryGetProperty("steps", out var steps)
            || steps.ValueKind != JsonValueKind.Array
            || steps.GetArrayLength() == 0)
        {
            errors.Add($"The walkthrough {fieldId} needs steps.");
            return;
        }

        foreach (var step in steps.EnumerateArray())
        {
            if (!HasTexts(step, "stepId", "title"))
            {
                errors.Add($"Each step of the walkthrough {fieldId} needs a stepId and a title.");
                continue;
            }

            var stepId = Text(step, "stepId");
            if (!found.Add((fieldId, stepId)))
            {
                errors.Add($"The stepId {stepId} is used more than once in the walkthrough {fieldId}.");
            }

            var hasImage = step.TryGetProperty("image", out var image);
            var hasVideo = step.TryGetProperty("video", out var video);
            if (hasImage == hasVideo)
            {
                errors.Add($"The step {stepId} of the walkthrough {fieldId} needs either an image or a video, and not both.");
            }
            else if (hasImage && !HasTexts(image, "src", "alt"))
            {
                errors.Add($"The image of the step {stepId} of the walkthrough {fieldId} needs a src and an alt.");
            }
            else if (hasVideo
                && !(HasTexts(video, "src", "description")
                    && Text(video, "contentType") is "video/mp4" or "video/webm"
                    && video.TryGetProperty("poster", out var poster)
                    && HasTexts(poster, "src", "alt")))
            {
                errors.Add(
                    $"The video of the step {stepId} of the walkthrough {fieldId} needs a src, a contentType of "
                    + "video/mp4 or video/webm, a description, and a poster with a src and an alt.");
            }
        }
    }

    /// <summary>Whether each of the properties holds text that is not blank.</summary>
    private static bool HasTexts(JsonElement element, params string[] names) =>
        names.All(name => !string.IsNullOrWhiteSpace(Text(element, name)));

    /// <summary>The property's text; null when there is none.</summary>
    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

    /// <summary>Whether the property holds something that is not empty, which the renderer counts as an answer.</summary>
    private static bool HasContent(JsonElement field, string name) =>
        field.TryGetProperty(name, out var value) && value.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.False => false,
            JsonValueKind.String => value.GetString() != "",
            JsonValueKind.Array => value.GetArrayLength() > 0,
            _ => true
        };
}
