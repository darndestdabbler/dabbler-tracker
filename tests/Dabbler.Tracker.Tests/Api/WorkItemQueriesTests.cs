using System.Net;
using System.Net.Http.Json;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.EntityFrameworkCore;
using Xunit;
using ItemLinkType = Dabbler.Tracker.Domain.WorkItems.ItemLinkType;
using RequirementOrigin = Dabbler.Tracker.Shared.WorkItems.RequirementOrigin;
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

    [Theory]
    [InlineData("Text=QUOTED", "REQ-5")]
    [InlineData("Text=%20field%20", "REQ-5 ISS-6")]
    [InlineData("Text=field&Type=Issue", "ISS-6")]
    [InlineData("Text=REQ-2", "REQ-2")]
    [InlineData("Text=iss-3", "ISS-3")]
    [InlineData("Text=REQ-3", "")]
    [InlineData("Text=5", "REQ-5 ISS-6")]
    [InlineData("Text=ISS-4", "")]
    [InlineData("Text=ISS-4&IncludeDeferred=true", "ISS-4")]
    [InlineData("Text=50%25", "ISS-6")]
    [InlineData("Text=%25", "ISS-6")]
    [InlineData("Text=_", "")]
    [InlineData("Text=%20", "REQ-1 REQ-2 REQ-5 ISS-3 ISS-6")]
    public async Task List_ByText_ReturnsWhatHasItInItsTitle_OrAsItsKeyOrNumber(string query, string expected)
    {
        _api.Business(db =>
        {
            db.AddRange(
                NewItem(_api.ProjectA, WorkItemType.Requirement, 5, 3, "A quoted field may hold a comma"),
                NewItem(_api.ProjectA, WorkItemType.Issue, 6, 3, "Only 50% of a field is read"));
            return db.SaveChanges();
        });

        Assert.Equal(expected, await KeysAsync(TrackerApiFactory.Pm, query));
    }

    [Theory]
    [InlineData("Text=semicolon", "REQ-5")]
    [InlineData("Text=NEWLINE", "REQ-5")]
    [InlineData("Text=tab", "")]
    public async Task List_ByText_LooksInTheSummaryAndTheSpecification_AsTheyAreNow(string query, string expected)
    {
        _api.Business(db =>
        {
            var item = NewItem(_api.ProjectA, WorkItemType.Requirement, 5, 3, "Separators");
            item.Edit(new("Separators", "A tab splits", "Or a tab", []), TrackerApiFactory.Pm, DateTime.UtcNow);
            item.Edit(new("Separators", "A semicolon splits", "Or a newline", []), TrackerApiFactory.Pm, DateTime.UtcNow);
            db.Add(item);
            return db.SaveChanges();
        });

        Assert.Equal(expected, await KeysAsync(TrackerApiFactory.Pm, query));
    }

    [Fact]
    public async Task List_ByReporter_ReturnsWhatThatPersonReported()
    {
        Assert.Equal("ISS-3", await KeysAsync(TrackerApiFactory.Pm, $"ReporterUserId={TrackerApiFactory.Developer}"));
        Assert.Equal("", await KeysAsync(
            TrackerApiFactory.Pm, $"ReporterUserId={TrackerApiFactory.Developer}&Mine=true"));
    }

    [Theory]
    [InlineData("ReportedFrom=2020-03-10&ReportedTo=2020-03-10", "REQ-5")]
    [InlineData("ReportedTo=2020-03-11", "REQ-5 REQ-6")]
    [InlineData("ReportedTo=2020-03-09", "")]
    [InlineData("ReportedFrom=2020-03-11", "REQ-1 REQ-2 REQ-6 ISS-3")]
    [InlineData("ReportedTo=9999-12-31", "REQ-1 REQ-2 REQ-5 REQ-6 ISS-3")]
    [InlineData("ChangedFrom=2020-03-20&ChangedTo=2020-03-20", "REQ-5")]
    [InlineData("ChangedFrom=2020-03-25&ChangedTo=2020-03-25", "REQ-6")]
    [InlineData("ChangedTo=2020-03-24", "REQ-5")]
    [InlineData("ChangedFrom=2020-03-21", "REQ-1 REQ-2 REQ-6 ISS-3")]
    public async Task List_ByDates_ReturnsWhatWasReportedOrLastChangedOnThoseDays(string query, string expected)
    {
        AddOld();

        Assert.Equal(expected, await KeysAsync(TrackerApiFactory.Pm, query));
    }

    [Fact]
    public async Task List_OfMine_ReturnsWhatThePersonReported()
    {
        Assert.Equal("ISS-3", await KeysAsync(TrackerApiFactory.Developer, "Mine=true"));
        Assert.Equal("ISS-3 ISS-4", await KeysAsync(TrackerApiFactory.Developer, "Mine=true&IncludeDeferred=true"));
        Assert.Equal("REQ-1 REQ-2", await KeysAsync(TrackerApiFactory.Pm, "Mine=true"));
    }

    [Fact]
    public async Task List_AssignedToMe_ReturnsWhatThePersonIsToSeeTo()
    {
        AssignSome();

        Assert.Equal("REQ-1 ISS-3", await KeysAsync(TrackerApiFactory.Developer, "AssignedToMe=true"));
        Assert.Equal("REQ-2", await KeysAsync(TrackerApiFactory.Pm, "AssignedToMe=true"));
    }

    [Fact]
    public async Task List_ByAssignee_ReturnsWhatThatPersonIsToSeeTo()
    {
        AssignSome();

        Assert.Equal("REQ-1 ISS-3", await KeysAsync(TrackerApiFactory.Pm, $"AssigneeUserId={TrackerApiFactory.Developer}"));
        Assert.Equal("", await KeysAsync(TrackerApiFactory.Pm, $"AssigneeUserId={TrackerApiFactory.NotOnTheProject}"));
        Assert.Equal("", await KeysAsync(
            TrackerApiFactory.Pm, $"AssigneeUserId={TrackerApiFactory.Developer}&AssignedToMe=true"));
    }

    [Fact]
    public async Task List_Unassigned_ReturnsWhatHasNoAssignee()
    {
        AssignSome();

        Assert.Equal("ISS-4", await KeysAsync(TrackerApiFactory.Pm, "Unassigned=true&IncludeDeferred=true"));
    }

    [Fact]
    public async Task List_Overdue_ReturnsWhatIsPastItsDueDate_AndNotDoneOrClosed()
    {
        AddBaseline();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        Change(items =>
        {
            items[1].SetDueDate(today.AddDays(-1), TrackerApiFactory.Pm, DateTime.UtcNow);
            // A day ahead, so that midnight during the test changes nothing.
            items[2].SetDueDate(today.AddDays(1), TrackerApiFactory.Pm, DateTime.UtcNow);
            items[7].SetDueDate(today.AddDays(-1), TrackerApiFactory.Pm, DateTime.UtcNow);
            items[8].SetDueDate(today.AddDays(-1), TrackerApiFactory.Pm, DateTime.UtcNow);
        });

        Assert.Equal("REQ-1", await KeysAsync(TrackerApiFactory.Pm, "Overdue=true"));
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

    [Theory]
    [InlineData("Origin=Inferred", "REQ-5 REQ-6 REQ-7 REQ-8")]
    [InlineData("Origin=Stated", "REQ-1 REQ-2")]
    [InlineData("Verification=NotYetVerified", "REQ-5")]
    [InlineData("Verification=ToRevise", "REQ-6")]
    [InlineData("Verification=Verified", "REQ-7")]
    [InlineData("Origin=Stated&Verification=Verified", "")]
    public async Task List_ByOriginOrVerification_ReturnsTheRequirementsThatHaveIt(string query, string expected)
    {
        AddBaseline();

        Assert.Equal(expected, await KeysAsync(TrackerApiFactory.Pm, query));
    }

    [Fact]
    public async Task List_SaysTheOriginAndTheVerificationOfARequirement()
    {
        AddBaseline();
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var items = await client.GetFromJsonAsync<List<WorkItemSummaryDto>>(ItemsUrl);

        Assert.Equal(
            [
                ("REQ-1", RequirementOrigin.Stated, null),
                ("REQ-2", RequirementOrigin.Stated, null),
                ("REQ-5", RequirementOrigin.Inferred, RequirementVerification.NotYetVerified),
                ("REQ-6", RequirementOrigin.Inferred, RequirementVerification.ToRevise),
                ("REQ-7", RequirementOrigin.Inferred, RequirementVerification.Verified),
                ("REQ-8", RequirementOrigin.Inferred, null),
                ("ISS-3", null, null)
            ],
            items!.Select(i => (i.Key, i.Origin, i.Verification)));
    }

    [Fact]
    public async Task List_OfNoRequirement_ReturnsTheIssuesAndStatedRequirementsThatNameNone()
    {
        AddBaseline();
        Assert.Equal("REQ-1 REQ-2 ISS-3", await KeysAsync(TrackerApiFactory.Pm, "NoRequirement=true"));

        // Another kind of link names no requirement, and being named by a link does not count.
        Link(1, 2, ItemLinkType.Changes);
        Link(3, 5, ItemLinkType.RelatesTo);
        Assert.Equal("REQ-2 ISS-3", await KeysAsync(TrackerApiFactory.Pm, "NoRequirement=true"));

        Link(3, 5, ItemLinkType.Against);
        Assert.Equal("REQ-2", await KeysAsync(TrackerApiFactory.Pm, "NoRequirement=true"));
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
    [InlineData("Number", "REQ-1 REQ-2 ISS-3 REQ-5 REQ-6", "REQ-6 REQ-5 ISS-3 REQ-2 REQ-1")]
    [InlineData("Title", "REQ-5 ISS-3 REQ-1 REQ-2 REQ-6", "REQ-6 REQ-2 REQ-1 ISS-3 REQ-5")]
    [InlineData("Stage", "REQ-1 REQ-2 REQ-5 REQ-6 ISS-3", "ISS-3 REQ-1 REQ-2 REQ-5 REQ-6")]
    [InlineData("Priority", "REQ-1 ISS-3 REQ-2 REQ-5 REQ-6", "REQ-6 REQ-5 REQ-2 REQ-1 ISS-3")]
    [InlineData("DueDate", "REQ-2 REQ-1 REQ-5 REQ-6 ISS-3", "REQ-1 REQ-2 REQ-5 REQ-6 ISS-3")]
    public async Task List_IsSorted_InEitherDirection_WithWhatHasNoValueLast(
        string sort, string ascending, string descending)
    {
        AddOld();
        Change(items =>
        {
            items[1].SetDueDate(new(2027, 1, 9), TrackerApiFactory.Pm, DateTime.UtcNow);
            items[2].SetDueDate(new(2027, 1, 8), TrackerApiFactory.Pm, DateTime.UtcNow);
        });
        SetTitles((5, "a comma"), (3, "Be brief"));

        Assert.Equal(ascending, await KeysAsync(TrackerApiFactory.Pm, $"Sort={sort}"));
        Assert.Equal(descending, await KeysAsync(TrackerApiFactory.Pm, $"Sort={sort}&Descending=true"));
    }

    [Fact]
    public async Task List_ByLastChange_CountsTheEditsAndTheEvents()
    {
        AddOld();
        Change(items => items[3].Block("No answer", TrackerApiFactory.Pm, DateTime.UtcNow.AddMinutes(1)));
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var items = await client.GetFromJsonAsync<List<WorkItemSummaryDto>>($"{ItemsUrl}?Sort=LastChange");

        Assert.Equal(["REQ-5", "REQ-6"], items!.Take(2).Select(i => i.Key));
        Assert.Equal(
            [new DateTime(2020, 3, 20, 23, 59, 59), new DateTime(2020, 3, 25)],
            items!.Take(2).Select(i => i.LastChangedAtUtc));
        Assert.Equal("ISS-3", items![^1].Key);
        Assert.StartsWith("ISS-3 ", await KeysAsync(TrackerApiFactory.Pm, "Sort=LastChange&Descending=true"));
    }

    [Fact]
    public async Task List_ByAssignee_IsSortedByName()
    {
        AssignSome();
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var items = await client.GetFromJsonAsync<List<WorkItemSummaryDto>>(
            $"{ItemsUrl}?Sort=Assignee&IncludeDeferred=true");

        var names = items!.Select(i => i.Assignee?.Name).ToList();
        Assert.Null(names[^1]);
        Assert.Equal(names[..^1].Order(StringComparer.OrdinalIgnoreCase), names[..^1]);
        Assert.Equal(2, names[..^1].Distinct().Count());
    }

    [Theory]
    [InlineData("PageSize=2", "REQ-1 REQ-2")]
    [InlineData("PageSize=2&Page=2", "ISS-3")]
    [InlineData("PageSize=2&Page=3", "")]
    [InlineData("PageSize=2&Sort=Number&Descending=true", "ISS-3 REQ-2")]
    [InlineData("Page=2", "REQ-1 REQ-2 ISS-3")]
    [InlineData("PageSize=1&Page=2&Type=Requirement", "REQ-2", "2")]
    public async Task List_GivesAPage_AndSaysHowManyMatch(string query, string expected, string total = "3")
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var response = await client.GetAsync($"{ItemsUrl}?{query}");

        var items = await response.Content.ReadFromJsonAsync<List<WorkItemSummaryDto>>();
        Assert.Equal(expected, string.Join(" ", items!.Select(i => i.Key)));
        Assert.Equal([total], response.Headers.GetValues(ApiHeaders.TotalCount));
    }

    [Theory]
    [InlineData("Type=Epic")]
    [InlineData("Stage=99")]
    [InlineData("Origin=Guessed")]
    [InlineData("Verification=99")]
    [InlineData("PriorityFrom=1.5")]
    [InlineData("AssigneeUserId=Ann")]
    [InlineData("ReporterUserId=Ann")]
    [InlineData("Sort=Reporter")]
    [InlineData("Page=0&PageSize=2")]
    [InlineData("PageSize=0")]
    [InlineData("PageSize=201")]
    [InlineData("ReportedFrom=yesterday")]
    [InlineData("ChangedTo=2020-02-30")]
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

    /// <summary>
    /// REQ-5 to REQ-8 in project A, inferred: REQ-5 is as it was imported, REQ-6
    /// was edited after it was confirmed, REQ-7 is confirmed, and REQ-8 is closed.
    /// </summary>
    private void AddBaseline() => _api.Business(db =>
    {
        var items = Enumerable.Range(5, 4).Select(number => WorkItem.CreateBaseline(
            _api.ProjectA,
            WorkItemType.Requirement,
            number,
            number,
            $"item-{number}",
            new WorkItemContent($"Item {number}", "", "", []),
            [new("src/Export.cs", "")],
            TrackerApiFactory.Pm,
            DateTime.UtcNow,
            out _)!).ToList();
        items[1].Confirm(TrackerApiFactory.Pm, DateTime.UtcNow);
        items[1].Edit(new WorkItemContent("Item 6", "", "More", []), TrackerApiFactory.Pm, DateTime.UtcNow);
        items[2].Confirm(TrackerApiFactory.Pm, DateTime.UtcNow);
        items[3].MarkNotIntended(_api.ProjectA, 9, 9, TrackerApiFactory.Pm, DateTime.UtcNow, out _);
        db.AddRange(items);
        return db.SaveChanges();
    });

    /// <summary>
    /// REQ-5, reported at the end of 10 March 2020 and edited on the 20th, and
    /// REQ-6, reported at the start of the 11th and blocked on the 25th.
    /// </summary>
    private void AddOld() => _api.Business(db =>
    {
        var edited = NewItem(_api.ProjectA, WorkItemType.Requirement, 5, 3, "Item 5",
            createdAtUtc: new(2020, 3, 10, 23, 59, 59, DateTimeKind.Utc));
        edited.Edit(new("Item 5", "", "More", []), TrackerApiFactory.Pm, new(2020, 3, 20, 23, 59, 59, DateTimeKind.Utc));
        var blocked = NewItem(_api.ProjectA, WorkItemType.Requirement, 6, 4, "Item 6",
            createdAtUtc: new(2020, 3, 11, 0, 0, 0, DateTimeKind.Utc));
        blocked.Block("No test data", TrackerApiFactory.Pm, new(2020, 3, 25, 0, 0, 0, DateTimeKind.Utc));
        db.AddRange(edited, blocked);
        return db.SaveChanges();
    });

    /// <summary>REQ-1 and ISS-3 to the developer, and REQ-2 to the PM.</summary>
    private void AssignSome()
    {
        var members = _api.Business(db => db.ProjectMembers.IgnoreQueryFilters()
            .Where(m => m.ProjectId == _api.ProjectA.Id).ToDictionary(m => m.UserId));
        Change(items =>
        {
            items[1].Assign(members[TrackerApiFactory.Developer], TrackerApiFactory.Pm, DateTime.UtcNow);
            items[2].Assign(members[TrackerApiFactory.Pm], TrackerApiFactory.Pm, DateTime.UtcNow);
            items[3].Assign(members[TrackerApiFactory.Developer], TrackerApiFactory.Pm, DateTime.UtcNow);
        });
    }

    /// <summary>Changes project A's items, which it gets by number.</summary>
    private void Change(Action<Dictionary<int, WorkItem>> change) => _api.Business(db =>
    {
        change(db.WorkItems.IgnoreQueryFilters().Where(i => i.ProjectId == _api.ProjectA.Id).ToDictionary(i => i.Number));
        return db.SaveChanges();
    });

    /// <summary>Gives these items of project A other titles, and leaves their history as it is.</summary>
    private void SetTitles(params (int Number, string Title)[] titles) => _api.Business(db =>
    {
        foreach (var (number, title) in titles)
        {
            db.WorkItems.IgnoreQueryFilters().Where(i => i.ProjectId == _api.ProjectA.Id && i.Number == number)
                .ExecuteUpdate(set => set.SetProperty(i => i.Title, title));
        }

        return 0;
    });

    private void Link(int source, int target, ItemLinkType type) => _api.Business(db =>
    {
        var items = db.WorkItems.IgnoreQueryFilters().Where(i => i.ProjectId == _api.ProjectA.Id).ToList();
        db.Add(ItemLink.Create(
            items.Single(i => i.Number == source), items.Single(i => i.Number == target),
            type, TrackerApiFactory.Pm, DateTime.UtcNow, out _)!);
        return db.SaveChanges();
    });

    private static WorkItem NewItem(
        Project project, WorkItemType type, int number, int rank, int reporterUserId, params string[] tags)
    {
        var item = NewItem(project, type, number, rank, $"Item {number}", reporterUserId);
        item.SetTags(tags);
        return item;
    }

    private static WorkItem NewItem(
        Project project, WorkItemType type, int number, int rank, string title,
        int reporterUserId = TrackerApiFactory.Pm, DateTime? createdAtUtc = null) =>
        WorkItem.Create(
            project,
            type,
            number,
            rank,
            parent: null,
            new WorkItemContent(title, "", "", []),
            reporterUserId,
            createdAtUtc ?? DateTime.UtcNow,
            out _)!;
}
