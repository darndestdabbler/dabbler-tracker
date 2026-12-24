using System.Text.Json;

namespace Dabbler.Tracker.Api.Forms;

/// <summary>A question that was answered, in the words of the form.</summary>
public sealed record AnsweredQuestion(string FieldId, string Question, string Answer);

/// <summary>Reads the answers of a Clarify or a testing form, whose sections are all standard ones.</summary>
public static class AnswerReader
{
    /// <summary>
    /// The questions that have an answer, in form order. Their texts come from
    /// the stored definition, and only the answers from what was submitted.
    /// </summary>
    public static IReadOnlyList<AnsweredQuestion> Read(string definitionJson, string answersJson)
    {
        using var definition = JsonDocument.Parse(definitionJson);
        using var answers = JsonDocument.Parse(answersJson);
        var values = FieldsOf(answers.RootElement)
            .Where(field => field.TryGetProperty("value", out _))
            .ToLookup(field => Text(field, "fieldId"), field => field.GetProperty("value"));

        var answered = new List<AnsweredQuestion>();
        foreach (var field in FieldsOf(definition.RootElement))
        {
            if (Text(field, "fieldId") is { } id
                && values[id].Select(value => Describe(value, field)).FirstOrDefault() is { Length: > 0 } answer)
            {
                answered.Add(new AnsweredQuestion(id, Text(field, "fieldLabel") ?? id, answer));
            }
        }

        return answered;
    }

    private static string Describe(JsonElement value, JsonElement field) => value.ValueKind switch
    {
        JsonValueKind.Null => "",
        JsonValueKind.True => "Yes",
        JsonValueKind.False => "No",
        JsonValueKind.Array => string.Join(", ", value.EnumerateArray().Select(one => LabelOf(one, field))),
        _ => LabelOf(value, field)
    };

    /// <summary>What the form calls the option with this value; the value itself when it is not one.</summary>
    private static string LabelOf(JsonElement value, JsonElement field) =>
        Items(field, "options")
            .Where(option => Text(option, "value") == value.ToString())
            .Select(option => Text(option, "label"))
            .FirstOrDefault() ?? value.ToString();

    private static IEnumerable<JsonElement> FieldsOf(JsonElement form) =>
        Items(form, "sections").SelectMany(section => Items(section, "fields"));

    /// <summary>The objects in the property's array; none when it has no array.</summary>
    private static IEnumerable<JsonElement> Items(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var items)
            && items.ValueKind == JsonValueKind.Array
                ? items.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object)
                : [];

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
