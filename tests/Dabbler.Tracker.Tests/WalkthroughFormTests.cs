using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Json.Schema;
using Xunit;

namespace Dabbler.Tracker.Tests;

/// <summary>
/// The form of the walk-through's kit, walkthrough.form.json, against the
/// schema of the pinned renderer and against the kit's session plan, whose
/// steps for the person it describes under the same numbers.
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
    public void Form_HasOneFieldForEachStepOfThePlan_AndNoOther()
    {
        var fields = _form["sections"]!.AsArray().SelectMany((section, index) => section!["fields"]!.AsArray()
            .Select(field => (Session: index + 1, Id: (string)field!["fieldId"]!, Label: (string)field["fieldLabel"]!)));

        Assert.Equal(PlanSteps().Select(step => (step.Session, FieldId(step.Number), Label(step))), fields, IgnoringCase);
    }

    [Fact]
    public void Plan_NumbersThePersonsSteps_From1To10() =>
        Assert.Equal(Enumerable.Range(1, 10), PlanSteps().Select(step => step.Number));

    [Theory]
    [InlineData(2, "rows/four-fields", "four fields")]
    [InlineData(6, "input/one-file", "the path")]
    [InlineData(6, "rows/four-fields", "four fields")]
    public void Form_FindsTheRequirementToLinkTo_ByAPartOfItsTitleInTheBaseline(int step, string inferenceKey, string typed)
    {
        // What the person types finds this requirement of the baseline and no other.
        var requirement = JsonNode.Parse(Read("csv-parser-baseline.json"))!["requirements"]!.AsArray()
            .Single(requirement => ((string)requirement!["title"]!).Contains(typed, StringComparison.OrdinalIgnoreCase))!;
        Assert.Equal(inferenceKey, (string)requirement["inferenceKey"]!);

        var instructions = (string)Fields().Single(field => (string)field["fieldId"]! == FieldId(step))["questionHtml"]!;

        Assert.Contains(
            $"choose <strong>Find item</strong>. Type part of the title of the requirement, <code>{typed}</code>, "
            + $"and choose <strong>{requirement["title"]}</strong>. Then choose <strong>Add link</strong>.",
            instructions);
        Assert.DoesNotContain("number", instructions);
        Assert.DoesNotContain("Baseline", instructions);
    }

    [Theory]
    [InlineData(7, "the private window is signed in for that one form only")]
    [InlineData(7, "close the private window once the form is submitted")]
    [InlineData(8, "go back to the window that is signed in as admin@local.test")]
    public void FormAndPlan_SayTheSameAboutTheWindow(int step, string guidance)
    {
        var instructions = (string)Fields().Single(field => (string)field["fieldId"]! == FieldId(step))["questionHtml"]!;
        // The item of the step, up to the next item, on one line.
        var item = Regex.Match(
            Read("walkthrough-session-plan.md"), $@"\*\*Step {step}\*\*.*?(?=\n\d+\. )", RegexOptions.Singleline).Value;

        Assert.Contains(guidance, Regex.Replace(instructions, "<[^>]+>", ""), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(guidance, Regex.Replace(item.Replace("`", ""), @"\s+", " "));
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

    /// <summary>The person's steps in the plan, with the session whose heading each is under.</summary>
    private static List<(int Session, int Number, string Title)> PlanSteps()
    {
        var steps = new List<(int, int, string)>();
        var session = 0;
        foreach (var line in Read("walkthrough-session-plan.md").Split('\n', StringSplitOptions.TrimEntries))
        {
            if (SessionHeading().Match(line) is { Success: true } heading)
            {
                session = int.Parse(heading.Groups[1].Value);
            }
            else if (session > 0 && ListItem().Match(line) is { Success: true } item && item.Groups[1].Value.Contains("Ask:"))
            {
                // One that the engine asks about without a number would have no field, so it may not go unseen.
                var step = PersonsStep().Match(item.Groups[1].Value);
                Assert.True(step.Success, line);
                steps.Add((session, int.Parse(step.Groups[1].Value), step.Groups[2].Value));
            }
        }

        return steps;
    }

    private static bool IgnoringCase((int Session, string Id, string Label) one, (int Session, string Id, string Label) other) =>
        (one.Session, one.Id) == (other.Session, other.Id) && one.Label.Equals(other.Label, StringComparison.OrdinalIgnoreCase);

    private IEnumerable<JsonNode> Fields() => _form["sections"]!.AsArray().SelectMany(section => section!["fields"]!.AsArray())!;

    private static string Label((int Session, int Number, string Title) step) => $"{step.Number}. {step.Title}";

    private static string FieldId(int number) => $"step-{number}";

    private static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name));

    [GeneratedRegex(@"^### Session (\d+):")]
    private static partial Regex SessionHeading();

    [GeneratedRegex(@"^\d+\. (.+)$")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"^\*\*Step (\d+)\*\* Ask: (.+)\.$")]
    private static partial Regex PersonsStep();
}
