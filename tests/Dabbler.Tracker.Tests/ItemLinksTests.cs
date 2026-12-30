using System.Net;
using AngleSharp.Dom;
using Bunit;
using Dabbler.Tracker.Shared.WorkItems;
using Dabbler.Tracker.Web.Components.Shared;
using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

/// <summary>The links of item 12 in project 7, where the dialog finds ISS-2.</summary>
public sealed class ItemLinksTests : BunitContext, IAsyncLifetime
{
    private const string Links = "api/projects/7/items/12/links";

    private readonly FakeTrackerApi _api = new();
    private readonly List<ItemLinkDto> _links = [];
    private readonly IRenderedComponent<MudDialogProvider> _dialogs;

    public ItemLinksTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;
        Render<MudPopoverProvider>();
        _dialogs = Render<MudDialogProvider>();

        _api.Answer("GET " + Links, _links);
        _api.Answer("GET api/projects/7/items", new List<WorkItemSummaryDto>
        {
            new(2, "ISS-2", WorkItemType.Issue, "Slow", WorkItemStage.Backlog, null, null, 1, [], RowVersion: 1, Moves: [])
        });
    }

    private List<string> Changes => _api.Requests.Where(request => !request.StartsWith("GET")).ToList();

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services can only be disposed of asynchronously, and xUnit
    // would otherwise call Dispose alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void TheLinks_ReadFromThisItem_AndLeadToTheOthers()
    {
        _links.Add(new(1, ItemLinkType.Blocks, true, 2, "ISS-2", "Slow", WorkItemStage.Backlog));
        _links.Add(new(2, ItemLinkType.Blocks, false, 3, "ISS-3", "No header", WorkItemStage.Done));
        _links.Add(new(3, ItemLinkType.Duplicates, true, 4, "REQ-4", "Save", WorkItemStage.Closed));
        _links.Add(new(4, ItemLinkType.Duplicates, false, 5, "REQ-5", "Keep", WorkItemStage.Backlog));
        _links.Add(new(5, ItemLinkType.RelatesTo, false, 6, "TASK-6", "Write", WorkItemStage.Verify));
        _links.Add(new(6, ItemLinkType.Against, true, 7, "REQ-7", "Sort", WorkItemStage.Done));
        _links.Add(new(7, ItemLinkType.Against, false, 8, "ISS-8", "Unsorted", WorkItemStage.Backlog));
        _links.Add(new(8, ItemLinkType.Changes, true, 9, "REQ-9", "Filter", WorkItemStage.Done));
        _links.Add(new(9, ItemLinkType.Changes, false, 10, "REQ-10", "Search", WorkItemStage.Develop));

        var page = RenderLinks();

        var links = page.FindAll("[data-testid=links] li");
        Assert.Equal(
            [
                "Blocks ISS-2 Slow (Backlog)",
                "Is blocked by ISS-3 No header (Done)",
                "Duplicates REQ-4 Save (Closed)",
                "Is duplicated by REQ-5 Keep (Backlog)",
                "Relates to TASK-6 Write (Verify)",
                "Is against REQ-7 Sort (Done)",
                "Has against it ISS-8 Unsorted (Backlog)",
                "Changes REQ-9 Filter (Done)",
                "Is changed by REQ-10 Search (Develop)"
            ],
            links.Select(link => string.Join(
                ' ', link.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))));
        Assert.Equal("/projects/7/items/2", links[0].QuerySelector("a")!.GetAttribute("href"));
    }

    [Fact]
    public async Task ALink_IsAdded_ToTheItemThatWasFound()
    {
        _api.Answer("POST " + Links, status: HttpStatusCode.NoContent);
        var page = RenderLinks();
        Assert.Empty(page.FindAll("[data-testid=links]"));
        Assert.True(Button(page, "Add link").HasAttribute("disabled"));

        await FindAsync(page, dialogs => dialogs.Find("[data-testid=found] button"));

        Assert.Equal("ISS-2 Slow", Text(page, "link-target"));
        Assert.Empty(_dialogs.FindAll(".mud-dialog"));
        _links.Add(new(1, ItemLinkType.RelatesTo, true, 2, "ISS-2", "Slow", WorkItemStage.Backlog));

        page.Find("[data-testid=add-link]").Submit();

        Assert.Equal($$"""POST {{Links}} {"type":"RelatesTo","targetNumber":2}""", Assert.Single(Changes));
        Assert.Single(page.FindAll("[data-testid=links] li"));
        Assert.Equal("", Text(page, "link-target"));
        Assert.True(Button(page, "Add link").HasAttribute("disabled"));
    }

    [Fact]
    public async Task CancellingTheDialog_KeepsTheItemChosenBefore()
    {
        var page = RenderLinks();
        await FindAsync(page, dialogs => dialogs.Find("[data-testid=found] button"));

        await FindAsync(page, dialogs => Button(dialogs, "Cancel"));

        Assert.Equal("ISS-2 Slow", Text(page, "link-target"));
    }

    [Fact]
    public async Task ALinkTheApiRefuses_SaysWhy_AndKeepsTheItem()
    {
        _api.Refuse("POST " + Links, HttpStatusCode.Conflict, new { detail = "Already linked." });
        var page = RenderLinks();
        await FindAsync(page, dialogs => dialogs.Find("[data-testid=found] button"));

        page.Find("[data-testid=add-link]").Submit();

        Assert.Equal("Already linked.", Text(page, "links-error"));
        Assert.Equal("ISS-2 Slow", Text(page, "link-target"));
        Assert.False(Button(page, "Add link").HasAttribute("disabled"));
    }

    [Fact]
    public void ALink_IsRemoved()
    {
        _links.Add(new(9, ItemLinkType.Blocks, true, 2, "ISS-2", "Slow", WorkItemStage.Backlog));
        _api.Answer($"DELETE {Links}/9", status: HttpStatusCode.NoContent);
        var page = RenderLinks();
        _links.Clear();

        page.Find("button[aria-label='Remove the link to ISS-2']").Click();

        Assert.Equal($"DELETE {Links}/9", Assert.Single(Changes));
        Assert.Empty(page.FindAll("[data-testid=links]"));
    }

    private IRenderedComponent<ItemLinks> RenderLinks() =>
        Render<ItemLinks>(parameters => parameters.Add(p => p.ProjectId, 7).Add(p => p.Number, 12));

    /// <summary>Opens the dialog, searches, and clicks what is given.</summary>
    private async Task FindAsync(IRenderedComponent<ItemLinks> page, Func<IRenderedComponent<MudDialogProvider>, IElement> choice)
    {
        var finding = Button(page, "Find item").ClickAsync(new());
        _dialogs.WaitForElement("#find-item-text").Input("slow");
        _dialogs.WaitForElement("[data-testid=found] button");
        await choice(_dialogs).ClickAsync(new());
        await finding;
    }

    private static IElement Button<T>(IRenderedComponent<T> component, string text) where T : IComponent =>
        component.FindAll("button").First(button => button.TextContent.Trim() == text);

    private static string Text(IRenderedComponent<ItemLinks> page, string testId) =>
        page.Find($"[data-testid={testId}]").TextContent.Trim();
}
