using System.Net;
using Bunit;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class ProjectsPageTests : BunitContext, IAsyncLifetime
{
    private readonly FakeTrackerApi _api = new();

    public ProjectsPageTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;

        // What anyone but a SystemAdmin gets.
        _api.Answer("GET api/projects/step-in", new List<StepInProjectDto>());
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    // MudBlazor's dialog service can only be disposed of asynchronously, and
    // xUnit would otherwise call Dispose alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public async Task Projects_AreListed_WithTheirRoles_AndTheArchivedOnesApart_OnlyWhenAskedFor()
    {
        ShowProjects();

        var page = Render<ProjectsPage>();

        Assert.Equal(["Website|PM, End user", "Intranet|Developer"], Rows(page, "projects"));
        Assert.Equal("/projects/7", page.Find("tbody a").GetAttribute("href"));
        Assert.Empty(Rows(page, "archived-projects"));
        Assert.Empty(page.FindAll("[data-testid=to-step-in]"));

        await page.Find("input[type=checkbox]").ChangeAsync(true);

        Assert.Equal(["Website|PM, End user", "Intranet|Developer"], Rows(page, "projects"));
        Assert.Equal(["Old site|Developer"], Rows(page, "archived-projects"));
    }

    [Fact]
    public async Task Search_FindsProjectsByAPartOfTheirName_TheArchivedOnesToo()
    {
        ShowProjects();
        var page = Render<ProjectsPage>();

        await page.Find("#search-projects").InputAsync(" SITE ");

        Assert.Equal(["Website|PM, End user"], Rows(page, "projects"));

        await page.Find("#search-projects").InputAsync("old");

        Assert.Empty(Rows(page, "projects"));
        Assert.Contains("There is an archived one", page.Find("[data-testid=none-found]").TextContent);

        await page.Find("input[type=checkbox]").ChangeAsync(true);

        Assert.Equal(["Old site|Developer"], Rows(page, "archived-projects"));
        Assert.DoesNotContain("There is an archived one", page.Find("[data-testid=none-found]").TextContent);

        await page.Find("#search-projects").InputAsync("nothing like it");

        Assert.Single(page.FindAll("[data-testid=none-archived]"));
    }

    [Fact]
    public async Task TheSearchAndTheSwitch_ApplyToTheProjectsToStepInOn()
    {
        ShowProjectsToStepIn();
        var page = Render<ProjectsPage>();
        Assert.Equal(["Intranet|Assignments|Step in as PM"], Rows(page, "to-step-in"));
        Assert.Empty(Rows(page, "archived-to-step-in"));

        await page.Find("input[type=checkbox]").ChangeAsync(true);
        await page.Find("#search-projects").InputAsync("site");

        Assert.Single(page.FindAll("[data-testid=none-to-step-in]"));
        Assert.Equal(["Old site|Assignments|Step in as PM"], Rows(page, "archived-to-step-in"));
    }

    [Theory]
    [InlineData("Step in", true)]
    [InlineData("Cancel", false)]
    public async Task StepIn_AsksFirst_AndThenOpensTheProject(string answer, bool stepsIn)
    {
        ShowProjectsToStepIn();
        _api.Answer("POST api/projects/4/step-in", status: HttpStatusCode.NoContent);

        var page = await StepInAsync(answer);

        Assert.Equal(
            "/projects/4/assignments", page.Find("[aria-label='Assignments of Intranet']").GetAttribute("href"));
        Assert.Equal(stepsIn, _api.Requests.Contains("POST api/projects/4/step-in"));
        Assert.Equal(stepsIn, Services.GetRequiredService<NavigationManager>().Uri.EndsWith("/projects/4"));
    }

    [Fact]
    public async Task StepIn_WhenRefused_ShowsTheReason()
    {
        ShowProjectsToStepIn();
        _api.Refuse("POST api/projects/4/step-in", HttpStatusCode.Forbidden, new { detail = "Only a SystemAdmin can." });

        var page = await StepInAsync("Step in");

        Assert.Contains("Only a SystemAdmin can.", page.Find("[data-testid=error]").TextContent);
    }

    [Fact]
    public void NoProjects_SaysHowToGetOne()
    {
        _api.Answer("GET api/projects", new List<ProjectDto>());

        Assert.Contains("not on any project yet", Render<ProjectsPage>().Find("[data-testid=no-projects]").TextContent);
    }

    [Fact]
    public void UnreachableApi_IsShownAsAnError_NotAsNoProjects()
    {
        _api.IsDown = true;

        var page = Render<ProjectsPage>();

        Assert.Contains("cannot be reached", page.Find("[data-testid=error]").TextContent);
        Assert.Empty(page.FindAll("[data-testid=no-projects]"));
    }

    [Fact]
    public async Task Create_SendsTheName_AndOpensTheProject()
    {
        _api.Answer("GET api/projects", new List<ProjectDto>());
        _api.Answer("POST api/projects", new ProjectDto(9, "Website", false, [ProjectRole.PM], [ProjectRole.PM], false), HttpStatusCode.Created);
        var page = Render<ProjectsPage>();
        Assert.True(page.Find("button[type=submit]").HasAttribute("disabled"));

        await page.Find("#new-project-name").InputAsync("Website");
        await page.Find("form").SubmitAsync();

        Assert.Contains("""POST api/projects {"name":"Website"}""", _api.Requests);
        Assert.EndsWith("/projects/9", Services.GetRequiredService<NavigationManager>().Uri);
    }

    [Fact]
    public async Task Create_WhenRefused_ShowsTheReason_AndKeepsTheName()
    {
        _api.Answer("GET api/projects", new List<ProjectDto>());
        _api.Refuse("POST api/projects", HttpStatusCode.BadRequest, new { detail = "You are not in an organization." });
        var page = Render<ProjectsPage>();

        await page.Find("#new-project-name").InputAsync("Website");
        await page.Find("form").SubmitAsync();

        Assert.Contains("You are not in an organization.", page.Find("[data-testid=error]").TextContent);
        Assert.Equal("Website", page.Find("#new-project-name").GetAttribute("value"));
    }

    private void ShowProjects() => _api.Answer("GET api/projects", new List<ProjectDto>
    {
        new(7, "Website", false, [ProjectRole.PM, ProjectRole.EndUser], [ProjectRole.PM, ProjectRole.EndUser], false),
        new(4, "Intranet", false, [ProjectRole.Developer], [ProjectRole.Developer], false),
        new(3, "Old site", true, [ProjectRole.Developer], [ProjectRole.PM, ProjectRole.Developer], true)
    });

    /// <summary>The rows of one of the page's tables, and none when it is not shown.</summary>
    private static IEnumerable<string> Rows(IRenderedComponent<ProjectsPage> page, string table) =>
        page.FindAll($"[data-testid={table}] tbody tr").Select(row =>
            string.Join("|", row.Children.Select(cell => cell.TextContent.Trim())));

    private void ShowProjectsToStepIn()
    {
        _api.Answer("GET api/projects", new List<ProjectDto>());
        _api.Answer("GET api/projects/step-in", new List<StepInProjectDto>
        {
            new(4, "Intranet", false), new(3, "Old site", true)
        });
    }

    /// <summary>Chooses Step in as PM for the first project, and then the answer to the question.</summary>
    private async Task<IRenderedComponent<ProjectsPage>> StepInAsync(string answer)
    {
        var dialogs = Render<MudDialogProvider>();
        var page = Render<ProjectsPage>();
        var steppingIn = page.Find("[aria-label='Step in as PM of Intranet']").ClickAsync(new());
        dialogs.WaitForElement(".mud-dialog");
        await dialogs.FindAll("button").Single(button => button.TextContent.Trim() == answer).ClickAsync(new());
        await steppingIn;
        return page;
    }
}
