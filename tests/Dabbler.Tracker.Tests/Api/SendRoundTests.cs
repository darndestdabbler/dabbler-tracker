using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using DomainOutcome = Dabbler.Tracker.Domain.WorkItems.RefinementOutcome;
using FormPurpose = Dabbler.Tracker.Domain.Forms.FormPurpose;
using ProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;
using RefinementRound = Dabbler.Tracker.Domain.WorkItems.RefinementRound;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>
/// Project A has REQ-1, which is in Clarify with one round that asks its
/// developer and its PM, and has a draft form.
/// </summary>
public sealed class SendRoundTests : IAsyncLifetime
{
    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;

    public SendRoundTests()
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
        await TransitionAsync(WorkItemStage.Clarify);
        await OpenRoundAsync();
        await SaveDraftAsync(1);
    }

    public Task DisposeAsync()
    {
        _pm.Dispose();
        _developer.Dispose();
        _api.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Send_PublishesTheReviewedForm_AndAsksEachRecipientAboutTheBaseRevision()
    {
        // The item moves on, but the questions are about the revision before.
        var item = (await _pm.GetFromJsonAsync<WorkItemDto>(Item))!;
        (await _pm.PutAsJsonAsync(Item, new EditWorkItemRequest(item.RowVersion, "Export", "", "Edited later", [])))
            .EnsureSuccessStatusCode();

        var sent = await SentAsync(await SendAsync(_pm, 1, Form("Reviewed")));

        var form = _api.Business(db => db.FormDefinitions.IgnoreQueryFilters().Single());
        Assert.Equal(
            (_api.ProjectA.Id, TrackerApiFactory.OrganizationA, "Reviewed"),
            (form.ProjectId, form.OrganizationId, form.Name));
        var version = _api.Business(db => db.FormVersions.IgnoreQueryFilters().Single());
        Assert.Equal(
            (form.Id, 1, FormPurpose.Clarify, TrackerApiFactory.Pm),
            (version.FormDefinitionId, version.VersionNumber, version.Purpose, version.PublishedByUserId));
        Assert.Equal(Form("Reviewed").GetRawText(), version.DefinitionJson);

        var round = Round();
        var baseRevision = _api.Business(db => db.WorkItemRevisions.IgnoreQueryFilters().Single(r => r.RevisionNumber == 1));
        Assert.Equal([TrackerApiFactory.Developer, TrackerApiFactory.Pm], round.Assignments.Select(a => a.UserId));
        Assert.All(round.Assignments, assignment => Assert.Equal(
            (version.Id, baseRevision.WorkItemId, baseRevision.Id, TrackerApiFactory.Pm),
            (assignment.FormVersionId, assignment.WorkItemId, assignment.BaseRevisionId, assignment.AssignedByUserId)));
        Assert.Null(round.DraftDefinitionJson);

        Assert.Equal(
            round.Assignments.Select(a => new SentFormDto(
                a.UserId == TrackerApiFactory.Pm ? "pm" : "developer",
                new FormAssignmentDto(a.Id, form.Id, 1, a.UserId),
                IsMailed: true)),
            sent);
        var rounds = (await _developer.GetFromJsonAsync<RefinementRoundsDto>(Item + "/rounds"))!;
        Assert.All(Assert.Single(rounds.Rounds).Recipients, recipient => Assert.NotNull(recipient.SentAtUtc));
    }

    [Fact]
    public async Task ALongTitle_IsCutShortInTheFormsName_ButNotInTheForm()
    {
        var title = new string('x', 201);

        await SentAsync(await SendAsync(_pm, 1, Form(title)));

        Assert.Equal(title[..200], _api.Business(db => db.FormDefinitions.IgnoreQueryFilters().Single()).Name);
        Assert.Contains(title, _api.Business(db => db.FormVersions.IgnoreQueryFilters().Single()).DefinitionJson);
    }

    [Fact]
    public async Task Send_MailsEachRecipientALink_ThatOpensTheirOwnAssignment()
    {
        var sent = await SentAsync(await SendAsync(_pm, 1, Form("Reviewed")));

        Assert.Equal(["developer@example.test", "pm@example.test"], _api.Mailer.Sent.Select(mail => mail.Email));
        foreach (var (mail, form) in _api.Mailer.Sent.Zip(sent))
        {
            var token = new Uri(mail.Url).Fragment[1..];
            var redeemed = await (await _pm.PostAsJsonAsync("api/form-links/redeem", new RedeemFormLinkRequest(token)))
                .Content.ReadFromJsonAsync<RedeemedFormLinkDto>();
            Assert.Equal((form.Assignment.Id, mail.Email), (redeemed!.AssignmentId, redeemed.Email));
        }

        var assigned = await _developer.GetFromJsonAsync<AssignedFormDto>(
            $"api/form-assignments/{sent[0].Assignment.Id}");
        Assert.Contains("\"formTitle\":\"Reviewed\"", assigned!.DefinitionJson);
    }

    [Fact]
    public async Task AMailThatFails_IsReported_AndCanBeMailedAgain()
    {
        _api.Mailer.Failing.Add("developer@example.test");

        var sent = await SentAsync(await SendAsync(_pm, 1, Form("Reviewed")));

        Assert.Equal([("developer", false), ("pm", true)], sent.Select(form => (form.RecipientName, form.IsMailed)));
        Assert.Equal(2, Round().Assignments.Count);

        _api.Mailer.Failing.Clear();
        var failed = sent[0].Assignment;
        AssertStatus(HttpStatusCode.NoContent, await _pm.PostAsync(
            $"api/projects/{_api.ProjectA.Id}/forms/{failed.FormId}/versions/{failed.VersionNumber}"
                + $"/assignments/{failed.Id}/links",
            null));
        Assert.Equal("developer@example.test", _api.Mailer.Sent[^1].Email);
    }

    [Fact]
    public async Task ARecipientWhoLeftTheProject_IsReportedAsNotMailed()
    {
        _api.Business(db => db.ProjectMembers.IgnoreQueryFilters()
            .Where(m => m.UserId == TrackerApiFactory.Developer).ExecuteDelete());

        var sent = await SentAsync(await SendAsync(_pm, 1, Form("Reviewed")));

        Assert.Equal([("developer", false), ("pm", true)], sent.Select(form => (form.RecipientName, form.IsMailed)));
    }

    [Fact]
    public async Task ASecondSending_Is409_AndMailsNobody()
    {
        await SentAsync(await SendAsync(_pm, 1, Form("Reviewed")));

        await AssertRefusedAsync("The form of this round was already sent.", 1);

        Assert.Equal(2, _api.Mailer.Sent.Count);
        Assert.Equal(2, Round().Assignments.Count);
    }

    [Fact]
    public async Task ARoundWithoutADraft_IsNotSent()
    {
        await OpenRoundAsync();

        await AssertRefusedAsync("This round has no draft form yet.", 2);

        AssertNothingSent();
    }

    [Fact]
    public async Task ADecidedRound_IsNotSent()
    {
        _api.Business(db =>
        {
            db.RefinementRounds.IgnoreQueryFilters().Single()
                .Decide(DomainOutcome.Abandoned, TrackerApiFactory.Pm, DateTime.UtcNow);
            return db.SaveChanges();
        });

        await AssertRefusedAsync("This round was already decided.", 1);

        AssertNothingSent();
    }

    [Fact]
    public async Task ARoundOfAnItemThatLeftClarify_IsNotSent()
    {
        await TransitionAsync(WorkItemStage.Closed, WorkItemResolution.WontDo);

        await AssertRefusedAsync("The form is sent only while the item is in Clarify.", 1);

        AssertNothingSent();
    }

    [Fact]
    public async Task AFormThatBreaksTheRules_Is400WithEachReason()
    {
        var response = await SendAsync(_pm, 1, Form("Short", questions: 2));

        AssertStatus(HttpStatusCode.BadRequest, response);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(["The form must have 3 to 7 questions, and has 2."], problem!.Errors["Definition"]);
        AssertStatus(HttpStatusCode.BadRequest, await _pm.PostAsJsonAsync(Item + "/rounds/1/send", new { }));
        AssertNothingSent();
    }

    [Fact]
    public async Task Send_IsForAPmOrBa()
    {
        AssertStatus(HttpStatusCode.Forbidden, await SendAsync(_developer, 1, Form("Reviewed")));
        AssertNothingSent();

        _api.Business(db =>
        {
            db.ProjectMembers.IgnoreQueryFilters().Single(m => m.UserId == TrackerApiFactory.Developer).Roles =
                [ProjectRole.BA];
            return db.SaveChanges();
        });
        AssertStatus(HttpStatusCode.OK, await SendAsync(_developer, 1, Form("Reviewed")));
    }

    [Theory]
    [InlineData(TrackerApiFactory.PmInB)]
    [InlineData(TrackerApiFactory.NotOnTheProject)]
    public async Task ARound_IsHiddenFromOtherOrganizations_AndFromSomeoneNotOnTheProject(int userId)
    {
        using var outsider = _api.CreateClientFor(userId);

        AssertStatus(HttpStatusCode.NotFound, await SendAsync(outsider, 1, Form("Reviewed")));

        AssertNothingSent();
    }

    [Fact]
    public async Task ARoundThatIsNotThere_Is404() =>
        AssertStatus(HttpStatusCode.NotFound, await SendAsync(_pm, 9, Form("Reviewed")));

    private string Item => $"api/projects/{_api.ProjectA.Id}/items/1";

    private Task<HttpResponseMessage> SendAsync(HttpClient client, int roundNumber, JsonElement definition) =>
        client.PostAsJsonAsync($"{Item}/rounds/{roundNumber}/send", new SendRoundRequest(definition));

    private static async Task<List<SentFormDto>> SentAsync(HttpResponseMessage response)
    {
        AssertStatus(HttpStatusCode.OK, response);
        return (await response.Content.ReadFromJsonAsync<List<SentFormDto>>())!;
    }

    private async Task AssertRefusedAsync(string expected, int roundNumber)
    {
        var response = await SendAsync(_pm, roundNumber, Form("Reviewed"));
        AssertStatus(HttpStatusCode.Conflict, response);
        Assert.Equal(expected, (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
    }

    private void AssertNothingSent()
    {
        Assert.Empty(_api.Mailer.Sent);
        Assert.Equal(0, _api.Business(db => db.FormDefinitions.IgnoreQueryFilters().Count()));
        Assert.Equal(0, _api.Business(db => db.FormAssignments.IgnoreQueryFilters().Count()));
    }

    private async Task TransitionAsync(WorkItemStage to, WorkItemResolution? resolution = null)
    {
        var item = (await _pm.GetFromJsonAsync<WorkItemDto>(Item))!;
        (await _pm.PostAsJsonAsync(
            Item + "/transition", new TransitionWorkItemRequest(item.RowVersion, to, resolution, "Decided")))
            .EnsureSuccessStatusCode();
    }

    private async Task OpenRoundAsync() =>
        (await _pm.PostAsJsonAsync(
            Item + "/rounds", new RequestClarificationRequest([TrackerApiFactory.Developer, TrackerApiFactory.Pm])))
            .EnsureSuccessStatusCode();

    private async Task SaveDraftAsync(int roundNumber) =>
        (await _pm.PutAsJsonAsync($"{Item}/rounds/{roundNumber}/draft", new SubmitFormDraftRequest(Form("Draft"))))
            .EnsureSuccessStatusCode();

    private RefinementRound Round() => _api.Business(db =>
        db.RefinementRounds.IgnoreQueryFilters().Include(r => r.Assignments).Single(r => r.RoundNumber == 1));

    private static JsonElement Form(string title, int questions = 3) => JsonSerializer.SerializeToElement(new
    {
        formTitle = title,
        sections = new[]
        {
            new
            {
                sectionId = "questions",
                sectionType = "standard",
                fields = Enumerable.Range(1, questions).Select(
                    n => new { fieldId = $"q{n}", fieldLabel = $"Question {n}", fieldType = "text" })
            }
        }
    });

    private static void AssertStatus(HttpStatusCode expected, HttpResponseMessage response) =>
        Assert.Equal(expected, response.StatusCode);
}
