using System.Text.Json;
using Acornima.Ast;
using Jint;

namespace Dabbler.Tracker.Api.Forms;

/// <summary>
/// One reason a submission is refused. TabId, RowIndex (from 0) and FieldId are
/// null where they do not apply. Label is how the form names the place to its
/// reader, such as "References, row 2, Email".
/// </summary>
public sealed record FormFieldError(
    string? SectionId,
    string? TabId,
    int? RowIndex,
    string? FieldId,
    string Kind,
    string Message,
    string Label);

/// <summary>
/// Checks answers with the pinned renderer's own validation code, run by Jint,
/// so the server and the page cannot disagree about a form's rules.
/// </summary>
public sealed class FormValidator
{
    private const string BeginMarker = "// BEGIN validation core";
    private const string EndMarker = "// END validation core";

    // A form's author writes regular expressions, and one can take for ever.
    private static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(2);

    // The rules come from the stored definition and only the answers from the
    // submission, whose own copy of the rules can have been edited. A row keeps
    // the section's own fields only: any other name in it could stand in for a
    // field elsewhere that a rule refers to.
    private const string CheckScript = """
        function check(definitionJson, answersJson) {
            const form = JSON.parse(definitionJson);
            const answers = JSON.parse(answersJson);
            const find = (items, key, id) =>
                Array.isArray(items) ? items.find((item) => item?.[key] === id) : undefined;
            const takeValues = (fields, answered) => {
                for (const field of fields ?? []) {
                    field.value = find(answered, "fieldId", field.fieldId)?.value;
                }
            };

            for (const section of form.sections) {
                const answered = find(answers?.sections, "sectionId", section.sectionId);
                if (section.sectionType === "repeating") {
                    const rows = Array.isArray(answered?.rows) ? answered.rows : [];
                    section.rows = rows.map((row) => Object.fromEntries(
                        (section.fields ?? []).map((field) => [field.fieldId, row?.[field.fieldId]])));
                } else if (section.sectionType === "tabbed") {
                    for (const tab of section.tabs ?? []) {
                        takeValues(tab.fields, find(answered?.tabs, "tabId", tab.tabId)?.fields);
                    }
                } else {
                    takeValues(section.fields, answered?.fields);
                }
            }

            const label = (error) => {
                const section = find(form.sections, "sectionId", error.sectionId);
                const fields = error.tabId === null
                    ? section?.fields
                    : find(section?.tabs, "tabId", error.tabId)?.fields;
                return [
                    section?.sectionTitle,
                    error.rowIndex === null ? null : `row ${error.rowIndex + 1}`,
                    find(fields, "fieldId", error.fieldId)?.fieldLabel ?? error.fieldId
                ].filter(Boolean).join(", ");
            };
            return JSON.stringify(validationCore.validateForm(form).errors
                .map((error) => ({ ...error, label: label(error) })));
        }
        """;

    private readonly Prepared<Script> _core = Engine.PrepareScript(ReadCore());
    private readonly Prepared<Script> _check = Engine.PrepareScript(CheckScript);

    /// <summary>
    /// What is wrong with the answers, in form order; empty when they may be
    /// submitted. Sections behind an access code are checked like any other:
    /// the file's word on what was locked cannot be trusted.
    /// </summary>
    public IReadOnlyList<FormFieldError> Validate(string definitionJson, JsonElement answers)
    {
        // An engine is not safe to share between requests; the parsed scripts are.
        using var engine = new Engine(options =>
        {
            options.TimeoutInterval(TimeLimit);
            options.RegexTimeoutInterval(TimeLimit);
        });
        var errors = engine
            .Execute(_core)
            .Execute(_check)
            .Invoke("check", definitionJson, answers.GetRawText())
            .AsString();
        return JsonSerializer.Deserialize<List<FormFieldError>>(errors, JsonSerializerOptions.Web)!;
    }

    private static string ReadCore()
    {
        using var stream = typeof(FormValidator).Assembly.GetManifestResourceStream("renderer.html")!;
        using var reader = new StreamReader(stream);
        var html = reader.ReadToEnd();
        var begin = html.IndexOf(BeginMarker, StringComparison.Ordinal);
        var end = html.IndexOf(EndMarker, StringComparison.Ordinal);
        return begin >= 0 && end > begin
            ? html[begin..end]
            : throw new InvalidOperationException("The pinned renderer has no validation core.");
    }
}
