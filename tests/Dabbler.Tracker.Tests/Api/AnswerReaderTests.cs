using Dabbler.Tracker.Api.Forms;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

public sealed class AnswerReaderTests
{
    private const string Definition = """
        { "sections": [
          { "sectionId": "a", "fields": [
            { "fieldId": "note", "fieldLabel": "Think big", "fieldType": "label" },
            { "fieldId": "format", "fieldLabel": "Which format?", "options": [
              { "value": "csv", "label": "CSV" }, { "value": "xlsx", "label": "Excel" } ] },
            { "fieldId": "columns", "fieldLabel": "Which columns?", "options": [
              { "value": "1", "label": "Name" }, { "value": "2", "label": "Date" } ] },
            { "fieldId": "daily", "fieldLabel": "Every day?" } ] },
          { "sectionId": "b", "fields": [
            { "fieldId": "rows", "fieldLabel": "How many rows?" },
            { "fieldId": "who", "fieldLabel": "Who uses it?" },
            { "fieldId": "else", "fieldLabel": "What else?" } ] }
        ] }
        """;

    [Fact]
    public void Compare_GivesEachQuestionAnsweredBeforeOrAfter_InFormOrder()
    {
        var compared = AnswerReader.Compare(
            Definition,
            """
            { "sections": [ { "fields": [
              { "fieldId": "format", "value": "csv" }, { "fieldId": "rows", "value": 500 },
              { "fieldId": "who", "value": "Sales" } ] } ] }
            """,
            """
            { "sections": [ { "fields": [
              { "fieldId": "who", "value": "Sales" }, { "fieldId": "format", "value": "xlsx" },
              { "fieldId": "daily", "value": true } ] } ] }
            """);

        Assert.Equal(
            [
                new("Which format?", null, "CSV", "Excel"),
                new("Every day?", null, null, "Yes"),
                new("How many rows?", null, "500", null),
                new("Who uses it?", null, "Sales", "Sales")
            ],
            compared);
    }

    [Fact]
    public void Read_GivesEachAnswerInTheWordsOfTheStoredForm()
    {
        var answers = AnswerReader.Read(Definition, """
            { "sections": [
              { "fields": [
                { "fieldId": "format", "fieldLabel": "Edited by the sender", "value": "csv" },
                { "fieldId": "columns", "value": ["2", "1"] },
                { "fieldId": "daily", "value": false },
                { "fieldId": "unknown", "value": "x" } ] },
              { "fields": [
                { "fieldId": "rows", "value": 500 }, { "fieldId": "who", "value": "Sales" } ] }
            ] }
            """);

        Assert.Equal(
            [
                new("format", "Which format?", "CSV"),
                new("columns", "Which columns?", "Date, Name"),
                new("daily", "Every day?", "No"),
                new("rows", "How many rows?", "500"),
                new("who", "Who uses it?", "Sales")
            ],
            answers);
    }

    [Fact]
    public void Read_NamesTheStepThatAQuestionIsAbout()
    {
        const string definition = """
            { "sections": [ { "fields": [
              { "fieldId": "a", "fieldLabel": "A?", "aboutStep": { "fieldId": "new", "stepId": "list" } },
              { "fieldId": "b", "fieldLabel": "B?", "aboutStep": { "fieldId": "new", "stepId": "gone" } },
              { "fieldId": "old", "fieldType": "walkthrough", "steps": [ { "stepId": "list", "title": "Before" } ] },
              { "fieldId": "new", "fieldType": "walkthrough", "steps": [
                { "stepId": "open", "title": "Open" }, { "stepId": "list", "title": "After" } ] } ] } ] }
            """;

        var answers = AnswerReader.Read(definition, """
            { "sections": [ { "fields": [ { "fieldId": "a", "value": "Yes" }, { "fieldId": "b", "value": "No" } ] } ] }
            """);

        Assert.Equal([new("a", "A?", "Yes", "After"), new("b", "B?", "No")], answers);
    }

    [Theory]
    [InlineData("""{ "sections": [ { "fields": [ { "fieldId": "who", "value": "" }, { "fieldId": "rows", "value": null }, { "fieldId": "columns", "value": [] }, { "fieldId": "else" } ] } ] }""")]
    [InlineData("""{ "sections": [ { "fields": "x" }, 1 ] }""")]
    [InlineData("{}")]
    public void Read_LeavesOutWhatHasNoAnswer(string answers) =>
        Assert.Empty(AnswerReader.Read(Definition, answers));
}
