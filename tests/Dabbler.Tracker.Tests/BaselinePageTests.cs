using System.Net;
using System.Text.Json;
using AngleSharp.Dom;
using Bunit;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Shared.WorkItems;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Data;
using Dabbler.Tracker.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

/// <summary>REQ-1 and REQ-2 are not yet verified, REQ-3 is to revise, and REQ-4 is verified.</summary>
public sealed class BaselinePageTests : BunitContext, IAsyncLifetime
{
    private const string Items = "api/projects/7/items";

    private static readonly Guid Exports = Guid.NewGuid();

    private readonly FakeTrackerApi _api = new();

    public BaselinePageTests()
    {
        Services.AddMudServices();
        Services.AddSingleton<MarkdownService>();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;
        Render<MudPopoverProvider>();

        ShowProjectTo(ProjectRole.BA);
        _api.Answer($"GET {Items}/baseline", new List<WorkItemDto>
        {
            Item(1, RequirementVerification.NotYetVerified),
            Item(2, RequirementVerification.NotYetVerified),
            Item(3, RequirementVerification.ToRevise),
            Item(4, RequirementVerification.Verified)
        });
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services can only be disposed of asynchronously, and xUnit
    // would otherwise call Dispose alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void TheRequirements_AreOnTheTabOfTheirVerification_WithACountOfEach()
    {
        var page = RenderPage();

        Assert.Equal("Website baseline", page.Find("h1").TextContent);
        Assert.Equal(["Not yet verified (2)", "To revise (1)", "Verified (1)"], Tabs(page));
        Assert.Equal(["REQ-1 Export 1", "REQ-2 Export 2"], Titles(page, RequirementVerification.NotYetVerified));
        Assert.Equal(["REQ-3 Export 3"], Titles(page, RequirementVerification.ToRevise));
        Assert.Equal(["REQ-4 Export 4"], Titles(page, RequirementVerification.Verified));
    }

    [Fact]
    public void ARequirement_ShowsItsSpecificationAsMarkdown_ItsCriteria_AndItsEvidence()
    {
        var requirement = Requirement(RenderPage(), 1);

        Assert.Equal("/projects/7/items/1", requirement.QuerySelector("h2 a")!.GetAttribute("href"));
        Assert.Equal("all", requirement.QuerySelector("[data-testid=specification] strong")!.TextContent);
        Assert.Null(requirement.QuerySelector("script"));
        Assert.Equal("Exports", requirement.QuerySelector("[data-testid=criteria] li")!.TextContent);
        Assert.Equal("src/Export.cs: The writer", requirement.QuerySelector("[data-testid=evidence] li")!.TextContent);
    }

    [Fact]
    public void TheActions_AreOffered_WithoutConfirmOnceARequirementIsVerified()
    {
        var page = RenderPage();

        Assert.Equal(["Confirm", "Correct", "Not intended"], Buttons(page, 1));
        Assert.Equal(["Confirm", "Correct", "Not intended"], Buttons(page, 3));
        Assert.Equal(["Correct", "Not intended"], Buttons(page, 4));
        Assert.Equal([3], Enumerable.Range(1, 4).Where(
            number => Requirement(page, number).QuerySelector("[data-testid=to-revise]") is not null));
    }

    [Theory]
    [InlineData(ProjectRole.Developer)]
    [InlineData(ProjectRole.EndUser)]
    public void AMemberWhoIsNotAPmOrBa_OnlyReads(ProjectRole role)
    {
        ShowProjectTo(role);

        var page = RenderPage();

        Assert.Equal(4, page.FindAll("[data-testid=requirement]").Count);
        Assert.Empty(page.FindAll("[data-testid=requirement] button"));
    }

    [Fact]
    public void ADeveloperWhoServesAsPm_Verifies()
    {
        _api.Answer("GET api/projects/7", new ProjectDto(
            7, "Website", false, [ProjectRole.Developer], [ProjectRole.PM, ProjectRole.Developer], true));

        Assert.NotEmpty(RenderPage().FindAll("[data-testid=requirement] button"));
    }

    [Fact]
    public async Task Confirm_VerifiesTheRequirement_AndMovesItToItsTab()
    {
        _api.Answer($"POST {Items}/1/confirm", Item(1, RequirementVerification.Verified));
        var page = RenderPage();

        await Button(page, 1, "Confirm").ClickAsync(new());

        Assert.Equal($$"""POST {{Items}}/1/confirm {"rowVersion":5}""", _api.Requests[^1]);
        Assert.Equal(["Not yet verified (1)", "To revise (1)", "Verified (2)"], Tabs(page));
        Assert.Equal(["REQ-1 Export 1", "REQ-4 Export 4"], Titles(page, RequirementVerification.Verified));
    }

    [Fact]
    public async Task Correct_SavesWhatThePersonMadeOfIt()
    {
        _api.Answer($"POST {Items}/3/correct", Item(3, RequirementVerification.Verified) with { Title = "Export to CSV" });
        var page = RenderPage();
        await Button(page, 3, "Correct").ClickAsync(new());
        Assert.Equal("Export 3", page.Find("#item-3-title").GetAttribute("value"));

        await page.Find("#item-3-title").InputAsync("Export to CSV");
        page.Find("#item-3-summary").Change("For a spreadsheet");
        page.Find("#item-3-specification").Change("As CSV");
        await Button(page, 3, "Add a criterion").ClickAsync(new());
        page.Find("#item-3-criterion-2").Change("Has a header");
        await Button(page, 3, "Save and verify").ClickAsync(new());

        var sent = _api.Requests[^1];
        Assert.StartsWith($"POST {Items}/3/correct ", sent);
        var body = JsonSerializer.Deserialize<EditWorkItemRequest>(sent[sent.IndexOf('{')..], JsonSerializerOptions.Web)!;
        Assert.Equal(
            (5, "Export to CSV", "For a spreadsheet", "As CSV"),
            (body.RowVersion, body.Title, body.Summary, body.SpecificationMarkdown));
        Assert.Equal([new(Exports, "Exports"), new(null, "Has a header")], body.AcceptanceCriteria);
        Assert.Equal(["REQ-3 Export to CSV", "REQ-4 Export 4"], Titles(page, RequirementVerification.Verified));
        Assert.Empty(page.FindAll("[data-testid=editor]"));
    }

    [Fact]
    public async Task ACorrection_NeedsATitle_AndCanBeDiscarded()
    {
        var page = RenderPage();
        await Button(page, 1, "Correct").ClickAsync(new());

        await page.Find("#item-1-title").InputAsync(" ");
        Assert.True(Button(page, 1, "Save and verify").HasAttribute("disabled"));
        await Button(page, 1, "Discard edits").ClickAsync(new());

        Assert.Equal(["Confirm", "Correct", "Not intended"], Buttons(page, 1));
        Assert.DoesNotContain(_api.Requests, request => request.StartsWith("POST"));
    }

    [Theory]
    [InlineData("Close and make an issue", true)]
    [InlineData("Cancel", false)]
    public async Task NotIntended_AsksFirst_AndTakesTheRequirementOffThePage(string answer, bool closes)
    {
        _api.Answer($"POST {Items}/2/not-intended", Item(2, null) with
        {
            Stage = WorkItemStage.Closed, Resolution = WorkItemResolution.NotIntended
        });
        var dialogs = Render<MudDialogProvider>();
        var page = RenderPage();

        var rejecting = Button(page, 2, "Not intended").ClickAsync(new());
        dialogs.WaitForElement(".mud-dialog");
        await dialogs.FindAll("button").Single(button => button.TextContent.Trim() == answer).ClickAsync(new());
        await rejecting;

        Assert.Equal(closes, _api.Requests.Contains($$"""POST {{Items}}/2/not-intended {"rowVersion":5}"""));
        Assert.Equal(closes ? 3 : 4, page.FindAll("[data-testid=requirement]").Count);
        Assert.Equal($"Not yet verified ({(closes ? 1 : 2)})", Tabs(page)[0]);
    }

    [Fact]
    public async Task ACorrectionTheApiRefuses_SaysWhy_AndKeepsTheEdits()
    {
        _api.Refuse($"POST {Items}/1/correct", HttpStatusCode.Conflict, new { detail = "This item was changed." });
        var page = RenderPage();
        await Button(page, 1, "Correct").ClickAsync(new());
        page.Find("#item-1-specification").Change("As CSV");

        await Button(page, 1, "Save and verify").ClickAsync(new());

        Assert.Equal(
            "This item was changed.",
            Requirement(page, 1).QuerySelector("[data-testid=requirement-error]")!.TextContent.Trim());
        Assert.Equal("As CSV", page.Find("#item-1-specification").TextContent);
        Assert.Equal("Not yet verified (2)", Tabs(page)[0]);
    }

    [Fact]
    public void ABaselineTheApiRefuses_ShowsOnlyTheReason()
    {
        _api.Answer($"GET {Items}/baseline", status: HttpStatusCode.NotFound);

        var page = RenderPage();

        Assert.Contains("not found", page.Find("[data-testid=error]").TextContent);
        Assert.Empty(page.FindAll("[role=tab]"));
    }

    [Fact]
    public void WithoutInferredRequirements_EachTabSaysSo()
    {
        _api.Answer($"GET {Items}/baseline", new List<WorkItemDto>());

        var page = RenderPage();

        Assert.Equal(["Not yet verified (0)", "To revise (0)", "Verified (0)"], Tabs(page));
        Assert.Equal(3, page.FindAll("[data-testid=none]").Count);
    }

    private void ShowProjectTo(ProjectRole role) =>
        _api.Answer("GET api/projects/7", new ProjectDto(7, "Website", false, [role], [role], false));

    private IRenderedComponent<BaselinePage> RenderPage() =>
        Render<BaselinePage>(parameters => parameters.Add(p => p.ProjectId, 7));

    private static WorkItemDto Item(int number, RequirementVerification? verification) => new(
        number, $"REQ-{number}", WorkItemType.Requirement, $"Export {number}", WorkItemStage.Done, null, null, null,
        number, [], null, 10, 5,
        new WorkItemRevisionDto(
            1, "", "Writes **all** rows <script>alert(1)</script>", [new(Exports, "Exports")], 10,
            new(2026, 12, 25, 9, 5, 0, DateTimeKind.Utc)),
        RequirementOrigin.Inferred,
        verification,
        [new("src/Export.cs", "The writer")]);

    private static List<string> Tabs(IRenderedComponent<BaselinePage> page) =>
        page.FindAll("[role=tab]").Select(tab => tab.TextContent.Trim()).ToList();

    private static IEnumerable<string> Titles(IRenderedComponent<BaselinePage> page, RequirementVerification tab) =>
        page.FindAll($"[data-testid={tab}] h2 a").Select(title => title.TextContent);

    private static IElement Requirement(IRenderedComponent<BaselinePage> page, int number) =>
        page.FindAll("[data-testid=requirement]")
            .Single(requirement => requirement.QuerySelector($"h2 a[href='/projects/7/items/{number}']") is not null);

    private static List<string> Buttons(IRenderedComponent<BaselinePage> page, int number) =>
        Requirement(page, number).QuerySelectorAll("button").Select(button => button.TextContent.Trim()).ToList();

    private static IElement Button(IRenderedComponent<BaselinePage> page, int number, string text) =>
        Requirement(page, number).QuerySelectorAll("button").Single(button => button.TextContent.Trim() == text);
}
