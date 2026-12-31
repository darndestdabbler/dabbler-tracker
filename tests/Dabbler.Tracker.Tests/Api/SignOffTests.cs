using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Dabbler.Tracker.Drafting.TestingFormDrafter;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>
/// Project A has REQ-1 with two criteria, which is in Verify with build 1.0 in
/// the test environment. The developer and the PM are asked to test it.
/// </summary>
public sealed class SignOffTests : IAsyncLifetime
{
    private const string NotAccepted = "A testing round of build 1.0 is not signed off as accepted.";

    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;
    private List<SentFormDto> _sent = [];

    public SignOffTests()
    {
        _pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        _developer = _api.CreateClientFor(TrackerApiFactory.Developer);
    }

    private string Project => $"api/projects/{_api.ProjectA.Id}";

    private string Item => Project + "/items/1";

    public async Task InitializeAsync()
    {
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
        await OkAsync(_pm.PostAsJsonAsync(Item + "/development-runs", new ImportDevelopmentRunRequest(
            $"p{_api.ProjectA.Id}-REQ-1-r1", "run-1", "acme/website", [27], DevelopmentRunOutcome.Passed, "Verified",
            "main", ["78dd8ee"], "Adds the export.")));
        await DeployAsync("1.0");
        await OkAsync(MoveAsync(WorkItemStage.Verify));
        await RequestTestingAsync();
    }

    public Task DisposeAsync()
    {
        _pm.Dispose();
        _developer.Dispose();
        _api.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task WhenAllPassed_TheBuildIsAccepted_AndTheItemMayBeDeployed()
    {
        await AnswerAsync(_developer, Pass, Pass);
        await AnswerAsync(_pm, Pass, Pass);
        await AssertRefusedAsync(NotAccepted, await MoveAsync(WorkItemStage.Deploy));

        var signedOff = await SignOffAsync();

        Assert.Equal(
            (RefinementOutcome.Accepted, WorkItemStage.Verify, 0, null),
            (signedOff.Outcome, signedOff.Stage, signedOff.IssueNumbers.Count, signedOff.ClarifyRoundNumber));
        var round = await RoundAsync();
        Assert.Equal((RefinementOutcome.Accepted, "pm"), (round.Outcome, round.DecidedByName));
        Assert.NotNull(round.DecidedAtUtc);
        Assert.Empty(round.Findings);
        await AssertRefusedAsync("This round was already decided.", await TrySignOffAsync());
        await OkAsync(MoveAsync(WorkItemStage.Deploy));
    }

    [Fact]
    public async Task AFailure_SendsTheItemBackToDevelop_WithWhatWasFound()
    {
        await AnswerAsync(_developer, Fail, Pass);
        await AnswerAsync(_pm, Pass, Pass);

        var finding = Assert.Single((await RoundAsync()).Findings);
        Assert.Equal(
            ("Exports every row", false, "developer", "It stops"),
            (finding.Criterion, finding.IsChangeRequest, finding.TestedByName, finding.Notes));
        Assert.Contains("signature=", finding.ScreenshotUrl);

        var signedOff = await SignOffAsync(FailureDestination.Develop);

        Assert.Equal((RefinementOutcome.SentBack, WorkItemStage.Develop), (signedOff.Outcome, signedOff.Stage));
        Assert.Empty(signedOff.IssueNumbers);
        var moved = (await _pm.GetFromJsonAsync<List<TimelineEntryDto>>(Item + "/timeline"))![^1];
        Assert.Equal(
            ("Testing build 1.0. Failed: Exports every row (It stops)", WorkItemStage.Verify, WorkItemStage.Develop),
            (moved.Reason, moved.FromStage, moved.ToStage));
        Assert.Equal(RefinementOutcome.SentBack, (await RoundAsync()).Outcome);
    }

    [Fact]
    public async Task ACorrectedTest_IsWhatIsSignedOff()
    {
        await AnswerAsync(_developer, Fail, Pass);
        await AnswerAsync(_pm, Pass, Pass);

        await OkAsync(CorrectAsync(null, Pass, Pass));

        Assert.Empty((await RoundAsync()).Findings);
        Assert.Equal(RefinementOutcome.Accepted, (await SignOffAsync()).Outcome);
        await AssertRefusedAsync("This round was already decided.", await CorrectAsync(1, Fail, Pass));
    }

    [Fact]
    public async Task ATestCorrectedToAFailure_NeedsAScreenshotThatIsAttached_AndSendsTheItemBack()
    {
        await AnswerAsync(_developer, Pass, Pass);
        await AnswerAsync(_pm, Pass, Pass);

        Assert.Equal(HttpStatusCode.BadRequest, (await CorrectAsync(null, "other.gif", [Fail, Pass])).StatusCode);
        await OkAsync(CorrectAsync(null, Fail, Pass));

        Assert.Equal("developer", Assert.Single((await RoundAsync()).Findings).TestedByName);
        Assert.Equal(RefinementOutcome.SentBack, (await SignOffAsync(FailureDestination.Develop)).Outcome);
    }

    [Fact]
    public async Task EachFailedCriterion_BecomesALinkedIssue_AndTheBuildIsAccepted()
    {
        await AnswerAsync(_developer, Fail, Fail);
        await AnswerAsync(_pm, Fail, Pass);

        var signedOff = await SignOffAsync(FailureDestination.LinkedIssues);

        Assert.Equal((RefinementOutcome.Accepted, WorkItemStage.Verify), (signedOff.Outcome, signedOff.Stage));
        Assert.Equal([2, 3], signedOff.IssueNumbers);
        var issue = (await _pm.GetFromJsonAsync<WorkItemDto>(Project + "/items/2"))!;
        Assert.Equal(
            (WorkItemType.Issue, WorkItemStage.Backlog, "REQ-1 fails: Exports every row", 1),
            (issue.Type, issue.Stage, issue.Title, issue.PriorityRank));
        Assert.Equal("Exports every row", Assert.Single(issue.CurrentRevision.AcceptanceCriteria).Text);
        Assert.Equal(
            "developer, with the screenshot screen.gif:\n\n> It stops\n\npm, with the screenshot screen.gif:\n\n> It stops",
            issue.CurrentRevision.SpecificationMarkdown);
        var links = (await _pm.GetFromJsonAsync<List<ItemLinkDto>>(Item + "/links"))!;
        Assert.Equal(
            [(2, ItemLinkType.RelatesTo), (3, ItemLinkType.RelatesTo)],
            links.Select(l => (l.Number, l.Type)).Order());
        await OkAsync(MoveAsync(WorkItemStage.Deploy));
    }

    [Fact]
    public async Task AChangeRequest_OpensAClarifyRound_ForWhoeverMadeIt()
    {
        await AnswerAsync(_developer, Pass, ChangeRequest);
        await AnswerAsync(_pm, Pass, Pass);

        var signedOff = await SignOffAsync();

        Assert.Equal(
            (RefinementOutcome.SentBack, WorkItemStage.Clarify, 1),
            (signedOff.Outcome, signedOff.Stage, signedOff.ClarifyRoundNumber));
        var clarify = Assert.Single((await _pm.GetFromJsonAsync<RefinementRoundsDto>(Item + "/rounds"))!.Rounds);
        Assert.Equal(
            ("Testing build 1.0. Change request: Keeps the filter (It stops)", null),
            (clarify.Reason, clarify.Outcome));
        Assert.Equal("developer", Assert.Single(clarify.Recipients).Name);
    }

    [Theory]
    [InlineData(FailureDestination.Develop, "Failed: Exports every row (It stops) ", new int[0])]
    [InlineData(FailureDestination.LinkedIssues, "", new[] { 2 })]
    public async Task AFailureBesideAChangeRequest_GoesBackWithIt_OrToItsIssue(
        FailureDestination failures, string failure, int[] issues)
    {
        await AnswerAsync(_developer, Fail, Pass);
        await AnswerAsync(_pm, Pass, ChangeRequest);

        var signedOff = await SignOffAsync(failures);

        Assert.Equal((RefinementOutcome.SentBack, WorkItemStage.Clarify), (signedOff.Outcome, signedOff.Stage));
        Assert.Equal(issues, signedOff.IssueNumbers);
        var clarify = Assert.Single((await _pm.GetFromJsonAsync<RefinementRoundsDto>(Item + "/rounds"))!.Rounds);
        Assert.Equal(
            $"Testing build 1.0. {failure}Change request: Keeps the filter (It stops)", clarify.Reason);
        Assert.Equal("pm", Assert.Single(clarify.Recipients).Name);
    }

    [Fact]
    public async Task ARound_IsSignedOff_OnlyOnceEveryoneHasAnswered()
    {
        await AnswerAsync(_developer, Pass, Pass);

        await AssertRefusedAsync("Not everyone who was asked has answered this round yet.", await TrySignOffAsync());

        Assert.Null((await RoundAsync()).Outcome);
    }

    [Fact]
    public async Task ACancelledForm_IsNotWaitedFor()
    {
        await AnswerAsync(_developer, Pass, Pass);
        await CancelAsync("pm");

        Assert.Equal(
            [("developer", false), ("pm", true)],
            (await RoundAsync()).Recipients.Select(r => (r.Name, r.CancelledAtUtc is not null)));
        Assert.Equal(RefinementOutcome.Accepted, (await SignOffAsync()).Outcome);
        await OkAsync(MoveAsync(WorkItemStage.Deploy));
    }

    [Fact]
    public async Task ARoundWithEveryFormCancelled_IsNotSignedOff_AndAnotherTakesItsPlace()
    {
        await CancelAsync("developer");
        await CancelAsync("pm");

        await AssertRefusedAsync(
            "Every form of this round was cancelled. Ask someone to test the build again.", await TrySignOffAsync());
        await AssertRefusedAsync(
            "Nobody was asked to test build 1.0, the latest test deployment.", await MoveAsync(WorkItemStage.Deploy));

        await RequestTestingAsync();
        await AnswerAsync(_developer, Pass, Pass);
        await AnswerAsync(_pm, Pass, Pass);
        await OkAsync(TrySignOffAsync(round: 2));
        await OkAsync(MoveAsync(WorkItemStage.Deploy));
    }

    [Fact]
    public async Task AFailure_NeedsSomewhereToGo()
    {
        await AnswerAsync(_developer, Fail, Pass);
        await AnswerAsync(_pm, Pass, Pass);

        Assert.Equal(HttpStatusCode.BadRequest, (await TrySignOffAsync()).StatusCode);

        Assert.Null((await RoundAsync()).Outcome);
    }

    [Fact]
    public async Task ALaterDeployment_IsNotAcceptedByAnEarlierRound()
    {
        await AnswerAsync(_developer, Pass, Pass);
        await AnswerAsync(_pm, Pass, Pass);
        await SignOffAsync();
        await DeployAsync("1.1");
        await AssertRefusedAsync(
            "Nobody was asked to test build 1.1, the latest test deployment.", await MoveAsync(WorkItemStage.Deploy));

        await RequestTestingAsync();
        await DeployAsync("1.2");
        await AnswerAsync(_developer, Pass, Pass);
        await AnswerAsync(_pm, Pass, Pass);

        await AssertRefusedAsync(
            "This round is about an earlier build. Have build 1.2 tested instead.",
            await TrySignOffAsync(round: 2));
    }

    [Fact]
    public async Task ASignOff_FromAStaleCopyOfTheItem_Is409_AndChangesNothing()
    {
        await AnswerAsync(_developer, Fail, Pass);
        await AnswerAsync(_pm, Pass, Pass);
        var stale = await RowVersionAsync();
        await OkAsync(_pm.PutAsJsonAsync(Item + "/tags", new SetWorkItemTagsRequest(stale, ["export"])));

        var response = await _pm.PostAsJsonAsync(
            Item + "/testing-rounds/1/sign-off", new SignOffRequest(stale, FailureDestination.LinkedIssues));

        await AssertRefusedAsync(
            "This item was changed since you opened it. Reload it to continue from there.", response);
        Assert.Null((await RoundAsync()).Outcome);
        Assert.Equal(1, _api.Business(db => db.WorkItems.IgnoreQueryFilters().Count()));
    }

    [Fact]
    public async Task OnlyAPmOrBa_SignsOff_AndOutsidersSeeNothing()
    {
        using var pmInB = _api.CreateClientFor(TrackerApiFactory.PmInB);
        using var notOnTheProject = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);

        Assert.Equal(HttpStatusCode.Forbidden, (await TrySignOffAsync(client: _developer)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await TrySignOffAsync(client: pmInB)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await TrySignOffAsync(client: notOnTheProject)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await TrySignOffAsync(round: 2)).StatusCode);
    }

    private async Task<HttpResponseMessage> TrySignOffAsync(
        FailureDestination? failures = null, int round = 1, HttpClient? client = null) =>
        await (client ?? _pm).PostAsJsonAsync(
            $"{Item}/testing-rounds/{round}/sign-off", new SignOffRequest(await RowVersionAsync(), failures));

    private async Task<SignedOffDto> SignOffAsync(FailureDestination? failures = null)
    {
        var response = await OkAsync(TrySignOffAsync(failures));
        return (await response.Content.ReadFromJsonAsync<SignedOffDto>())!;
    }

    private async Task<TestingRoundDto> RoundAsync() =>
        Assert.Single((await _developer.GetFromJsonAsync<List<TestingRoundDto>>(Item + "/testing-rounds"))!);

    private async Task<int> RowVersionAsync() => (await _pm.GetFromJsonAsync<WorkItemDto>(Item))!.RowVersion;

    private async Task RequestTestingAsync()
    {
        var response = await OkAsync(_pm.PostAsJsonAsync(
            Item + "/testing-rounds",
            new RequestTestingRequest([TrackerApiFactory.Developer, TrackerApiFactory.Pm])));
        _sent = (await response.Content.ReadFromJsonAsync<List<SentFormDto>>())!;
    }

    /// <summary>Submits the person's testing form of the latest round, with a result for each criterion.</summary>
    private async Task AnswerAsync(HttpClient client, params string[] results)
    {
        var url = $"api/form-assignments/{AssignmentOf(client == _pm ? "pm" : "developer")}/response";
        var answers = await FormAsync("screen.gif", results);
        var saved = await OkAsync(client.PostAsJsonAsync(url + "/save-draft", new SaveFormResponseRequest(answers, null)));
        using var image = new MultipartFormDataContent
        {
            { new ByteArrayContent(Encoding.ASCII.GetBytes("GIF89a")), "file", "screen.gif" }
        };
        await OkAsync(client.PostAsync(url + "/attachments", image));
        var lastSaved = (await saved.Content.ReadFromJsonAsync<FormResponseDto>())!.SavedAtUtc;
        await OkAsync(client.PostAsJsonAsync(url + "/submit", new SaveFormResponseRequest(answers, lastSaved)));
    }

    private Task CancelAsync(string name) => OkAsync(_pm.PostAsJsonAsync(
        $"{Project}/assignments/{AssignmentOf(name)}/cancel", new CancelAssignmentRequest("Not needed")));

    private int AssignmentOf(string name) => _sent.Single(s => s.RecipientName == name).Assignment.Id;

    /// <summary>As the PM, corrects the developer's testing form, whose last correction is this one.</summary>
    private Task<HttpResponseMessage> CorrectAsync(int? last, params string[] results) =>
        CorrectAsync(last, "screen.gif", results);

    private async Task<HttpResponseMessage> CorrectAsync(int? last, string screenshot, string[] results) =>
        await _pm.PostAsJsonAsync(
            $"{Project}/assignments/{AssignmentOf("developer")}/corrections",
            new CorrectFormRequest(await FormAsync(screenshot, results), "They called", last));

    /// <summary>A testing form with a result for each criterion, and what each needs that did not pass.</summary>
    private async Task<JsonElement> FormAsync(string screenshot, string[] results)
    {
        var criteria = (await _pm.GetFromJsonAsync<WorkItemDto>(Item))!.CurrentRevision.AcceptanceCriteria;
        return JsonSerializer.SerializeToElement(new
        {
            sections = criteria.Zip(results).Select((answered, index) => new
            {
                sectionId = $"criterion-{index + 1}",
                fields = answered.Second == Pass
                    ? [Field(ResultFieldId(answered.First.Id), Pass)]
                    : new[]
                    {
                        Field(ResultFieldId(answered.First.Id), answered.Second),
                        Field(NotesFieldId(answered.First.Id), "It stops"),
                        Field(ScreenshotFieldId(answered.First.Id), screenshot)
                    }
            })
        });

        static object Field(string id, string value) => new { fieldId = id, value };
    }

    private async Task<HttpResponseMessage> MoveAsync(WorkItemStage to) => await _pm.PostAsJsonAsync(
        Item + "/transition", new TransitionWorkItemRequest(await RowVersionAsync(), to, null, "Clear"));

    private Task DeployAsync(string buildVersion) => OkAsync(_pm.PostAsJsonAsync(
        Project + "/deployments",
        new RecordDeploymentRequest(
            DeploymentEnvironment.Test, "https://test.example.com", buildVersion, "78dd8ee", DateTimeOffset.UtcNow, [1])));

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
