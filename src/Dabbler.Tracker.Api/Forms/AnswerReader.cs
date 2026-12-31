using System.Text.Json;

namespace Dabbler.Tracker.Api.Forms;

/// <summary>
/// A question that was answered, in the words of the form. Step is the title of
/// the walkthrough step that the question is about; null when it is about none.
/// </summary>
public sealed record AnsweredQuestion(string FieldId, string Question, string Answer, string? Step = null);

/// <summary>A question as it was answered before and after a correction; null where it had no answer.</summary>
public sealed record ComparedAnswer(string Question, string? Step, string? Before, string? After);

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

        var steps = FieldsOf(definition.RootElement)
            .SelectMany(field => Items(field, "steps"), (field, step) =>
                (Id: (Text(field, "fieldId"), Text(step, "stepId")), Title: Text(step, "title")))
            .ToLookup(step => step.Id, step => step.Title);

        var answered = new List<AnsweredQuestion>();
        foreach (var field in FieldsOf(definition.RootElement))
        {
            if (Text(field, "fieldId") is { } id
                && values[id].Select(value => Describe(value, field)).FirstOrDefault() is { Length: > 0 } answer)
            {
                answered.Add(new AnsweredQuestion(id, Text(field, "fieldLabel") ?? id, answer, StepOf(field)));
            }
        }

        return answered;

        string? StepOf(JsonElement field) =>
            field.TryGetProperty("aboutStep", out var step) && step.ValueKind == JsonValueKind.Object
                ? steps[(Text(step, "fieldId"), Text(step, "stepId"))].FirstOrDefault()
                : null;
    }

    /// <summary>The questions that have an answer in either, in form order.</summary>
    public static IReadOnlyList<ComparedAnswer> Compare(string definitionJson, string beforeJson, string afterJson)
    {
        var before = Read(definitionJson, beforeJson).ToDictionary(a => a.FieldId);
        var after = Read(definitionJson, afterJson).ToDictionary(a => a.FieldId);
        using var definition = JsonDocument.Parse(definitionJson);
        return (
            from id in FieldsOf(definition.RootElement).Select(field => Text(field, "fieldId")).OfType<string>()
            let was = before.GetValueOrDefault(id)
            let became = after.GetValueOrDefault(id)
            let either = was ?? became
            where either is not null
            select new ComparedAnswer(either.Question, either.Step, was?.Answer, became?.Answer)).ToList();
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

    /// <summary>The fields of every section, in form order.</summary>
    public static IEnumerable<JsonElement> FieldsOf(JsonElement form) =>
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
