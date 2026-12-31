using Dabbler.Security.Entities;
using Dabbler.Tracker.Tests.Api;
using Dabbler.Tracker.Web.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class RemovedRoleInterceptorTests : IDisposable
{
    private const int Admin = TrackerApiFactory.Pm;
    private const int Developer = TrackerApiFactory.Developer;

    private readonly TrackerApiFactory _api = new();

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task ARoleMarkedAsDeleted_IsGone_AndCanBeGivenAgain_AndOtherRolesStay()
    {
        _api.MakeSystemAdmin(Admin);
        _api.MakeSystemAdmin(Developer);
        await using var db = _api.CreateSecurityContext(new RemovedRoleInterceptor());

        // As the library's page takes a role away, and gives it.
        var role = await db.AppUserRoles.SingleAsync(r => r.UserId == Developer);
        role.DeletedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        Assert.Equal([Admin], UsersWithTheRole());

        db.Add(new AppUserRole { UserId = Developer, RoleId = role.RoleId });
        await db.SaveChangesAsync();

        Assert.Equal([Admin, Developer], UsersWithTheRole());
    }

    private List<int> UsersWithTheRole() =>
        _api.Security(db => db.AppUserRoles.Select(r => r.UserId).Order().ToList());
}
