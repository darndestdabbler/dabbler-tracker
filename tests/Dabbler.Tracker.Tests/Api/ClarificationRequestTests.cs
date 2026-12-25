using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Tracker.Drafting;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using ProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>Project A has REQ-1, which its developer reported, in Develop on the approved revision 1.</summary>
public sealed class ClarificationRequestTests : IAsyncLifetime
{
    private const string Question = "Does the export include archived rows?";

    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;
    private readonly HttpClient _dabbler;

    public ClarificationRequestTests()
    {
        _pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        _developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        _dabbler = _api.CreateClient();
        _api.Drafter.Draft = new FormDraft(Form, null);
    }

    private static JsonElement Form => JsonElement.Parse("""
        {
          "formTitle": "Export",
          "sections": [ { "sectionId": "questions", "sectionType": "standard", "fields": [
            { "fieldId": "q1", "fieldLabel": "Archived rows?", "fieldType": "text" },
            { "fieldId": "q2", "fieldLabel": "Deleted rows?", "fieldType": "text" },
            { "fieldId": "q3", "fieldLabel": "Which order?", "fieldType": "text" } ] } ]
        }
        """);

    private string Items => $"{ApiRoutes.Projects}/{_api.ProjectA.Id}/items";

    private string Item => Items + "/1";

    private RaiseClarificationRequest Request => new($"p{_api.ProjectA.Id}-REQ-1-r1", Question);

    public async Task InitializeAsync()
    {
        await SignInAsync(_dabbler, _pm, _api.ProjectA.Id);
        await OkAsync(_developer.PostAsJsonAsync(Items, new CreateWorkItemRequest(
            WorkItemType.Requirement, null, "Export", "", "As a file", [new(null, "Exports every row")])));
        _api.Business(db =>
        {
            db.WorkItems.IgnoreQueryFilters().Include(i => i.Revisions).Single()
                .ApproveCurrentRevision(TrackerApiFactory.Pm, DateTime.UtcNow);
            return db.SaveChanges();
        });
        await MoveAsync(WorkItemStage.Develop);
    }

    public Task DisposeAsync()
    {
        _pm.Dispose();
        _developer.Dispose();
        _dabbler.Dispose();
        _api.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task AQuestion_BlocksTheItem_AndDraftsAFormToReview_ThatIsSentToNobody()
    {
        var raised = await RaiseAsync();

        Assert.Equal(new RaisedClarificationDto(1, true), raised);
        var item = await ItemAsync();
        Assert.Equal((WorkItemStage.Develop, Question), (item.Stage, item.BlockedReason));
        var round = Assert.Single((await RoundsAsync()).Rounds);
        Assert.Equal((1, Question, "pm"), (round.BaseRevisionNumber, round.Reason, round.RequestedByName));
        Assert.Equal(new RoundRecipientDto("developer", null, null), Assert.Single(round.Recipients));
        var draft = await _pm.GetFromJsonAsync<FormDraftDto>(Item + "/rounds/1/draft");
        Assert.True(JsonElement.DeepEquals(Form, draft!.Definition!.Value));
        Assert.Equal(Question, Assert.Single(_api.Drafter.Requests).Reason);
        Assert.Empty(_api.Mailer.Sent);
    }

    [Fact]
    public async Task TheReviewedForm_IsSent_OnceTheItemIsMovedToClarify()
    {
        await RaiseAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync()).StatusCode);

        await MoveAsync(WorkItemStage.Clarify, "A scope gap");
        await OkAsync(SendAsync());

        Assert.Equal("developer@example.test", Assert.Single(_api.Mailer.Sent).Email);
    }

    [Fact]
    public async Task ADraftThatFails_LeavesTheRequest_ForAPmToHaveItDrafted()
    {
        _api.Drafter.Draft = new FormDraft(null, "Claude cannot be reached.");

        Assert.Equal(new RaisedClarificationDto(1, false), await RaiseAsync());

        Assert.Equal(Question, (await ItemAsync()).BlockedReason);
        _api.Drafter.Draft = new FormDraft(Form, null);
        await OkAsync(_pm.PostAsync(Item + "/rounds/1/draft", null));
    }

    [Fact]
    public async Task ADraftThatAPersonSavedMeanwhile_Stays()
    {
        var theirs = JsonElement.Parse(Form.GetRawText().Replace("Export", "By a person"));
        _api.Drafter.Meanwhile = () => _pm.PutAsJsonAsync(
            Item + "/rounds/1/draft", new SubmitFormDraftRequest(theirs)).GetAwaiter().GetResult()
            .EnsureSuccessStatusCode();

        Assert.True((await RaiseAsync()).IsDrafted);

        var draft = await _pm.GetFromJsonAsync<FormDraftDto>(Item + "/rounds/1/draft");
        Assert.Equal("By a person", draft!.Definition!.Value.GetProperty("formTitle").GetString());
    }

    [Fact]
    public async Task WhenTheReporterLeftTheProject_ItsPmsAndBasAreAsked()
    {
        _api.Business(db => db.ProjectMembers.IgnoreQueryFilters()
            .Where(m => m.UserId == TrackerApiFactory.Developer).ExecuteDelete());

        await RaiseAsync();

        Assert.Equal("pm", Assert.Single(Assert.Single((await RoundsAsync()).Rounds).Recipients).Name);
    }

    [Fact]
    public async Task WhenTheReporterLeftAProjectWithoutAPm_ItsBasAndDevelopersAreAsked()
    {
        _api.StaffProjectA(
            (TrackerApiFactory.Pm, ProjectRole.Developer), (TrackerApiFactory.NotOnTheProject, ProjectRole.BA));

        await RaiseAsync();

        Assert.Equal(["other", "pm"], Assert.Single((await RoundsAsync()).Rounds).Recipients.Select(r => r.Name).Order());
    }

    [Fact]
    public async Task ARequestSentTwice_IsRefused_AndOpensNoSecondRound()
    {
        await RaiseAsync();

        await AssertConflictAsync("The item is already blocked.", Request);

        Assert.Single((await RoundsAsync()).Rounds);
    }

    [Fact]
    public async Task AQuestionAboutAnOutdatedRevision_Is409_AndLeavesTheItemAsItIs()
    {
        await AssertConflictAsync(
            "The question is about an outdated revision. Revision 1 of REQ-1 is the one to develop: pull its spec pack.",
            Request with { CorrelationId = $"p{_api.ProjectA.Id}-REQ-1-r2" });

        Assert.Null((await ItemAsync()).BlockedReason);
        Assert.Empty((await RoundsAsync()).Rounds);
    }

    [Fact]
    public async Task OutsideDevelop_Is409_AndWithoutAQuestion_Is400()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(Request with { Question = " " })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest, (await PostAsync(Request with { Question = new('x', 1001) })).StatusCode);
        await MoveAsync(WorkItemStage.Clarify, "A scope gap");

        await AssertConflictAsync("A question is raised only about an item that is in Develop.", Request);
    }

    [Fact]
    public async Task OnlyATokenOfTheItemsProject_RaisesAQuestion()
    {
        using var pmInB = _api.CreateClientFor(TrackerApiFactory.PmInB);
        using var other = _api.CreateClient();
        await SignInAsync(other, pmInB, _api.ProjectB.Id);

        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(Request, other)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostAsync(Request, _pm)).StatusCode);
        Assert.Null((await ItemAsync()).BlockedReason);
    }

    private Task<HttpResponseMessage> PostAsync(RaiseClarificationRequest request, HttpClient? client = null) =>
        (client ?? _dabbler).PostAsJsonAsync(ApiRoutes.Dabbler + "/items/1/clarification-requests", request);

    private async Task<RaisedClarificationDto> RaiseAsync() =>
        (await (await OkAsync(PostAsync(Request))).Content.ReadFromJsonAsync<RaisedClarificationDto>())!;

    private async Task AssertConflictAsync(string reason, RaiseClarificationRequest request)
    {
        var response = await PostAsync(request);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(reason, (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
    }

    private Task<HttpResponseMessage> SendAsync() =>
        _pm.PostAsJsonAsync(Item + "/rounds/1/send", new SendRoundRequest(Form));

    private async Task<WorkItemDto> ItemAsync() => (await _pm.GetFromJsonAsync<WorkItemDto>(Item))!;

    private async Task<RefinementRoundsDto> RoundsAsync() =>
        (await _pm.GetFromJsonAsync<RefinementRoundsDto>(Item + "/rounds"))!;

    private async Task MoveAsync(WorkItemStage to, string? reason = "It is clear") =>
        await OkAsync(_pm.PostAsJsonAsync(
            Item + "/transition",
            new TransitionWorkItemRequest((await ItemAsync()).RowVersion, to, null, reason)));

    private static async Task SignInAsync(HttpClient client, HttpClient pm, int projectId)
    {
        var issued = await OkAsync(pm.PostAsJsonAsync(
            $"{ApiRoutes.Projects}/{projectId}/api-tokens", new IssueApiTokenRequest("dabbler")));
        client.DefaultRequestHeaders.Authorization =
            new("Bearer", (await issued.Content.ReadFromJsonAsync<IssuedApiTokenDto>())!.Token);
    }

    private static async Task<HttpResponseMessage> OkAsync(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return response;
    }
}
