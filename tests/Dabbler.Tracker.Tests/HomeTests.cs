using Bunit;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Data;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class HomeTests : BunitContext, IAsyncLifetime
{
    private const string Mine = "GET api/my-work";

    private static readonly DateTime Sent = new(2026, 12, 29, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Saved = new(2026, 12, 30, 14, 5, 0, DateTimeKind.Utc);
    private static readonly MyItemDto Export =
        new(7, "Website", 1, "REQ-1", "Export", WorkItemStage.Develop, new DateOnly(2026, 12, 28), true);
    private static readonly MyItemDto Crash = new(8, "Shop", 3, "ISS-3", "Crash", WorkItemStage.Clarify, null, false);
    private static readonly MyItemDto Import = new(8, "Shop", 2, "REQ-2", "Import", WorkItemStage.Done, null, false);

    private readonly FakeTrackerApi _api = new();

    public HomeTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;
        _api.Answer("GET api/me", new { Id = 10, Email = "ann@example.test" });
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void MyWork_NamesOfEachItem_TheProjectTheStageAndTheDueDate()
    {
        _api.Answer(Mine, new MyWorkDto(
            [Export, Crash], [Crash], [new(Export, "Which button?", "Bob", Sent)], []));

        var page = Render<Home>();

        Assert.Contains("ann@example.test", page.Find("[data-testid=api-user]").TextContent);
        Assert.Equal(
            ["REQ-1 Export|Website|Develop|Due 28 Dec 2026Overdue", "ISS-3 Crash|Shop|Clarify|"], Rows(page, "assigned"));
        Assert.Equal(["ISS-3 Crash|Shop|Clarify|"], Rows(page, "reported"));
        Assert.Equal(
            ["REQ-1 Export|Which button?|Bob, 29 Dec 2026, 09:00 UTC|Website|Develop|Due 28 Dec 2026Overdue"],
            Rows(page, "questions"));
        Assert.Equal(
            ["/projects/7/items/1", "/projects/8/items/3"],
            page.FindAll("[data-testid=assigned] a").Select(link => link.GetAttribute("href")));
    }

    [Fact]
    public void FinishedItems_AreShownOnRequest()
    {
        _api.Answer(Mine, new MyWorkDto([Import], [Crash, Import], [], []));
        var page = Render<Home>();
        Assert.Contains("There are none.", page.Find("[data-testid=assigned]").TextContent);
        Assert.Single(Rows(page, "reported"));

        page.Find("input[type=checkbox]").Change(true);

        Assert.Equal(["REQ-2 Import|Shop|Done|"], Rows(page, "assigned"));
        Assert.Equal(2, Rows(page, "reported").Count);
    }

    [Fact]
    public void MyForms_OpenToBeFilledIn_ThoseNotSubmittedFirst()
    {
        _api.Answer(Mine, new MyWorkDto([], [], [],
        [
            new(5, "Test REQ-1", 7, "Website", new(1, "REQ-1", "Export"), Sent, AssignmentState.Submitted, new(Saved, Saved)),
            new(4, "Questions", 7, "Website", new(1, "REQ-1", "Export"), Sent, AssignmentState.Draft, new(Saved, null)),
            new(3, "Survey", 8, "Shop", null, Sent, AssignmentState.NotOpened, null)
        ]));

        var page = Render<Home>();

        Assert.Equal(
            [
                "Questions|REQ-1 Export|Website|29 Dec 2026, 09:00 UTC|Draft, saved 30 Dec 2026, 14:05 UTC|Continue",
                "Survey||Shop|29 Dec 2026, 09:00 UTC|Not opened|Fill in",
                "Test REQ-1|REQ-1 Export|Website|29 Dec 2026, 09:00 UTC|Submitted 30 Dec 2026, 14:05 UTC|Open"
            ],
            Rows(page, "forms"));
        Assert.Equal(
            ["/assignments/4", "/assignments/3", "/assignments/5"],
            page.FindAll("[data-testid=forms] td:last-child a").Select(link => link.GetAttribute("href")));
    }

    [Fact]
    public void WithNothing_ThePageSaysSo()
    {
        _api.Answer(Mine, new MyWorkDto([], [], [], []));

        var page = Render<Home>();

        Assert.Empty(page.FindAll("table"));
        Assert.Contains("You were not asked", page.Find("[data-testid=forms]").TextContent);
    }

    [Fact]
    public void WhenTheApiIsDown_ThePageSaysSo()
    {
        _api.IsDown = true;

        Assert.Contains("cannot be reached", Render<Home>().Find("[data-testid=api-error]").TextContent);
    }

    private static List<string> Rows(IRenderedComponent<Home> page, string testId) => page
        .FindAll($"[data-testid={testId}] tbody tr")
        .Select(row => string.Join("|", row.Children.Select(cell =>
            string.Join(' ', cell.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))))
        .ToList();
}
