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
}
