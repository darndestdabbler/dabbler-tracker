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
    public async Task ListAndGet_SayInWhichRolesTheCallerActs()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Developer);
        await AssertActsAsync([ProjectRole.Developer], developersServeAsPm: false);

        _api.StaffProjectA(
            (TrackerApiFactory.Pm, DomainProjectRole.BA), (TrackerApiFactory.Developer, DomainProjectRole.Developer));
        await AssertActsAsync([ProjectRole.PM, ProjectRole.Developer], developersServeAsPm: true);

        async Task AssertActsAsync(ProjectRole[] roles, bool developersServeAsPm)
        {
            var listed = Assert.Single(await ListAsync(TrackerApiFactory.Developer));
            var read = await client.GetFromJsonAsync<ProjectDto>($"api/projects/{_api.ProjectA.Id}");
            Assert.All([listed, read!], project =>
            {
                Assert.Equal([ProjectRole.Developer], project.MyRoles);
                Assert.Equal(roles, project.MyActingRoles);
                Assert.Equal(developersServeAsPm, project.DevelopersServeAsPm);
            });
        }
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

    [Fact]
    public async Task Rename_OfAnArchivedProject_IsRefused_UntilItIsRestored()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        await _api.AssertRefusedUntilRestoredAsync(
            () => client.PutAsJsonAsync($"api/projects/{_api.ProjectA.Id}", new ProjectNameRequest("Renamed")),
            () => Assert.Equal("Project A", Stored(_api.ProjectA.Id).Name));

        Assert.Equal("Renamed", Stored(_api.ProjectA.Id).Name);
        Assert.False(Stored(_api.ProjectA.Id).IsArchived);
    }

    [Theory]
    [InlineData(TrackerApiFactory.Developer, HttpStatusCode.Forbidden)]
    [InlineData(TrackerApiFactory.NotOnTheProject, HttpStatusCode.NotFound)]
    [InlineData(TrackerApiFactory.PmInB, HttpStatusCode.NotFound)]
    public async Task Restore_AsAnyoneButAPm_IsRefused(int userId, HttpStatusCode expected)
    {
        await _api.ArchiveProjectAAsync();
        using var client = _api.CreateClientFor(userId);

        var response = await client.PostAsync($"api/projects/{_api.ProjectA.Id}/restore", null);

        Assert.Equal(expected, response.StatusCode);
        Assert.True(Stored(_api.ProjectA.Id).IsArchived);
    }

    [Fact]
    public async Task StepIn_OnAnArchivedProject_LetsTheSystemAdminRestoreIt()
    {
        await _api.ArchiveProjectAAsync();
        _api.MakeSystemAdmin(TrackerApiFactory.NotOnTheProject);
        using var admin = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        var url = $"api/projects/{_api.ProjectA.Id}";

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"{url}/step-in", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"{url}/restore", null)).StatusCode);

        Assert.False(Stored(_api.ProjectA.Id).IsArchived);
    }

    [Fact]
    public async Task StepIn_MakesASystemAdminAPmLikeAnyOther_WhoCanTakeTheAbsentOneOffAndLeaveAgain()
    {
        _api.MakeSystemAdmin(TrackerApiFactory.NotOnTheProject);
        using var admin = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        using var developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        var url = $"api/projects/{_api.ProjectA.Id}";

        // Until then, neither the admin nor the developer has any right that they did not have before.
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"{url}/archive", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await developer.PostAsync($"{url}/archive", null)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"{url}/step-in", null)).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await developer.PostAsync($"{url}/archive", null)).StatusCode);
        Assert.Equal(TrackerApiFactory.OrganizationA, StoredMember(TrackerApiFactory.NotOnTheProject)!.OrganizationId);
        Assert.Equal([DomainProjectRole.PM], StoredMember(TrackerApiFactory.NotOnTheProject)!.Roles);
        var makePm = await developer.PutAsJsonAsync(
            $"{url}/members/{TrackerApiFactory.Developer}", new ChangeProjectRolesRequest([ProjectRole.PM]));
        Assert.Equal(HttpStatusCode.Forbidden, makePm.StatusCode);
        makePm = await admin.PutAsJsonAsync(
            $"{url}/members/{TrackerApiFactory.Developer}", new ChangeProjectRolesRequest([ProjectRole.PM]));
        var removeAbsent = await admin.DeleteAsync($"{url}/members/{TrackerApiFactory.Pm}");
        var leave = await admin.DeleteAsync($"{url}/members/{TrackerApiFactory.NotOnTheProject}");
        Assert.All([makePm, removeAbsent, leave], r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
        Assert.Null(StoredMember(TrackerApiFactory.NotOnTheProject));
    }

    [Fact]
    public async Task StepIn_KeepsTheRolesTheSystemAdminHas_AndASecondTimeChangesNothing()
    {
        _api.MakeSystemAdmin(TrackerApiFactory.Developer);
        using var admin = _api.CreateClientFor(TrackerApiFactory.Developer);

        for (var time = 1; time <= 2; time++)
        {
            var response = await admin.PostAsync($"api/projects/{_api.ProjectA.Id}/step-in", null);

            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Equal(
                [DomainProjectRole.Developer, DomainProjectRole.PM], StoredMember(TrackerApiFactory.Developer)!.Roles);
        }
    }

    [Theory]
    [InlineData(TrackerApiFactory.Pm)]
    [InlineData(TrackerApiFactory.Developer)]
    [InlineData(TrackerApiFactory.NotOnTheProject)]
    [InlineData(TrackerApiFactory.PmInB)]
    public async Task StepIn_AsAnyoneButASystemAdmin_Is403_AndTheyAreShownNoProjects(int userId)
    {
        using var client = _api.CreateClientFor(userId);
        var before = StoredMember(userId)?.Roles;

        var response = await client.PostAsync($"api/projects/{_api.ProjectA.Id}/step-in", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(before, StoredMember(userId)?.Roles);
        Assert.Empty(await ListToStepInAsync(client));
    }

    [Fact]
    public async Task StepIn_OnAProjectOfAnotherOrganization_OrOnNone_Is404()
    {
        _api.MakeSystemAdmin(TrackerApiFactory.PmInB);
        using var admin = _api.CreateClientFor(TrackerApiFactory.PmInB);

        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.PostAsync($"api/projects/{_api.ProjectA.Id}/step-in", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync("api/projects/999/step-in", null)).StatusCode);
        Assert.Null(StoredMember(TrackerApiFactory.PmInB));
    }

    [Fact]
    public async Task ListToStepIn_HasTheOrganizationsProjectsThatTheSystemAdminIsNotAPmOf()
    {
        _api.MakeSystemAdmin(TrackerApiFactory.Developer);
        using var admin = _api.CreateClientFor(TrackerApiFactory.Developer);
        using var other = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        await admin.PostAsJsonAsync("api/projects", new ProjectNameRequest("The admin's own"));
        await other.PostAsJsonAsync("api/projects", new ProjectNameRequest("Another"));

        // One they are not on, and one where they are a developer only.
        Assert.Equal(["Another", "Project A"], (await ListToStepInAsync(admin)).Select(p => p.Name));

        await admin.PostAsync($"api/projects/{_api.ProjectA.Id}/step-in", null);

        Assert.Equal(["Another"], (await ListToStepInAsync(admin)).Select(p => p.Name));
    }

    private static async Task<List<StepInProjectDto>> ListToStepInAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<StepInProjectDto>>("api/projects/step-in"))!;

    private ProjectMember? StoredMember(int userId) => _api.Business(db => db.ProjectMembers.IgnoreQueryFilters()
        .SingleOrDefault(m => m.ProjectId == _api.ProjectA.Id && m.UserId == userId));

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
