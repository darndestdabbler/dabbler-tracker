using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Drafting;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using FormPurpose = Dabbler.Tracker.Domain.Forms.FormPurpose;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>
/// Project A has REQ-1 with one criterion, which is in Verify: a run developed
/// its revision 1, and build 1.0 of it is in the test environment.
/// </summary>
public sealed class TestingAssignmentsTests : IAsyncLifetime
{
    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;

    public TestingAssignmentsTests()
    {
        _pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        _developer = _api.CreateClientFor(TrackerApiFactory.Developer);
    }

    private string Project => $"api/projects/{_api.ProjectA.Id}";

    private string Item => Project + "/items/1";

    private string Rounds => Item + "/testing-rounds";

    public async Task InitializeAsync()
    {
        (await _pm.PostAsJsonAsync(Project + "/items", new CreateWorkItemRequest(
            WorkItemType.Requirement, null, "Export", "", "As a file", [new(null, "Exports every row")])))
            .EnsureSuccessStatusCode();
        _api.Business(db =>
        {
            db.WorkItems.IgnoreQueryFilters().Include(i => i.Revisions).Single()
                .ApproveCurrentRevision(TrackerApiFactory.Pm, DateTime.UtcNow);
            return db.SaveChanges();
        });
        await MoveAsync(WorkItemStage.Develop);
        await DevelopAsync("run-1", "Adds the export.");
        await DeployAsync("1.0");
        await MoveAsync(WorkItemStage.Verify);
    }

    public Task DisposeAsync()
    {
        _pm.Dispose();
        _developer.Dispose();
        _api.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task RequestTesting_PinsEachAssignment_ToTheRevisionAndTheDeployment_AndMailsIt()
    {
        var sent = await RequestAsync(TrackerApiFactory.Developer, TrackerApiFactory.Pm, TrackerApiFactory.Developer);

        Assert.Equal([("developer", true), ("pm", true)], sent.Select(s => (s.RecipientName, s.IsMailed)));
        Assert.Equal(["developer@example.test", "pm@example.test"], _api.Mailer.Sent.Select(mail => mail.Email));
        var item = _api.Business(db => db.WorkItems.IgnoreQueryFilters().Include(i => i.Revisions).Single());
        var deployment = _api.Business(db => db.Deployments.IgnoreQueryFilters().Single());
        var round = _api.Business(db => db.RefinementRounds.IgnoreQueryFilters().Single());
        Assert.All(Assignments(), a => Assert.Equal(
            (item.Id, item.CurrentRevision.Id, deployment.Id, round.Id),
            (a.WorkItemId, a.BaseRevisionId, a.DeploymentId, a.RefinementRoundId)));
        Assert.Equal(FormPurpose.Verify, _api.Business(db => db.FormVersions.IgnoreQueryFilters().Single()).Purpose);

        var form = await _developer.GetFromJsonAsync<AssignedFormDto>(
            $"api/form-assignments/{sent[0].Assignment.Id}");
        Assert.Equal("Test REQ-1: Export", form!.FormName);
        Assert.Contains("Adds the export.", form.DefinitionJson);
        Assert.Contains("Exports every row", form.DefinitionJson);

        var listed = Assert.Single(await ListAsync(_developer));
        Assert.Equal(
            (1, 1, deployment.Id, "1.0", "https://test.example.com", "pm"),
            (listed.RoundNumber, listed.RevisionNumber, listed.DeploymentId, listed.BuildVersion, listed.Url,
                listed.RequestedByName));
        Assert.Equal(["developer", "pm"], listed.Recipients.Select(r => r.Name));

        // The Clarify rounds are counted and shown apart.
        Assert.Empty((await _pm.GetFromJsonAsync<RefinementRoundsDto>(Item + "/rounds"))!.Rounds);
    }

    [Fact]
    public async Task ALaterDeployment_StartsWithNoAnswers_AndTheEarlierOneKeepsItsOwn()
    {
        var first = await RequestAsync(TrackerApiFactory.Developer);
        await PassAsync(first[0]);
        await DeployAsync("1.1");
        var second = await RequestAsync(TrackerApiFactory.Developer);

        var rounds = await ListAsync(_pm);

        Assert.Equal([(1, "1.0"), (2, "1.1")], rounds.Select(r => (r.RoundNumber, r.BuildVersion)));
        Assert.NotNull(Assert.Single(rounds[0].Recipients).AnsweredAtUtc);
        Assert.Null(Assert.Single(rounds[1].Recipients).AnsweredAtUtc);
        var assignment = await _developer.GetFromJsonAsync<AssignedFormDto>(
            $"api/form-assignments/{second[0].Assignment.Id}");
        Assert.Null(assignment!.Response);
        Assert.Equal(rounds.Select(r => (int?)r.DeploymentId), Assignments().Select(a => a.DeploymentId));
    }

    [Fact]
    public async Task AnItemThatWentBackToDevelop_IsTestedAgain_OnlyInANewBuild()
    {
        await RequestAsync(TrackerApiFactory.Developer);
        await MoveAsync(WorkItemStage.Develop, "It fails");
        await AssertRefusedAsync("Testing is requested only for an item that is in Verify.");

        await DevelopAsync("run-2", "Fixes the export.");
        await DeployAsync("1.1");
        await MoveAsync(WorkItemStage.Verify);
        await RequestAsync(TrackerApiFactory.Developer);

        Assert.Equal(["1.0", "1.1"], (await ListAsync(_pm)).Select(r => r.BuildVersion));
        Assert.Contains(
            "Fixes the export.",
            _api.Business(db => db.FormVersions.IgnoreQueryFilters().OrderBy(v => v.Id).Last()).DefinitionJson);
    }

    [Fact]
    public async Task AMailThatFails_IsReported_AndThePersonIsAskedAllTheSame()
    {
        _api.Mailer.Failing.Add("developer@example.test");

        Assert.False(Assert.Single(await RequestAsync(TrackerApiFactory.Developer)).IsMailed);

        Assert.Single(Assignments());
    }

    [Fact]
    public async Task OnlyMembers_CanBeAsked_AndAtLeastOne()
    {
        foreach (var recipients in new int[][] { [], [TrackerApiFactory.Developer, TrackerApiFactory.NotOnTheProject] })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(_pm, recipients)).StatusCode);
        }

        AssertNothingSent();
    }

    [Fact]
    public async Task Testing_IsRequestedByAPmOrBa_AndHiddenFromOutsiders()
    {
        using var pmInB = _api.CreateClientFor(TrackerApiFactory.PmInB);
        using var notOnTheProject = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);

        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(_developer, TrackerApiFactory.Pm)).StatusCode);
        foreach (var outsider in new[] { pmInB, notOnTheProject })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(outsider, TrackerApiFactory.Pm)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(Rounds)).StatusCode);
        }

        AssertNothingSent();
    }

    private Task<HttpResponseMessage> PostAsync(HttpClient client, params int[] recipients) =>
        client.PostAsJsonAsync(Rounds, new RequestTestingRequest(recipients));

    private async Task<List<SentFormDto>> RequestAsync(params int[] recipients)
    {
        var response = await PostAsync(_pm, recipients);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<SentFormDto>>())!;
    }

    private async Task AssertRefusedAsync(string expected)
    {
        var response = await PostAsync(_pm, TrackerApiFactory.Developer);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(expected, (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
    }

    private async Task<List<TestingRoundDto>> ListAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<TestingRoundDto>>(Rounds))!;

    private async Task PassAsync(SentFormDto sent)
    {
        var criterion = (await _pm.GetFromJsonAsync<WorkItemDto>(Item))!.CurrentRevision.AcceptanceCriteria[0];
        var answers = JsonSerializer.SerializeToElement(new
        {
            sections = new[]
            {
                new
                {
                    sectionId = "criterion-1",
                    fields = new[]
                    {
                        new
                        {
                            fieldId = TestingFormDrafter.ResultFieldId(criterion.Id),
                            value = TestingFormDrafter.Pass
                        }
                    }
                }
            }
        });
        (await _developer.PostAsJsonAsync(
            $"api/form-assignments/{sent.Assignment.Id}/response/submit", new SaveFormResponseRequest(answers, null)))
            .EnsureSuccessStatusCode();
    }

    private async Task MoveAsync(WorkItemStage to, string reason = "Clear") =>
        (await _pm.PostAsJsonAsync(Item + "/transition", new TransitionWorkItemRequest(
            (await _pm.GetFromJsonAsync<WorkItemDto>(Item))!.RowVersion, to, null, reason)))
            .EnsureSuccessStatusCode();

    private async Task DevelopAsync(string runId, string changeSummary) =>
        (await _pm.PostAsJsonAsync(Item + "/development-runs", new ImportDevelopmentRunRequest(
            $"p{_api.ProjectA.Id}-REQ-1-r1", runId, "acme/website", [26], DevelopmentRunOutcome.Passed, "Verified",
            "main", ["78dd8ee"], changeSummary)))
            .EnsureSuccessStatusCode();

    private async Task DeployAsync(string buildVersion) =>
        (await _pm.PostAsJsonAsync(Project + "/deployments", new RecordDeploymentRequest(
            DeploymentEnvironment.Test, "https://test.example.com", buildVersion, "78dd8ee", DateTimeOffset.UtcNow,
            [1])))
            .EnsureSuccessStatusCode();

    private List<FormAssignment> Assignments() =>
        _api.Business(db => db.FormAssignments.IgnoreQueryFilters().OrderBy(a => a.Id).ToList());

    private void AssertNothingSent()
    {
        Assert.Empty(_api.Mailer.Sent);
        Assert.Empty(Assignments());
        Assert.Equal(0, _api.Business(db => db.FormDefinitions.IgnoreQueryFilters().Count()));
    }
}
