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

/// <summary>The dialog opened from item 12 of project 7.</summary>
public sealed class FindItemDialogTests : BunitContext, IAsyncLifetime
{
    private const string Items = "GET api/projects/7/items";

    private static readonly WorkItemSummaryDto Slow = Item(2, "ISS-2", WorkItemType.Issue, "Slow export");
    private static readonly WorkItemSummaryDto Export = Item(12, "REQ-12", WorkItemType.Requirement, "Export");
    private static readonly WorkItemSummaryDto Json = Item(14, "REQ-14", WorkItemType.Requirement, "Export as JSON");

    private readonly FakeTrackerApi _api = new();
    private readonly IRenderedComponent<MudDialogProvider> _dialogs;

    public FindItemDialogTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;
        _dialogs = Render<MudDialogProvider>();
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services can only be disposed of asynchronously, and xUnit
    // would otherwise call Dispose alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task TheItemsThatMatch_AreListed_WithoutTheOneThePersonIsOn()
    {
        _api.Answer(Items, new[] { Slow, Export, Json });
        await OpenAsync();
        Assert.Empty(_dialogs.FindAll("[data-testid=found]"));
        Assert.Equal("", Text("found-count"));

        Search("a & b");

        _dialogs.WaitForAssertion(() => Assert.Equal("2 items match.", Text("found-count")));
        Assert.Equal(
            ["ISS-2 Slow export|Issue · Backlog", "REQ-14 Export as JSON|Requirement · Backlog"],
            _dialogs.FindAll("[data-testid=found] button").Select(button => string.Join('|',
                button.Children.Select(part => part.TextContent))));
        Assert.Equal($"{Items}?IncludeDeferred=true&Text=a%20%26%20b", Assert.Single(_api.Requests));
    }

    [Fact]
    public async Task ChoosingAnItem_ClosesTheDialogWithIt()
    {
        _api.Answer(Items, new[] { Slow, Json });
        var dialog = await OpenAsync();
        Search("export");

        await _dialogs.WaitForElement("[data-testid=found] li:last-child button").ClickAsync(new());

        var result = await dialog.Result.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("REQ-14", Assert.IsType<WorkItemSummaryDto>(result!.Data).Key);
    }

    [Fact]
    public async Task Cancel_ClosesTheDialogWithoutAnItem()
    {
        var dialog = await OpenAsync();

        await _dialogs.FindAll("button").Single(button => button.TextContent.Trim() == "Cancel").ClickAsync(new());

        Assert.True((await dialog.Result.WaitAsync(TimeSpan.FromSeconds(5)))!.Canceled);
    }

    [Fact]
    public async Task WhenOnlyTheItemThePersonIsOnMatches_ItSaysThatNoOtherDoes()
    {
        _api.Answer(Items, new[] { Export });
        await OpenAsync();

        Search("REQ-12");

        _dialogs.WaitForAssertion(() => Assert.Equal("No other item matches “REQ-12”.", Text("found-count")));
        Assert.Empty(_dialogs.FindAll("[data-testid=found]"));
    }

    [Fact]
    public async Task ClearingTheText_ClearsTheList_WithoutASearch()
    {
        _api.Answer(Items, new[] { Slow });
        await OpenAsync();
        Search("slow");
        _dialogs.WaitForElement("[data-testid=found]");

        Search("");

        _dialogs.WaitForAssertion(() => Assert.Empty(_dialogs.FindAll("[data-testid=found]")));
        Assert.Equal("", Text("found-count"));
        Assert.Single(_api.Requests);
    }

    [Fact]
    public async Task ASearchTheApiRefuses_SaysWhy()
    {
        _api.Refuse(Items, HttpStatusCode.NotFound, new { detail = "There is no such project." });
        await OpenAsync();

        Search("slow");

        _dialogs.WaitForAssertion(() => Assert.Equal("There is no such project.", Text("find-error")));
        Assert.Equal("", Text("found-count"));
    }

    [Fact]
    public async Task ItsParts_AreNamedForAScreenReader()
    {
        _api.Answer(Items, new[] { Slow });
        await OpenAsync();
        Search("slow");

        Assert.Equal("Items that match", _dialogs.WaitForElement("[data-testid=found]").GetAttribute("aria-label"));
        Assert.Contains("Part of the title or the text", _dialogs.Find("label[for=find-item-text]").TextContent);
        Assert.Equal("status", _dialogs.Find("[data-testid=found-count]").GetAttribute("role"));
    }

    private async Task<IDialogReference> OpenAsync()
    {
        var dialog = await _dialogs.InvokeAsync(() => Services.GetRequiredService<IDialogService>().ShowAsync<FindItemDialog>(
            "Find item",
            new DialogParameters<FindItemDialog> { { d => d.ProjectId, 7 }, { d => d.Number, 12 } }));
        _dialogs.WaitForElement("#find-item-text");
        return dialog;
    }

    private void Search(string text) => _dialogs.Find("#find-item-text").Input(text);

    private string Text(string testId) => _dialogs.Find($"[data-testid={testId}]").TextContent.Trim();

    private static WorkItemSummaryDto Item(int number, string key, WorkItemType type, string title) =>
        new(number, key, type, title, WorkItemStage.Backlog, null, null, 1, [], RowVersion: 1, Moves: []);
}
