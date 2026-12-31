using System.Net;
using System.Net.Http.Json;
using Dabbler.Security.Authorization;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Shared.Users;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>The users as a SystemAdmin sees and changes them. PiiDeletionTests has the deletion.</summary>
public sealed class UsersControllerTests : IDisposable
{
    private const int Admin = TrackerApiFactory.NotOnTheProject;
    private const int Developer = TrackerApiFactory.Developer;

    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _admin;

    public UsersControllerTests()
    {
        _api.MakeSystemAdmin(Admin);
        _admin = _api.CreateClientFor(Admin);
    }

    public void Dispose()
    {
        _admin.Dispose();
        _api.Dispose();
    }

    [Fact]
    public async Task List_HasEveryone_WithTheRolesTheyHaveNow_ButNobodyWhoWasDeleted()
    {
        _api.MakeSystemAdmin(Developer);
        _api.Security(db => db.AppUserRoles.Where(r => r.UserId == Developer)
            .ExecuteUpdate(set => set.SetProperty(r => r.DeletedAt, DateTime.UtcNow)));
        (await _admin.DeleteAsync($"api/users/{TrackerApiFactory.PmInB}/personal-data")).EnsureSuccessStatusCode();

        var users = (await _admin.GetFromJsonAsync<List<UserDto>>("api/users"))!;

        Assert.Equal(["developer", "nowhere", "other", "pm"], users.Select(user => user.Name));
        Assert.Equal("developer@example.test", users[0].Email);
        Assert.True(users[0].IsActive);
        Assert.Empty(users[0].Roles);
        Assert.Equal([BakedInRoles.SystemAdmin], users[2].Roles);
    }

    [Theory]
    [InlineData(Developer, "Project A", ProjectRole.Developer)]
    [InlineData(TrackerApiFactory.PmInB, "Project B", ProjectRole.PM)]
    public async Task Get_HasTheirProjects_InAnyOrganization_WithTheirRoles(int userId, string project, ProjectRole role)
    {
        var details = (await _admin.GetFromJsonAsync<UserDetailsDto>($"api/users/{userId}"))!;

        Assert.Equal(userId, details.User.Id);
        var only = Assert.Single(details.Projects);
        Assert.Equal((project, false), (only.Name, only.IsArchived));
        Assert.Equal([role], only.Roles);
    }

    [Fact]
    public async Task ADeactivatedUser_IsRefused_AndKeepsTheirProjectsAndWhatTheyWrote_UntilActivatedAgain()
    {
        using var developer = _api.CreateClientFor(Developer);
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        var items = $"api/projects/{_api.ProjectA.Id}/items";
        (await developer.PostAsJsonAsync(items, new CreateWorkItemRequest(
            WorkItemType.Issue, null, "Export fails", "", "", []))).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NoContent, (await ChangeAsync(_admin, Developer, " Dev ", false)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await developer.GetAsync("api/me")).StatusCode);
        var timeline = await pm.GetFromJsonAsync<List<TimelineEntryDto>>($"{items}/1/timeline");
        Assert.Equal("Dev", Assert.Single(timeline!).UserName);
        var details = (await _admin.GetFromJsonAsync<UserDetailsDto>($"api/users/{Developer}"))!;
        Assert.False(details.User.IsActive);
        Assert.Single(details.Projects);

        await ChangeAsync(_admin, Developer, "Dev", true);

        Assert.Equal(HttpStatusCode.OK, (await developer.GetAsync("api/me")).StatusCode);
    }

    [Fact]
    public async Task ASystemAdmin_ChangesTheirOwnName_ButCannotDeactivateThemselves()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await ChangeAsync(_admin, Admin, "Ada", true)).StatusCode);

        var refused = await ChangeAsync(_admin, Admin, "Bea", false);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("deactivate yourself", await refused.Content.ReadAsStringAsync());
        var stored = _api.Security(db => db.AppUsers.Single(user => user.Id == Admin));
        Assert.Equal(("Ada", true), (stored.DisplayName, stored.IsActive));
    }

    [Theory]
    [InlineData("""{"name":" ","isActive":true}""")]
    [InlineData("""{"name":"Dev"}""")]
    public async Task AChange_NeedsANameAndAState(string body)
    {
        using var content = new StringContent(body, null, "application/json");

        Assert.Equal(HttpStatusCode.BadRequest, (await _admin.PutAsync($"api/users/{Developer}", content)).StatusCode);
    }

    [Fact]
    public async Task AUserWhoDoesNotExist_OrWasDeleted_Is404()
    {
        (await _admin.DeleteAsync($"api/users/{Developer}/personal-data")).EnsureSuccessStatusCode();

        foreach (var userId in new[] { 999, Developer })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await _admin.GetAsync($"api/users/{userId}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await ChangeAsync(_admin, userId, "Dev", true)).StatusCode);
        }
    }

    [Fact]
    public async Task AnyoneElse_IsRefused_EvenAPm_AndForThemselves()
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);

        Assert.Equal(HttpStatusCode.Forbidden, (await pm.GetAsync("api/users")).StatusCode);
        foreach (var userId in new[] { TrackerApiFactory.Pm, Developer })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await pm.GetAsync($"api/users/{userId}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await ChangeAsync(pm, userId, "Changed", false)).StatusCode);
        }

        Assert.False(_api.Security(db => db.AppUsers.Any(user => user.DisplayName == "Changed" || !user.IsActive)));
    }

    private static Task<HttpResponseMessage> ChangeAsync(HttpClient client, int userId, string name, bool isActive) =>
        client.PutAsJsonAsync($"api/users/{userId}", new ChangeUserRequest(name, isActive));
}
