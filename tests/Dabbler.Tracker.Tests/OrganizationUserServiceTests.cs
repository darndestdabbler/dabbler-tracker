using Dabbler.Security.Abstractions;
using Dabbler.Security.Services;
using Dabbler.Tracker.Tests.Api;
using Dabbler.Tracker.Web.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class OrganizationUserServiceTests : IDisposable
{
    private readonly TrackerApiFactory _api = new();

    public void Dispose() => _api.Dispose();

    [Theory]
    [InlineData(TrackerApiFactory.Pm, TrackerApiFactory.OrganizationA)]
    [InlineData(TrackerApiFactory.PmInB, TrackerApiFactory.OrganizationB)]
    public async Task ANewUser_IsInTheOrganizationOfWhoeverCreatesThem(int creator, int organization)
    {
        var user = await CreateAsync(creator);

        var membership = Assert.Single(_api.Security(db =>
            db.AppUserOrganizationMemberships.Where(m => m.UserId == user).ToList()));
        Assert.Equal((organization, true, true), (membership.OrganizationId, membership.IsActive, membership.IsDefault));
    }

    [Fact]
    public async Task WithoutAnOrganizationToGive_TheUserIsStillCreated()
    {
        var user = await CreateAsync(TrackerApiFactory.WithoutOrganization);

        Assert.Equal("new@example.test", _api.Security(db => db.AppUsers.Single(u => u.Id == user)).Email);
        Assert.Empty(_api.Security(db => db.AppUserOrganizationMemberships.Where(m => m.UserId == user).ToList()));
    }

    /// <summary>Through the interface, as the library's page does.</summary>
    private async Task<int> CreateAsync(int creator)
    {
        await using var db = _api.CreateSecurityContext();
        IUserService users = new OrganizationUserService(db, NullLogger<UserService>.Instance);
        return (await users.CreateAsync(" New@example.test ", "New", creator)).Id;
    }
}
