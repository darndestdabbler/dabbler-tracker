using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Dabbler.Tracker.Drafting.TestingFormDrafter;
using ProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>
/// Project A has a PM, a developer and a BA, who is called "other", and REQ-1
/// with two criteria. It is in Verify: run-1 developed it, with a screenshot of
/// the second criterion, and build 1.0 is in the test environment.
/// </summary>
public sealed class AnalystCheckTests : IAsyncLifetime
{
    private const int Ba = TrackerApiFactory.NotOnTheProject;

    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _ba;
    private readonly HttpClient _developer;
    private readonly HttpClient _dabbler;

    public AnalystCheckTests()
    {
        _api.StaffProjectA(
            (TrackerApiFactory.Pm, ProjectRole.PM),
            (TrackerApiFactory.Developer, ProjectRole.Developer),
            (Ba, ProjectRole.BA));
        _pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        _ba = _api.CreateClientFor(Ba);
        _developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        _dabbler = _api.CreateClient();
    }

    private string Project => $"{ApiRoutes.Projects}/{_api.ProjectA.Id}";

    private string Item => Project + "/items/1";

    private string Checks => Item + "/analyst-checks";

    public async Task InitializeAsync()
    {
        var issued = await OkAsync(_pm.PostAsJsonAsync(Project + "/api-tokens", new IssueApiTokenRequest("dabbler")));
        _dabbler.DefaultRequestHeaders.Authorization =
            new("Bearer", (await issued.Content.ReadFromJsonAsync<IssuedApiTokenDto>())!.Token);
        await OkAsync(_pm.PostAsJsonAsync(Project + "/items", new CreateWorkItemRequest(
            WorkItemType.Requirement, null, "Export", "", "As a file",
            [new(null, "Exports every row"), new(null, "Keeps the filter")])));
        _api.Business(db =>
        {
            db.WorkItems.IgnoreQueryFilters().Include(i => i.Revisions).Single()
                .ApproveCurrentRevision(TrackerApiFactory.Pm, DateTime.UtcNow);
            return db.SaveChanges();
        });
        await OkAsync(MoveAsync(WorkItemStage.Develop));
        await DevelopAsync("run-1");
        await ShowAsync("run-1");
        await DeployAsync();
        await OkAsync(MoveAsync(WorkItemStage.Verify));
    }

    public Task DisposeAsync()
    {
        _pm.Dispose();
        _ba.Dispose();
        _developer.Dispose();
        _dabbler.Dispose();
        _api.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task ACheck_ShowsTheAnalystTheEvidence_WithAQuestionForEachCriterion()
    {
        var sent = await RequestAsync();

        Assert.Equal(("other", true), (sent.RecipientName, sent.IsMailed));
        Assert.Equal("other@example.test", Assert.Single(_api.Mailer.Sent).Email);
        var form = (await _ba.GetFromJsonAsync<AssignedFormDto>($"api/form-assignments/{sent.Assignment.Id}"))!;
        Assert.Equal("Check REQ-1: Export", form.FormName);
        var sections = JsonElement.Parse(form.DefinitionJson).GetProperty("sections");
        var step = Assert.Single(sections[0].GetProperty("fields")[1].GetProperty("steps").EnumerateArray());
        Assert.Equal("The filter", step.GetProperty("title").GetString());
        // What is signed says which file was shown, and the file opens from its link.
        var image = step.GetProperty("image");
        Assert.Equal(64, image.GetProperty("sha256").GetString()!.Length);
        Assert.Contains("signature=", image.GetProperty("src").GetString());
        Assert.Equal(
            "step-1",
            sections[2].GetProperty("fields")[0].GetProperty("aboutStep").GetProperty("stepId").GetString());

        var check = await CheckAsync();
        Assert.Equal((1, 1, "run-1", "pm"), (check.RoundNumber, check.RevisionNumber, check.RunId, check.RequestedByName));
        Assert.Equal(("other", null), (check.Analyst.Name, check.Analyst.AnsweredAtUtc));
        Assert.Empty(check.Findings);
        Assert.Null(check.Outcome);
    }

    [Fact]
    public async Task WhenAllLooksRight_TheItemStays_AndStillNeedsTesting_ToBeDeployed()
    {
        await AnswerAsync(await RequestAsync(), LooksRight, LooksRight);

        var closed = await CloseAsync();

        Assert.Equal((RefinementOutcome.Accepted, WorkItemStage.Verify, null),
            (closed.Outcome, closed.Stage, closed.ClarifyRoundNumber));
        var check = await CheckAsync();
        Assert.Equal((RefinementOutcome.Accepted, "other"), (check.Outcome, check.DecidedByName));
        Assert.NotNull(check.Analyst.AnsweredAtUtc);
        await AssertRefusedAsync("This round was already decided.", await TryCloseAsync(_ba));
        await AssertRefusedAsync(
            "Nobody was asked to test build 1.0, the latest test deployment.", await MoveAsync(WorkItemStage.Deploy));
        Assert.Empty((await _pm.GetFromJsonAsync<List<TestingRoundDto>>(Item + "/testing-rounds"))!);
    }

    [Fact]
    public async Task AWrong_LetsTheAnalystSendTheItemBackToDevelop_WithTheNotesAsTheReason()
    {
        await AnswerAsync(await RequestAsync(), Wrong, LooksRight);

        Assert.Equal(
            new CheckFindingDto("Exports every row", false, "Rows are missing"), Assert.Single((await CheckAsync()).Findings));
        // Nothing moves until someone decides it.
        Assert.Equal(WorkItemStage.Verify, (await ItemAsync()).Stage);

        var closed = await CloseAsync();

        Assert.Equal((RefinementOutcome.SentBack, WorkItemStage.Develop, null),
            (closed.Outcome, closed.Stage, closed.ClarifyRoundNumber));
        var moved = (await _pm.GetFromJsonAsync<List<TimelineEntryDto>>(Item + "/timeline"))![^1];
        Assert.Equal(
            ("Analyst's check of run run-1. Wrong: Exports every row (Rows are missing)",
                WorkItemStage.Verify, WorkItemStage.Develop),
            (moved.Reason, moved.FromStage, moved.ToStage));
        Assert.Equal(
            ["developer@example.test", "pm@example.test"], _api.Notifications.Sent.Select(mail => mail.Email).Order());
        Assert.All(
            _api.Notifications.Sent, mail => Assert.Equal("REQ-1 did not pass the analyst's check", mail.Subject));
    }

    [Fact]
    public async Task ACorrectedCheck_IsWhatIsClosed()
    {
        var sent = await RequestAsync();
        await AnswerAsync(sent, Wrong, LooksRight);

        await OkAsync(_pm.PostAsJsonAsync(
            $"{Project}/assignments/{sent.Assignment.Id}/corrections",
            new CorrectFormRequest(await FormAsync(LooksRight, LooksRight), "They called", null)));

        Assert.Empty((await CheckAsync()).Findings);
        Assert.Equal(RefinementOutcome.Accepted, (await CloseAsync()).Outcome);
    }

    [Fact]
    public async Task AChangeRequest_OpensAClarifyRound_ForTheAnalyst()
    {
        await AnswerAsync(await RequestAsync(), Wrong, ChangeRequest);

        var closed = await CloseAsync(_pm);

        Assert.Equal((RefinementOutcome.SentBack, WorkItemStage.Clarify, 1),
            (closed.Outcome, closed.Stage, closed.ClarifyRoundNumber));
        var clarify = Assert.Single((await _pm.GetFromJsonAsync<RefinementRoundsDto>(Item + "/rounds"))!.Rounds);
        Assert.Equal(
            "Analyst's check of run run-1. Wrong: Exports every row (Rows are missing) "
                + "Change request: Keeps the filter (Rows are missing)",
            clarify.Reason);
        Assert.Equal("other", Assert.Single(clarify.Recipients).Name);
    }

    [Fact]
    public async Task AfterAnotherRun_AnEarlierCheckDecidesNothing_AndTheNewRunNeedsItsOwnScreenshot()
    {
        await AnswerAsync(await RequestAsync(), Wrong, LooksRight);
        await OkAsync(MoveAsync(WorkItemStage.Develop));
        await AssertRefusedAsync("An analyst's check is made only of an item that is in Verify.", await TryRequestAsync());
        await DevelopAsync("run-2");
        await DeployAsync();
        await OkAsync(MoveAsync(WorkItemStage.Verify));

        await AssertRefusedAsync(
            "This check is about an earlier run. Have run run-2 checked instead.", await TryCloseAsync(_ba));
        await AssertRefusedAsync("Run run-2, the latest that passed, has no screenshot to check.", await TryRequestAsync());
        Assert.Null((await CheckAsync()).Outcome);
    }

    [Fact]
    public async Task ACheck_IsClosedOnlyOnceAnswered_AndNotFromAStaleCopyOfTheItem()
    {
        var sent = await RequestAsync();
        await AssertRefusedAsync("This check is not answered yet.", await TryCloseAsync(_ba));
        await AnswerAsync(sent, Wrong, LooksRight);

        await AssertRefusedAsync(
            "This item was changed since you opened it. Reload it to continue from there.",
            await _ba.PostAsJsonAsync(
                Checks + "/1/close", new CloseAnalystCheckRequest((await ItemAsync()).RowVersion - 1)));

        Assert.Null((await CheckAsync()).Outcome);
    }

    [Fact]
    public async Task OnlyAPmOrBa_IsAsked_AndRequestsAndCloses_AndOutsidersSeeNothing()
    {
        using var pmInB = _api.CreateClientFor(TrackerApiFactory.PmInB);

        foreach (var analyst in new int?[] { null, TrackerApiFactory.Developer, TrackerApiFactory.PmInB })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await TryRequestAsync(analyst: analyst)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await TryRequestAsync(_developer)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await TryRequestAsync(pmInB)).StatusCode);
        Assert.Empty(_api.Mailer.Sent);

        await RequestAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await TryCloseAsync(_developer)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await TryCloseAsync(pmInB)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await TryCloseAsync(_ba, round: 2)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await pmInB.GetAsync(Checks)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _developer.GetAsync(Checks)).StatusCode);
    }

    private Task<HttpResponseMessage> TryRequestAsync(HttpClient? client = null, int? analyst = Ba) =>
        (client ?? _pm).PostAsJsonAsync(Checks, new RequestAnalystCheckRequest(analyst));

    private async Task<SentFormDto> RequestAsync() =>
        (await (await OkAsync(TryRequestAsync())).Content.ReadFromJsonAsync<SentFormDto>())!;

    private async Task<HttpResponseMessage> TryCloseAsync(HttpClient client, int round = 1) =>
        await client.PostAsJsonAsync(
            $"{Checks}/{round}/close", new CloseAnalystCheckRequest((await ItemAsync()).RowVersion));

    private async Task<ClosedAnalystCheckDto> CloseAsync(HttpClient? client = null) =>
        (await (await OkAsync(TryCloseAsync(client ?? _ba))).Content.ReadFromJsonAsync<ClosedAnalystCheckDto>())!;

    private async Task<AnalystCheckDto> CheckAsync() =>
        Assert.Single((await _developer.GetFromJsonAsync<List<AnalystCheckDto>>(Checks))!);

    private async Task<WorkItemDto> ItemAsync() => (await _pm.GetFromJsonAsync<WorkItemDto>(Item))!;

    /// <summary>Submits the analyst's form, with a result for each criterion and notes where they are required.</summary>
    private async Task AnswerAsync(SentFormDto sent, params string[] results) =>
        await OkAsync(_ba.PostAsJsonAsync(
            $"api/form-assignments/{sent.Assignment.Id}/response/submit",
            new SaveFormResponseRequest(await FormAsync(results), null)));

    private async Task<JsonElement> FormAsync(params string[] results)
    {
        var criteria = (await ItemAsync()).CurrentRevision.AcceptanceCriteria;
        return JsonSerializer.SerializeToElement(new
        {
            sections = criteria.Zip(results).Select((answered, index) => new
            {
                sectionId = $"criterion-{index + 1}",
                fields = answered.Second == LooksRight
                    ? [Field(ResultFieldId(answered.First.Id), LooksRight)]
                    : new[]
                    {
                        Field(ResultFieldId(answered.First.Id), answered.Second),
                        Field(NotesFieldId(answered.First.Id), "Rows are missing")
                    }
            })
        });

        static object Field(string id, string value) => new { fieldId = id, value };
    }

    private async Task<HttpResponseMessage> MoveAsync(WorkItemStage to) => await _pm.PostAsJsonAsync(
        Item + "/transition", new TransitionWorkItemRequest((await ItemAsync()).RowVersion, to, null, "Clear"));

    private Task DevelopAsync(string runId) => OkAsync(_dabbler.PostAsJsonAsync(
        ApiRoutes.Dabbler + "/items/1/runs",
        new ImportDevelopmentRunRequest(
            $"p{_api.ProjectA.Id}-REQ-1-r1", runId, "acme/website", [45], DevelopmentRunOutcome.Passed, "Verified",
            "main", ["78dd8ee"], "Adds the export.")));

    private async Task ShowAsync(string runId)
    {
        var criterion = (await ItemAsync()).CurrentRevision.AcceptanceCriteria[1];
        using var form = new MultipartFormDataContent
        {
            { new StringContent(runId), "runId" },
            { new StringContent("filter"), "key" },
            { new StringContent("1"), "order" },
            { new StringContent("The filter"), "title" },
            { new StringContent("The filter is still set"), "caption" },
            { new StringContent(criterion.Id.ToString()), "criterionId" },
            { new ByteArrayContent(Encoding.ASCII.GetBytes("GIF89a")), "file", "filter.gif" }
        };
        await OkAsync(_dabbler.PostAsync(ApiRoutes.Dabbler + "/items/1/runs/evidence", form));
    }

    private Task DeployAsync() => OkAsync(_pm.PostAsJsonAsync(
        Project + "/deployments",
        new RecordDeploymentRequest(
            DeploymentEnvironment.Test, "https://test.example.com", "1.0", "78dd8ee", DateTimeOffset.UtcNow, [1])));

    private static async Task<HttpResponseMessage> OkAsync(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return response;
    }

    private static async Task AssertRefusedAsync(string expected, HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(expected, (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
    }
}
