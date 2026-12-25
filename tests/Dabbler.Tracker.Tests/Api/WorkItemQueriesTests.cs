using System.Net;
using System.Net.Http.Json;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared.WorkItems;
using Xunit;
using WorkItemStage = Dabbler.Tracker.Domain.WorkItems.WorkItemStage;
using WorkItemType = Dabbler.Tracker.Domain.WorkItems.WorkItemType;

namespace Dabbler.Tracker.Tests.Api;

public sealed class WorkItemQueriesTests : IDisposable
{
    private readonly TrackerApiFactory _api = new();

    /// <summary>
    /// REQ-1 to ISS-4 in project A: REQ-2 is blocked, ISS-3 is in Clarify,
    /// and ISS-4 is deferred. The developer reported ISS-3 and ISS-4.
    /// Project B has one item like REQ-1.
    /// </summary>
    public WorkItemQueriesTests()
    {
        var requirement = NewItem(_api.ProjectA, WorkItemType.Requirement, 1, 1, TrackerApiFactory.Pm, "ui", "export");
        var blocked = NewItem(_api.ProjectA, WorkItemType.Requirement, 2, 2, TrackerApiFactory.Pm, "ui");
        blocked.Block("No test data", TrackerApiFactory.Pm, DateTime.UtcNow);
        var issue = NewItem(_api.ProjectA, WorkItemType.Issue, 3, 1, TrackerApiFactory.Developer, "ui-kit", "export");
        issue.Transition(WorkItemStage.Clarify, null, null, TrackerApiFactory.Pm, DateTime.UtcNow);
        var deferred = NewItem(_api.ProjectA, WorkItemType.Issue, 4, 2, TrackerApiFactory.Developer, "ui");
        deferred.Defer("Next year", TrackerApiFactory.Pm, DateTime.UtcNow);
        var inB = NewItem(_api.ProjectB, WorkItemType.Requirement, 1, 1, TrackerApiFactory.PmInB, "ui", "export");
        _api.Business(db =>
        {
            db.AddRange(requirement, blocked, issue, deferred, inB);
            return db.SaveChanges();
        });
    }

    public void Dispose() => _api.Dispose();

    [Theory]
    [InlineData("", "REQ-1 REQ-2 ISS-3")]
    [InlineData("IncludeDeferred=true", "REQ-1 REQ-2 ISS-3 ISS-4")]
    [InlineData("Type=Issue", "ISS-3")]
    [InlineData("Stage=Clarify", "ISS-3")]
    [InlineData("Stage=Done", "")]
    [InlineData("PriorityFrom=2", "REQ-2")]
    [InlineData("PriorityTo=1", "REQ-1 ISS-3")]
    [InlineData("PriorityFrom=2&PriorityTo=2&IncludeDeferred=true", "REQ-2 ISS-4")]
    [InlineData("Type=Requirement&PriorityTo=1", "REQ-1")]
    public async Task List_ReturnsWhatMatchesAllOfTheQuery(string query, string expected) =>
        Assert.Equal(expected, await KeysAsync(TrackerApiFactory.Pm, query));

    [Theory]
    [InlineData("Tags=ui", "REQ-1 REQ-2")]
    [InlineData("Tags=ui&Tags=export", "REQ-1")]
    [InlineData("Tags=%20Export%20&Tags=", "REQ-1 ISS-3")]
    [InlineData("Tags=ui&Tags=unknown", "")]
    public async Task List_ByTags_ReturnsTheItemsThatCarryEveryOne(string query, string expected) =>
        Assert.Equal(expected, await KeysAsync(TrackerApiFactory.Pm, query));

    [Fact]
    public async Task List_OfMine_ReturnsWhatThePersonReported()
    {
        Assert.Equal("ISS-3", await KeysAsync(TrackerApiFactory.Developer, "Mine=true"));
        Assert.Equal("ISS-3 ISS-4", await KeysAsync(TrackerApiFactory.Developer, "Mine=true&IncludeDeferred=true"));
        Assert.Equal("REQ-1 REQ-2", await KeysAsync(TrackerApiFactory.Pm, "Mine=true"));
    }

    [Fact]
    public async Task List_LeavesOutATask_WhenAPriorityIsAskedFor()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        (await client.PostAsJsonAsync(ItemsUrl, new CreateWorkItemRequest(
            Shared.WorkItems.WorkItemType.Task, 1, "Write it", "", "", []))).EnsureSuccessStatusCode();

        Assert.Equal("REQ-1 REQ-2 ISS-3 TASK-5", await KeysAsync(TrackerApiFactory.Pm, ""));
        Assert.Equal("REQ-1 REQ-2 ISS-3", await KeysAsync(TrackerApiFactory.Pm, "PriorityFrom=1"));
    }

    [Fact]
    public async Task List_SaysWhereEachItemIs_AndWhyItIsBlockedOrDeferred()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var items = await client.GetFromJsonAsync<List<WorkItemSummaryDto>>($"{ItemsUrl}?IncludeDeferred=true");

        Assert.Equal(
            [
                (Shared.WorkItems.WorkItemStage.Backlog, null, null),
                (Shared.WorkItems.WorkItemStage.Backlog, "No test data", null),
                (Shared.WorkItems.WorkItemStage.Clarify, null, null),
                (Shared.WorkItems.WorkItemStage.Backlog, null, "Next year")
            ],
            items!.Select(i => (i.Stage, i.BlockedReason, i.DeferredReason)));
    }

    [Theory]
    [InlineData("Type=Epic")]
    [InlineData("Stage=99")]
    [InlineData("PriorityFrom=1.5")]
    public async Task List_WithAValueThatDoesNotExist_Is400(string query)
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"{ItemsUrl}?{query}")).StatusCode);
    }

    private string ItemsUrl => $"api/projects/{_api.ProjectA.Id}/items";

    private async Task<string> KeysAsync(int userId, string query)
    {
        using var client = _api.CreateClientFor(userId);
        var items = await client.GetFromJsonAsync<List<WorkItemSummaryDto>>($"{ItemsUrl}?{query}");
        return string.Join(" ", items!.Select(i => i.Key));
    }

    private static WorkItem NewItem(
        Project project, WorkItemType type, int number, int rank, int reporterUserId, params string[] tags)
    {
        var item = WorkItem.Create(
            project,
            type,
            number,
            rank,
            parent: null,
            new WorkItemContent($"Item {number}", "", "", []),
            reporterUserId,
            DateTime.UtcNow,
            out _)!;
        item.SetTags(tags);
        return item;
    }
}
