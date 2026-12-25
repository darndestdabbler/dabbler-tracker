using System.Diagnostics;
using System.Text.Json;
using Dabbler.Tracker.Api.Forms;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

public sealed class FormValidatorTests
{
    private const string Definition = """
        {
          "formTitle": "Contact",
          "sections": [
            {
              "sectionId": "about", "sectionTitle": "About you", "sectionType": "standard",
              "fields": [
                { "fieldId": "name", "fieldLabel": "Full name", "fieldType": "text", "required": true },
                { "fieldId": "wants-call", "fieldLabel": "Call me", "fieldType": "checkbox" },
                { "fieldId": "phone", "fieldLabel": "Phone", "fieldType": "phone", "required": true,
                  "visibleWhen": { "fieldId": "wants-call", "operator": "equals", "value": true } }
              ]
            },
            {
              "sectionId": "references", "sectionTitle": "References", "sectionType": "repeating", "minRows": 1,
              "fields": [
                { "fieldId": "email", "fieldLabel": "Email", "fieldType": "email", "required": true }
              ]
            },
            {
              "sectionId": "more", "sectionTitle": "More", "sectionType": "tabbed",
              "tabs": [
                { "tabId": "work", "fields": [
                  { "fieldId": "years", "fieldLabel": "Years", "fieldType": "number", "validation": { "max": 50 } } ] }
              ]
            }
          ]
        }
        """;

    private readonly FormValidator _validator = new();

    [Fact]
    public void Validate_AnswersThatKeepEveryRule_FindsNothing() =>
        Assert.Empty(Validate(Definition, Answers()));

    [Fact]
    public void Validate_NamesEachFieldThatBreaksARule_InFormOrder()
    {
        var errors = Validate(
            Definition, Answers(name: "", rows: """{ "email": "a@example.test" }, { "email": "" }""", years: "51"));

        Assert.Equal(
            [
                new("about", null, null, "name", "required", "This field is required.", "About you, Full name"),
                new("references", null, 1, "email", "required", "This field is required.", "References, row 2, Email"),
                new("more", "work", null, "years", "invalid", "Value must be at most 50.", "More, Years")
            ],
            errors);
    }

    [Fact]
    public void Validate_TooFewRows_NamesTheSection()
    {
        var error = Assert.Single(Validate(Definition, Answers(rows: "")));

        Assert.Equal(("references", "below-min", "References"), (error.SectionId, error.Kind, error.Label));
        Assert.Null(error.FieldId);
    }

    [Theory]
    [InlineData("false", 0)]
    [InlineData("true", 1)]
    public void Validate_ChecksAConditionalFieldOnlyWhileItShows(string wantsCall, int expected) =>
        Assert.Equal(expected, Validate(Definition, Answers(wantsCall: wantsCall)).Count);

    [Fact]
    public void Validate_TakesTheRulesFromTheDefinition_NotFromTheAnswers()
    {
        // The submitted copy says that nothing is required, and hides the field.
        var errors = Validate(Definition, """
            {
              "sections": [
                { "sectionId": "about", "sectionType": "standard", "fields": [
                  { "fieldId": "name", "fieldType": "label", "required": false, "visible": false, "value": "" } ] },
                { "sectionId": "references", "sectionType": "standard", "minRows": 0, "rows": [] }
              ]
            }
            """);

        Assert.Equal(["required", "below-min"], errors.Select(e => e.Kind));
    }

    [Fact]
    public void Validate_IgnoresNamesInARowThatAreNotItsFields()
    {
        const string definition = """
            {
              "sections": [
                { "sectionId": "s", "fields": [ { "fieldId": "kind", "fieldType": "text" } ] },
                { "sectionId": "r", "sectionType": "repeating", "fields": [
                  { "fieldId": "why", "fieldType": "text", "required": true,
                    "visibleWhen": { "fieldId": "kind", "operator": "equals", "value": "other" } } ] }
              ]
            }
            """;

        var errors = Validate(definition, """
            {
              "sections": [
                { "sectionId": "s", "fields": [ { "fieldId": "kind", "value": "other" } ] },
                { "sectionId": "r", "rows": [ { "kind": "hide it", "why": "" } ] }
              ]
            }
            """);

        Assert.Equal("why", Assert.Single(errors).FieldId);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{ "sections": 1 }""")]
    [InlineData("""{ "sections": [ null, { "sectionId": "about", "fields": [ null ] }, { "sectionId": "references", "rows": {} } ] }""")]
    public void Validate_AnswersOfAnotherShape_CountAsNotAnswered(string answers) =>
        Assert.Equal(["required", "below-min"], Validate(Definition, answers).Select(e => e.Kind));

    [Fact]
    public void Validate_ARowThatIsNotAnObject_CountsAsEmpty() =>
        Assert.Equal("required", Assert.Single(Validate(Definition, Answers(rows: "null"))).Kind);

    [Fact]
    public void Validate_ASectionBehindAnAccessCode_IsChecked()
    {
        var locked = Definition.Replace(
            "\"formTitle\"", "\"accessCode\": { \"lockedSections\": [\"about\"] }, \"formTitle\"");

        Assert.Equal("name", Assert.Single(Validate(locked, Answers(name: ""))).FieldId);
    }

    [Fact]
    public void Validate_APatternThatNeverFinishes_IsCutOff()
    {
        const string definition = """
            { "sections": [ { "sectionId": "s", "fields": [
              { "fieldId": "f", "fieldType": "text", "validation": { "pattern": "^(\\w+\\s?)*\\1$" } } ] } ] }
            """;
        var answers = $$"""
            { "sections": [ { "sectionId": "s", "fields": [ { "fieldId": "f", "value": "{{new string('a', 60)}}!" } ] } ] }
            """;
        var clock = Stopwatch.StartNew();

        Assert.ThrowsAny<TimeoutException>(() => Validate(definition, answers));

        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(20));
    }

    private IReadOnlyList<FormFieldError> Validate(string definition, string answers)
    {
        using var document = JsonDocument.Parse(answers);
        return _validator.Validate(definition, document.RootElement);
    }

    private static string Answers(
        string name = "Ada",
        string wantsCall = "false",
        string rows = """{ "email": "a@example.test" }""",
        string years = "3") => $$"""
        {
          "sections": [
            { "sectionId": "about", "fields": [
              { "fieldId": "name", "value": "{{name}}" },
              { "fieldId": "wants-call", "value": {{wantsCall}} },
              { "fieldId": "phone", "value": "" } ] },
            { "sectionId": "references", "rows": [ {{rows}} ] },
            { "sectionId": "more", "tabs": [
              { "tabId": "work", "fields": [ { "fieldId": "years", "value": {{years}} } ] } ] }
          ]
        }
        """;
}
