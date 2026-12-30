using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Signing;
using Dabbler.Tracker.Drafting;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using DomainOutcome = Dabbler.Tracker.Domain.WorkItems.RefinementOutcome;
using ProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>Project A has REQ-1, which is in Clarify with one round that asks its developer.</summary>
public sealed class DraftingControllerTests : IAsyncLifetime
{
    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;

    public DraftingControllerTests()
    {
        _pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        _developer = _api.CreateClientFor(TrackerApiFactory.Developer);
    }

    public async Task InitializeAsync()
    {
        (await _pm.PostAsJsonAsync(
            $"api/projects/{_api.ProjectA.Id}/items",
            new CreateWorkItemRequest(WorkItemType.Requirement, null, "Export", "", "As a file", [])))
            .EnsureSuccessStatusCode();
        (await _pm.PostAsJsonAsync(
            Item + "/transition", new TransitionWorkItemRequest(1, WorkItemStage.Clarify, null, null)))
            .EnsureSuccessStatusCode();
        await OpenRoundAsync();
    }

    public Task DisposeAsync()
    {
        _pm.Dispose();
        _developer.Dispose();
        _api.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Draft_SavesWhatTheDrafterMade_AndSendsNothing()
    {
        _api.Drafter.Draft = new FormDraft(Form("By AI"), null);

        var response = await _pm.PostAsync(DraftOf(1), null);

        AssertStatus(HttpStatusCode.OK, response);
        Assert.Equal(
            Form("By AI").GetRawText(),
            (await response.Content.ReadFromJsonAsync<FormDraftDto>())!.Definition!.Value.GetRawText());
        Assert.Equal(Form("By AI").GetRawText(), SavedDraft());
        Assert.Empty(_api.Mailer.Sent);
        Assert.Equal(0, _api.Business(db => db.FormAssignments.IgnoreQueryFilters().Count()));
    }

    [Fact]
    public async Task Draft_GivesTheDrafterTheRoundsRevision_AndTheEarlierRounds()
    {
        _api.Drafter.Draft = new FormDraft(Form("By AI"), null);
        await AttachAsync("item.png");
        await AttachAsync("recording.webm", [0x1A, 0x45, 0xDF, 0xA3, 0x42, 0x82, 0x84, .. "webm"u8]);
        AnswerFirstRound(submitted: true);
        AnswerFirstRound(submitted: false);
        await OpenRoundAsync("The scope changed");
        var item = (await _pm.GetFromJsonAsync<WorkItemDto>(Item))!;
        (await _pm.PutAsJsonAsync(Item, new EditWorkItemRequest(item.RowVersion, "Export", "", "Edited later", [])))
            .EnsureSuccessStatusCode();

        AssertStatus(HttpStatusCode.OK, await _pm.PostAsync(DraftOf(2), null));

        var request = Assert.Single(_api.Drafter.Requests);
        Assert.Equal("As a file", request.BaseRevision.SpecificationMarkdown);
        Assert.Equal("The scope changed", request.Reason);
        Assert.Equal([ProjectRole.Developer], Assert.Single(request.RecipientRoles));
        var earlier = Assert.Single(request.EarlierRounds);
        Assert.Equal((1, DomainOutcome.NoChangeNeeded), (earlier.RoundNumber, earlier.Outcome!.Value));
        // Only what was submitted, without the block that names the person.
        Assert.Equal("""[{"sectionId":"s"}]""", Assert.Single(earlier.Answers).GetRawText());
        var file = Assert.Single(request.Files);
        Assert.Equal(("item.png", "image/png"), (file.FileName, file.ContentType));
        Assert.Equal(Png, file.Content);
        Assert.Empty(request.Walkthroughs);
    }

    [Fact]
    public async Task Draft_GivesTheDrafterAnEarlierAnswer_AsItWasCorrected()
    {
        _api.Drafter.Draft = new FormDraft(Form("By AI"), null);
        AnswerFirstRound(submitted: true, decide: false);
        _api.Business(db =>
        {
            var response = db.FormResponses.IgnoreQueryFilters().Include(r => r.Corrections).Single();
            Assert.Null(response.Correct(
                JsonElement.Parse("""{"sections":[{"sectionId":"corrected"}]}"""), "They called", TrackerApiFactory.Pm,
                "pm@example.test", DateTime.UtcNow, _api.Services.GetRequiredService<ISignatureService>()));
            return db.SaveChanges();
        });
        await OpenRoundAsync("The scope changed");

        AssertStatus(HttpStatusCode.OK, await _pm.PostAsync(DraftOf(2), null));

        var earlier = Assert.Single(Assert.Single(_api.Drafter.Requests).EarlierRounds);
        Assert.Equal("""[{"sectionId":"corrected"}]""", Assert.Single(earlier.Answers).GetRawText());
    }

    [Fact]
    public async Task Draft_GivesTheDrafterTheWalkthroughOfTheDraft_OrElseOfTheLatestEarlierForm()
    {
        _api.Drafter.Draft = new FormDraft(Form("By AI"), null);
        AnswerFirstRound(submitted: true);
        _api.Business(db =>
        {
            var version = db.FormVersions.IgnoreQueryFilters().Single();
            db.Entry(version).Property(v => v.DefinitionJson).CurrentValue = FormWithWalkthrough("Earlier").GetRawText();
            return db.SaveChanges();
        });
        await OpenRoundAsync();

        AssertStatus(HttpStatusCode.OK, await _pm.PostAsync(DraftOf(2), null));
        AssertStatus(HttpStatusCode.OK, await SubmitAsync(_pm, 2, FormWithWalkthrough("Newer")));
        AssertStatus(HttpStatusCode.OK, await _pm.PostAsync(DraftOf(2), null));

        Assert.Equal(
            ["Earlier", "Newer"],
            _api.Drafter.Requests.Select(r => Assert.Single(r.Walkthroughs).GetProperty("fieldLabel").GetString()));
    }

    [Fact]
    public async Task Draft_ThatFails_Is502WithTheReason_AndKeepsTheDraftBefore()
    {
        await SubmitAsync(_pm, 1, Form("Before"));
        _api.Drafter.Draft = new FormDraft(null, "Claude cannot be reached. Try again.");

        var response = await _pm.PostAsync(DraftOf(1), null);

        AssertStatus(HttpStatusCode.BadGateway, response);
        Assert.Equal("Claude cannot be reached. Try again.", await DetailAsync(response));
        Assert.Equal(Form("Before").GetRawText(), SavedDraft());
    }

    [Fact]
    public async Task Draft_DoesNotOverwriteOneThatWasSubmittedMeanwhile()
    {
        _api.Drafter.Draft = new FormDraft(Form("By AI"), null);
        _api.Drafter.Meanwhile = () => _api.Business(db =>
        {
            Assert.Empty(db.RefinementRounds.IgnoreQueryFilters().Single().SaveDraft(Form("By an agent")));
            return db.SaveChanges();
        });

        var response = await _pm.PostAsync(DraftOf(1), null);

        AssertStatus(HttpStatusCode.Conflict, response);
        Assert.Contains("changed while the form was drafted", await DetailAsync(response));
        Assert.Equal(Form("By an agent").GetRawText(), SavedDraft());
    }

    [Fact]
    public async Task Get_GivesTheSavedDraft_AndNoDefinitionBeforeThereIsOne()
    {
        Assert.Null((await _pm.GetFromJsonAsync<FormDraftDto>(DraftOf(1)))!.Definition);
        await SubmitAsync(_pm, 1, Form("By an agent"));

        var draft = (await _pm.GetFromJsonAsync<FormDraftDto>(DraftOf(1)))!;

        Assert.Equal(Form("By an agent").GetRawText(), draft.Definition!.Value.GetRawText());
    }

    [Fact]
    public async Task Submit_SavesTheDraft_WithoutTheAppsDrafter()
    {
        var response = await SubmitAsync(_pm, 1, Form("By an agent"));

        AssertStatus(HttpStatusCode.OK, response);
        Assert.Equal(Form("By an agent").GetRawText(), SavedDraft());
        Assert.Empty(_api.Drafter.Requests);
    }

    [Fact]
    public async Task Submit_OfADraftThatBreaksTheRules_Is400WithEachReason()
    {
        var unflagged = JsonSerializer.SerializeToElement(new
        {
            formTitle = "Export",
            sections = new[]
            {
                new
                {
                    sectionType = "standard",
                    fields = new[] { new { fieldId = "q1", fieldLabel = "Which?", fieldType = "text", value = "CSV" } }
                }
            }
        });

        var response = await SubmitAsync(_pm, 1, unflagged);

        AssertStatus(HttpStatusCode.BadRequest, response);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(
            [
                "The answer pre-filled in q1 must be flagged requiresHumanReview.",
                "The form must have 3 to 7 questions, and has 1."
            ],
            problem!.Errors["Definition"]);
        Assert.Null(SavedDraft());
    }

    [Fact]
    public async Task Submit_WithoutADefinition_Is400()
    {
        AssertStatus(HttpStatusCode.BadRequest, await _pm.PutAsJsonAsync(DraftOf(1), new { }));
        Assert.Null(SavedDraft());
    }

    [Fact]
    public async Task ADecidedRound_TakesNoDraft()
    {
        _api.Business(db =>
        {
            db.RefinementRounds.IgnoreQueryFilters().Single()
                .Decide(DomainOutcome.Abandoned, TrackerApiFactory.Pm, DateTime.UtcNow);
            return db.SaveChanges();
        });

        await AssertAllAsync(HttpStatusCode.Conflict, _pm, 1);

        Assert.Empty(_api.Drafter.Requests);
    }

    [Fact]
    public async Task ARoundWhoseFormWasSent_TakesNoDraft()
    {
        AnswerFirstRound(submitted: false, decide: false);

        await AssertAllAsync(HttpStatusCode.Conflict, _pm, 1);

        Assert.Empty(_api.Drafter.Requests);
    }

    [Fact]
    public async Task Drafting_IsForAPmOrBa()
    {
        await AssertAllAsync(HttpStatusCode.Forbidden, _developer, 1);
        Assert.Empty(_api.Drafter.Requests);

        _api.Business(db =>
        {
            db.ProjectMembers.IgnoreQueryFilters().Single(m => m.UserId == TrackerApiFactory.Developer).Roles =
                [ProjectRole.BA];
            return db.SaveChanges();
        });
        _api.Drafter.Draft = new FormDraft(Form("By AI"), null);
        await AssertAllAsync(HttpStatusCode.OK, _developer, 1);
    }

    [Theory]
    [InlineData(TrackerApiFactory.PmInB)]
    [InlineData(TrackerApiFactory.NotOnTheProject)]
    public async Task ARound_IsHiddenFromOtherOrganizations_AndFromSomeoneNotOnTheProject(int userId)
    {
        using var outsider = _api.CreateClientFor(userId);

        await AssertAllAsync(HttpStatusCode.NotFound, outsider, 1);

        Assert.Empty(_api.Drafter.Requests);
        Assert.Null(SavedDraft());
    }

    [Fact]
    public async Task ARoundThatIsNotThere_Is404() => await AssertAllAsync(HttpStatusCode.NotFound, _pm, 9);

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1];

    private string Item => $"api/projects/{_api.ProjectA.Id}/items/1";

    private string DraftOf(int roundNumber) => $"{Item}/rounds/{roundNumber}/draft";

    private Task<HttpResponseMessage> SubmitAsync(HttpClient client, int roundNumber, JsonElement definition) =>
        client.PutAsJsonAsync(DraftOf(roundNumber), new SubmitFormDraftRequest(definition));

    private async Task AssertAllAsync(HttpStatusCode expected, HttpClient client, int roundNumber)
    {
        AssertStatus(expected, await client.GetAsync(DraftOf(roundNumber)));
        AssertStatus(expected, await client.PostAsync(DraftOf(roundNumber), null));
        AssertStatus(expected, await SubmitAsync(client, roundNumber, Form("By an agent")));
    }

    private async Task OpenRoundAsync(string? reason = null) =>
        (await _pm.PostAsJsonAsync(
            Item + "/rounds", new RequestClarificationRequest([TrackerApiFactory.Developer], reason)))
            .EnsureSuccessStatusCode();

    private async Task AttachAsync(string fileName, byte[]? content = null)
    {
        var file = new ByteArrayContent(content ?? Png);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        using var form = new MultipartFormDataContent { { file, "file", fileName } };
        (await _pm.PostAsync(Item + "/attachments", form)).EnsureSuccessStatusCode();
    }

    /// <summary>Sends the first round's form to one more person, who saves or submits an answer.</summary>
    private void AnswerFirstRound(bool submitted, bool decide = true)
    {
        var sent = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        _api.Business(db =>
        {
            var round = db.RefinementRounds.IgnoreQueryFilters().Single(r => r.RoundNumber == 1);
            var assignment = db.FormAssignments.IgnoreQueryFilters().Single(a => a.Id == sent.Id);
            assignment.RefinementRoundId = round.Id;
            var version = db.FormVersions.IgnoreQueryFilters().Single(v => v.Id == assignment.FormVersionId);
            var form = db.FormDefinitions.IgnoreQueryFilters().Single(f => f.Id == version.FormDefinitionId);
            var response = FormResponse.Start(assignment, version, form, "someone@example.test");
            using var answers = JsonDocument.Parse(
                """{"assignment":{"issuedTo":"someone@example.test"},"sections":[{"sectionId":"s"}]}""");
            Assert.Null(submitted
                ? response.Submit(
                    answers.RootElement, DateTime.UtcNow, _api.Services.GetRequiredService<ISignatureService>())
                : response.SaveDraft(answers.RootElement, DateTime.UtcNow));
            db.Add(response);
            if (decide)
            {
                round.Decide(DomainOutcome.NoChangeNeeded, TrackerApiFactory.Pm, DateTime.UtcNow);
            }

            return db.SaveChanges();
        });
    }

    private string? SavedDraft() => _api.Business(
        db => db.RefinementRounds.IgnoreQueryFilters().Single(r => r.RoundNumber == 1).DraftDefinitionJson);

    private static JsonElement Form(string title) => JsonSerializer.SerializeToElement(new
    {
        formTitle = title,
        sections = new[]
        {
            new
            {
                sectionId = "questions",
                sectionType = "standard",
                fields = Enumerable.Range(1, 3).Select(
                    n => new { fieldId = $"q{n}", fieldLabel = $"Question {n}", fieldType = "text" })
            }
        }
    });

    private static JsonElement FormWithWalkthrough(string label)
    {
        var form = JsonNode.Parse(Form("With a walkthrough").GetRawText())!;
        form["sections"]![0]!["fields"]!.AsArray().Add(JsonNode.Parse($$"""
            { "fieldId": "flow", "fieldLabel": "{{label}}", "fieldType": "walkthrough",
              "steps": [ { "stepId": "list", "title": "The list", "image": { "src": "attachment:1", "alt": "A list" } } ] }
            """));
        return JsonSerializer.SerializeToElement(form);
    }

    private static async Task<string?> DetailAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail;

    private static void AssertStatus(HttpStatusCode expected, HttpResponseMessage response) =>
        Assert.Equal(expected, response.StatusCode);
}
