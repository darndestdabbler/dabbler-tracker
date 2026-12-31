using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using Dabbler.Security.Abstractions;
using Dabbler.Security.Authorization;
using Dabbler.Security.Entities;
using Dabbler.Security.Services;
using Dabbler.Tracker.Tests.Api;
using Dabbler.Tracker.Web.Components;
using Dabbler.Tracker.Web.Components.Layout;
using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

/// <summary>Who reaches the pages of users and roles, by their address and by the menu.</summary>
public sealed class AdminPagesTests : BunitContext, IAsyncLifetime
{
    private readonly TrackerApiFactory _api = new();
    private readonly FakeTrackerApi _tracker = new();
    private readonly BunitAuthorizationContext _user;

    public AdminPagesTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_tracker));
        Services.AddScoped(_ => _api.CreateSecurityContext());
        Services.AddScoped<IUserService, UserService>();
        Services.AddScoped<IExternalLoginService, ExternalLoginService>();
        JSInterop.Mode = JSRuntimeMode.Loose;
        _user = AddAuthorization();

        _api.Security(security =>
        {
            security.Add(new AppRole { Name = BakedInRoles.SystemAdmin, Description = "All of it" });
            return security.SaveChanges();
        });
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        await _api.DisposeAsync();
    }

    [Theory]
    [InlineData("/admin/users", "User Management", "developer@example.test")]
    [InlineData("/admin/users/new", "Create User", "Email Address")]
    [InlineData("/admin/users/11/roles", "Role Assignments", "developer (developer@example.test)")]
    [InlineData("/admin/roles", "Role Management", "All of it")]
    public void ASystemAdmin_OpensTheLibrarysPage(string address, string heading, string content)
    {
        _user.SetAuthorized("Admin").SetRoles(BakedInRoles.SystemAdmin);

        var page = Open(address);

        page.WaitForAssertion(() =>
        {
            Assert.Equal(heading, page.Find("h1").TextContent);
            Assert.Contains(content, page.Markup);
        });
    }

    [Fact]
    public void OnesOwnRoles_AreForAnotherSystemAdmin()
    {
        _user.SetAuthorized("Admin").SetRoles(BakedInRoles.SystemAdmin)
            .SetClaims(new Claim(ClaimTypes.NameIdentifier, "11"));

        var page = Open("/admin/users/11/roles");

        Assert.Single(page.FindAll("[data-testid=own-roles]"));
        Assert.DoesNotContain("Role Assignments", page.Markup);
    }

    [Theory]
    [InlineData("/admin/users")]
    [InlineData("/admin/users/new")]
    [InlineData("/admin/users/11")]
    [InlineData("/admin/users/11/roles")]
    [InlineData("/admin/roles")]
    [InlineData("/admin/audit")]
    public void AnyoneElse_IsRefused(string address)
    {
        _user.SetAuthorized("Developer").SetRoles("UserAdministrator");

        var page = Open(address);

        Assert.Single(page.FindAll("[data-testid=access-denied-card]"));
        Assert.Empty(page.FindAll("h1"));
    }

    /// <summary>The audit needs SQL Server's history tables, so its page is only looked up here.</summary>
    [Fact]
    public void EveryAdminPage_AsksForSystemAdmin()
    {
        var pages = typeof(Routes).Assembly.GetTypes()
            .Where(type => type.GetCustomAttributes(typeof(RouteAttribute), false)
                .Cast<RouteAttribute>().Any(route => route.Template.StartsWith("/admin")))
            .ToList();

        Assert.NotEmpty(pages);
        Assert.All(pages, page => Assert.Equal(
            BakedInRoles.SystemAdmin,
            Assert.Single(page.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>()).Roles));
    }

    [Theory]
    [InlineData(BakedInRoles.SystemAdmin, true)]
    [InlineData("UserAdministrator", false)]
    public void TheMenu_ShowsThePages_ToASystemAdminOnly(string role, bool shown)
    {
        _user.SetAuthorized("Somebody").SetRoles(role);

        var links = Render<MainLayout>().FindAll("nav a").Select(link => link.GetAttribute("href")).ToList();

        Assert.Equal(
            shown ? ["/", "/projects", "/admin/users", "/admin/roles", "/admin/audit"] : ["/", "/projects"], links);
    }

    private IRenderedComponent<Routes> Open(string address)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(address);
        return Render<Routes>();
    }
}
