using System.Text.Json;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.Attachments;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Drafting;
using Xunit;

namespace Dabbler.Tracker.Tests.Drafting;

public sealed class TestingFormDrafterTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 9, 0, 0, DateTimeKind.Utc);

    private readonly WorkItem _item = WorkItem.Create(
        new Project { Id = 7, OrganizationId = 3, Name = "Website" },
        WorkItemType.Requirement,
        1,
        1,
        null,
        new WorkItemContent("Export", "", "", [(null, "Exports <all> rows"), (null, "Keeps the filter")]),
        10,
        Now,
        out _)!;

    [Fact]
    public void Draft_HasASectionForEachCriterion_AfterWhatToTest()
    {
        var form = Draft("Adds a button.");

        Assert.True(FormDefinitionValidator.Validate(form).IsValid);
        Assert.Equal("Test REQ-1: Export", form.GetProperty("formTitle").GetString());
        var sections = form.GetProperty("sections").EnumerateArray().ToList();
        Assert.Equal(
            ["What to test", "Criterion 1", "Criterion 2"],
            sections.Select(s => s.GetProperty("sectionTitle").GetString()));
        foreach (var (section, criterion) in sections.Skip(1).Zip(_item.CurrentRevision.AcceptanceCriteria))
        {
            var fields = section.GetProperty("fields").EnumerateArray().ToList();
            Assert.Equal(
                [
                    TestingFormDrafter.ResultFieldId(criterion.Id),
                    TestingFormDrafter.NotesFieldId(criterion.Id),
                    TestingFormDrafter.ScreenshotFieldId(criterion.Id)
                ],
                fields.Select(f => f.GetProperty("fieldId").GetString()));
            Assert.Equal(criterion.Text, fields[0].GetProperty("fieldLabel").GetString());
            Assert.Equal(
                ["Pass", "Fail", "Change request"],
                fields[0].GetProperty("options").EnumerateArray().Select(o => o.GetProperty("value").GetString()));
        }
    }

    [Fact]
    public void Draft_SaysWhereTheBuildIsAndWhatChanged_AndTakesNoTextForHtml()
    {
        var html = IntroductionOf(Draft("Adds a <button>.\nFixes A & B."));

        Assert.Contains("build 1.4.2 at <strong>https://test.example.com/?a=1&amp;b=2</strong>", html);
        Assert.Contains("<p>Adds a &lt;button&gt;.<br>Fixes A &amp; B.</p>", html);
    }

    [Fact]
    public void Draft_OfABuildWithoutAnAddress_SaysToTryItAndNamesNone()
    {
        var form = Draft("Adds a button.", url: null);

        Assert.True(FormDefinitionValidator.Validate(form).IsValid);
        var html = IntroductionOf(form);
        Assert.Contains("<p>Try build 1.4.2 with each criterion below.</p>", html);
        Assert.Contains("<p>Adds a button.</p>", html);
    }

    [Theory]
    [InlineData(TestingFormDrafter.Pass, false)]
    [InlineData(TestingFormDrafter.Fail, true)]
    [InlineData(TestingFormDrafter.ChangeRequest, true)]
    public void NotesAndAScreenshot_AreRequiredOnlyWhenTheCriterionDidNotPass(string result, bool required)
    {
        var criteria = _item.CurrentRevision.AcceptanceCriteria;

        var errors = Validate(
            (TestingFormDrafter.ResultFieldId(criteria[0].Id), result),
            (TestingFormDrafter.ResultFieldId(criteria[1].Id), TestingFormDrafter.Pass));

        Assert.Equal(
            required
                ? [TestingFormDrafter.NotesFieldId(criteria[0].Id), TestingFormDrafter.ScreenshotFieldId(criteria[0].Id)]
                : [],
            errors.Select(e => e.FieldId!));
    }

    [Fact]
    public void EachCriterion_NeedsAResult() =>
        Assert.Equal(
            _item.CurrentRevision.AcceptanceCriteria.Select(c => TestingFormDrafter.ResultFieldId(c.Id)),
            Validate().Select(e => e.FieldId));

    [Fact]
    public void DraftCheck_ShowsTheEvidenceInOrder_AsAWalkthrough()
    {
        var form = DraftCheck();

        Assert.Equal("Check REQ-1: Export", form.GetProperty("formTitle").GetString());
        var fields = form.GetProperty("sections")[0].GetProperty("fields");
        Assert.Contains("<p>Adds a &lt;button&gt;.</p>", fields[0].GetProperty("questionHtml").GetString());
        Assert.Equal("walkthrough", fields[1].GetProperty("fieldType").GetString());
        var steps = fields[1].GetProperty("steps");
        AssertJson(
            """
            [
              {"stepId":"step-1","title":"The start","caption":"About start",
               "video":{"src":"attachment:52","contentType":"video/mp4","description":"About start",
                 "poster":{"src":"attachment:51","alt":"About filter"}}},
              {"stepId":"step-2","title":"The filter","caption":"About filter",
               "image":{"src":"attachment:51","alt":"About filter"}},
              {"stepId":"step-3","title":"The filter again","caption":"About filter again",
               "image":{"src":"attachment:53","alt":"About filter again"}}
            ]
            """,
            steps);
    }

    [Fact]
    public void DraftCheck_AsksAboutEachCriterion_TiedToTheFirstStepThatShowsIt()
    {
        var form = DraftCheck();

        // The rules of a Clarify form cover the steps, and the four questions here keep to them.
        Assert.Empty(FormDefinitionValidator.ValidateClarifyDraft(form));
        var results = form.GetProperty("sections").EnumerateArray().Skip(1)
            .Select(section => section.GetProperty("fields")[0]).ToList();
        Assert.Equal(["Exports <all> rows", "Keeps the filter"], results.Select(r => r.GetProperty("fieldLabel").GetString()));
        Assert.All(results, result => Assert.Equal(
            ["Looks right", "Wrong", "Change request"],
            result.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("value").GetString())));
        Assert.False(results[0].TryGetProperty("aboutStep", out _));
        AssertJson("""{"fieldId":"evidence","stepId":"step-2"}""", results[1].GetProperty("aboutStep"));
    }

    [Theory]
    [InlineData(TestingFormDrafter.LooksRight, false)]
    [InlineData(TestingFormDrafter.Wrong, true)]
    [InlineData(TestingFormDrafter.ChangeRequest, true)]
    public void InACheck_OnlyNotesAreRequired_AndOnlyWhenTheCriterionDoesNotLookRight(string result, bool required)
    {
        var criteria = _item.CurrentRevision.AcceptanceCriteria;

        var errors = Validate(
            DraftCheck(),
            (TestingFormDrafter.ResultFieldId(criteria[0].Id), result),
            (TestingFormDrafter.ResultFieldId(criteria[1].Id), TestingFormDrafter.LooksRight));

        Assert.Equal(
            required ? [TestingFormDrafter.NotesFieldId(criteria[0].Id)] : [], errors.Select(e => e.FieldId!));
    }

    private static void AssertJson(string expected, JsonElement actual) =>
        Assert.True(JsonElement.DeepEquals(JsonElement.Parse(expected), actual), actual.GetRawText());

    /// <summary>A recording, and then two images of the second criterion, given in another order.</summary>
    private JsonElement DraftCheck()
    {
        var revision = _item.CurrentRevision;
        _item.ApproveCurrentRevision(10, Now);
        Assert.Null(_item.Transition(WorkItemStage.Develop, null, "It is clear", 10, Now));
        var run = DevelopmentRun.Import(
            _item,
            _item.CorrelationIdOf(revision),
            new DevelopmentRunResults(
                "s45", "acme/website", [45], DevelopmentRunOutcome.Passed, "Verified", "main", ["78dd8ee"],
                "Adds a <button>."),
            10,
            Now,
            out _)!;
        var filter = revision.AcceptanceCriteria[1].Id;
        return TestingFormDrafter.DraftCheck(
            _item,
            revision,
            run,
            [
                Evidence(53, 3, "filter again", "GIF89a", filter),
                Evidence(51, 2, "filter", "GIF89a", filter),
                Evidence(52, 1, "start", "\0\0\0\u0018ftypisom", null)
            ]);

        RunEvidence Evidence(int attachmentId, int order, string name, string content, Guid? criterionId)
        {
            var evidence = RunEvidence.Record(
                run,
                revision,
                new RunEvidenceDetails(name, order, $"The {name}", $"About {name}", criterionId),
                Attachment.ForWorkItem(
                    _item, name, new MemoryStream(System.Text.Encoding.ASCII.GetBytes(content)), 10, Now, out _)!,
                out _)!;
            // The database gives an attachment its id.
            typeof(RunEvidence).GetProperty(nameof(RunEvidence.AttachmentId))!.SetValue(evidence, attachmentId);
            return evidence;
        }
    }

    private static string IntroductionOf(JsonElement form) =>
        form.GetProperty("sections")[0].GetProperty("fields")[0].GetProperty("questionHtml").GetString()!;

    private JsonElement Draft(string changeSummary, string? url = "https://test.example.com/?a=1&b=2") =>
        TestingFormDrafter.Draft(
            _item,
            _item.CurrentRevision,
            changeSummary,
            Deployment.Record(
                new Project { Id = 7, OrganizationId = 3, Name = "Website" },
                new DeploymentDetails(
                    DeploymentEnvironment.Test, url, "1.4.2", "78dd8ee", Now),
                [_item],
                10,
                Now,
                out _)!);

    private IReadOnlyList<FormFieldError> Validate(params (string FieldId, string Value)[] answers) =>
        Validate(Draft(""), answers);

    private static IReadOnlyList<FormFieldError> Validate(
        JsonElement form, params (string FieldId, string Value)[] answers)
    {
        return new FormValidator().Validate(form.GetRawText(), JsonSerializer.SerializeToElement(new
        {
            sections = form.GetProperty("sections").EnumerateArray().Select(section => new
            {
                sectionId = section.GetProperty("sectionId").GetString(),
                fields = answers.Select(a => new { fieldId = a.FieldId, value = a.Value })
            })
        }));
    }
}
