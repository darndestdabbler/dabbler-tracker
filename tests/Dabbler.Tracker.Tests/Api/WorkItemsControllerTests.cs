using System.Net;
using System.Net.Http.Json;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.EntityFrameworkCore;
using Xunit;
using ProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;
using RequirementVerification = Dabbler.Tracker.Shared.WorkItems.RequirementVerification;
using WorkItemStage = Dabbler.Tracker.Shared.WorkItems.WorkItemStage;
using WorkItemType = Dabbler.Tracker.Shared.WorkItems.WorkItemType;

namespace Dabbler.Tracker.Tests.Api;

public sealed class WorkItemsControllerTests : IDisposable
{
    private readonly TrackerApiFactory _api = new();

    private string ItemsUrl => $"api/projects/{_api.ProjectA.Id}/items";

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task Create_StoresTheItem_WithItsFirstRevision_ForAnyMember()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Developer);

        var response = await client.PostAsJsonAsync(ItemsUrl, new CreateWorkItemRequest(
            WorkItemType.Issue, null, " Export fails ", "Why", "# How", [new(null, "Exports")]));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<WorkItemDto>())!;
        Assert.Equal(("ISS-1", "Export fails", 1), (created.Key, created.Title, created.PriorityRank));
        Assert.Equal(TrackerApiFactory.Developer, created.ReporterUserId);
        Assert.Equal((WorkItemStage.Backlog, null), (created.Stage, created.Resolution));
        Assert.Equal((null, null), (created.BlockedReason, created.DeferredReason));
        Assert.Equal((1, "Why", "# How"), (
            created.CurrentRevision.RevisionNumber,
            created.CurrentRevision.Summary,
            created.CurrentRevision.SpecificationMarkdown));
        Assert.Equal("Exports", Assert.Single(created.CurrentRevision.AcceptanceCriteria).Text);
        var stored = Assert.Single(StoredItems());
        Assert.Equal(TrackerApiFactory.OrganizationA, stored.OrganizationId);
        Assert.Equal(TrackerApiFactory.OrganizationA, Assert.Single(stored.Revisions).OrganizationId);
        Assert.Equal(
            $"/{ItemsUrl}/1", response.Headers.Location!.AbsolutePath);
    }

    [Fact]
    public async Task Create_NumbersItemsThroughTheProject_AndRanksEachTypeOnItsOwn()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        using var pmInB = _api.CreateClientFor(TrackerApiFactory.PmInB);

        var items = new[]
        {
            await CreateAsync(client, WorkItemType.Requirement),
            await CreateAsync(client, WorkItemType.Issue),
            await CreateAsync(client, WorkItemType.Requirement),
            await CreateAsync(client, WorkItemType.Task, parentNumber: 2)
        };
        var inB = await pmInB.PostAsJsonAsync($"api/projects/{_api.ProjectB.Id}/items", Request());

        Assert.Equal(["REQ-1", "ISS-2", "REQ-3", "TASK-4"], items.Select(i => i.Key));
        Assert.Equal([1, 1, 2, null], items.Select(i => i.PriorityRank));
        Assert.Equal([null, null, null, 2], items.Select(i => i.ParentNumber));
        Assert.Equal("REQ-1", (await inB.Content.ReadFromJsonAsync<WorkItemDto>())!.Key);
    }

    [Fact]
    public async Task Create_WithInvalidInput_Is400()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        CreateWorkItemRequest[] requests =
        [
            Request() with { Type = null },
            Request() with { Title = " " },
            Request() with { AcceptanceCriteria = [new(null, " ")] },
            Request() with { AcceptanceCriteria = [new(Guid.NewGuid(), "Not a criterion yet")] },
            Request() with { ParentNumber = 99 },
            Request() with { Type = WorkItemType.Task }
        ];

        foreach (var request in requests)
        {
            var response = await client.PostAsJsonAsync(ItemsUrl, request);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Empty(StoredItems());
    }

    [Fact]
    public async Task Create_WithAnAssigneeAndADueDate_SetsBoth_AndTellsTheAssignee()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        await CreateAsync(client);
        var due = new DateOnly(2027, 1, 8);

        var task = await ReadAsync(await client.PostAsJsonAsync(ItemsUrl, Request() with
        {
            Type = WorkItemType.Task,
            ParentNumber = 1,
            AssigneeUserId = TrackerApiFactory.Developer,
            DueDate = due
        }));

        Assert.Equal((new ItemAssigneeDto(TrackerApiFactory.Developer, "developer"), due), (task.Assignee, task.DueDate));
        Assert.Equal("TASK-2 is assigned to you", Assert.Single(_api.Notifications.Sent).Subject);
        var timeline = await client.GetFromJsonAsync<List<TimelineEntryDto>>($"{ItemsUrl}/2/timeline");
        Assert.Equal(
            [TimelineEntryKind.Created, TimelineEntryKind.DueDateChanged, TimelineEntryKind.Assigned],
            timeline!.Select(e => e.Kind));
    }

    [Fact]
    public async Task Create_WithAnAssigneeWhoIsNotAMember_Is400_AndCreatesNothing()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var response = await client.PostAsJsonAsync(
            ItemsUrl, Request() with { AssigneeUserId = TrackerApiFactory.NotOnTheProject });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(StoredItems());
        Assert.Empty(_api.Notifications.Sent);
    }

    [Fact]
    public async Task Create_ByAnEndUser_TakesNoAssigneeAndNoDueDate()
    {
        _api.StaffProjectA((TrackerApiFactory.Pm, ProjectRole.PM), (TrackerApiFactory.NotOnTheProject, ProjectRole.EndUser));
        using var client = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        CreateWorkItemRequest[] requests =
        [
            Request() with { AssigneeUserId = TrackerApiFactory.Pm },
            Request() with { DueDate = new DateOnly(2027, 1, 8) }
        ];

        foreach (var request in requests)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(ItemsUrl, request)).StatusCode);
        }

        Assert.Empty(StoredItems());
    }

    [Fact]
    public async Task Tasks_ReturnsTheItemsOwnTasks_DeferredOnesToo_WithTheMovesTheCallerMayMake()
    {
        _api.StaffProjectA(
            (TrackerApiFactory.Pm, ProjectRole.PM),
            (TrackerApiFactory.Developer, ProjectRole.Developer),
            (TrackerApiFactory.NotOnTheProject, ProjectRole.EndUser));
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        using var developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        using var endUser = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        await CreateAsync(pm);
        await CreateAsync(pm, WorkItemType.Issue);
        var open = await CreateAsync(pm, WorkItemType.Task, parentNumber: 1);
        await CreateAsync(pm, WorkItemType.Task, parentNumber: 2);
        var deferred = await CreateAsync(pm, WorkItemType.Task, parentNumber: 1);
        await ReadAsync(await pm.PostAsJsonAsync(
            $"{ItemsUrl}/{deferred.Number}/defer", new FlagWorkItemRequest(deferred.RowVersion, "Later")));
        await ReadAsync(await AssignAsync(pm, open, TrackerApiFactory.Developer, new DateOnly(2027, 1, 8)));

        var tasks = (await developer.GetFromJsonAsync<List<ItemTaskDto>>($"{ItemsUrl}/1/tasks"))!;

        Assert.Equal([(3, 1), (5, 1)], tasks.Select(task => (task.Item.Number, task.Item.ParentNumber!.Value)));
        Assert.Equal(("developer", new DateOnly(2027, 1, 8)), (tasks[0].Item.Assignee!.Name, tasks[0].Item.DueDate));
        Assert.Equal(new WorkItemMoveDto(WorkItemStage.Develop, false), Assert.Single(tasks[0].Moves));
        Assert.Equal("Later", tasks[1].Item.DeferredReason);
        Assert.Empty(tasks[1].Moves);
        Assert.All(
            (await endUser.GetFromJsonAsync<List<ItemTaskDto>>($"{ItemsUrl}/1/tasks"))!, task => Assert.Empty(task.Moves));
        Assert.Empty((await pm.GetFromJsonAsync<List<ItemTaskDto>>($"{ItemsUrl}/3/tasks"))!);
    }

    [Fact]
    public async Task Edit_SavesTheNextRevision_AndKeepsTheIdsOfTheCriteriaThatStay()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = await CreateAsync(client, criteria: ["One", "Two"]);
        var two = item.CurrentRevision.AcceptanceCriteria[1];

        var response = await EditAsync(client, item, new(two.Id, "Two, reworded"), new(null, "Three"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var edited = (await response.Content.ReadFromJsonAsync<WorkItemDto>())!;
        Assert.Equal(("Edited", 2), (edited.Title, edited.CurrentRevision.RevisionNumber));
        Assert.Equal(new AcceptanceCriterionDto(two.Id, "Two, reworded"), edited.CurrentRevision.AcceptanceCriteria[0]);
        Assert.NotEqual(item.RowVersion, edited.RowVersion);
        var revisions = Assert.Single(StoredItems()).Revisions.OrderBy(r => r.RevisionNumber).ToList();
        Assert.Equal(["One", "Two"], revisions[0].AcceptanceCriteria.Select(c => c.Text));
        Assert.Equal(["Two, reworded", "Three"], revisions[1].AcceptanceCriteria.Select(c => c.Text));
    }

    [Fact]
    public async Task Edit_WithACriterionIdTheItemDoesNotHave_Is400()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = await CreateAsync(client);

        var response = await EditAsync(client, item, new AcceptanceCriterionInput(Guid.NewGuid(), "Unknown"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Single(Assert.Single(StoredItems()).Revisions);
    }

    [Fact]
    public async Task SetTags_ReplacesTheTags_AndAddsNoRevision()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = await CreateAsync(client);

        var first = await SetTagsAsync(client, item, "Old");
        var tagged = (await first.Content.ReadFromJsonAsync<WorkItemDto>())!;
        await SetTagsAsync(client, tagged, " UI ", "ui", "Reports");

        var stored = Assert.Single(StoredItems());
        Assert.Equal(["ui", "reports"], stored.Tags);
        Assert.Single(stored.Revisions);
    }

    [Fact]
    public async Task SetTags_WithATagThatIsTooLong_Is400()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = await CreateAsync(client);

        var response = await SetTagsAsync(client, item, new string('a', WorkItem.MaxTagLength + 1));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AChange_FromAStaleRowVersion_Is409_AndChangesNothing()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var stale = await CreateAsync(client);
        (await SetTagsAsync(client, stale, "first")).EnsureSuccessStatusCode();

        var edit = await EditAsync(client, stale);
        var tags = await SetTagsAsync(client, stale, "second");

        Assert.Equal(
            [HttpStatusCode.Conflict, HttpStatusCode.Conflict], [edit.StatusCode, tags.StatusCode]);
        var stored = Assert.Single(StoredItems());
        Assert.Equal(["first"], stored.Tags);
        Assert.Single(stored.Revisions);
    }

    [Fact]
    public async Task Get_ReturnsTheItem_WithItsCurrentRevision()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = await CreateAsync(client);
        await EditAsync(client, item);

        var read = await client.GetFromJsonAsync<WorkItemDto>($"{ItemsUrl}/{item.Number}");

        Assert.Equal(("Edited", 2), (read!.Title, read.CurrentRevision.RevisionNumber));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{ItemsUrl}/99")).StatusCode);
    }

    [Fact]
    public async Task List_ReturnsTheProjectsItems_TypeByType_InOrderOfPriority()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        await CreateAsync(client, WorkItemType.Issue);
        await CreateAsync(client, WorkItemType.Requirement);
        await CreateAsync(client, WorkItemType.Requirement);
        var other = await client.PostAsJsonAsync("api/projects", new ProjectNameRequest("Second in A"));
        var otherId = (await other.Content.ReadFromJsonAsync<ProjectDto>())!.Id;

        var items = await client.GetFromJsonAsync<List<WorkItemSummaryDto>>(ItemsUrl);
        var otherItems = await client.GetFromJsonAsync<List<WorkItemSummaryDto>>($"api/projects/{otherId}/items");

        Assert.Equal(["REQ-2", "REQ-3", "ISS-1"], items!.Select(i => i.Key));
        Assert.Empty(otherItems!);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"api/projects/{otherId}/items/1")).StatusCode);
    }

    [Fact]
    public async Task Baseline_ReturnsTheInferredRequirementsAtDone_Whole_ToAnyMember()
    {
        using var developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        await CreateAsync(developer);
        _api.Business(db =>
        {
            var closed = NewBaseline(_api.ProjectA, 2, 2);
            closed.MarkNotIntended(_api.ProjectA, 9, 9, TrackerApiFactory.Pm, DateTime.UtcNow, out _);
            var confirmed = NewBaseline(_api.ProjectA, 3, 4);
            confirmed.Confirm(TrackerApiFactory.Pm, DateTime.UtcNow);
            var corrected = NewBaseline(_api.ProjectA, 4, 3);
            corrected.Edit(
                new WorkItemContent("Export", "", "As CSV", [(null, "Has a header")]), TrackerApiFactory.Pm, DateTime.UtcNow);
            db.AddRange(closed, confirmed, corrected, NewBaseline(_api.ProjectB, 1, 1));
            return db.SaveChanges();
        });

        var baseline = await developer.GetFromJsonAsync<List<WorkItemDto>>($"{ItemsUrl}/baseline");

        Assert.Equal(
            [("REQ-4", RequirementVerification.NotYetVerified), ("REQ-3", RequirementVerification.Verified)],
            baseline!.Select(i => (i.Key, i.Verification!.Value)));
        var revision = baseline![0].CurrentRevision;
        Assert.Equal((2, "As CSV"), (revision.RevisionNumber, revision.SpecificationMarkdown));
        Assert.Equal("Has a header", Assert.Single(revision.AcceptanceCriteria).Text);
        Assert.Equal([new RequirementEvidenceDto("src/Export.cs", "The writer")], baseline[0].Evidence);
    }

    [Theory]
    [InlineData(TrackerApiFactory.NotOnTheProject)]
    [InlineData(TrackerApiFactory.PmInB)]
    public async Task EveryAction_ForSomeoneNotOnTheProject_Is404(int userId)
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = await CreateAsync(pm);
        using var client = _api.CreateClientFor(userId);

        HttpResponseMessage[] responses =
        [
            await client.GetAsync(ItemsUrl),
            await client.GetAsync($"{ItemsUrl}/{item.Number}"),
            await client.GetAsync($"{ItemsUrl}/{item.Number}/tasks"),
            await client.GetAsync($"{ItemsUrl}/baseline"),
            await client.PostAsJsonAsync(ItemsUrl, Request()),
            await EditAsync(client, item),
            await SetTagsAsync(client, item, "mine"),
            await AssignAsync(client, item, userId, null)
        ];

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
        Assert.Equal(item.RowVersion, Assert.Single(StoredItems()).RowVersion);
    }

    [Fact]
    public async Task AnItem_IsChanged_OnlyByAPmABaOrItsReporter()
    {
        _api.Business(db =>
        {
            db.Add(new ProjectMember
            {
                OrganizationId = TrackerApiFactory.OrganizationA,
                ProjectId = _api.ProjectA.Id,
                UserId = TrackerApiFactory.NotOnTheProject,
                Roles = [ProjectRole.BA]
            });
            return db.SaveChanges();
        });
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        using var ba = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        using var developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        var pmsItem = await CreateAsync(pm);
        var developersItem = await CreateAsync(developer);

        Assert.Equal(HttpStatusCode.Forbidden, (await EditAsync(developer, pmsItem)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SetTagsAsync(developer, pmsItem, "x")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await EditAsync(ba, pmsItem)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await EditAsync(developer, developersItem)).StatusCode);
    }

    [Fact]
    public async Task Assign_SetsWhoAndByWhen_WhichTheItemTheListAndTheTimelineSay()
    {
        using var developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        var item = await CreateAsync(developer);
        Assert.Equal((null, null, false), (item.Assignee, item.DueDate, item.IsOverdue));
        var past = new DateOnly(2026, 1, 8);

        item = await ReadAsync(await AssignAsync(developer, item, TrackerApiFactory.Pm, past));

        var pm = new ItemAssigneeDto(TrackerApiFactory.Pm, "pm");
        Assert.Equal((pm, past, true), (item.Assignee, item.DueDate, item.IsOverdue));
        Assert.Equal(1, item.CurrentRevision.RevisionNumber);
        var listed = Assert.Single((await developer.GetFromJsonAsync<List<WorkItemSummaryDto>>(ItemsUrl))!);
        Assert.Equal((pm, past, true), (listed.Assignee, listed.DueDate, listed.IsOverdue));

        item = await ReadAsync(await AssignAsync(developer, item, null, null));

        Assert.Equal((null, null, false), (item.Assignee, item.DueDate, item.IsOverdue));
        var timeline = await developer.GetFromJsonAsync<List<TimelineEntryDto>>($"{ItemsUrl}/{item.Number}/timeline");
        Assert.Equal(
            [
                (TimelineEntryKind.DueDateChanged, "8 Jan 2026", null),
                (TimelineEntryKind.Assigned, null, "pm"),
                (TimelineEntryKind.DueDateChanged, "No due date", null),
                (TimelineEntryKind.Unassigned, null, "pm")
            ],
            timeline!.Skip(1).Select(e => (e.Kind, e.Reason, e.AssigneeName)));
        Assert.All(timeline!, e => Assert.Equal("developer", e.UserName));
    }

    [Theory]
    [InlineData(TrackerApiFactory.NotOnTheProject)]
    [InlineData(TrackerApiFactory.PmInB)]
    [InlineData(99)]
    public async Task Assign_ToSomeoneWhoIsNotAMember_Is400_AndChangesNothing(int userId)
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = await CreateAsync(client);

        var response = await AssignAsync(client, item, userId, new DateOnly(2027, 1, 8));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Only a member of the project can be the assignee.", await response.Content.ReadAsStringAsync());
        var stored = Assert.Single(StoredItems());
        Assert.Equal((null, null, item.RowVersion), (stored.AssigneeUserId, stored.DueDate, stored.RowVersion));
    }

    [Theory]
    [InlineData(ProjectRole.PM, true)]
    [InlineData(ProjectRole.BA, true)]
    [InlineData(ProjectRole.Developer, true)]
    [InlineData(ProjectRole.EndUser, false)]
    public async Task Assign_IsForAPmABaOrADeveloper_NotForTheReporterAsSuch(ProjectRole role, bool may)
    {
        _api.StaffProjectA((TrackerApiFactory.Pm, ProjectRole.PM), (TrackerApiFactory.NotOnTheProject, role));
        using var client = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        var item = await CreateAsync(client);

        var actions = await client.GetFromJsonAsync<WorkItemActionsDto>($"{ItemsUrl}/{item.Number}/actions");
        var response = await AssignAsync(client, item, TrackerApiFactory.NotOnTheProject, null);

        Assert.Equal(may, actions!.CanAssign);
        Assert.Equal(may ? HttpStatusCode.OK : HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData(TrackerApiFactory.Pm, 3)]
    [InlineData(TrackerApiFactory.Developer, 0)]
    public async Task List_GivesTheMovesThatTheItemsActionsGive_AndItsRowVersion(int userId, int moves)
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        using var client = _api.CreateClientFor(userId);
        var item = await ReadAsync(await SetTagsAsync(pm, await CreateAsync(pm), "ui"));

        var listed = Assert.Single((await client.GetFromJsonAsync<List<WorkItemSummaryDto>>(ItemsUrl))!);

        var actions = await client.GetFromJsonAsync<WorkItemActionsDto>($"{ItemsUrl}/{item.Number}/actions");
        Assert.Equal(moves, listed.Moves.Count);
        Assert.Equal(actions!.Moves, listed.Moves);
        Assert.Equal(item.RowVersion, listed.RowVersion);
    }

    [Fact]
    public async Task CreateAndEdit_InAnArchivedProject_AreRefused_UntilItIsRestored()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = await CreateAsync(client);

        await _api.AssertRefusedUntilRestoredAsync(
            () => client.PostAsJsonAsync(ItemsUrl, Request()), () => Assert.Single(StoredItems()));
        await _api.AssertRefusedUntilRestoredAsync(
            () => EditAsync(client, item), () => Assert.Equal("Export", StoredItems()[0].Title));
    }

    private static async Task<WorkItemDto> ReadAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<WorkItemDto>())!;
    }

    private Task<HttpResponseMessage> AssignAsync(
        HttpClient client, WorkItemDto item, int? assigneeUserId, DateOnly? dueDate) =>
        client.PutAsJsonAsync(
            $"{ItemsUrl}/{item.Number}/assignment",
            new AssignWorkItemRequest(item.RowVersion, assigneeUserId, dueDate));

    private static WorkItem NewBaseline(Project project, int number, int rank) => WorkItem.CreateBaseline(
        project,
        Tracker.Domain.WorkItems.WorkItemType.Requirement,
        number,
        rank,
        $"export-{number}",
        new WorkItemContent("Export", "", "Writes a file", []),
        [new("src/Export.cs", "The writer")],
        TrackerApiFactory.Pm,
        DateTime.UtcNow,
        out _)!;

    private static CreateWorkItemRequest Request() => new(WorkItemType.Requirement, null, "Export", "", "", []);

    private async Task<WorkItemDto> CreateAsync(
        HttpClient client,
        WorkItemType type = WorkItemType.Requirement,
        int? parentNumber = null,
        params string[] criteria)
    {
        var response = await client.PostAsJsonAsync(ItemsUrl, Request() with
        {
            Type = type,
            ParentNumber = parentNumber,
            AcceptanceCriteria = criteria.Select(text => new AcceptanceCriterionInput(null, text)).ToList()
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<WorkItemDto>())!;
    }

    private Task<HttpResponseMessage> EditAsync(
        HttpClient client, WorkItemDto item, params AcceptanceCriterionInput[] criteria) =>
        client.PutAsJsonAsync(
            $"{ItemsUrl}/{item.Number}", new EditWorkItemRequest(item.RowVersion, "Edited", "", "", criteria));

    private Task<HttpResponseMessage> SetTagsAsync(HttpClient client, WorkItemDto item, params string[] tags) =>
        client.PutAsJsonAsync(
            $"{ItemsUrl}/{item.Number}/tags", new SetWorkItemTagsRequest(item.RowVersion, tags));

    private List<WorkItem> StoredItems() => _api.Business(db =>
        db.WorkItems.IgnoreQueryFilters().Include(i => i.Revisions).OrderBy(i => i.Id).ToList());
}
