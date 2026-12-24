using System.Text.Json;
using Dabbler.Tracker.Domain.Forms;
using Xunit;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class FormDefinitionValidatorTests
{
    private static FormDefinitionValidator.Result Validate(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return FormDefinitionValidator.Validate(doc.RootElement);
    }

    [Fact]
    public void Validate_ValidDefinition_ReturnsTitleDescriptionAndVersion()
    {
        var result = Validate("""
            {
              "formTitle": " Sample ",
              "formDescription": "A simple form",
              "formVersion": " 1.2 ",
              "sections": [{"name":"a"},{"name":"b"}]
            }
            """);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.Equal("Sample", result.Title);
        Assert.Equal("A simple form", result.Description);
        Assert.Equal("1.2", result.Version);
    }

    [Theory]
    [InlineData("""{"sections":[{"name":"a"}]}""")]
    [InlineData("""{"formTitle":"  ","sections":[{"name":"a"}]}""")]
    [InlineData("""{"formTitle":7,"sections":[{"name":"a"}]}""")]
    public void Validate_NoUsableTitle_IsRefused(string json)
    {
        var result = Validate(json);

        Assert.False(result.IsValid);
        Assert.Null(result.Title);
        Assert.Contains("formTitle", Assert.Single(result.Errors));
    }

    [Theory]
    [InlineData("""{"formTitle":"Sample"}""")]
    [InlineData("""{"formTitle":"Sample","sections":[]}""")]
    [InlineData("""{"formTitle":"Sample","sections":{"name":"a"}}""")]
    public void Validate_NoSections_IsRefused(string json)
    {
        var result = Validate(json);

        Assert.False(result.IsValid);
        Assert.Contains("sections", Assert.Single(result.Errors));
    }

    [Fact]
    public void Validate_SeveralProblems_ReportsThemAll()
    {
        Assert.Equal(2, Validate("{}").Errors.Count);
    }

    [Fact]
    public void Validate_RootThatIsNotAnObject_IsRefused()
    {
        var result = Validate("[1,2,3]");

        Assert.False(result.IsValid);
        Assert.Contains("JSON object", Assert.Single(result.Errors));
    }

    [Fact]
    public void Validate_NoVersion_IsValidWithANullVersion()
    {
        var result = Validate("""{"formTitle":"Sample","sections":[{"name":"a"}]}""");

        Assert.True(result.IsValid);
        Assert.Null(result.Version);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(7, true)]
    [InlineData(8, false)]
    public void ValidateClarifyDraft_AllowsThreeToSevenQuestions(int questions, bool allowed)
    {
        var errors = ValidateDraft(Enumerable.Range(1, questions).Select(Question)
            .Append("""{"fieldId":"note","fieldLabel":"Note","fieldType":"label"}"""));

        Assert.Equal(
            allowed ? [] : [$"The form must have 3 to 7 questions, and has {questions}."],
            errors);
    }

    [Theory]
    [InlineData("""  "value":"Yes" """, false)]
    [InlineData("""  "value":"Yes","requiresHumanReview":false """, false)]
    [InlineData("""  "defaultValue":["Yes"] """, false)]
    [InlineData("""  "value":"Yes","requiresHumanReview":true """, true)]
    [InlineData("""  "value":"" """, true)]
    [InlineData("""  "value":null,"defaultValue":[] """, true)]
    public void ValidateClarifyDraft_NeedsEachGuessFlagged(string answer, bool allowed)
    {
        var errors = ValidateDraft(
            [Question(1), Question(2), """{"fieldId":"q3","fieldLabel":"Q","fieldType":"text",""" + answer + "}"]);

        Assert.Equal(allowed ? [] : ["The answer pre-filled in q3 must be flagged requiresHumanReview."], errors);
    }

    [Theory]
    [InlineData("""{"fieldId":"q1","fieldLabel":"Q","fieldType":"text"}""", "The fieldId q1 is used more than once.")]
    [InlineData("""{"fieldId":"q4","fieldType":"text"}""", "Each field needs a fieldId and a fieldLabel.")]
    [InlineData("7", "Each field needs a fieldId and a fieldLabel.")]
    [InlineData("""{"fieldId":"q4","fieldLabel":"Q","fieldType":"slider"}""", "The field q4 has no fieldType that the renderer knows.")]
    public void ValidateClarifyDraft_RefusesAFieldTheRendererCannotShow(string field, string expected) =>
        Assert.Equal(expected, Assert.Single(ValidateDraft([Question(1), Question(2), Question(3), field])));

    [Theory]
    [InlineData("radio", "", false)]
    [InlineData("dropdown", """,  "options":[] """, false)]
    [InlineData("checkbox-group", """,  "options":null """, false)]
    [InlineData("radio", """,  "options":[{"value":"csv","label":"CSV"}] """, true)]
    public void ValidateClarifyDraft_NeedsOptionsForAChoice(string type, string options, bool allowed)
    {
        var errors = ValidateDraft(
            [Question(1), Question(2), $$"""{"fieldId":"q3","fieldLabel":"Which?","fieldType":"{{type}}"{{options}}}"""]);

        Assert.Equal(allowed ? [] : ["The question \"Which?\" needs options to choose from."], errors);
    }

    [Theory]
    [InlineData("""{"sectionId":"s","sectionType":"repeating","fields":[]}""")]
    [InlineData("""{"sectionId":"s","sectionType":"standard"}""")]
    [InlineData("7")]
    public void ValidateClarifyDraft_RefusesASectionThatIsNotStandard(string section)
    {
        using var doc = JsonDocument.Parse($$"""{"formTitle":"Export","sections":[{{section}}]}""");

        Assert.Contains(
            "Each section must have the sectionType standard and an array of fields.",
            FormDefinitionValidator.ValidateClarifyDraft(doc.RootElement));
    }

    [Fact]
    public void ValidateClarifyDraft_RefusesWhatTheRendererCannotLoad()
    {
        using var doc = JsonDocument.Parse("{}");

        Assert.Equal(2, FormDefinitionValidator.ValidateClarifyDraft(doc.RootElement).Count);
    }

    private static string Question(int number) =>
        $$"""{"fieldId":"q{{number}}","fieldLabel":"Question {{number}}","fieldType":"text"}""";

    private static IReadOnlyList<string> ValidateDraft(IEnumerable<string> fields)
    {
        using var doc = JsonDocument.Parse(
            """{"formTitle":"Export","sections":[{"sectionId":"s","sectionType":"standard","fields":["""
            + string.Join(",", fields) + "]}]}");
        return FormDefinitionValidator.ValidateClarifyDraft(doc.RootElement);
    }
}
