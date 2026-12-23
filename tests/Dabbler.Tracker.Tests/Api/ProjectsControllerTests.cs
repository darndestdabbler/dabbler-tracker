using System.Net;
using System.Net.Http.Json;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Shared.Projects;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using DomainProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;
using ProjectRole = Dabbler.Tracker.Shared.Projects.ProjectRole;

namespace Dabbler.Tracker.Tests.Api;

public sealed class ProjectsControllerTests : IDisposable
{
    private readonly TrackerApiFactory _api = new();

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task List_ReturnsOnlyTheCallersProjects_WithTheirRoles()
    {
        var project = Assert.Single(await ListAsync(TrackerApiFactory.Developer));

        Assert.Equal("Project A", project.Name);
        Assert.Equal([ProjectRole.Developer], project.MyRoles);
        Assert.Empty(await ListAsync(TrackerApiFactory.NotOnTheProject));
    }

    [Fact]
    public async Task List_PutsArchivedProjectsLast()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        await client.PostAsJsonAsync("api/projects", new ProjectNameRequest("Zebra"));
        await client.PostAsync($"api/projects/{_api.ProjectA.Id}/archive", null);

        var projects = await ListAsync(TrackerApiFactory.Pm);

        Assert.Equal([("Zebra", false), ("Project A", true)], projects.Select(p => (p.Name, p.IsArchived)));
    }

    [Fact]
    public async Task Get_AsAMember_ReturnsTheProject()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Developer);

        var project = await client.GetFromJsonAsync<ProjectDto>($"api/projects/{_api.ProjectA.Id}");

        Assert.Equal("Project A", project!.Name);
    }

    [Theory]
    [InlineData(TrackerApiFactory.NotOnTheProject)]
    [InlineData(TrackerApiFactory.PmInB)]
    public async Task EveryAction_OnAProjectTheCallerIsNotOn_Is404(int userId)
    {
        using var client = _api.CreateClientFor(userId);
        var url = $"api/projects/{_api.ProjectA.Id}";

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PutAsJsonAsync(url, new ProjectNameRequest("Taken"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"{url}/archive", null)).StatusCode);
        AssertProjectAIsUnchanged();
    }

    [Fact]
    public async Task RenameAndArchive_AsAMemberWhoIsNotAPm_Are403()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Developer);
        var url = $"api/projects/{_api.ProjectA.Id}";

        var rename = await client.PutAsJsonAsync(url, new ProjectNameRequest("Mine"));
        var archive = await client.PostAsync($"{url}/archive", null);

        Assert.Equal(HttpStatusCode.Forbidden, rename.StatusCode);
        Assert.Equal("Only a PM of the project can do this.",
            (await rename.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
        Assert.Equal(HttpStatusCode.Forbidden, archive.StatusCode);
        AssertProjectAIsUnchanged();
    }

    [Fact]
    public async Task Create_UsesTheCallersOrganization_AndMakesThemItsPm()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);

        var response = await client.PostAsJsonAsync("api/projects", new ProjectNameRequest(" New project "));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await client.GetFromJsonAsync<ProjectDto>(response.Headers.Location);
        Assert.Equal("New project", created!.Name);
        Assert.Equal([ProjectRole.PM], created.MyRoles);

        var member = _api.Business(db =>
            db.ProjectMembers.IgnoreQueryFilters().Single(m => m.ProjectId == created.Id));
        Assert.Equal(TrackerApiFactory.OrganizationA, Stored(created.Id).OrganizationId);
        Assert.Equal(TrackerApiFactory.OrganizationA, member.OrganizationId);
        Assert.Equal(TrackerApiFactory.NotOnTheProject, member.UserId);
        Assert.Equal([DomainProjectRole.PM], member.Roles);
    }

    [Fact]
    public async Task Create_WithoutAnOrganization_Is400()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.WithoutOrganization);

        var response = await client.PostAsJsonAsync("api/projects", new ProjectNameRequest("New project"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task CreateAndRename_WithoutAName_Are400(string? name)
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var create = await client.PostAsJsonAsync("api/projects", new { name });
        var rename = await client.PutAsJsonAsync($"api/projects/{_api.ProjectA.Id}", new { name });

        Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, rename.StatusCode);
    }

    [Fact]
    public async Task Rename_AsThePm_ChangesTheName()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var response = await client.PutAsJsonAsync(
            $"api/projects/{_api.ProjectA.Id}", new ProjectNameRequest("Renamed"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("Renamed", Stored(_api.ProjectA.Id).Name);
    }

    [Fact]
    public async Task Archive_AsThePm_KeepsTheProject()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var response = await client.PostAsync($"api/projects/{_api.ProjectA.Id}/archive", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(Stored(_api.ProjectA.Id).IsArchived);
    }

    private async Task<List<ProjectDto>> ListAsync(int userId)
    {
        using var client = _api.CreateClientFor(userId);
        return (await client.GetFromJsonAsync<List<ProjectDto>>("api/projects"))!;
    }

    private Project Stored(int id) =>
        _api.Business(db => db.Projects.IgnoreQueryFilters().Single(p => p.Id == id));

    private void AssertProjectAIsUnchanged()
    {
        var project = Stored(_api.ProjectA.Id);
        Assert.Equal("Project A", project.Name);
        Assert.False(project.IsArchived);
    }
}
