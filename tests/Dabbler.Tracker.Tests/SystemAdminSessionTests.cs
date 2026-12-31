using System.Security.Claims;
using Dabbler.Security.Services;
using Dabbler.Tracker.Tests.Api;
using Dabbler.Tracker.Web.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class SystemAdminSessionTests : IDisposable
{
    private const int Admin = TrackerApiFactory.NotOnTheProject;

    private readonly TrackerApiFactory _api = new();

    public SystemAdminSessionTests() => _api.MakeSystemAdmin(Admin);

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task ASystemAdmin_StaysSignedIn_UntilTheyAreDeactivated()
    {
        var user = await SignInAsync(Admin);
        Assert.False(await IsOverAsync(user));

        _api.Security(db => db.AppUsers.Where(u => u.Id == Admin)
            .ExecuteUpdate(set => set.SetProperty(u => u.IsActive, false)));

        Assert.True(await IsOverAsync(user));
    }

    [Fact]
    public async Task ASystemAdmin_WhoLosesTheRole_IsSignedOut()
    {
        var user = await SignInAsync(Admin);

        // As the library's page takes a role away.
        _api.Security(db => db.AppUserRoles.Where(r => r.UserId == Admin)
            .ExecuteUpdate(set => set.SetProperty(r => r.DeletedAt, DateTime.UtcNow)));

        Assert.True(await IsOverAsync(user));
    }

    [Fact]
    public async Task AnyoneElse_IsLeftToTheApi() =>
        Assert.False(await IsOverAsync(await SignInAsync(TrackerApiFactory.Developer)));

    private Task<ClaimsPrincipal> SignInAsync(int userId) =>
        AskAsync(async sessions => (await sessions.CreatePrincipalAsync(userId))!);

    private Task<bool> IsOverAsync(ClaimsPrincipal user) =>
        AskAsync(sessions => SystemAdminSession.IsOverAsync(user, sessions, CancellationToken.None));

    private async Task<T> AskAsync<T>(Func<IUserSessionContextService, Task<T>> ask)
    {
        using var scope = _api.Services.CreateScope();
        return await ask(scope.ServiceProvider.GetRequiredService<IUserSessionContextService>());
    }
}
