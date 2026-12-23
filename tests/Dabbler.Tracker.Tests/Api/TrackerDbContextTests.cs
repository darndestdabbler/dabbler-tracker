using Dabbler.Security.Authorization;
using Dabbler.Tracker.Domain.Projects;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

public sealed class TrackerDbContextTests(TrackerDbFixture fixture) : IClassFixture<TrackerDbFixture>
{
    [Theory]
    [InlineData(TrackerDbFixture.OrganizationA, "Project A")]
    [InlineData(TrackerDbFixture.OrganizationB, "Project B")]
    public async Task Projects_InOneOrganization_LeavesOutTheOthers(int organizationId, string expected)
    {
        using var db = fixture.CreateContext(organizationId);

        var project = Assert.Single(await db.Projects.ToListAsync());

        Assert.Equal(expected, project.Name);
    }

    [Theory]
    [InlineData(TrackerDbFixture.OrganizationA, 10)]
    [InlineData(TrackerDbFixture.OrganizationB, 20)]
    public async Task ProjectMembers_InOneOrganization_LeavesOutTheOthers(int organizationId, int expectedUserId)
    {
        using var db = fixture.CreateContext(organizationId);

        var member = Assert.Single(await db.ProjectMembers.ToListAsync());

        Assert.Equal(expectedUserId, member.UserId);
    }

    [Fact]
    public async Task Find_WithAnotherOrganizationsId_ReturnsNull()
    {
        using var db = fixture.CreateContext(TrackerDbFixture.OrganizationA);

        Assert.Null(await db.Projects.FindAsync(fixture.ProjectB.Id));
        Assert.Null(await db.ProjectMembers.FindAsync(fixture.MemberB.Id));
    }

    [Fact]
    public async Task Queries_WithNoActiveOrganization_ReturnNothing()
    {
        using var db = fixture.CreateContext(organizationId: null, BakedInRoles.User);

        Assert.Empty(await db.Projects.ToListAsync());
        Assert.Empty(await db.ProjectMembers.ToListAsync());
    }

    [Fact]
    public async Task Queries_AsSystemAdmin_ReturnEveryOrganizations()
    {
        using var db = fixture.CreateContext(TrackerDbFixture.OrganizationA, BakedInRoles.SystemAdmin);

        Assert.Equal(2, await db.Projects.CountAsync());
        Assert.Equal(2, await db.ProjectMembers.CountAsync());
    }

    [Fact]
    public async Task ProjectMembers_KeepEveryRole()
    {
        using var db = fixture.CreateContext(TrackerDbFixture.OrganizationA);

        var member = await db.ProjectMembers.SingleAsync();

        Assert.Equal([ProjectRole.PM, ProjectRole.Developer], member.Roles);
    }
}
