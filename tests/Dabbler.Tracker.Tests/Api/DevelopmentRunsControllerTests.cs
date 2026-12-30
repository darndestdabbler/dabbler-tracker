using System.Net;
using System.Net.Http.Json;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using ProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>Project A has REQ-1 with TASK-2 and TASK-3, which are in Develop.</summary>
public sealed class DevelopmentRunsControllerTests : IAsyncLifetime
{
    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;

    public DevelopmentRunsControllerTests()
    {
        _pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        _developer = _api.CreateClientFor(TrackerApiFactory.Developer);
    }

    private string Items => $"{ApiRoutes.Projects}/{_api.ProjectA.Id}/items";

    private string Item => Items + "/2";

    private string Runs => Item + "/development-runs";

    private ImportDevelopmentRunRequest Run => new(
        $"p{_api.ProjectA.Id}-TASK-2-r1", "s24-a", "acme/website", [24, 25], DevelopmentRunOutcome.Passed,
        "Verified after 1 round", "main", ["78dd8ee"], "Exports CSV");

    public async Task InitializeAsync()
    {
        await CreateAsync(WorkItemType.Requirement, null);
        foreach (var number in new[] { 2, 3 })
        {
            await CreateAsync(WorkItemType.Task, 1);
            await MoveAsync($"{Items}/{number}", WorkItemStage.Develop);
        }
    }

    public Task DisposeAsync()
    {
        _pm.Dispose();
        _developer.Dispose();
        _api.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Import_WithTheSpecPacksCorrelationId_KeepsTheRun_AndShowsItInTheTimeline()
    {
        var pack = await _developer.GetFromJsonAsync<SpecPackDto>(Item + "/spec-pack?repository=acme/website");

        var imported = await _developer.PostAsJsonAsync(Runs, Run with { CorrelationId = pack!.CorrelationId });

        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
        var run = Assert.Single(await ListAsync(_pm, Runs));
        Assert.Equal(("s24-a", 1, "acme/website"), (run.RunId, run.RevisionNumber, run.Repository));
        Assert.Equal([24, 25], run.SessionNumbers);
        Assert.Equal(
            (DevelopmentRunOutcome.Passed, "Verified after 1 round"), (run.Outcome, run.VerdictSummary));
        Assert.Equal(("main", "Exports CSV"), (run.Branch, run.ChangeSummary));
        Assert.Equal(["78dd8ee"], run.CommitShas);
        Assert.Empty(await ListAsync(_pm, Items + "/3/development-runs"));
        var entry = (await _pm.GetFromJsonAsync<List<TimelineEntryDto>>(Item + "/timeline"))![^1];
        Assert.Equal(
            (TimelineEntryKind.Imported, "developer", "Run s24-a passed, on revision 1"),
            (entry.Kind, entry.UserName, entry.Reason));
    }

    [Fact]
    public async Task Import_OfARevisionThatIsNotTheLatest_IsKeptWithThatRevision()
    {
        var item = (await _pm.GetFromJsonAsync<WorkItemDto>(Item))!;
        (await _pm.PutAsJsonAsync(Item, new EditWorkItemRequest(item.RowVersion, "Export", "", "More", [])))
            .EnsureSuccessStatusCode();

        await ImportAsync(HttpStatusCode.OK, Run);
        await ImportAsync(HttpStatusCode.OK, Run with { CorrelationId = Run.CorrelationId[..^1] + "2", RunId = "s24-b" });

        Assert.Equal([("s24-a", 1), ("s24-b", 2)], (await ListAsync(_pm, Runs)).Select(r => (r.RunId, r.RevisionNumber)));
    }

    [Fact]
    public async Task Import_OfTheSameRunAgain_Is409_ButAnotherItemTakesIt()
    {
        await ImportAsync(HttpStatusCode.OK, Run);

        var again = await ImportAsync(HttpStatusCode.Conflict, Run with { ChangeSummary = "Other" });

        Assert.Equal(
            "This run was already imported for this item.",
            (await again.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
        Assert.Equal("Exports CSV", Assert.Single(await ListAsync(_pm, Runs)).ChangeSummary);
        var other = await _pm.PostAsJsonAsync(
            Items + "/3/development-runs", Run with { CorrelationId = $"p{_api.ProjectA.Id}-TASK-3-r1" });
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
    }

    [Fact]
    public async Task Import_OutsideDevelop_Is409()
    {
        await MoveAsync(Item, WorkItemStage.Done);

        await ImportAsync(HttpStatusCode.Conflict, Run);

        Assert.Empty(await ListAsync(_pm, Runs));
    }

    [Fact]
    public async Task Import_WithWrongResults_Is400_AndKeepsNothing()
    {
        var refused = await ImportAsync(
            HttpStatusCode.BadRequest, Run with { CorrelationId = $"p{_api.ProjectA.Id}-TASK-3-r1" });
        Assert.Equal(
            "The correlation id is not one of TASK-2's.",
            Assert.Single((await refused.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors[""]));

        await ImportAsync(HttpStatusCode.BadRequest, Run with { SessionNumbers = [] });
        await ImportAsync(HttpStatusCode.BadRequest, Run with { CommitShas = [null] });
        await ImportAsync(HttpStatusCode.BadRequest, Run with { RunId = " " });
        await ImportAsync(HttpStatusCode.BadRequest, Run with { Outcome = null });
        await ImportAsync(HttpStatusCode.BadRequest, new { Run.RunId });

        Assert.Empty(await ListAsync(_pm, Runs));
    }

    [Fact]
    public async Task Runs_AreImportedByAPmBaOrDeveloper_AndSeenByEveryMember()
    {
        await ImportAsync(HttpStatusCode.OK, Run);
        _api.Business(db =>
        {
            db.ProjectMembers.IgnoreQueryFilters().Single(m => m.UserId == TrackerApiFactory.Developer).Roles =
                [ProjectRole.EndUser];
            return db.SaveChanges();
        });

        await ImportAsync(HttpStatusCode.Forbidden, Run with { RunId = "s24-b" }, _developer);

        Assert.Single(await ListAsync(_developer, Runs));
    }

    [Fact]
    public async Task Runs_AreHiddenFromOtherOrganizations_AndFromSomeoneNotOnTheProject()
    {
        await ImportAsync(HttpStatusCode.OK, Run);
        foreach (var userId in new[] { TrackerApiFactory.PmInB, TrackerApiFactory.NotOnTheProject })
        {
            using var client = _api.CreateClientFor(userId);

            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Runs)).StatusCode);
            await ImportAsync(HttpStatusCode.NotFound, Run with { RunId = "s24-b" }, client);
        }

        Assert.Single(await ListAsync(_pm, Runs));
    }

    private async Task<HttpResponseMessage> ImportAsync(HttpStatusCode expected, object run, HttpClient? client = null)
    {
        var response = await (client ?? _pm).PostAsJsonAsync(Runs, run);
        Assert.Equal(expected, response.StatusCode);
        return response;
    }

    private static async Task<List<DevelopmentRunDto>> ListAsync(HttpClient client, string url) =>
        (await client.GetFromJsonAsync<List<DevelopmentRunDto>>(url))!;

    private async Task CreateAsync(WorkItemType type, int? parent) => (await _pm.PostAsJsonAsync(
        Items, new CreateWorkItemRequest(type, parent, "Export", "", "", []))).EnsureSuccessStatusCode();

    private async Task MoveAsync(string item, WorkItemStage to)
    {
        var rowVersion = (await _pm.GetFromJsonAsync<WorkItemDto>(item))!.RowVersion;
        (await _pm.PostAsJsonAsync(item + "/transition", new TransitionWorkItemRequest(rowVersion, to, null, null)))
            .EnsureSuccessStatusCode();
    }
}
