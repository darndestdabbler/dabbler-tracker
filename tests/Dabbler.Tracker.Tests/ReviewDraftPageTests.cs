using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using AngleSharp.Dom;
using Bunit;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Components.Shared;
using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class ReviewDraftPageTests : BunitContext, IAsyncLifetime
{
    private const string Round = "api/projects/7/items/12/rounds/2";

    /// <summary>One question of each kind, a rule and a field type that the page does not know, and a note.</summary>
    private const string Draft = """
        {
          "formTitle": "REQ-12: Export",
          "formDescription": "About the export.",
          "sections": [ { "sectionId": "s", "sectionType": "standard", "fields": [
            { "fieldId": "note", "fieldLabel": "Think of the big lists", "fieldType": "label" },
            { "fieldId": "question-1", "fieldLabel": "Who uses it?", "fieldType": "textarea", "helpText": "Roles",
              "value": "Sales", "requiresHumanReview": true, "visibleWhen": { "fieldId": "when" } },
            { "fieldId": "question-2", "fieldLabel": "Which format?", "fieldType": "radio", "required": true,
              "options": [ { "value": "csv", "label": "CSV" }, { "value": "xlsx", "label": "Excel" } ],
              "value": "csv", "requiresHumanReview": true },
            { "fieldId": "columns", "fieldLabel": "Which columns?", "fieldType": "checkbox-group",
              "options": [ { "value": "a", "label": "Name" }, { "value": "b", "label": "Date" } ] },
            { "fieldId": "when", "fieldLabel": "By when?", "fieldType": "date",
              "defaultValue": "2027-01-31", "requiresHumanReview": true }
          ] } ]
        }
        """;

    private readonly FakeTrackerApi _api = new();

    public ReviewDraftPageTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;
        Render<MudPopoverProvider>();

        _api.Answer("GET api/projects/7/items/12", new WorkItemDto(
            12, "REQ-12", WorkItemType.Requirement, "Export", WorkItemStage.Clarify, null, null, null, 3, [], null, 10, 4,
            new WorkItemRevisionDto(1, "", "", [], 10, DateTime.UtcNow)));
        _api.Answer("GET api/projects/7/items/12/rounds", new RefinementRoundsDto(
            [RoundOf(1, "Old"), RoundOf(2, "Bob", "Cid") with { Reason = "New scope" }], true));
        _api.Answer($"GET {Round}/draft", DraftOf(Draft));
        _api.Answer($"PUT {Round}/draft", DraftOf(Draft));
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services can only be disposed of asynchronously, and xUnit
    // would otherwise call Dispose alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void TheDraft_IsShown_WithWhoIsAskedAndWhy()
    {
        var page = RenderPage();

        Assert.Equal("/projects/7/items/12", page.Find("[data-testid=item]").GetAttribute("href"));
        Assert.Equal("REQ-12 Export", Text(page, "item"));
        Assert.Equal(
            "For Bob, Cid, about revision 1 of the item. Reason for this round: New scope", Text(page, "about"));
        Assert.Equal("REQ-12: Export", page.Find("#form-title").GetAttribute("value"));
        Assert.Equal(
            ["Note", "Question 1", "Question 2", "Question 3", "Question 4"],
            page.FindAll("[data-testid=editor] h2").Select(heading => heading.TextContent));
        Assert.Equal("Sales", page.Find("#question-1-guess").TextContent);
        Assert.Equal("CSV\nExcel", page.Find("#question-2-options").TextContent);
        Assert.Contains("2027-01-31", Text(page, "other-guess"));
    }

    [Fact]
    public void AWalkthrough_IsANote_AndNotAQuestion()
    {
        _api.Answer($"GET {Round}/draft", DraftOf(Draft.Replace("\"label\" },", "\"walkthrough\" },")));

        var page = RenderPage();

        Assert.Equal(
            ["Note", "Question 1", "Question 2", "Question 3", "Question 4"],
            page.FindAll("[data-testid=editor] h2").Select(heading => heading.TextContent));
    }

    [Fact]
    public async Task SavingWithoutAChange_KeepsTheDraftAsItWas()
    {
        var page = RenderPage();

        await Button(page, "Save draft").ClickAsync(new());

        AssertSaved(JsonNode.Parse(Draft)!);
        Assert.Contains("not sent yet", Text(page, "saved"));
    }

    [Fact]
    public async Task TheTexts_AreEdited()
    {
        var page = RenderPage();
        page.Find("#form-title").Change("Export");
        page.Find("#form-introduction").Change("Three questions.");
        page.Find("#question-1-label").Change("Who needs it?");
        page.Find("#question-1-help").Change("");
        page.Find("#question-1-guess").Change("Support");
        page.Find("#note-label").Change("Think of the small ones");

        await Button(page, "Save draft").ClickAsync(new());

        AssertSaved(Changed(form =>
        {
            form["formTitle"] = "Export";
            form["formDescription"] = "Three questions.";
            var question = Field(form, 1);
            question["fieldLabel"] = "Who needs it?";
            question.Remove("helpText");
            question["value"] = "Support";
            Field(form, 0)["fieldLabel"] = "Think of the small ones";
        }));
    }

    [Fact]
    public async Task AGuess_IsFlaggedForReview_AndTheFlagGoesWithIt()
    {
        var page = RenderPage();
        page.Find("#question-1-guess").Change("");
        Checkbox(page, "Name").Change(true);
        Checkbox(page, "Date").Change(true);
        Checkbox(page, "Name").Change(false);
        await Button(page, "Remove the guess").ClickAsync(new());

        await Button(page, "Save draft").ClickAsync(new());

        AssertSaved(Changed(form =>
        {
            Field(form, 1).Remove("value");
            Field(form, 1).Remove("requiresHumanReview");
            Field(form, 3)["value"] = new JsonArray("b");
            Field(form, 3)["requiresHumanReview"] = true;
            Field(form, 4).Remove("defaultValue");
            Field(form, 4).Remove("requiresHumanReview");
        }));
    }

    [Fact]
    public async Task AChoiceThatIsTakenAway_TakesTheGuessWithIt_AndTheOthersKeepTheirValues()
    {
        var page = RenderPage();
        page.Find("#question-2-options").Change("Excel\n\n PDF \nPDF");

        await Button(page, "Save draft").ClickAsync(new());

        AssertSaved(Changed(form =>
        {
            var question = Field(form, 2);
            question["options"] = JsonNode.Parse(
                """[{"value":"xlsx","label":"Excel"},{"value":"PDF","label":"PDF"}]""");
            question.Remove("value");
            question.Remove("requiresHumanReview");
        }));
    }

    [Fact]
    public async Task AnotherWayToAnswer_ClearsTheGuess_AndTheChoicesItHasNoUseFor()
    {
        var page = RenderPage();
        await SelectAsync(page, 1, "textarea");

        await Button(page, "Save draft").ClickAsync(new());

        AssertSaved(Changed(form =>
        {
            var question = Field(form, 2);
            question["fieldType"] = "textarea";
            foreach (var name in new[] { "options", "value", "requiresHumanReview" })
            {
                question.Remove(name);
            }
        }));
    }

    [Fact]
    public async Task Questions_AreAddedAndRemoved()
    {
        var page = RenderPage();
        page.Find("button[aria-label='Remove question 1']").Click();
        page.Find("button[aria-label='Remove note']").Click();
        await Button(page, "Add a question").ClickAsync(new());
        page.Find("#question-1-label").Change("Anything else?");

        await Button(page, "Save draft").ClickAsync(new());

        AssertSaved(Changed(form =>
        {
            var fields = form["sections"]![0]!["fields"]!.AsArray();
            fields.RemoveAt(1);
            fields.RemoveAt(0);
            fields.Add(JsonNode.Parse(
                """{"fieldId":"question-1","fieldLabel":"Anything else?","fieldType":"textarea"}"""));
        }));
        Assert.Equal(4, page.FindAll("[data-testid=question]").Count);
    }

    [Fact]
    public async Task ADraftTheApiRefuses_SaysWhy_AndKeepsTheEdits()
    {
        _api.Refuse($"PUT {Round}/draft", HttpStatusCode.BadRequest, new
        {
            errors = new Dictionary<string, string[]> { ["Definition"] = ["The form must have 3 to 7 questions."] }
        });
        var page = RenderPage();
        page.Find("#form-title").Change("Edited");

        await Button(page, "Save draft").ClickAsync(new());

        Assert.Equal("The form must have 3 to 7 questions.", Text(page, "error"));
        Assert.Equal("Edited", page.Find("#form-title").GetAttribute("value"));
        Assert.Empty(page.FindAll("[data-testid=saved]"));
    }

    [Fact]
    public async Task ThePreview_ShowsTheEditedForm_AsTheApiMakesItReady()
    {
        _api.Answer($"POST {Round}/draft/preview", DraftOf("""{ "formTitle": "With links" }"""));
        var page = RenderPage();
        page.Find("#form-title").Change("Edited");

        await Button(page, "Preview").ClickAsync(new());

        var body = Assert.Single(_api.Requests, request => request.StartsWith($"POST {Round}/draft/preview"));
        AssertJson(Changed(form => form["formTitle"] = "Edited"), body);
        var host = page.FindComponent<RendererHost>().Instance;
        Assert.True(host.Preview);
        Assert.Equal("With links", JsonNode.Parse(host.DefinitionJson)!["formTitle"]!.ToString());
        Assert.Empty(page.FindAll("[data-testid=editor]"));

        await Button(page, "Back to editing").ClickAsync(new());
        Assert.Equal("Edited", page.Find("#form-title").GetAttribute("value"));

        // What is saved is the edited form, and not the one with links.
        await Button(page, "Save draft").ClickAsync(new());
        AssertJson(
            Changed(form => form["formTitle"] = "Edited"),
            Assert.Single(_api.Requests, request => request.StartsWith($"PUT {Round}/draft")));
    }

    [Fact]
    public async Task WithoutADraft_OneIsMadeWithAi()
    {
        _api.Answer($"GET {Round}/draft", new FormDraftDto(null));
        _api.Refuse($"POST {Round}/draft", HttpStatusCode.BadGateway, new { detail = "There is no API key." });
        var page = RenderPage();
        Assert.Empty(page.FindAll("[data-testid=editor]"));

        await Button(page, "Draft with AI").ClickAsync(new());
        Assert.Equal("There is no API key.", Text(page, "error"));

        _api.Answer($"POST {Round}/draft", DraftOf(Draft));
        await Button(page, "Draft with AI").ClickAsync(new());
        Assert.Equal(4, page.FindAll("[data-testid=question]").Count);
        Assert.Empty(page.FindAll("[data-testid=error]"));
    }

    [Fact]
    public async Task TheFormOnThePage_IsSent_OnceConfirmed()
    {
        _api.Answer($"POST {Round}/send", new List<SentFormDto> { Sent(21, "Bob", true), Sent(22, "Cid", true) });
        var page = RenderPage();
        page.Find("#form-title").Change("Edited");

        await SendAsync(page, "Send form");

        var body = Assert.Single(_api.Requests, request => request.StartsWith($"POST {Round}/send"));
        AssertJson(Changed(form => form["formTitle"] = "Edited"), body);
        Assert.Equal("The form was sent.", Text(page, "sent"));
        Assert.Equal(["Bob: the link was mailed", "Cid: the link was mailed"], Mails(page));
        Assert.Empty(page.FindAll("[data-testid=editor], button"));
    }

    [Fact]
    public async Task Cancelling_SendsNothing()
    {
        var page = RenderPage();

        await SendAsync(page, "Cancel");

        Assert.DoesNotContain(_api.Requests, request => request.StartsWith("POST"));
        Assert.Single(page.FindAll("[data-testid=editor]"));
    }

    [Fact]
    public async Task ASendingTheApiRefuses_SaysWhy_AndKeepsTheForm()
    {
        _api.Refuse($"POST {Round}/send", HttpStatusCode.Conflict, new { detail = "Not in Clarify." });
        var page = RenderPage();

        await SendAsync(page, "Send form");

        Assert.Equal("Not in Clarify.", Text(page, "error"));
        Assert.Single(page.FindAll("[data-testid=editor]"));
        Assert.Empty(page.FindAll("[data-testid=sent]"));
    }

    [Fact]
    public async Task ALinkThatWasNotMailed_IsMailedAgain()
    {
        const string link = "POST api/projects/7/forms/3/versions/1/assignments/22/links";
        _api.Answer($"POST {Round}/send", new List<SentFormDto> { Sent(21, "Bob", true), Sent(22, "Cid", false) });
        _api.Refuse(link, HttpStatusCode.Conflict, new { detail = "No longer on the project." });
        var page = RenderPage();
        await SendAsync(page, "Send form");
        Assert.StartsWith("Cid: the link could not be mailed", Mails(page)[1]);

        await Button(page, "Try again").ClickAsync(new());
        Assert.Equal("No longer on the project.", Text(page, "error"));

        _api.Answer(link, status: HttpStatusCode.NoContent);
        await Button(page, "Try again").ClickAsync(new());
        Assert.Equal(["Bob: the link was mailed", "Cid: the link was mailed"], Mails(page));
        Assert.Empty(page.FindAll("[data-testid=error]"));
    }

    [Fact]
    public void ARoundTheApiRefuses_ShowsOnlyTheReason()
    {
        _api.Refuse($"GET {Round}/draft", HttpStatusCode.Conflict, new { detail = "Already sent." });

        var page = RenderPage();

        Assert.Equal("Already sent.", Text(page, "error"));
        Assert.Empty(page.FindAll("[data-testid=about], [data-testid=editor], button"));
    }

    private IRenderedComponent<ReviewDraftPage> RenderPage() => Render<ReviewDraftPage>(parameters => parameters
        .Add(p => p.ProjectId, 7).Add(p => p.Number, 12).Add(p => p.RoundNumber, 2));

    private async Task SendAsync(IRenderedComponent<ReviewDraftPage> page, string answer)
    {
        var dialogs = Render<MudDialogProvider>();
        var sending = Button(page, "Send").ClickAsync(new());
        dialogs.WaitForElement(".mud-dialog");
        Assert.Contains("Bob, Cid", dialogs.Find(".mud-dialog").TextContent);
        await Button(dialogs, answer).ClickAsync(new());
        await sending;
    }

    /// <summary>Chooses how the question at this place is answered.</summary>
    private static async Task SelectAsync(IRenderedComponent<ReviewDraftPage> page, int question, string type)
    {
        var select = page.FindComponents<MudSelect<string>>()
            .Where(s => s.Instance.Label == "How it is answered").ElementAt(question);
        await page.InvokeAsync(() => select.Instance.ValueChanged.InvokeAsync(type));
    }

    private static RefinementRoundDto RoundOf(int number, params string[] names) => new(
        number, 1, null, "Ann", DateTime.UtcNow, names.Select(name => new RoundRecipientDto(name, null, null)).ToList(),
        null, null, null);

    private static SentFormDto Sent(int assignmentId, string name, bool isMailed) =>
        new(name, new FormAssignmentDto(assignmentId, 3, 1, assignmentId), isMailed);

    private static FormDraftDto DraftOf(string json) => new(JsonElement.Parse(json));

    private static JsonNode Changed(Action<JsonNode> change)
    {
        var form = JsonNode.Parse(Draft)!;
        change(form);
        return form;
    }

    private static JsonObject Field(JsonNode form, int index) => form["sections"]![0]!["fields"]![index]!.AsObject();

    private void AssertSaved(JsonNode expected) =>
        AssertJson(expected, Assert.Single(_api.Requests, request => request.StartsWith("PUT")));

    private static void AssertJson(JsonNode expected, string request)
    {
        var actual = JsonNode.Parse(request[request.IndexOf('{')..])!["definition"]!;
        Assert.True(JsonNode.DeepEquals(expected, actual), $"Expected {expected}\nbut got {actual}");
    }

    private static List<string> Mails(IRenderedComponent<ReviewDraftPage> page) =>
        page.FindAll("[data-testid=mails] li").Select(mail => mail.TextContent.Trim()).ToList();

    private static IElement Checkbox(IRenderedComponent<ReviewDraftPage> page, string label) =>
        page.FindAll("label").Single(l => l.TextContent.Trim() == label).QuerySelector("input[type=checkbox]")!;

    private static IElement Button<T>(IRenderedComponent<T> component, string text) where T : IComponent =>
        component.FindAll("button").First(button => button.TextContent.Trim() == text);

    private static string Text(IRenderedComponent<ReviewDraftPage> page, string testId) => string.Join(
        ' ', page.Find($"[data-testid={testId}]").TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
