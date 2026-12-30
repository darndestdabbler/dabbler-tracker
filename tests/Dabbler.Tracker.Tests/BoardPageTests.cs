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
    private const string Transition = "POST api/projects/7/items/1/transition";

    private readonly FakeTrackerApi _api = new();
    private IRenderedComponent<MudPopoverProvider>? _popovers;
    private IRenderedComponent<MudDialogProvider>? _dialogs;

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
        AnswerItems(
        [
            Item(1, "REQ-1", WorkItemType.Requirement, WorkItemStage.Backlog, 1, "ui", "export"),
            Item(2, "REQ-2", WorkItemType.Requirement, WorkItemStage.Verify, 2) with { BlockedReason = "No test data" },
            Item(3, "TASK-3", WorkItemType.Task, WorkItemStage.Backlog, null) with { DeferredReason = "Next year" }
        ]);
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
        AnswerItems(
        [
            Item(1, "REQ-1", WorkItemType.Requirement, WorkItemStage.Backlog, 1) with
            {
                Assignee = new(11, "Bob"), DueDate = new(2026, 1, 8), IsOverdue = true
            },
            Item(2, "REQ-2", WorkItemType.Requirement, WorkItemStage.Backlog, 2) with { DueDate = new(2027, 1, 8) },
            Item(3, "REQ-3", WorkItemType.Requirement, WorkItemStage.Backlog, 3)
        ]);

        var shown = RenderPage(query).FindAll(items);

        Assert.EndsWith("Bob", Assert.Single(Marks(shown[0], "assignee")));
        Assert.Equal(["Due 8 Jan 2026", "Due 8 Jan 2027"], shown.SelectMany(item => Marks(item, "due")));
        Assert.Equal(["Overdue"], Marks(shown[0], "overdue"));
        Assert.Empty(Marks(shown[1], "overdue"));
        Assert.DoesNotContain("Bob", shown[1].TextContent);
        Assert.Empty(Marks(shown[2], "due"));
    }

    [Fact]
    public async Task ASearch_IsAskedOfTheApi_AndKeptInTheAddress_UntilItIsBlank()
    {
        var page = RenderPage("?Text=slow&Stage=Verify");
        Assert.Equal("slow", page.Find("#search-text").GetAttribute("value"));

        await TypeAsync("quoted field");

        Assert.Equal(Items + "?Text=quoted%20field&Stage=Verify", _api.Requests[^1]);
        Assert.EndsWith("?Text=quoted%20field&Stage=Verify", Address);

        await TypeAsync(" ");

        Assert.Equal(Items + "?Stage=Verify", _api.Requests[^1]);

        Task TypeAsync(string text) => page.InvokeAsync(() => page.FindComponents<MudTextField<string>>()
            .Single(field => field.Instance.Label?.StartsWith("Search") == true).Instance.ValueChanged.InvokeAsync(text));
    }

    [Theory]
    [InlineData("Reported from", "ReportedFrom")]
    [InlineData("Reported to", "ReportedTo")]
    [InlineData("Last changed from", "ChangedFrom")]
    [InlineData("Last changed to", "ChangedTo")]
    public async Task ADate_IsAskedOfTheApi_AndKeptInTheAddress(string label, string name)
    {
        var page = RenderPage($"?{name}=2027-01-08");
        Assert.Equal(label, page.Find($"label[for={name}]").TextContent);
        Assert.Equal("2027-01-08", page.Find($"#{name}").GetAttribute("value"));

        await page.Find($"#{name}").ChangeAsync("2027-01-09");

        Assert.Equal($"{Items}?{name}=2027-01-09", _api.Requests[^1]);
        Assert.EndsWith($"?{name}=2027-01-09", Address);

        await page.Find($"#{name}").ChangeAsync("");

        Assert.Equal(Items, _api.Requests[^1]);
    }

    [Theory]
    [InlineData("Assigned to", "AssigneeUserId")]
    [InlineData("Reported by", "ReporterUserId")]
    public async Task OnePersonsItems_AreAskedFor_AndKeptInTheAddress(string label, string name)
    {
        var page = RenderPage($"?{name}=10");
        var select = page.FindComponents<MudSelect<int?>>().Single(s => s.Instance.Label == label);
        Assert.Equal("Ann", select.Find("input").GetAttribute("value"));

        await page.InvokeAsync(() => select.Instance.ValueChanged.InvokeAsync(11));

        Assert.Equal($"{Items}?{name}=11", _api.Requests[^1]);
        Assert.EndsWith($"?{name}=11", Address);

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
            .Single(field => field.Instance.Label?.Contains("tags") == true).Instance.ValueChanged.InvokeAsync("ui, export,"));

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
        AnswerItems(
        [
            Item(1, "REQ-1", WorkItemType.Requirement, WorkItemStage.Backlog, 1) with { Origin = RequirementOrigin.Stated },
            Item(2, "REQ-2", WorkItemType.Requirement, WorkItemStage.Done, 2) with
            {
                Origin = RequirementOrigin.Inferred, Verification = RequirementVerification.ToRevise
            },
            Item(3, "ISS-3", WorkItemType.Issue, WorkItemStage.Backlog, 1)
        ]);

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
            Items + "?Type=Issue&PriorityTo=5&Tags=ui&Tags=export&View=list&IncludeDeferred=True&PageSize=50", _api.Requests[^1]);
    }

    [Fact]
    public async Task AHeading_SortsTheListByItsColumn_AndTheOtherWayWhenChosenAgain()
    {
        var page = RenderPage("?View=list&Page=2");
        Assert.Empty(page.FindAll("th[aria-sort]"));

        await Button(page, "Due date").ClickAsync(new());

        Assert.EndsWith("?View=list&Sort=DueDate", Address);
        Assert.Equal(Items + "?View=list&Sort=DueDate&PageSize=50", _api.Requests[^1]);
        Assert.Equal(("Due date", "ascending"), SortedBy());

        await Button(page, "Due date").ClickAsync(new());

        Assert.Equal(Items + "?View=list&Sort=DueDate&Descending=True&PageSize=50", _api.Requests[^1]);
        Assert.Equal(("Due date", "descending"), SortedBy());

        await Button(page, "Title").ClickAsync(new());

        Assert.Equal(Items + "?View=list&Sort=Title&PageSize=50", _api.Requests[^1]);
        Assert.Equal(("Title", "ascending"), SortedBy());

        await Button(page, "Board").ClickAsync(new());

        Assert.Equal(Items, _api.Requests[^1]);

        (string, string?) SortedBy()
        {
            var heading = Assert.Single(page.FindAll("th[aria-sort]"));
            return (heading.TextContent.Trim(), heading.GetAttribute("aria-sort"));
        }
    }

    [Theory]
    [InlineData("Item", "Number")]
    [InlineData("Title", "Title")]
    [InlineData("Stage", "Stage")]
    [InlineData("Priority", "Priority")]
    [InlineData("Assignee", "Assignee")]
    [InlineData("Due date", "DueDate")]
    [InlineData("Last change", "LastChange")]
    public async Task EachColumnThatCanBeSorted_HasSuchAHeading(string heading, string sort)
    {
        var page = RenderPage("?View=list");

        await Button(page, heading).ClickAsync(new());

        Assert.EndsWith($"&Sort={sort}", Address);
    }

    [Fact]
    public void TheList_SaysWhenEachItemLastChanged()
    {
        AnswerItems(
        [
            Item(1, "REQ-1", WorkItemType.Requirement, WorkItemStage.Backlog, 1) with { LastChangedAtUtc = new(2027, 1, 8) }
        ]);

        Assert.Equal("8 Jan 2027", RenderPage("?View=list").Find("tbody td:nth-child(9)").TextContent);
    }

    [Fact]
    public async Task TheList_ShowsAPageAtATime_WithTheNumberFound_AndAFilterGoesBackToTheFirst()
    {
        _api.AnswerPage(Items, [Item(51, "REQ-51", WorkItemType.Requirement, WorkItemStage.Backlog, 51)], 120);
        var page = RenderPage("?View=list&Page=2");

        Assert.Equal("120 items found", page.Find("[data-testid=found]").TextContent);
        Assert.Equal(Items + "?View=list&Page=2&PageSize=50", _api.Requests[^1]);
        Assert.Equal("2", page.Find(".mud-pagination [aria-current=page], .mud-pagination [aria-current=true]").TextContent.Trim());

        await Button(page, "3").ClickAsync(new());

        Assert.EndsWith("?View=list&Page=3", Address);
        Assert.Equal(Items + "?View=list&Page=3&PageSize=50", _api.Requests[^1]);

        await Switch(page, "Overdue").ChangeAsync(true);

        Assert.EndsWith("?View=list&Overdue=True", Address);
    }

    [Fact]
    public void AListOfOnePage_HasNoPagesToChoose()
    {
        var page = RenderPage("?View=list");

        Assert.Equal("3 items found", page.Find("[data-testid=found]").TextContent);
        Assert.Empty(page.FindComponents<MudPagination>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("?View=list")]
    public void WithoutItems_ThePageSaysSo(string query)
    {
        AnswerItems([]);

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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACard_GoesToAnotherStage_WhenItIsDragged_OrByItsMenu(bool isDragged)
    {
        AnswerItems([Movable(new WorkItemMoveDto(WorkItemStage.Clarify, false))]);
        var page = RenderPage();
        _api.Answer(Transition);
        AnswerItems([Movable() with { Stage = WorkItemStage.Clarify }]);

        await (isDragged ? DragAsync(page, WorkItemStage.Clarify) : ChooseAsync(page, WorkItemStage.Clarify));

        page.WaitForAssertion(() => Assert.Equal("REQ-1 is now in Clarify.", page.Find("[data-testid=moved]").TextContent));
        Assert.Equal(Transition + " {\"rowVersion\":4,\"to\":\"Clarify\",\"resolution\":null,\"reason\":null}", Assert.Single(Moves));
        Assert.Equal(Items, _api.Requests[^1]);
        Assert.Equal("Clarify", StageOfTheCard(page));
    }

    [Fact]
    public async Task AColumnTheItemCannotGoTo_DoesNotTakeItsCard()
    {
        AnswerItems([Movable(new WorkItemMoveDto(WorkItemStage.Clarify, false))]);
        var page = RenderPage();

        await page.Find(".mud-drop-item").DragStartAsync(new());

        Assert.Equal("stage-Clarify", Assert.Single(page.FindAll(".board-can-drop")).GetAttribute("aria-labelledby"));

        await Column(page, WorkItemStage.Verify).DropAsync(new());

        Assert.Empty(Moves);
        Assert.Equal("Backlog", StageOfTheCard(page));
    }

    [Fact]
    public void ACardWithoutAMove_IsNotDragged_AndHasNoMenu()
    {
        AnswerItems([Movable()]);

        var page = RenderPage();

        Assert.Equal("false", page.Find(".mud-drop-item").GetAttribute("draggable"));
        Assert.Empty(page.FindAll("[data-testid=move-to]"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMoveThatNeedsAReason_AsksForItFirst_AndCanBeCalledOff(bool isDragged)
    {
        AnswerItems([Movable(new WorkItemMoveDto(WorkItemStage.Develop, true))]);
        var page = RenderPage();
        _api.Answer(Transition);
        Task Move() => isDragged ? DragAsync(page, WorkItemStage.Develop) : ChooseAsync(page, WorkItemStage.Develop);

        var move = Move();
        _dialogs!.WaitForElement("[data-testid=move-form]");
        Assert.Contains("Move REQ-1 to Develop", _dialogs!.Markup);
        await _dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "Cancel").ClickAsync(new());
        await move;

        Assert.Empty(Moves);
        Assert.Equal("Backlog", StageOfTheCard(page));

        move = Move();
        _dialogs.WaitForElement("#move-reason").Input("A clear bug");
        await _dialogs!.Find("[data-testid=move-form]").SubmitAsync();
        await move;

        page.WaitForAssertion(() => Assert.EndsWith(
            "\"to\":\"Develop\",\"resolution\":null,\"reason\":\"A clear bug\"}", Assert.Single(Moves)));
    }

    [Fact]
    public async Task ADragToClosed_AsksForTheResolution()
    {
        AnswerItems([Movable(new WorkItemMoveDto(WorkItemStage.Closed, false))]);
        var page = RenderPage();
        _api.Answer(Transition);

        var move = DragAsync(page, WorkItemStage.Closed);
        _dialogs!.WaitForElement("[data-testid=move-form]");
        var resolution = _dialogs!.FindComponent<MudSelect<WorkItemResolution?>>();
        await page.InvokeAsync(() => resolution.Instance.ValueChanged.InvokeAsync(WorkItemResolution.WontDo));
        await _dialogs!.Find("[data-testid=move-form]").SubmitAsync();
        await move;

        page.WaitForAssertion(() => Assert.EndsWith(
            "\"to\":\"Closed\",\"resolution\":\"WontDo\",\"reason\":null}", Assert.Single(Moves)));
    }

    [Fact]
    public async Task AMoveThatTheApiRefuses_PutsTheCardBack_AndSaysWhy()
    {
        AnswerItems([Movable(new WorkItemMoveDto(WorkItemStage.Clarify, false))]);
        var page = RenderPage();
        _api.Refuse(Transition, HttpStatusCode.Conflict, new { detail = "The item was changed elsewhere." });

        await DragAsync(page, WorkItemStage.Clarify);

        page.WaitForAssertion(() => Assert.Equal(
            "REQ-1 was not moved. The item was changed elsewhere.", page.Find("[data-testid=move-error]").TextContent.Trim()));
        Assert.Equal("Backlog", StageOfTheCard(page));
        Assert.Equal(Items, _api.Requests[^1]);
        Assert.Equal("true", page.Find(".mud-drop-item").GetAttribute("draggable"));
    }

    private List<string> Moves => _api.Requests.Where(request => request.StartsWith(Transition)).ToList();

    /// <summary>A requirement in Backlog, with the moves the person may make on it.</summary>
    private static WorkItemSummaryDto Movable(params WorkItemMoveDto[] moves) =>
        Item(1, "REQ-1", WorkItemType.Requirement, WorkItemStage.Backlog, 1) with { Moves = moves };

    private static async Task DragAsync(IRenderedComponent<BoardPage> page, WorkItemStage to)
    {
        await page.Find(".mud-drop-item").DragStartAsync(new());
        await Column(page, to).DropAsync(new());
    }

    private async Task ChooseAsync(IRenderedComponent<BoardPage> page, WorkItemStage to)
    {
        await page.Find("[aria-label='Move to another stage: REQ-1']").ClickAsync(new());
        await _popovers!.WaitForElements(".mud-menu-item").Single(o => o.TextContent.Trim() == to.ToString()).ClickAsync(new());
    }

    private static IElement Column(IRenderedComponent<BoardPage> page, WorkItemStage stage) =>
        page.Find($".board-column[aria-labelledby=stage-{stage}]");

    private static string? StageOfTheCard(IRenderedComponent<BoardPage> page) =>
        page.Find("[data-testid=card]").Closest(".board-column")!.GetAttribute("identifier");

    private IRenderedComponent<BoardPage> RenderPage(string query = "")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/projects/7/board" + query);
        _popovers = Render<MudPopoverProvider>();
        _dialogs = Render<MudDialogProvider>();
        return Render<BoardPage>(parameters => parameters.Add(p => p.ProjectId, 7));
    }

    private void AnswerItems(List<WorkItemSummaryDto> items) => _api.AnswerPage(Items, items, items.Count);

    private static WorkItemSummaryDto Item(
        int number, string key, WorkItemType type, WorkItemStage stage, int? rank, params string[] tags) =>
        new(number, key, type, $"Item {number}", stage, null, null, rank, tags, RowVersion: 4, Moves: []);

    private static IElement Button(IRenderedComponent<BoardPage> page, string label) =>
        page.FindAll("button").Single(button => button.TextContent.Trim() == label);

    private static IElement Switch(IRenderedComponent<BoardPage> page, string label) =>
        page.FindAll("label").Single(l => l.TextContent.Trim() == label).QuerySelector("input")!;

    private static IEnumerable<string> Marks(IElement card, string testId) =>
        card.QuerySelectorAll($"[data-testid={testId}]").Select(mark => mark.TextContent.Trim());
}
