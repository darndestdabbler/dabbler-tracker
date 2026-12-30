using System.Net;
using System.Text.Json;
using Dabbler.Tracker.Domain.WorkItems;

namespace Dabbler.Tracker.Drafting;

/// <summary>
/// Makes the form that asks whether each acceptance criterion of an item holds
/// in one deployment, and the analyst's check, which asks whether each looks
/// right in the evidence of a run, before anyone tests it. All they say is
/// written already, so no AI is asked.
/// </summary>
public static class TestingFormDrafter
{
    // A result, as the form's options have it.
    public const string Pass = "Pass";
    public const string Fail = "Fail";
    public const string ChangeRequest = "Change request";

    // What an analyst's check has in place of Pass and Fail.
    public const string LooksRight = "Looks right";
    public const string Wrong = "Wrong";

    private const string WalkthroughId = "evidence";

    /// <summary>Holds the result for the criterion with this id.</summary>
    public static string ResultFieldId(Guid criterionId) => $"{criterionId}-result";

    /// <summary>What the person saw; asked only when the result is not the good one.</summary>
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

    /// <summary>
    /// The definition of an analyst's check: the evidence of the run as a
    /// walkthrough, and a section for each criterion of the revision, tied to
    /// the first step that shows it. Needs the evidence loaded with its
    /// attachments, and an image among it, because a recording shows one until
    /// it plays.
    /// </summary>
    public static JsonElement DraftCheck(
        WorkItem item, WorkItemRevision revision, DevelopmentRun run, IReadOnlyList<RunEvidence> evidence)
    {
        var ordered = evidence.OrderBy(e => e.Order).ThenBy(e => e.Id).ToList();
        var poster = ordered.First(e => e.Attachment.IsImage);
        return JsonSerializer.SerializeToElement(
            new
            {
                FormTitle = $"Check {item.Key}: {item.Title}",
                Sections = revision.AcceptanceCriteria
                    .Select((criterion, index) => Section(
                        $"criterion-{index + 1}",
                        $"Criterion {index + 1}",
                        CheckFieldsFor(criterion, ordered.FindIndex(e => e.CriterionId == criterion.Id))))
                    .Prepend(Section("build", "What was built",
                    [
                        CheckIntroduction(run),
                        new
                        {
                            FieldId = WalkthroughId,
                            FieldLabel = "Walkthrough",
                            FieldType = "walkthrough",
                            Steps = ordered.Select((shown, index) => Step(shown, index, poster))
                        }
                    ]))
            },
            ClaudeRequest.Json);
    }

    private static object Step(RunEvidence shown, int index, RunEvidence poster) => new
    {
        StepId = StepId(index),
        shown.Title,
        shown.Caption,
        Image = shown.Attachment.IsImage ? Image(shown) : null,
        Video = shown.Attachment.IsImage
            ? null
            : new
            {
                Src = Source(shown),
                shown.Attachment.ContentType,
                Description = shown.Caption,
                Poster = Image(poster)
            }
    };

    private static object Image(RunEvidence shown) => new { Src = Source(shown), Alt = shown.Caption };

    private static string Source(RunEvidence shown) => $"attachment:{shown.AttachmentId}";

    private static string StepId(int index) => $"step-{index + 1}";

    private static object CheckIntroduction(DevelopmentRun run) => new
    {
        FieldId = "introduction",
        FieldLabel = "What was built",
        FieldType = "html-block",
        QuestionHtml = $"""
            <p>Go through the walkthrough, and say for each criterion below whether what it shows looks right. This is a check of images and recordings: people test the application itself afterwards.</p>
            {WhatChanged(run.ChangeSummary)}
            """
    };

    private static object[] CheckFieldsFor(AcceptanceCriterion criterion, int stepIndex) =>
    [
        ResultField(
            criterion,
            [LooksRight, Wrong, ChangeRequest],
            stepIndex < 0 ? null : new { FieldId = WalkthroughId, StepId = StepId(stepIndex) }),
        NotesField(criterion, "What do you see, and what did you expect?", When(criterion, Wrong, ChangeRequest))
    ];

    private static object Section(string id, string title, object[] fields) =>
        new { SectionId = id, SectionTitle = title, SectionType = "standard", Fields = fields };

    private static object Introduction(string changeSummary, Deployment deployment) => new
    {
        FieldId = "introduction",
        FieldLabel = "What to test",
        FieldType = "html-block",
        QuestionHtml = $"""
            <p>{WhereToTry(deployment)}</p>
            {WhatChanged(changeSummary)}
            """
    };

    // The address is no link: it would open in the form's place.
    private static string WhereToTry(Deployment deployment) => deployment.Url is { } url
        ? $"Open build {Encode(deployment.BuildVersion)} at <strong>{Encode(url)}</strong> and try each criterion below."
        : $"Try build {Encode(deployment.BuildVersion)} with each criterion below.";

    private static string WhatChanged(string changeSummary) => $"""
        <p><strong>What changed</strong></p>
        <p>{Encode(changeSummary).ReplaceLineEndings("<br>")}</p>
        """;

    private static object[] FieldsFor(AcceptanceCriterion criterion)
    {
        var whenNotPassed = When(criterion, Fail, ChangeRequest);
        return
        [
            ResultField(criterion, [Pass, Fail, ChangeRequest]),
            NotesField(criterion, "What did you do, what happened, and what did you expect?", whenNotPassed),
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

    private static object ResultField(AcceptanceCriterion criterion, string[] results, object? aboutStep = null) => new
    {
        FieldId = ResultFieldId(criterion.Id),
        FieldLabel = criterion.Text,
        FieldType = "radio",
        Required = true,
        Options = results.Select(result => new { Value = result, Label = result }),
        AboutStep = aboutStep
    };

    private static object NotesField(AcceptanceCriterion criterion, string help, object visibleWhen) => new
    {
        FieldId = NotesFieldId(criterion.Id),
        FieldLabel = "Notes",
        FieldType = "textarea",
        Required = true,
        HelpText = help,
        VisibleWhen = visibleWhen
    };

    /// <summary>Shows a field only when the criterion's result is one of these.</summary>
    private static object When(AcceptanceCriterion criterion, params string[] results) => new
    {
        FieldId = ResultFieldId(criterion.Id),
        Operator = "in",
        Value = results
    };

    private static string Encode(string text) => WebUtility.HtmlEncode(text);
}
