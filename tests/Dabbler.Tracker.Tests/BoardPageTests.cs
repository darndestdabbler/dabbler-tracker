using System.Net;
using AngleSharp.Dom;
using Bunit;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Shared.WorkItems;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class BoardPageTests : BunitContext, IAsyncLifetime
{
    private const string Items = "GET api/projects/7/items";

    private readonly FakeTrackerApi _api = new();
    private IRenderedComponent<MudPopoverProvider>? _popovers;

    public BoardPageTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;

        _api.Answer("GET api/projects/7", new ProjectDto(7, "Website", false, [ProjectRole.PM], [ProjectRole.PM], false));
        _api.Answer("GET api/projects/7/members", new List<ProjectMemberDto>
        {
            new(10, "Ann", "ann@example.test", [ProjectRole.PM]),
            new(11, "Bob", "bob@example.test", [ProjectRole.Developer])
        });
        _api.Answer(Items, new List<WorkItemSummaryDto>
        {
            Item(1, "REQ-1", WorkItemType.Requirement, WorkItemStage.Backlog, 1, "ui", "export"),
            Item(2, "REQ-2", WorkItemType.Requirement, WorkItemStage.Verify, 2) with { BlockedReason = "No test data" },
            Item(3, "TASK-3", WorkItemType.Task, WorkItemStage.Backlog, null) with { DeferredReason = "Next year" }
        });
    }

    private string Address => Services.GetRequiredService<NavigationManager>().Uri;

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services can only be disposed of asynchronously, and xUnit
    // would otherwise call Dispose alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void Board_HasOneColumnForEachStage_WithItsItems()
    {
        var page = RenderPage();

        var columns = page.FindAll(".board-column");
        Assert.Equal(
            ["Backlog (2)", "Clarify (0)", "Develop (0)", "Verify (1)", "Deploy (0)", "Done (0)", "Closed (0)"],
            columns.Select(column => column.QuerySelector("h2")!.TextContent));
        Assert.Equal(
            ["REQ-1 Item 1", "TASK-3 Item 3"], columns[0].QuerySelectorAll("a").Select(link => link.TextContent));
        Assert.Equal("/projects/7/items/2", columns[3].QuerySelector("a")!.GetAttribute("href"));
        Assert.Equal("Website", page.Find("h1").TextContent);
        Assert.Equal("/projects/7/items/new", page.Find("[data-testid=new-item]").GetAttribute("href"));
    }

    [Fact]
    public void ACard_ShowsItsTags_AndWhetherItIsBlockedOrDeferred()
    {
        var cards = RenderPage().FindAll("[data-testid=card]");

        Assert.Equal(["ui", "export"], Marks(cards[0], "tag"));
        Assert.Empty(Marks(cards[0], "blocked"));
        Assert.Contains("priority 1", cards[0].TextContent);
        Assert.Equal(["Deferred"], Marks(cards[1], "deferred"));
        Assert.DoesNotContain("priority", cards[1].TextContent);
        Assert.Equal(["Blocked"], Marks(cards[2], "blocked"));
        Assert.Equal("No test data", cards[2].QuerySelector("[data-testid=blocked]")!.GetAttribute("title"));
    }

    [Fact]
    public async Task List_ShowsTheSameItems_AsATable()
    {
        var page = RenderPage();

        await Button(page, "List").ClickAsync(new());

        Assert.Empty(page.FindAll("[data-testid=board]"));
        Assert.Equal(["REQ-1", "REQ-2", "TASK-3"], page.FindAll("tbody td:first-child").Select(cell => cell.TextContent));
        Assert.Equal("true", Button(page, "List").GetAttribute("aria-pressed"));

        await Button(page, "Board").ClickAsync(new());

        Assert.Single(page.FindAll("[data-testid=board]"));
        Assert.Equal("http://localhost/projects/7/board", Address);
    }

    [Theory]
    [InlineData("Show deferred", "?IncludeDeferred=True")]
    [InlineData("My submissions", "?Mine=True")]
    [InlineData("Assigned to me", "?AssignedToMe=True")]
    [InlineData("No assignee", "?Unassigned=True")]
    [InlineData("Overdue", "?Overdue=True")]
    [InlineData("Questions for me", "?QuestionsForMe=True")]
    [InlineData("No requirement", "?NoRequirement=True")]
    public async Task ASwitch_AsksTheApiAgain_UntilItIsTurnedOff(string label, string query)
    {
        var page = RenderPage();
        Assert.Equal(Items, _api.Requests[^1]);

        await Switch(page, label).ChangeAsync(true);

        Assert.Equal(Items + query, _api.Requests[^1]);
        Assert.EndsWith(query, Address);

        await Switch(page, label).ChangeAsync(false);

        Assert.Equal(Items, _api.Requests[^1]);
    }

    [Theory]
    [InlineData("", "[data-testid=card]")]
    [InlineData("?View=list", "[data-testid=list] tbody tr")]
    public void TheAssigneeAndTheDueDate_AreShown_AndOverdueIsSaidInWords(string query, string items)
    {
        _api.Answer(Items, new List<WorkItemSummaryDto>
        {
            Item(1, "REQ-1", WorkItemType.Requirement, WorkItemStage.Backlog, 1) with
            {
                Assignee = new(11, "Bob"), DueDate = new(2026, 1, 8), IsOverdue = true
            },
            Item(2, "REQ-2", WorkItemType.Requirement, WorkItemStage.Backlog, 2) with { DueDate = new(2027, 1, 8) },
            Item(3, "REQ-3", WorkItemType.Requirement, WorkItemStage.Backlog, 3)
        });

        var shown = RenderPage(query).FindAll(items);

        Assert.EndsWith("Bob", Assert.Single(Marks(shown[0], "assignee")));
        Assert.Equal(["Due 8 Jan 2026", "Due 8 Jan 2027"], shown.SelectMany(item => Marks(item, "due")));
        Assert.Equal(["Overdue"], Marks(shown[0], "overdue"));
        Assert.Empty(Marks(shown[1], "overdue"));
        Assert.DoesNotContain("Bob", shown[1].TextContent);
        Assert.Empty(Marks(shown[2], "due"));
    }

    [Fact]
    public async Task OnePersonsItems_AreAskedFor_AndKeptInTheAddress()
    {
        var page = RenderPage("?AssigneeUserId=10");
        var select = page.FindComponent<MudSelect<int?>>();
        Assert.Equal("Ann", select.Find("input").GetAttribute("value"));

        await page.InvokeAsync(() => select.Instance.ValueChanged.InvokeAsync(11));

        Assert.Equal(Items + "?AssigneeUserId=11", _api.Requests[^1]);
        Assert.EndsWith("?AssigneeUserId=11", Address);

        await page.InvokeAsync(() => select.Instance.ValueChanged.InvokeAsync(null));

        Assert.Equal(Items, _api.Requests[^1]);
    }

    [Fact]
    public async Task TheFilters_AreAskedOfTheApi_AndKeptInTheAddress()
    {
        var page = RenderPage();
        var selects = page.FindComponents<MudSelect<object>>();
        var ranks = page.FindComponents<MudNumericField<decimal?>>();

        await page.InvokeAsync(() => selects[0].Instance.ValueChanged.InvokeAsync(WorkItemType.Issue));
        await page.InvokeAsync(() => selects[1].Instance.ValueChanged.InvokeAsync(WorkItemStage.Verify));
        await page.InvokeAsync(() => ranks[0].Instance.ValueChanged.InvokeAsync(2m));
        await page.InvokeAsync(() => ranks[1].Instance.ValueChanged.InvokeAsync(5m));
        await page.InvokeAsync(() => page.FindComponents<MudTextField<string>>()
            .Single().Instance.ValueChanged.InvokeAsync("ui, export,"));

        Assert.Equal(
            Items + "?Type=Issue&Stage=Verify&PriorityFrom=2&PriorityTo=5&Tags=ui&Tags=export", _api.Requests[^1]);
        Assert.EndsWith("?Type=Issue&Stage=Verify&PriorityFrom=2&PriorityTo=5&Tags=ui&Tags=export", Address);
    }

    [Fact]
    public async Task OriginAndVerification_AreChosenByTheirLabels_AndKeptInTheAddress()
    {
        var page = RenderPage();

        await ChooseAsync("Origin", "Inferred");
        await ChooseAsync("Verification", "Not yet verified");

        Assert.Equal(Items + "?Origin=Inferred&Verification=NotYetVerified", _api.Requests[^1]);
        Assert.EndsWith("?Origin=Inferred&Verification=NotYetVerified", Address);

        async Task ChooseAsync(string label, string option)
        {
            var select = page.FindComponents<MudSelect<object>>().Single(s => s.Instance.Label == label);
            await page.InvokeAsync(select.Instance.OpenMenu);
            await _popovers!.WaitForElements(".mud-list-item").Single(o => o.TextContent.Trim() == option).ClickAsync(new());
        }
    }

    [Fact]
    public void AnAddressWithOriginAndVerification_FillsThemIn()
    {
        var page = RenderPage("?Origin=Inferred&Verification=ToRevise&NoRequirement=True");

        Assert.Equal(
            ["Origin: Inferred", "Verification: To revise"],
            page.FindAll("[role=search] .mud-chip").Select(chip => chip.TextContent.Trim()));
        Assert.True(Switch(page, "No requirement").HasAttribute("checked"));
        Assert.Equal(Items + "?Origin=Inferred&Verification=ToRevise&NoRequirement=True", _api.Requests[^1]);
    }

    [Fact]
    public void TheList_SaysWhereARequirementComesFrom_AndWhetherItIsVerified()
    {
        _api.Answer(Items, new List<WorkItemSummaryDto>
        {
            Item(1, "REQ-1", WorkItemType.Requirement, WorkItemStage.Backlog, 1) with { Origin = RequirementOrigin.Stated },
            Item(2, "REQ-2", WorkItemType.Requirement, WorkItemStage.Done, 2) with
            {
                Origin = RequirementOrigin.Inferred, Verification = RequirementVerification.ToRevise
            },
            Item(3, "ISS-3", WorkItemType.Issue, WorkItemStage.Backlog, 1)
        });

        Assert.Equal(
            ["Stated", "Inferred, to revise", ""],
            RenderPage("?View=list").FindAll("tbody td:nth-child(5)").Select(cell => cell.TextContent));
    }

    [Fact]
    public async Task AnAddressWithFilters_FillsThemIn_AndASwitchKeepsThem()
    {
        var page = RenderPage("?Type=Issue&PriorityTo=5&Tags=ui&Tags=export&View=list");

        // The panel names each filter it holds.
        Assert.Equal(
            ["Type: Issue", "Priority ≤ 5", "Has all of these tags (a, b): ui, export"],
            page.FindAll("[role=search] .mud-chip").Select(chip => chip.TextContent.Trim()));
        Assert.Single(page.FindAll("[data-testid=list]"));

        await Switch(page, "Show deferred").ChangeAsync(true);

        Assert.Equal(
            Items + "?Type=Issue&PriorityTo=5&Tags=ui&Tags=export&View=list&IncludeDeferred=True", _api.Requests[^1]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?View=list")]
    public void WithoutItems_ThePageSaysSo(string query)
    {
        _api.Answer(Items, new List<WorkItemSummaryDto>());

        Assert.Single(RenderPage(query).FindAll("[data-testid=no-items]"));
    }

    [Fact]
    public void WhenTheApiRefuses_ThePageShowsTheReason_AndNoItems()
    {
        _api.Refuse(Items, HttpStatusCode.BadRequest,
            new { errors = new { Stage = new[] { "The value 'Lost' is not valid for Stage." } } });

        var page = RenderPage("?Stage=Lost");

        Assert.Contains("'Lost' is not valid", page.Find("[data-testid=error]").TextContent);
        Assert.Empty(page.FindAll("[data-testid=board]"));
    }

    private IRenderedComponent<BoardPage> RenderPage(string query = "")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/projects/7/board" + query);
        _popovers = Render<MudPopoverProvider>();
        return Render<BoardPage>(parameters => parameters.Add(p => p.ProjectId, 7));
    }

    private static WorkItemSummaryDto Item(
        int number, string key, WorkItemType type, WorkItemStage stage, int? rank, params string[] tags) =>
        new(number, key, type, $"Item {number}", stage, null, null, rank, tags);

    private static IElement Button(IRenderedComponent<BoardPage> page, string label) =>
        page.FindAll("button").Single(button => button.TextContent.Trim() == label);

    private static IElement Switch(IRenderedComponent<BoardPage> page, string label) =>
        page.FindAll("label").Single(l => l.TextContent.Trim() == label).QuerySelector("input")!;

    private static IEnumerable<string> Marks(IElement card, string testId) =>
        card.QuerySelectorAll($"[data-testid={testId}]").Select(mark => mark.TextContent.Trim());
}
