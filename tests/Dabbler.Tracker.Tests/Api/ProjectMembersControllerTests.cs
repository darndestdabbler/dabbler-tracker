using System.Net;
using System.Net.Http.Json;
using System.Text;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using DomainProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;
using ProjectRole = Dabbler.Tracker.Shared.Projects.ProjectRole;

namespace Dabbler.Tracker.Tests.Api;

public sealed class ProjectMembersControllerTests : IDisposable
{
    private readonly TrackerApiFactory _api = new();

    private string MembersUrl => $"api/projects/{_api.ProjectA.Id}/members";

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task List_AsAMember_NamesEveryone()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Developer);

        var members = await client.GetFromJsonAsync<List<ProjectMemberDto>>(MembersUrl);

        Assert.Equal(
            [("developer", "developer@example.test"), ("pm", "pm@example.test")],
            members!.Select(m => (m.Name, m.Email)));
        Assert.Equal([ProjectRole.PM], members![1].Roles);
    }

    [Theory]
    [InlineData(TrackerApiFactory.NotOnTheProject)]
    [InlineData(TrackerApiFactory.PmInB)]
    public async Task EveryAction_OnAProjectTheCallerIsNotOn_Is404(int userId)
    {
        using var client = _api.CreateClientFor(userId);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(MembersUrl)).StatusCode);
        await AssertChangesAreRefusedAsync(client, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task EveryChange_AsAMemberWhoIsNotAPm_Is403()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Developer);

        await AssertChangesAreRefusedAsync(client, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Add_StoresTheRoles_UnderTheProjectsOrganization()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var response = await client.PostAsJsonAsync(MembersUrl,
            new AddProjectMemberRequest(" Other@example.test ", [ProjectRole.BA, ProjectRole.EndUser]));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var member = Stored(TrackerApiFactory.NotOnTheProject);
        Assert.Equal(TrackerApiFactory.OrganizationA, member!.OrganizationId);
        Assert.Equal([DomainProjectRole.BA, DomainProjectRole.EndUser], member.Roles);
    }

    [Theory]
    [InlineData("nobody@example.test")]
    [InlineData("pm-in-b@example.test")]
    public async Task Add_SomeoneOutsideTheOrganization_Is400_WithoutSayingWhichItIs(string email)
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var response = await client.PostAsJsonAsync(MembersUrl,
            new AddProjectMemberRequest(email, [ProjectRole.BA]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(["Nobody in the project's organization has this email."], problem!.Errors["Email"]);
    }

    [Fact]
    public async Task Add_SomeoneAlreadyOnTheProject_Is409()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var response = await client.PostAsJsonAsync(MembersUrl,
            new AddProjectMemberRequest("developer@example.test", [ProjectRole.BA]));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""["Owner"]""")]
    [InlineData("[99]")]
    public async Task AddAndChangeRoles_WithoutAKnownRole_Are400(string roles)
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

        var add = await client.PostAsync(MembersUrl,
            Json($$"""{"email":"other@example.test","roles":{{roles}}}"""));
        var change = await client.PutAsync($"{MembersUrl}/{TrackerApiFactory.Developer}",
            Json($$"""{"roles":{{roles}}}"""));

        Assert.Equal(HttpStatusCode.BadRequest, add.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, change.StatusCode);
    }

    [Fact]
    public async Task ChangeRoles_ReplacesThem()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var response = await client.PutAsJsonAsync($"{MembersUrl}/{TrackerApiFactory.Developer}",
            new ChangeProjectRolesRequest([ProjectRole.PM, ProjectRole.BA]));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal([DomainProjectRole.PM, DomainProjectRole.BA], Stored(TrackerApiFactory.Developer)!.Roles);
    }

    [Fact]
    public async Task Remove_TakesThePersonOffTheProject()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);

        var response = await client.DeleteAsync($"{MembersUrl}/{TrackerApiFactory.Developer}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Null(Stored(TrackerApiFactory.Developer));
    }

    [Fact]
    public async Task Remove_TakesThePersonOffTheirItems()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var items = $"api/projects/{_api.ProjectA.Id}/items";
        foreach (var assignee in new[] { TrackerApiFactory.Developer, TrackerApiFactory.Pm })
        {
            var created = await client.PostAsJsonAsync(
                items, new CreateWorkItemRequest(WorkItemType.Issue, null, "Export", "", "", []));
            var item = (await created.Content.ReadFromJsonAsync<WorkItemDto>())!;
            (await client.PutAsJsonAsync(
                $"{items}/{item.Number}/assignment", new AssignWorkItemRequest(item.RowVersion, assignee, null)))
                .EnsureSuccessStatusCode();
        }

        await client.DeleteAsync($"{MembersUrl}/{TrackerApiFactory.Developer}");

        var left = await client.GetFromJsonAsync<List<WorkItemSummaryDto>>(items);
        Assert.Equal([null, "pm"], left!.Select(i => i.Assignee?.Name));
        var timeline = await client.GetFromJsonAsync<List<TimelineEntryDto>>($"{items}/1/timeline");
        Assert.Equal(
            (TimelineEntryKind.Unassigned, "pm", "developer"),
            (timeline![^1].Kind, timeline[^1].UserName, timeline[^1].AssigneeName));
    }

    [Fact]
    public async Task ChangeRolesAndRemove_ThatLeaveNeitherAPmNorADeveloper_Are409()
    {
        _api.StaffProjectA(
            (TrackerApiFactory.Pm, DomainProjectRole.PM), (TrackerApiFactory.NotOnTheProject, DomainProjectRole.BA));
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var url = $"{MembersUrl}/{TrackerApiFactory.Pm}";

        var change = await client.PutAsJsonAsync(url, new ChangeProjectRolesRequest([ProjectRole.BA]));
        var remove = await client.DeleteAsync(url);

        Assert.Equal(HttpStatusCode.Conflict, change.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, remove.StatusCode);
        Assert.Equal("A project needs at least one PM or developer.",
            (await change.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
        Assert.Equal([DomainProjectRole.PM], Stored(TrackerApiFactory.Pm)!.Roles);
    }

    [Fact]
    public async Task TheLastPm_CanMakeThemselvesADeveloper_AndStillManagesTheProjectAlone()
    {
        _api.StaffProjectA((TrackerApiFactory.Pm, DomainProjectRole.PM));
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var url = $"{MembersUrl}/{TrackerApiFactory.Pm}";

        var change = await client.PutAsJsonAsync(url, new ChangeProjectRolesRequest([ProjectRole.Developer]));
        var add = await client.PostAsJsonAsync(
            MembersUrl, new AddProjectMemberRequest("other@example.test", [ProjectRole.EndUser]));

        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.NoContent], [change.StatusCode, add.StatusCode]);
        Assert.Equal([DomainProjectRole.Developer], Stored(TrackerApiFactory.Pm)!.Roles);
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync(url)).StatusCode);
    }

    [Fact]
    public async Task ADeveloperWhoServesAsPm_LosesThatOnceThereIsAPm_AndABaNeverHasIt()
    {
        _api.StaffProjectA(
            (TrackerApiFactory.Developer, DomainProjectRole.Developer), (TrackerApiFactory.Pm, DomainProjectRole.BA));
        using var developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        using var ba = _api.CreateClientFor(TrackerApiFactory.Pm);
        var url = $"{MembersUrl}/{TrackerApiFactory.Pm}";
        var makePm = new ChangeProjectRolesRequest([ProjectRole.PM]);

        Assert.Equal(HttpStatusCode.Forbidden, (await ba.PutAsJsonAsync(url, makePm)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await developer.PutAsJsonAsync(url, makePm)).StatusCode);

        await AssertChangesAreRefusedAsync(developer, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ChangeRolesAndRemove_OfSomeoneNotOnTheProject_Are404()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var url = $"{MembersUrl}/{TrackerApiFactory.PmInB}";

        var change = await client.PutAsJsonAsync(url, new ChangeProjectRolesRequest([ProjectRole.BA]));

        Assert.Equal(HttpStatusCode.NotFound, change.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(url)).StatusCode);
    }

    [Fact]
    public async Task EveryChange_OnAnArchivedProject_IsRefused_AndIsTakenOnceItIsRestored()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        await _api.ArchiveProjectAAsync();
        await AssertChangesAreRefusedAsync(client, HttpStatusCode.Conflict);
        await _api.RestoreProjectAAsync();

        var response = await client.PutAsJsonAsync(
            $"{MembersUrl}/{TrackerApiFactory.Developer}", new ChangeProjectRolesRequest([ProjectRole.BA]));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal([DomainProjectRole.BA], Stored(TrackerApiFactory.Developer)!.Roles);
    }

    private async Task AssertChangesAreRefusedAsync(HttpClient client, HttpStatusCode expected)
    {
        var developer = $"{MembersUrl}/{TrackerApiFactory.Developer}";

        var add = await client.PostAsJsonAsync(MembersUrl,
            new AddProjectMemberRequest("other@example.test", [ProjectRole.PM]));
        var change = await client.PutAsJsonAsync(developer, new ChangeProjectRolesRequest([ProjectRole.PM]));
        var remove = await client.DeleteAsync(developer);

        Assert.Equal([expected, expected, expected], [add.StatusCode, change.StatusCode, remove.StatusCode]);
        Assert.Null(Stored(TrackerApiFactory.NotOnTheProject));
        Assert.Equal([DomainProjectRole.Developer], Stored(TrackerApiFactory.Developer)!.Roles);
    }

    private ProjectMember? Stored(int userId) => _api.Business(db => db.ProjectMembers.IgnoreQueryFilters()
        .SingleOrDefault(m => m.ProjectId == _api.ProjectA.Id && m.UserId == userId));
}
