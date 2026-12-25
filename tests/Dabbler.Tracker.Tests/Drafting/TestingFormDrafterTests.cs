using System.Text.Json;
using Dabbler.Tracker.Api.Forms;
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
        var html = Draft("Adds a <button>.\nFixes A & B.")
            .GetProperty("sections")[0].GetProperty("fields")[0].GetProperty("questionHtml").GetString();

        Assert.Contains("build 1.4.2 at <strong>https://test.example.com/?a=1&amp;b=2</strong>", html);
        Assert.Contains("<p>Adds a &lt;button&gt;.<br>Fixes A &amp; B.</p>", html);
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

    private JsonElement Draft(string changeSummary) => TestingFormDrafter.Draft(
        _item,
        _item.CurrentRevision,
        changeSummary,
        Deployment.Record(
            new Project { Id = 7, OrganizationId = 3, Name = "Website" },
            new DeploymentDetails(
                DeploymentEnvironment.Test, "https://test.example.com/?a=1&b=2", "1.4.2", "78dd8ee", Now),
            [_item],
            10,
            Now,
            out _)!);

    private IReadOnlyList<FormFieldError> Validate(params (string FieldId, string Value)[] answers)
    {
        var form = Draft("");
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
