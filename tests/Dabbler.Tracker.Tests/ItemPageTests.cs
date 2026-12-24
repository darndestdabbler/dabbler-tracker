using Bunit;
using Dabbler.Tracker.Shared.Attachments;
using Dabbler.Tracker.Shared.WorkItems;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Data;
using Dabbler.Tracker.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class ItemPageTests : BunitContext, IAsyncLifetime
{
    private static readonly DateTime Morning = new(2026, 12, 24, 9, 5, 0, DateTimeKind.Utc);

    private static readonly WorkItemDto Requirement = new(
        12, "REQ-12", WorkItemType.Requirement, "Export", WorkItemStage.Clarify, null, null, null, 3,
        ["ui", "export"], null, 10, 4,
        new WorkItemRevisionDto(
            2,
            "Save the list as a file",
            "## Why\n\n**All** rows <script>alert(1)</script>",
            [new(Guid.NewGuid(), "Opens in Excel"), new(Guid.NewGuid(), "Has a header")],
            10,
            Morning));

    private readonly FakeTrackerApi _api = new();
    private readonly List<AttachmentDto> _attachments = [];

    public ItemPageTests()
    {
        Services.AddMudServices();
        Services.AddSingleton<MarkdownService>();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services can only be disposed of asynchronously, and xUnit
    // would otherwise call Dispose alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void TheItem_IsShown_WithItsTagsAndCurrentRevision()
    {
        var page = RenderPage(Requirement);

        Assert.Equal("REQ-12 Export", page.Find("h1").TextContent);
        Assert.Equal("Requirement · Clarify · Priority 3", Text(page, "facts"));
        Assert.Equal(["ui", "export"], page.FindAll("[data-testid=tag]").Select(tag => tag.TextContent.Trim()));
        Assert.Equal("Save the list as a file", Text(page, "summary"));
        Assert.Equal(
            ["Opens in Excel", "Has a header"],
            page.FindAll("[data-testid=criteria] li").Select(criterion => criterion.TextContent));
        Assert.Equal("Revision 2, 24 Dec 2026, 09:05 UTC", Text(page, "revision"));
        Assert.Empty(page.FindAll("[data-testid=blocked], [data-testid=deferred], [data-testid=parent]"));
    }

    [Fact]
    public void TheSpecification_IsRenderedAsMarkdown_WithoutRawHtml()
    {
        var specification = RenderPage(Requirement).Find("[data-testid=specification]");

        Assert.Equal("Why", specification.QuerySelector("h2")!.TextContent);
        Assert.Equal("All", specification.QuerySelector("strong")!.TextContent);
        Assert.Null(specification.QuerySelector("script"));
    }

    [Fact]
    public void TheHistory_SaysWhoDidWhat_WhenAndWhy()
    {
        var page = RenderPage(
            Requirement,
            new(WorkItemEventKind.Created, 10, "Ann", Morning, null, null, null),
            new(WorkItemEventKind.Transitioned, 11, "Bob", Morning.AddHours(1), "Asked for often",
                WorkItemStage.Backlog, WorkItemStage.Clarify));

        Assert.Equal(
            [
                "24 Dec 2026, 09:05 UTC|Ann|Created|",
                "24 Dec 2026, 10:05 UTC|Bob|Moved from Backlog to Clarify|Asked for often"
            ],
            page.FindAll("[data-testid=history] tbody tr")
                .Select(row => string.Join('|', row.Children.Select(cell => cell.TextContent))));
    }

    [Fact]
    public void ABlockedAndDeferredTask_SaysWhy_AndLinksToItsParent()
    {
        var page = RenderPage(Requirement with
        {
            Type = WorkItemType.Task,
            PriorityRank = null,
            ParentNumber = 3,
            BlockedReason = "No test data",
            DeferredReason = "Next year"
        });

        Assert.Equal("Task · Clarify", Text(page, "facts"));
        Assert.Contains("No test data", Text(page, "blocked"));
        Assert.Contains("Next year", Text(page, "deferred"));
        Assert.Equal("/projects/7/items/3", page.Find("[data-testid=parent]").GetAttribute("href"));
    }

    [Theory]
    [InlineData(WorkItemResolution.WontDo, "won't do")]
    [InlineData(WorkItemResolution.CannotReproduce, "cannot reproduce")]
    [InlineData(WorkItemResolution.Duplicate, "duplicate")]
    public void AClosedItem_SaysHowItWasResolved(WorkItemResolution resolution, string expected)
    {
        var page = RenderPage(Requirement with { Stage = WorkItemStage.Closed, Resolution = resolution });

        Assert.Equal($"Requirement · Closed: {expected} · Priority 3", Text(page, "facts"));
    }

    [Fact]
    public void TheAttachments_AreLinksThatDownloadThem()
    {
        _attachments.Add(new(4, "screen.png", "image/png", 1_600_000, ""));
        _attachments.Add(new(5, "intake.form.json", "application/json", 1025, ""));

        var page = RenderPage(Requirement);

        Assert.Equal(
            [
                "/projects/7/items/12/attachments/4|screen.png|screen.png (1.5 MB)",
                "/projects/7/items/12/attachments/5|intake.form.json|intake.form.json (2 KB)"
            ],
            page.FindAll("[data-testid=attachments] li").Select(file => string.Join('|',
                file.QuerySelector("a")!.GetAttribute("href"),
                file.QuerySelector("a")!.GetAttribute("download"),
                string.Join(' ', file.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))));
    }

    [Fact]
    public void WithoutAttachments_ThereIsNoListOfThem() =>
        Assert.Empty(RenderPage(Requirement).FindAll("[data-testid=attachments]"));

    [Fact]
    public void AnotherItemsNumber_ShowsThatItem()
    {
        var page = RenderPage(Requirement);
        Answer(Requirement with { Number = 13, Key = "REQ-13" });

        page.Render(parameters => parameters.Add(p => p.Number, 13));

        Assert.Equal("REQ-13 Export", page.Find("h1").TextContent);
    }

    [Fact]
    public void AnItemTheApiRefuses_ShowsOnlyTheReason()
    {
        var page = Render<ItemPage>(parameters => parameters.Add(p => p.ProjectId, 7).Add(p => p.Number, 99));

        Assert.Contains("not found", Text(page, "error"));
        Assert.Empty(page.FindAll("h1"));
    }

    private IRenderedComponent<ItemPage> RenderPage(WorkItemDto item, params WorkItemEventDto[] events)
    {
        Answer(item, events);
        return Render<ItemPage>(parameters => parameters.Add(p => p.ProjectId, 7).Add(p => p.Number, item.Number));
    }

    private void Answer(WorkItemDto item, params WorkItemEventDto[] events)
    {
        _api.Answer($"GET api/projects/7/items/{item.Number}", item);
        _api.Answer($"GET api/projects/7/items/{item.Number}/events", events);
        _api.Answer($"GET api/projects/7/items/{item.Number}/attachments", _attachments);
    }

    private static string Text(IRenderedComponent<ItemPage> page, string testId) =>
        page.Find($"[data-testid={testId}]").TextContent.Trim();
}
