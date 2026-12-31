using System.Net;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using Dabbler.Security.Authorization;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Shared.Users;
using Dabbler.Tracker.Web.Components.Pages.Admin;
using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class UserPageTests : BunitContext, IAsyncLifetime
{
    private const string Get = "GET api/users/5";
    private const string Put = "PUT api/users/5";
    private const string Delete = "DELETE api/users/5/personal-data";

    private readonly FakeTrackerApi _api = new();
    private readonly BunitAuthorizationContext _signedIn;

    public UserPageTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;
        _signedIn = AddAuthorization();
        _signedIn.SetAuthorized("Ann").SetClaims(new Claim(ClaimTypes.NameIdentifier, "4"));

        AnswerWith(isActive: true);
        _api.Answer(Put, status: HttpStatusCode.NoContent);
        _api.Answer(Delete, status: HttpStatusCode.NoContent);
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void AUser_IsShown_WithTheirRoles_AndTheirProjectsWithTheRolesOnThem()
    {
        var page = Open();

        Assert.Equal("Bob", page.Find("h1").TextContent);
        Assert.Equal("bob@example.test", page.Find("[data-testid=address]").TextContent);
        Assert.Equal(BakedInRoles.SystemAdmin, page.Find("[data-testid=roles]").TextContent);
        Assert.Equal(
            ["Website|PM, End user", "Old site (archived)|Developer"],
            page.FindAll("[data-testid=projects] tbody tr").Select(row =>
                string.Join("|", row.Children.Select(cell => cell.TextContent.Trim()))));
        Assert.Single(page.FindAll("a[href='/admin/users/5/roles']"));
        Assert.Empty(page.FindAll("[data-testid=inactive]"));
    }

    [Theory]
    [InlineData(true, "Deactivate")]
    [InlineData(false, "Activate")]
    public async Task DeactivatingAndActivating_KeepTheName_AndShowTheNewState(bool isActive, string button)
    {
        AnswerWith(isActive);
        var page = Open();
        AnswerWith(!isActive);

        await Button(page, button).ClickAsync(new());

        Assert.Contains($$"""{{Put}} {"name":"Bob","isActive":{{(isActive ? "false" : "true")}}}""", _api.Requests);
        Assert.Equal(isActive ? 1 : 0, page.FindAll("[data-testid=inactive]").Count);
    }

    [Fact]
    public async Task Rename_SendsTheName_AndKeepsTheState()
    {
        AnswerWith(isActive: false);
        var page = Open();

        await page.Find("#user-name").InputAsync("Robert");
        await page.Find("[data-testid=rename]").SubmitAsync();

        Assert.Contains($$"""{{Put}} {"name":"Robert","isActive":false}""", _api.Requests);
    }

    [Fact]
    public async Task ARefusedChange_ShowsTheReason()
    {
        _api.Refuse(Put, HttpStatusCode.Forbidden, new { detail = "Only a SystemAdmin can." });
        var page = Open();

        await Button(page, "Deactivate").ClickAsync(new());

        Assert.Equal("Only a SystemAdmin can.", page.Find("[data-testid=error]").TextContent.Trim());
    }

    [Theory]
    [InlineData("Delete", true)]
    [InlineData("Cancel", false)]
    public async Task DeletingPersonalData_AsksFirst_AndThenGoesBackToTheUsers(string answer, bool deletes)
    {
        var dialogs = Render<MudDialogProvider>();
        var page = Open();

        var deleting = Button(page, "Delete personal data").ClickAsync(new());
        dialogs.WaitForElement(".mud-dialog");
        await dialogs.FindAll("button").Single(button => button.TextContent.Trim() == answer).ClickAsync(new());
        await deleting;

        Assert.Equal(deletes, _api.Requests.Contains(Delete));
        Assert.Equal(deletes, Services.GetRequiredService<NavigationManager>().Uri.EndsWith("/admin/users"));
    }

    [Fact]
    public void OnesOwnAccount_CanBeRenamedOnly()
    {
        _signedIn.SetClaims(new Claim(ClaimTypes.NameIdentifier, "5"));

        var page = Open();

        Assert.Single(page.FindAll("[data-testid=own-account]"));
        Assert.Empty(page.FindAll("a[href='/admin/users/5/roles']"));
        Assert.Equal(["Rename"], page.FindAll("button").Select(button => button.TextContent.Trim()));
    }

    [Fact]
    public void AUserWhoIsGone_IsSaidToBe()
    {
        _api.Refuse(Get, HttpStatusCode.NotFound, new { });

        Assert.Contains("not found", Open().Find("[data-testid=error]").TextContent);
    }

    private void AnswerWith(bool isActive) => _api.Answer(Get, new UserDetailsDto(
        new(5, "Bob", "bob@example.test", isActive, [BakedInRoles.SystemAdmin]),
        [
            new(7, "Website", false, [ProjectRole.PM, ProjectRole.EndUser]),
            new(3, "Old site", true, [ProjectRole.Developer])
        ]));

    private IRenderedComponent<UserPage> Open() => Render<UserPage>(page => page.Add(p => p.UserId, 5));

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<UserPage> page, string text) =>
        page.FindAll("button").Single(button => button.TextContent.Trim() == text);
}
