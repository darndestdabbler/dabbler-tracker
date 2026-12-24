using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Security.Authorization;
using Dabbler.Security.Entities;
using Dabbler.Security.Models;
using Dabbler.Tracker.Api.Users;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Signing;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

public sealed class PiiDeletionTests : IDisposable
{
    private const int Admin = TrackerApiFactory.NotOnTheProject;
    private const int Developer = TrackerApiFactory.Developer;

    private readonly TrackerApiFactory _api = new();

    public PiiDeletionTests() => _api.Security(security =>
    {
        var role = security.AppRoles.SingleOrDefault(r => r.Name == BakedInRoles.SystemAdmin)
            ?? security.Add(new AppRole { Name = BakedInRoles.SystemAdmin, Description = "All" }).Entity;
        security.Add(new AppUserRole { UserId = Admin, Role = role });
        return security.SaveChanges();
    });

    public void Dispose() => _api.Dispose();

    [Theory]
    [InlineData(Developer)]
    [InlineData(Admin)]
    public async Task ThePersonOrASystemAdmin_OverwritesTheNameAndTheAddress_AndEndsTheSignIn(int caller)
    {
        using var client = _api.CreateClientFor(caller);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(client, Developer)).StatusCode);

        var user = StoredUser(Developer);
        Assert.Equal(("Deleted user", "deleted-11@deleted.invalid"), (user.DisplayName, user.Email));
        Assert.Equal(PiiDeletionService.PlaceholderEmailFor(Developer), user.Email);
        Assert.False(user.IsActive);
        Assert.NotNull(user.DeletedAt);
        Assert.Equal(caller, user.DeletedBy);
        using var developer = _api.CreateClientFor(Developer);
        Assert.Equal(HttpStatusCode.Unauthorized, (await developer.GetAsync("api/me")).StatusCode);
    }

    [Fact]
    public async Task AnyoneElse_IsRefused_EvenAPm()
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);

        Assert.Equal(HttpStatusCode.Forbidden, (await DeleteAsync(pm, Developer)).StatusCode);

        Assert.Equal("developer@example.test", StoredUser(Developer).Email);
    }

    [Fact]
    public async Task AUserWhoDoesNotExist_Is404_AndDoingItAgainDoesNoHarm()
    {
        using var admin = _api.CreateClientFor(Admin);

        Assert.Equal(HttpStatusCode.NotFound, (await DeleteAsync(admin, 999)).StatusCode);
        await DeleteAsync(admin, Developer);
        var first = StoredUser(Developer);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(admin, Developer)).StatusCode);

        Assert.Equal(first.DeletedAt, StoredUser(Developer).DeletedAt);
    }

    [Fact]
    public async Task SignInData_AndRoles_AreDeleted_AndOnlyTheirs()
    {
        _api.Security(security =>
        {
            foreach (var (id, email) in new[] { (Developer, "developer@example.test"), (Admin, "other@example.test") })
            {
                security.AddRange(
                    new MagicLinkToken { Email = email, ExpiresAt = DateTime.UtcNow },
                    new AppExternalLogin
                    {
                        UserId = id, Provider = "Entra", ProviderSubjectId = $"{id}", ProviderEmail = email
                    },
                    new AppUserMfa { UserId = id },
                    new AppSensitiveAccessLog
                    {
                        EventKind = SensitiveAccessEventKind.UserCreated,
                        UserId = TrackerApiFactory.Pm,
                        RoleName = BakedInRoles.SystemAdmin,
                        EntityKey = "AppUser",
                        EntityId = $"{id}",
                        Details = $"target_email={email}"
                    });
            }

            security.Add(new AppUserRole
            {
                UserId = Developer,
                Role = security.AppRoles.Single(r => r.Name == BakedInRoles.SystemAdmin)
            });
            return security.SaveChanges();
        });
        using var admin = _api.CreateClientFor(Admin);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(admin, Developer)).StatusCode);

        _api.Security(security =>
        {
            Assert.Equal("other@example.test", Assert.Single(security.MagicLinkTokens).Email);
            Assert.Equal(Admin, Assert.Single(security.AppExternalLogins).UserId);
            Assert.Equal(Admin, Assert.Single(security.AppUserMfas).UserId);
            Assert.Equal(Admin, Assert.Single(security.AppUserRoles).UserId);
            Assert.Equal(
                ["target_email=deleted-11@deleted.invalid", "target_email=other@example.test"],
                security.AppSensitiveAccessLogs.OrderBy(l => l.Id).Select(l => l.Details));
            return 0;
        });
    }

    [Fact]
    public async Task DraftsWithTheirFiles_AndFormLinks_AreDeleted_AndASignedSubmissionStaysValid()
    {
        using var developer = _api.CreateClientFor(Developer);
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        var submitted = await AnswerAsync(developer, Developer, "submit");
        var draft = await AnswerAsync(developer, Developer, "save-draft");
        var othersDraft = await AnswerAsync(pm, TrackerApiFactory.Pm, "save-draft");
        await AttachAsync(developer, draft);
        await AttachAsync(pm, othersDraft);
        AddLink(draft, Developer);
        AddLink(othersDraft, TrackerApiFactory.Pm);
        var before = StoredResponses().Single(r => r.FormAssignmentId == submitted);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(developer, Developer)).StatusCode);

        var left = StoredResponses();
        Assert.Equal([submitted, othersDraft], left.Select(r => r.FormAssignmentId));
        Assert.Equal((before.UserEmail, before.Signature), (left[0].UserEmail, left[0].Signature));
        Assert.True(left[0].Verify(_api.Services.GetRequiredService<ISignatureService>()));
        Assert.Single(_api.StoredFiles());
        Assert.Equal(
            TrackerApiFactory.Pm, Assert.Single(_api.Business(db => db.FormLinks.IgnoreQueryFilters().ToList())).UserId);
    }

    [Fact]
    public async Task WhatThePersonWrote_Stays_ByADeletedUser()
    {
        using var developer = _api.CreateClientFor(Developer);
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        var items = $"api/projects/{_api.ProjectA.Id}/items";
        (await developer.PostAsJsonAsync(items, new CreateWorkItemRequest(
            WorkItemType.Issue, null, "Export fails", "", "", []))).EnsureSuccessStatusCode();
        (await developer.PostAsJsonAsync(
            $"{items}/1/comments", new AddCommentRequest("Every time"))).EnsureSuccessStatusCode();

        await DeleteAsync(developer, Developer);

        var timeline = await pm.GetFromJsonAsync<List<TimelineEntryDto>>($"{items}/1/timeline");
        Assert.Equal(
            [("Deleted user", null), ("Deleted user", "Every time")],
            timeline!.Select(e => (e.UserName, e.Comment?.Text)));
    }

    private static Task<HttpResponseMessage> DeleteAsync(HttpClient client, int userId) =>
        client.DeleteAsync($"api/users/{userId}/personal-data");

    /// <summary>Has the person answer a new form, and returns its assignment's id.</summary>
    private async Task<int> AnswerAsync(HttpClient client, int userId, string action)
    {
        var assignment = _api.AssignForm(_api.ProjectA, userId);
        using var answers = JsonDocument.Parse("{}");
        var response = await client.PostAsJsonAsync(
            $"api/form-assignments/{assignment.Id}/response/{action}",
            new SaveFormResponseRequest(answers.RootElement, null));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return assignment.Id;
    }

    private static async Task AttachAsync(HttpClient client, int assignmentId)
    {
        using var form = new MultipartFormDataContent
        {
            { new ByteArrayContent([0xFF, 0xD8, 0xFF]), "file", "screen.jpg" }
        };
        (await client.PostAsync($"api/form-assignments/{assignmentId}/response/attachments", form))
            .EnsureSuccessStatusCode();
    }

    private void AddLink(int assignmentId, int userId) => _api.Business(db =>
    {
        db.Add(new FormLink
        {
            OrganizationId = TrackerApiFactory.OrganizationA,
            ProjectId = _api.ProjectA.Id,
            FormAssignmentId = assignmentId,
            UserId = userId,
            TokenHash = BitConverter.GetBytes(assignmentId),
            IssuedAtUtc = DateTime.UtcNow,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(14)
        });
        return db.SaveChanges();
    });

    private AppUser StoredUser(int id) => _api.Security(security => security.AppUsers.Single(u => u.Id == id));

    private List<FormResponse> StoredResponses() => _api.Business(db =>
        db.FormResponses.IgnoreQueryFilters().AsNoTracking().OrderBy(r => r.Id).ToList());
}
