using System.Net;
using Bunit;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class ProjectsPageTests : BunitContext
{
    private readonly FakeTrackerApi _api = new();

    public ProjectsPageTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void Projects_AreListed_WithRolesAndStatus()
    {
        _api.Answer("GET api/projects", new List<ProjectDto>
        {
            new(7, "Website", false, [ProjectRole.PM, ProjectRole.EndUser]),
            new(3, "Old site", true, [ProjectRole.Developer])
        });

        var page = Render<ProjectsPage>();

        Assert.Equal(
            ["Website|PM, End user|Active", "Old site|Developer|Archived"],
            page.FindAll("tbody tr").Select(row =>
                string.Join("|", row.Children.Select(cell => cell.TextContent.Trim()))));
        Assert.Equal("/projects/7", page.Find("tbody a").GetAttribute("href"));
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
        _api.Answer("POST api/projects", new ProjectDto(9, "Website", false, [ProjectRole.PM]), HttpStatusCode.Created);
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
}
