using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Json.Schema;
using Xunit;

namespace Dabbler.Tracker.Tests;

/// <summary>
/// The form of the walk-through's kit, walkthrough.form.json, against the
/// schema of the pinned renderer and against the kit's session plan, whose
/// steps it describes under the same numbers.
/// </summary>
public sealed partial class WalkthroughFormTests
{
    private static readonly string FormText = Read("walkthrough.form.json");

    private readonly JsonNode _form = JsonNode.Parse(FormText)!;

    [Fact]
    public void Form_IsValidByTheSchemaOfThePinnedRenderer()
    {
        var schema = JsonSchema.FromText(Read("form-schema.json"));

        var result = schema.Evaluate(JsonNode.Parse(FormText), new EvaluationOptions { OutputFormat = OutputFormat.List });

        Assert.True(result.IsValid, JsonSerializer.Serialize(result));
    }

    [Fact]
    public void Form_HasOneFieldForEachStepOfThePlan_InTheSameOrder()
    {
        var steps = PlanSteps();
        Assert.NotEmpty(steps);

        var fields = _form["sections"]!.AsArray().SelectMany((section, index) => Results(section!)
            .Select(field => (Session: index + 1, Number: Number(field), Id: (string)field["fieldId"]!)));

        Assert.Equal(steps.Select(step => (step.Session, step.Number, FieldId(step.Number))), fields);
    }

    [Fact]
    public void Form_NamesEachStepThatTheEngineAsksAbout_AsThePlanDoes()
    {
        var labels = Results().ToDictionary(Number, field => ((string)field["fieldLabel"]!).Split(' ', 2)[1]);
        var asked = PlanSteps().Where(step => step.Text.StartsWith("Ask: ")).ToList();

        Assert.NotEmpty(asked);
        Assert.All(asked, step => Assert.Equal(step.Text["Ask: ".Length..].TrimEnd('.'), labels[step.Number], ignoreCase: true));
    }

    [Fact]
    public void Form_AsksForNotes_OnFailOnly()
    {
        var fields = Fields().ToDictionary(field => (string)field["fieldId"]!);

        Assert.All(Results(), result =>
        {
            Assert.Equal(["Pass", "Fail", "Skipped"], result["options"]!.AsArray().Select(option => (string)option!["value"]!));
            var id = (string)result["fieldId"]!;
            var notes = fields[$"{id}-notes"];
            Assert.True((bool)notes["required"]!);
            Assert.Equal(
                (id, "equals", "Fail"),
                ((string)notes["visibleWhen"]!["fieldId"]!, (string)notes["visibleWhen"]!["operator"]!, (string)notes["visibleWhen"]!["value"]!));
        });
    }

    [Theory]
    [InlineData("1.5", "rows/four-fields")]
    [InlineData("3.11", "input/one-file")]
    [InlineData("3.17", "rows/four-fields")]
    public void Form_NamesTheRequirementToLinkTo_ByItsTitleInTheBaseline(string step, string inferenceKey)
    {
        var requirement = JsonNode.Parse(Read("csv-parser-baseline.json"))!["requirements"]!.AsArray()
            .Single(requirement => (string)requirement!["inferenceKey"]! == inferenceKey)!;

        var instructions = (string)Results().Single(field => Number(field) == step)["questionHtml"]!;

        Assert.Contains($"type the number of the requirement <strong>{requirement["title"]}</strong>", instructions);
    }

    [Fact]
    public void Form_GivesNoItemNumber() => Assert.DoesNotMatch(@"\b(REQ|ISS)-\d", FormText);

    [Fact]
    public void Navigation_LeadsToEachStep_InTheSameOrder()
    {
        var targets = _form["navigation"]!["groups"]!.AsArray()
            .SelectMany(group => group!["children"]!.AsArray())
            .Select(step => (string)step!["target"]!["fieldId"]!);

        Assert.Equal(PlanSteps().Select(step => FieldId(step.Number)), targets);
    }

    /// <summary>The numbered steps of the plan, with the session whose heading each is under.</summary>
    private static List<(int Session, string Number, string Text)> PlanSteps()
    {
        var steps = new List<(int, string, string)>();
        var session = 0;
        foreach (var line in Read("walkthrough-session-plan.md").Split('\n', StringSplitOptions.TrimEntries))
        {
            if (SessionHeading().Match(line) is { Success: true } heading)
            {
                session = int.Parse(heading.Groups[1].Value);
            }
            else if (session > 0 && ListItem().IsMatch(line))
            {
                // An item without its number would have no field, so it may not go unseen.
                var step = NumberedStep().Match(line);
                Assert.True(step.Success, line);
                steps.Add((session, step.Groups[1].Value, step.Groups[2].Value));
            }
        }

        return steps;
    }

    private IEnumerable<JsonNode> Fields() => _form["sections"]!.AsArray().SelectMany(section => section!["fields"]!.AsArray())!;

    private IEnumerable<JsonNode> Results() => _form["sections"]!.AsArray().SelectMany(section => Results(section!));

    private static IEnumerable<JsonNode> Results(JsonNode section) =>
        section["fields"]!.AsArray().Where(field => (string)field!["fieldType"]! == "radio")!;

    private static string Number(JsonNode field) => ((string)field["fieldLabel"]!).Split(' ')[0];

    private static string FieldId(string number) => $"step-{number.Replace('.', '-')}";

    private static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name));

    [GeneratedRegex(@"^### Session (\d+):")]
    private static partial Regex SessionHeading();

    [GeneratedRegex(@"^\d+\. ")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"^\d+\. \*\*(\d+\.\d+)\*\* (.+)$")]
    private static partial Regex NumberedStep();
}
