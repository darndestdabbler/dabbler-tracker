using System.Net;
using System.Text.Json;
using Dabbler.Tracker.Domain.WorkItems;

namespace Dabbler.Tracker.Drafting;

/// <summary>
/// Makes the form that asks whether each acceptance criterion of an item holds
/// in one deployment. All it says is written already, so no AI is asked.
/// </summary>
public static class TestingFormDrafter
{
    // A result, as the form's options have it.
    public const string Pass = "Pass";
    public const string Fail = "Fail";
    public const string ChangeRequest = "Change request";

    /// <summary>Holds the result for the criterion with this id.</summary>
    public static string ResultFieldId(Guid criterionId) => $"{criterionId}-result";

    /// <summary>What the person saw; asked only when the result is not <see cref="Pass"/>.</summary>
    public static string NotesFieldId(Guid criterionId) => $"{criterionId}-notes";

    /// <summary>
    /// The name of an image that is attached to the answers, because the
    /// renderer has no field for a file; asked when the notes are.
    /// </summary>
    public static string ScreenshotFieldId(Guid criterionId) => $"{criterionId}-screenshot";

    /// <summary>The <c>.form.json</c> definition, with a section for each criterion of the revision.</summary>
    public static JsonElement Draft(
        WorkItem item, WorkItemRevision revision, string changeSummary, Deployment deployment) =>
        JsonSerializer.SerializeToElement(
            new
            {
                FormTitle = $"Test {item.Key}: {item.Title}",
                Sections = revision.AcceptanceCriteria
                    .Select((criterion, index) => Section(
                        $"criterion-{index + 1}", $"Criterion {index + 1}", FieldsFor(criterion)))
                    .Prepend(Section("build", "What to test", [Introduction(changeSummary, deployment)]))
            },
            ClaudeRequest.Json);

    private static object Section(string id, string title, object[] fields) =>
        new { SectionId = id, SectionTitle = title, SectionType = "standard", Fields = fields };

    // The address is no link: it would open in the form's place.
    private static object Introduction(string changeSummary, Deployment deployment) => new
    {
        FieldId = "introduction",
        FieldLabel = "What to test",
        FieldType = "html-block",
        QuestionHtml = $"""
            <p>Open build {Encode(deployment.BuildVersion)} at <strong>{Encode(deployment.Url)}</strong> and try each criterion below.</p>
            <p><strong>What changed</strong></p>
            <p>{Encode(changeSummary).ReplaceLineEndings("<br>")}</p>
            """
    };

    private static object[] FieldsFor(AcceptanceCriterion criterion)
    {
        var whenNotPassed = new
        {
            FieldId = ResultFieldId(criterion.Id),
            Operator = "in",
            Value = new[] { Fail, ChangeRequest }
        };
        return
        [
            new
            {
                FieldId = ResultFieldId(criterion.Id),
                FieldLabel = criterion.Text,
                FieldType = "radio",
                Required = true,
                Options = new[] { Pass, Fail, ChangeRequest }.Select(result => new { Value = result, Label = result })
            },
            new
            {
                FieldId = NotesFieldId(criterion.Id),
                FieldLabel = "Notes",
                FieldType = "textarea",
                Required = true,
                HelpText = "What did you do, what happened, and what did you expect?",
                VisibleWhen = whenNotPassed
            },
            new
            {
                FieldId = ScreenshotFieldId(criterion.Id),
                FieldLabel = "Screenshot",
                FieldType = "text",
                Required = true,
                HelpText = "Attach the image on this page, outside the form, and write its file name here.",
                VisibleWhen = whenNotPassed
            }
        ];
    }

    private static string Encode(string text) => WebUtility.HtmlEncode(text);
}
