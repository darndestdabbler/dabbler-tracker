using System.Security.Claims;
using Dabbler.Security.Authorization;
using Dabbler.Security.Services;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Projects;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>
/// Tracker's database in SQLite, in memory, with two organizations that
/// each have one project with one member.
/// </summary>
public sealed class TrackerDbFixture : IDisposable
{
    public const int OrganizationA = 1;
    public const int OrganizationB = 2;

    // The in-memory database lasts as long as this connection is open.
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public TrackerDbFixture()
    {
        _connection.Open();

        using var db = CreateContext(organizationId: null);
        db.Database.EnsureCreated();

        ProjectA = new Project { OrganizationId = OrganizationA, Name = "Project A" };
        ProjectB = new Project { OrganizationId = OrganizationB, Name = "Project B" };
        db.AddRange(ProjectA, ProjectB);
        db.SaveChanges();

        MemberA = new ProjectMember
        {
            OrganizationId = OrganizationA,
            ProjectId = ProjectA.Id,
            UserId = 10,
            Roles = [ProjectRole.PM, ProjectRole.Developer]
        };
        MemberB = new ProjectMember
        {
            OrganizationId = OrganizationB,
            ProjectId = ProjectB.Id,
            UserId = 20,
            Roles = [ProjectRole.EndUser]
        };
        db.AddRange(MemberA, MemberB);
        db.SaveChanges();
    }

    public Project ProjectA { get; }

    public Project ProjectB { get; }

    public ProjectMember MemberA { get; }

    public ProjectMember MemberB { get; }

    /// <summary>
    /// A context for a user whose active organization and roles are these,
    /// carried in the claims the Api's InternalUserMiddleware sets.
    /// </summary>
    public TrackerDbContext CreateContext(int? organizationId, params string[] roles)
    {
        var claims = roles.Select(role => new Claim(ClaimTypes.Role, role)).ToList();
        if (organizationId is { } id)
        {
            claims.Add(new Claim(
                UserSessionContextConstants.ActiveOrganizationIdClaimType, id.ToString()));
        }

        var user = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));

        return new TrackerDbContext(
            new DbContextOptionsBuilder<TrackerDbContext>().UseSqlite(_connection).Options,
            new FixedHttpContextAccessor { HttpContext = new DefaultHttpContext { User = user } },
            new OrganizationScopeFilter(),
            new PlatformBakedInRoleProvider());
    }

    public void Dispose() => _connection.Dispose();

    // HttpContextAccessor shares one context per async flow, so two
    // TrackerDbContexts in one test would see the same user.
    private sealed class FixedHttpContextAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }
}
