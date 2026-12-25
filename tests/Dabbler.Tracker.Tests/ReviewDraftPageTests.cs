using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using AngleSharp.Dom;
using Bunit;
using Dabbler.Tracker.Shared.Attachments;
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

    /// <summary>An image of the item, and a recording of a comment.</summary>
    private const string Walkthrough = """
        { "fieldId": "walkthrough-1", "fieldLabel": "Exporting", "fieldType": "walkthrough", "steps": [
          { "stepId": "step-1", "title": "The list", "caption": "With the new button",
            "image": { "src": "attachment:31", "alt": "A list with an Export button" } },
          { "stepId": "step-2", "title": "Sending",
            "video": { "src": "attachment:33", "contentType": "video/webm",
              "description": "Export is chosen and a file is saved",
              "poster": { "src": "attachment:31", "alt": "The list" } } }
        ] }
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
        _api.Answer("GET api/projects/7/items/12/attachments", new List<AttachmentDto>
        {
            FileOf(31, "list.png", "image/png"), FileOf(32, "old.form.json", "application/json")
        });
        _api.Answer("GET api/projects/7/items/12/timeline", new List<TimelineEntryDto>
        {
            new(TimelineEntryKind.Created, 10, "Ann", DateTime.UtcNow, null, null, null, null),
            new(TimelineEntryKind.Comment, 10, "Ann", DateTime.UtcNow, null, null, null, new CommentDto(
                5, "See this", null, null, null, null, false, [FileOf(33, "send.webm", "video/webm")]))
        });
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
    public void AWalkthrough_IsNotAQuestion()
    {
        _api.Answer($"GET {Round}/draft", DraftOf(Draft.Replace("\"label\" },", "\"walkthrough\" },")));

        var page = RenderPage();

        Assert.Equal(
            ["Walkthrough", "Question 1", "Question 2", "Question 3", "Question 4"],
            page.FindAll("[data-testid=editor] h2").Select(heading => heading.TextContent));
    }

    [Fact]
    public async Task AWalkthrough_IsMadeFromTheFilesOfTheItemAndOfItsComments()
    {
        var page = RenderPage();
        await Button(page, "Add a walkthrough").ClickAsync(new());
        Assert.DoesNotContain("Add a walkthrough", page.Markup);
        Assert.Equal(["list.png", "send.webm"], page.FindComponent<WalkthroughEditor>().Instance.Files.Select(f => f.FileName));

        await AddStepAsync(page, "list.png");
        await AddStepAsync(page, "send.webm");
        page.Find("#walkthrough-1-label").Change("Exporting");
        page.Find("#walkthrough-1-step-1-title").Change("The list");
        page.Find("#walkthrough-1-step-1-caption").Change("With the new button");
        page.Find("#walkthrough-1-step-1-alt").Change("A list with an Export button");
        page.Find("#walkthrough-1-step-2-title").Change("Sending");
        page.Find("#walkthrough-1-step-2-description").Change("Export is chosen and a file is saved");
        await ChooseAsync(page, "Image shown before it plays", "attachment:31");
        page.Find("#walkthrough-1-step-2-poster-alt").Change("The list");

        await Button(page, "Save draft").ClickAsync(new());

        AssertSaved(Changed(form => FieldsOf(form).Insert(0, JsonNode.Parse(Walkthrough))));
    }

    [Fact]
    public async Task TheStepsOfAWalkthrough_AreMovedAndRemoved()
    {
        _api.Answer($"GET {Round}/draft", DraftOf(
            Changed(form => FieldsOf(form).Insert(0, JsonNode.Parse(Walkthrough))).ToJsonString()));
        var page = RenderPage();
        Assert.Equal(["list.png", "send.webm"], StepFiles(page));
        Assert.Equal(
            "/projects/7/items/12/attachments/31", page.Find("[data-testid=step] img").GetAttribute("src"));
        Assert.Equal(
            "/projects/7/items/12/attachments/33", page.Find("[data-testid=step] video").GetAttribute("src"));
        Assert.True(page.Find("button[aria-label='Move step 1 up']").HasAttribute("disabled"));
        Assert.True(page.Find("button[aria-label='Move step 2 down']").HasAttribute("disabled"));

        page.Find("button[aria-label='Move step 2 up']").Click();
        Assert.Equal(["send.webm", "list.png"], StepFiles(page));
        page.Find("button[aria-label='Remove step 2']").Click();
        // The id of the step that is gone is free again.
        await AddStepAsync(page, "list.png");
        await Button(page, "Save draft").ClickAsync(new());

        AssertSaved(Changed(form =>
        {
            var walkthrough = JsonNode.Parse(Walkthrough)!;
            var steps = walkthrough["steps"]!.AsArray();
            steps.RemoveAt(0);
            steps.Add(JsonNode.Parse(
                """{ "stepId": "step-1", "title": "", "image": { "src": "attachment:31", "alt": "" } }"""));
            FieldsOf(form).Insert(0, walkthrough);
        }));

        page.Find("button[aria-label='Remove walkthrough']").Click();
        Assert.Empty(page.FindAll("[data-testid=walkthrough]"));
        Assert.Contains("Add a walkthrough", page.Markup);
    }

    [Fact]
    public async Task AQuestion_IsTiedToAStep_AndNoLongerOnceTheStepIsGone()
    {
        _api.Answer($"GET {Round}/draft", DraftOf(
            Changed(form => FieldsOf(form).Insert(0, JsonNode.Parse(Walkthrough))).ToJsonString()));
        var page = RenderPage();
        page.Find("#walkthrough-1-step-1-title").Change("The new list");
        Assert.Equal(["Step 1: The new list", "Step 2: Sending"], StepsOf(page));

        await ChooseAsync(page, AboutStep, "walkthrough-1/step-1", 0);
        await ChooseAsync(page, AboutStep, "walkthrough-1/step-2", 1);
        await ChooseAsync(page, AboutStep, "walkthrough-1/step-2", 2);
        await ChooseAsync(page, AboutStep, "", 2);
        await Button(page, "Save draft").ClickAsync(new());

        AssertSaved(Changed(form =>
        {
            Field(form, 1)["aboutStep"] = JsonNode.Parse("""{ "fieldId": "walkthrough-1", "stepId": "step-1" }""");
            Field(form, 2)["aboutStep"] = JsonNode.Parse("""{ "fieldId": "walkthrough-1", "stepId": "step-2" }""");
            FieldsOf(form).Insert(0, JsonNode.Parse(Walkthrough));
            Field(form, 0)["steps"]![0]!["title"] = "The new list";
        }));

        page.Find("button[aria-label='Remove step 1']").Click();
        Assert.Equal(["Step 1: Sending"], StepsOf(page));
        Assert.Equal([null, "walkthrough-1/step-2", null, null], StepsAskedAbout(page));

        page.Find("button[aria-label='Remove walkthrough']").Click();
        Assert.DoesNotContain(page.FindComponents<MudSelect<string>>(), select => select.Instance.Label == AboutStep);
        _api.Requests.Clear();
        await Button(page, "Save draft").ClickAsync(new());
        AssertSaved(JsonNode.Parse(Draft)!);
    }

    [Fact]
    public void TheStepsOfSeveralWalkthroughs_AreToldApart()
    {
        _api.Answer($"GET {Round}/draft", DraftOf(Changed(form =>
        {
            FieldsOf(form).Insert(0, JsonNode.Parse(Walkthrough));
            FieldsOf(form).Add(JsonNode.Parse(Walkthrough.Replace("walkthrough-1", "other").Replace("Exporting", "Before")));
        }).ToJsonString()));

        Assert.Equal(
            ["Exporting, step 1: The list", "Exporting, step 2: Sending", "Before, step 1: The list", "Before, step 2: Sending"],
            StepsOf(RenderPage()));
    }

    [Fact]
    public void WithoutImagesAndRecordings_ThePageSaysHowToAddThem()
    {
        _api.Answer("GET api/projects/7/items/12/attachments", new List<AttachmentDto>());
        _api.Answer("GET api/projects/7/items/12/timeline", new List<TimelineEntryDto>());

        var page = RenderPage();

        Assert.Contains("attach images or recordings", Text(page, "no-walkthrough"));
        Assert.Empty(page.FindAll("[data-testid=no-walkthrough] button"));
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
    public async Task DraftingAgain_SavesTheFormOnThePageFirst_OnceConfirmed()
    {
        _api.Answer($"POST {Round}/draft", DraftOf(Draft.Replace("Who uses it?", "Who exports?")));
        var page = RenderPage();
        page.Find("#form-title").Change("Edited");

        await ConfirmAsync(page, "Draft again with AI", "Cancel");
        Assert.DoesNotContain(_api.Requests, request => request.StartsWith("PUT") || request.StartsWith("POST"));

        await ConfirmAsync(page, "Draft again with AI", "Draft again");
        AssertSaved(Changed(form => form["formTitle"] = "Edited"));
        Assert.Equal($"POST {Round}/draft", _api.Requests[^1]);
        Assert.Equal("Who exports?", page.Find("#question-1-label").TextContent);
        Assert.Empty(page.FindAll("[data-testid=saved]"));
    }

    [Fact]
    public async Task DraftingAgain_DoesNotReplaceAFormThatCannotBeSaved()
    {
        _api.Refuse($"PUT {Round}/draft", HttpStatusCode.BadRequest, new { detail = "A step needs a title." });
        var page = RenderPage();

        await ConfirmAsync(page, "Draft again with AI", "Draft again");

        Assert.Equal("A step needs a title.", Text(page, "error"));
        Assert.DoesNotContain(_api.Requests, request => request.StartsWith("POST"));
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
        var question = await ConfirmAsync(page, "Send", answer);
        Assert.Contains("Bob, Cid", question);
    }

    /// <summary>Chooses the button and answers the question it asks, which is returned.</summary>
    private async Task<string> ConfirmAsync(IRenderedComponent<ReviewDraftPage> page, string button, string answer)
    {
        var dialogs = Render<MudDialogProvider>();
        var acting = Button(page, button).ClickAsync(new());
        dialogs.WaitForElement(".mud-dialog");
        var question = dialogs.Find(".mud-dialog").TextContent;
        await Button(dialogs, answer).ClickAsync(new());
        await acting;
        return question;
    }

    private static AttachmentDto FileOf(int id, string name, string contentType) => new(id, name, contentType, 9, "");

    private static JsonArray FieldsOf(JsonNode form) => form["sections"]![0]!["fields"]!.AsArray();

    private static List<string> StepFiles(IRenderedComponent<ReviewDraftPage> page) =>
        page.FindAll("[data-testid=file]").Select(file => file.TextContent).ToList();

    private const string AboutStep = "Step of the walkthrough it is about";

    /// <summary>The steps that the first question can be about.</summary>
    private static List<string> StepsOf(IRenderedComponent<ReviewDraftPage> page) =>
        page.FindComponents<QuestionEditor>().First(q => q.Instance.Number == 1).Instance.Steps
            .Select(step => step.Label).ToList();

    /// <summary>The step that each question is about, in the form as it is now.</summary>
    private static List<string?> StepsAskedAbout(IRenderedComponent<ReviewDraftPage> page) =>
        page.FindComponents<QuestionEditor>().Where(q => q.Instance.Number is not null)
            .Select(q => WalkthroughStep.NameIn(q.Instance.Field)).ToList();

    private static async Task AddStepAsync(IRenderedComponent<ReviewDraftPage> page, string fileName)
    {
        var file = page.FindComponent<WalkthroughEditor>().Instance.Files.Single(f => f.FileName == fileName);
        var select = page.FindComponent<MudSelect<AttachmentDto>>();
        await page.InvokeAsync(() => select.Instance.ValueChanged.InvokeAsync(file));
        await Button(page, "Add a step").ClickAsync(new());
    }

    /// <summary>Chooses a value in the select with this label.</summary>
    private static async Task ChooseAsync(IRenderedComponent<ReviewDraftPage> page, string label, string value, int index = 0)
    {
        var select = page.FindComponents<MudSelect<string>>().Where(s => s.Instance.Label == label).ElementAt(index);
        await page.InvokeAsync(() => select.Instance.ValueChanged.InvokeAsync(value));
    }

    /// <summary>Chooses how the question at this place is answered.</summary>
    private static Task SelectAsync(IRenderedComponent<ReviewDraftPage> page, int question, string type) =>
        ChooseAsync(page, "How it is answered", type, question);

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
