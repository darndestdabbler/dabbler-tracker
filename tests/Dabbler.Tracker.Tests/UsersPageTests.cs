using Bunit;
using Dabbler.Security.Abstractions;
using Dabbler.Security.Authorization;
using Dabbler.Security.Services;
using Dabbler.Tracker.Shared.Users;
using Dabbler.Tracker.Tests.Api;
using Dabbler.Tracker.Web.Components.Pages.Admin;
using Dabbler.Tracker.Web.Data;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class UsersPageTests : BunitContext, IAsyncLifetime
{
    private readonly TrackerApiFactory _security = new();
    private readonly FakeTrackerApi _api = new();

    public UsersPageTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_api));
        // For the library's list, which reads the database itself.
        Services.AddScoped(_ => _security.CreateSecurityContext());
        Services.AddScoped<IUserService, UserService>();
        JSInterop.Mode = JSRuntimeMode.Loose;
        Render<MudPopoverProvider>();

        _api.Answer("GET api/users", new List<UserDto>
        {
            new(4, "Ann", "ann@example.test", true, [BakedInRoles.SystemAdmin]),
            new(5, "Bob", "bob@other.test", false, [])
        });
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        await _security.DisposeAsync();
    }

    [Theory]
    [InlineData(" ANN ", "Ann|ann@example.test|Active|SystemAdmin")]
    [InlineData("other.test", "Bob|bob@other.test|Inactive|")]
    public async Task Search_FindsUsersByAPartOfTheirNameOrAddress(string search, string found)
    {
        var page = Render<UsersPage>();
        Assert.Equal("User Management", page.Find("h1").TextContent);

        await page.Find("#search-users").InputAsync(search);

        Assert.Equal([found], page.FindAll("[data-testid=found-users] tbody tr").Select(row =>
            string.Join("|", row.Children.Select(cell => cell.TextContent.Trim()))));
        Assert.StartsWith("/admin/users/", page.Find("[data-testid=found-users] a").GetAttribute("href"));
        Assert.DoesNotContain("User Management", page.Markup);

        await page.Find("#search-users").InputAsync("");

        Assert.Equal("User Management", page.Find("h1").TextContent);
    }

    [Fact]
    public async Task WhenNobodyIsFound_ThePageSaysSo()
    {
        var page = Render<UsersPage>();

        await page.Find("#search-users").InputAsync("nobody like it");

        Assert.Single(page.FindAll("[data-testid=none-found]"));
    }

    [Fact]
    public void WhenTheApiIsDown_ThePageSaysSo()
    {
        _api.IsDown = true;

        Assert.Contains("cannot be reached", Render<UsersPage>().Find("[data-testid=error]").TextContent);
    }
}
