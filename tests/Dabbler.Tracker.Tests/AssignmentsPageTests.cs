using System.Net;
using Bunit;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class AssignmentsPageTests : BunitContext, IAsyncLifetime
{
    private const string Assignments = "GET api/projects/7/assignments";

    private static readonly DateTime Sent = new(2026, 12, 29, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Saved = new(2026, 12, 30, 14, 5, 0, DateTimeKind.Utc);
    private static readonly AssigneeDto Ann = new(10, "Ann");
    private static readonly AssigneeDto Bob = new(11, "Bob");

    private readonly FakeTrackerApi _api = new();

    public AssignmentsPageTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;

        _api.Answer(Assignments, new ProjectAssignmentsDto("Website", [Ann, Bob],
        [
            new(5, "Test REQ-1: Export", true, new(1, "REQ-1", "Export"), new(RoundKind.Verify, 2), Bob, Sent,
                AssignmentState.Submitted, new(Saved, Saved)),
            new(4, "Export questions", false, new(1, "REQ-1", "Export"), new(RoundKind.Clarify, 1), Ann, Sent,
                AssignmentState.Draft, new(Saved, null)),
            new(3, "Check REQ-1", false, new(1, "REQ-1", "Export"), new(RoundKind.Check, 1), Ann, Sent,
                AssignmentState.NotOpened, null),
            new(2, "Survey", false, null, null, Ann, Sent, AssignmentState.NotOpened, null)
        ]));
    }

    private string Address => Services.GetRequiredService<NavigationManager>().Uri;

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services can only be disposed of asynchronously, and xUnit
    // would otherwise call Dispose alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void EachAssignment_IsARow_ThatOpensIt()
    {
        var page = RenderPage();

        Assert.Equal("Assignments", page.Find("h1").TextContent);
        Assert.Equal("Website", page.Find("[data-testid=project]").TextContent);
        Assert.Equal(
            [
                "Test REQ-1: Export|A test|REQ-1 Export|Testing round 2|Bob|29 Dec 2026, 09:00 UTC|Submitted 30 Dec 2026, 14:05 UTC",
                "Export questions|Answers|REQ-1 Export|Clarify round 1|Ann|29 Dec 2026, 09:00 UTC|Draft, saved 30 Dec 2026, 14:05 UTC",
                "Check REQ-1|Answers|REQ-1 Export|Analyst's check 1|Ann|29 Dec 2026, 09:00 UTC|Not opened",
                "Survey|Answers|||Ann|29 Dec 2026, 09:00 UTC|Not opened"
            ],
            page.FindAll("tbody tr").Select(row => string.Join("|", row.Children.Select(cell => cell.TextContent.Trim()))));
        Assert.Equal(
            ["/projects/7/assignments/5", "/projects/7/items/1"],
            page.FindAll("tbody tr:first-child a").Select(link => link.GetAttribute("href")));
    }

    [Fact]
    public void ThoseNotSubmitted_CanBeCancelled_WithAReason()
    {
        const string cancel = "POST api/projects/7/assignments/4/cancel";
        List(canCancel: true, new(4, "Questions", false, null, null, Ann, Sent, AssignmentState.Draft, new(Saved, null)),
            new(3, "Survey", false, null, null, Bob, Sent, AssignmentState.NotOpened, null),
            new(2, "Test", true, null, null, Bob, Sent, AssignmentState.Submitted, new(Saved, Saved)));
        _api.Refuse(cancel, HttpStatusCode.Conflict, new { detail = "It was submitted." });
        var page = RenderPage();
        Assert.Equal(
            ["Cancel Questions for Ann", "Cancel Survey for Bob"],
            page.FindAll("tbody button").Select(button => button.GetAttribute("aria-label")));

        page.Find("tbody button").Click();
        Assert.True(page.Find("[data-testid=cancel-form] button[type=submit]").HasAttribute("disabled"));
        page.Find("#cancel-reason").Input("Not needed");
        page.Find("[data-testid=cancel-form]").Submit();

        Assert.Contains("It was submitted.", page.Find("[data-testid=not-cancelled]").TextContent);
        Assert.Equal($$"""{{cancel}} {"reason":"Not needed"}""", _api.Requests[^1]);

        _api.Answer(cancel, status: HttpStatusCode.NoContent);
        List(canCancel: true, new ProjectAssignmentDto(
            4, "Questions", false, null, null, Ann, Sent, AssignmentState.Cancelled, new(Saved, null),
            new("Dee", Saved, "Not needed")));
        page.Find("[data-testid=cancel-form]").Submit();

        Assert.Empty(page.FindAll("[data-testid=cancel-form], tbody button"));
        Assert.Contains("Cancelled 30 Dec 2026, 14:05 UTC, by Dee", page.Find("tbody").TextContent);
    }

    [Fact]
    public void KeepingAForm_AsksForNoReasonAnyMore_AndSendsNothing()
    {
        List(canCancel: true, new ProjectAssignmentDto(
            3, "Survey", false, null, null, Bob, Sent, AssignmentState.NotOpened, null));
        var page = RenderPage();
        page.Find("tbody button").Click();

        page.Find("[data-testid=cancel-form] button[type=button]").Click();

        Assert.Empty(page.FindAll("[data-testid=cancel-form]"));
        Assert.Equal(Assignments, _api.Requests[^1]);
    }

    [Fact]
    public void WhoeverMayNotCancel_IsNotOfferedIt() => Assert.Empty(RenderPage().FindAll("tbody button"));

    private void List(bool canCancel, params ProjectAssignmentDto[] assignments) =>
        _api.Answer(Assignments, new ProjectAssignmentsDto("Website", [Ann, Bob], assignments, canCancel));

    [Fact]
    public async Task TheFilters_AreAskedOfTheApi_KeptInTheAddress_AndPassedToTheAssignment()
    {
        var page = RenderPage();
        Assert.Equal(Assignments, _api.Requests[^1]);

        await page.InvokeAsync(() => page.FindComponent<MudSelect<int?>>().Instance.ValueChanged.InvokeAsync(11));
        await page.InvokeAsync(() => page.FindComponent<MudSelect<AssignmentState?>>()
            .Instance.ValueChanged.InvokeAsync(AssignmentState.NotOpened));

        Assert.Equal(Assignments + "?UserId=11&State=NotOpened", _api.Requests[^1]);
        Assert.EndsWith("/projects/7/assignments?UserId=11&State=NotOpened", Address);
        Assert.Equal(
            "/projects/7/assignments/5?UserId=11&State=NotOpened", page.Find("tbody a").GetAttribute("href"));

        await page.InvokeAsync(() => page.FindComponent<MudSelect<int?>>().Instance.ValueChanged.InvokeAsync(null));

        Assert.Equal(Assignments + "?State=NotOpened", _api.Requests[^1]);
    }

    [Fact]
    public void AnAddressWithFilters_FillsThemIn()
    {
        var page = RenderPage("?UserId=11&State=NotOpened");

        Assert.Equal(Assignments + "?UserId=11&State=NotOpened", _api.Requests[^1]);
        var shown = page.FindAll("input").Select(input => input.GetAttribute("value")).ToList();
        Assert.Contains("Bob", shown);
        Assert.Contains("Not opened", shown);
    }

    [Theory]
    [InlineData(false, "Nobody was asked")]
    [InlineData(true, "with these filters")]
    public void WithoutAssignments_ThePageSaysWhy(bool someoneWasAsked, string expected)
    {
        _api.Answer(Assignments, new ProjectAssignmentsDto("Website", someoneWasAsked ? [Ann] : [], []));

        Assert.Contains(expected, RenderPage().Find("[data-testid=no-assignments]").TextContent);
    }

    [Fact]
    public void WhenTheApiRefuses_ThePageShowsOnlyTheReason()
    {
        _api.Refuse(Assignments, HttpStatusCode.Forbidden, new { detail = "Only a PM can." });

        var page = RenderPage();

        Assert.Contains("Only a PM can.", page.Find("[data-testid=error]").TextContent);
        Assert.Empty(page.FindAll("table"));
        Assert.Empty(page.FindAll("input"));
    }

    private IRenderedComponent<AssignmentsPage> RenderPage(string query = "")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/projects/7/assignments" + query);
        Render<MudPopoverProvider>();
        return Render<AssignmentsPage>(parameters => parameters.Add(p => p.ProjectId, 7));
    }
}
