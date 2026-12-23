using Dabbler.Security.Data;
using Dabbler.Security.Entities;
using Dabbler.Tracker.Api;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Projects;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>
/// The Api hosted in memory, with its business and security databases in
/// SQLite. Organization A has a project with a PM and a developer, and one
/// person who is on no project; organization B has a project with its own PM.
/// </summary>
public sealed class TrackerApiFactory : WebApplicationFactory<CurrentUser>
{
    public const int OrganizationA = 1;
    public const int OrganizationB = 2;

    public const int Pm = 10;
    public const int Developer = 11;
    public const int NotOnTheProject = 12;
    public const int PmInB = 20;
    public const int WithoutOrganization = 30;

    // Each in-memory database lasts as long as its connection is open.
    private readonly SqliteConnection _business = new("DataSource=:memory:");
    private readonly SqliteConnection _security = new("DataSource=:memory:");

    public TrackerApiFactory()
    {
        _business.Open();
        _security.Open();

        using var security = CreateSecurityContext();
        security.Database.EnsureCreated();
        security.AddRange(
            new AppOrganization { Id = OrganizationA, Key = "a", Name = "Organization A" },
            new AppOrganization { Id = OrganizationB, Key = "b", Name = "Organization B" },
            User(Pm, "pm", OrganizationA),
            User(Developer, "developer", OrganizationA),
            User(NotOnTheProject, "other", OrganizationA),
            User(PmInB, "pm-in-b", OrganizationB),
            User(WithoutOrganization, "nowhere", organizationId: null));
        security.SaveChanges();

        ProjectA = new Project { OrganizationId = OrganizationA, Name = "Project A" };
        ProjectB = new Project { OrganizationId = OrganizationB, Name = "Project B" };
        Business(db =>
        {
            db.Database.EnsureCreated();
            db.AddRange(ProjectA, ProjectB);
            db.SaveChanges();
            db.AddRange(
                Member(ProjectA, Pm, ProjectRole.PM),
                Member(ProjectA, Developer, ProjectRole.Developer),
                Member(ProjectB, PmInB, ProjectRole.PM));
            return db.SaveChanges();
        });
    }

    public Project ProjectA { get; }

    public Project ProjectB { get; }

    /// <summary>A client whose requests carry what Web sends for this user.</summary>
    public HttpClient CreateClientFor(int userId)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(
            "X-Internal-Api-Key",
            Services.GetRequiredService<IConfiguration>()["DabblerSecurity:InternalApiKey"]);
        client.DefaultRequestHeaders.Add("X-App-User-Id", userId.ToString());
        return client;
    }

    /// <summary>
    /// Reads or writes the business database with no user. Its queries need
    /// IgnoreQueryFilters.
    /// </summary>
    public T Business<T>(Func<TrackerDbContext, T> use)
    {
        using var scope = Services.CreateScope();
        return use(scope.ServiceProvider.GetRequiredService<TrackerDbContext>());
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.ConfigureTestServices(services =>
        {
            var options = new DbContextOptionsBuilder<TrackerDbContext>().UseSqlite(_business).Options;
            services.AddScoped(provider =>
                ActivatorUtilities.CreateInstance<TrackerDbContext>(provider, options));
            services.AddScoped(_ => CreateSecurityContext());
        });

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        _business.Dispose();
        _security.Dispose();
    }

    private DabblerSecurityDbContext CreateSecurityContext() => new SqliteSecurityDbContext(
        new DbContextOptionsBuilder<DabblerSecurityDbContext>().UseSqlite(_security).Options);

    private static AppUser User(int id, string name, int? organizationId) => new()
    {
        Id = id,
        Email = $"{name}@example.test",
        DisplayName = name,
        IsProvisioned = true,
        IsActive = true,
        OrganizationMemberships = organizationId is { } organization
            ? [new AppUserOrganizationMembership { OrganizationId = organization, IsActive = true, IsDefault = true }]
            : []
    };

    private static ProjectMember Member(Project project, int userId, ProjectRole role) => new()
    {
        OrganizationId = project.OrganizationId,
        ProjectId = project.Id,
        UserId = userId,
        Roles = [role]
    };

    /// <summary>
    /// Dabbler.Security's model without its temporal period columns, which
    /// SQL Server fills in and SQLite would find missing.
    /// </summary>
    private sealed class SqliteSecurityDbContext(DbContextOptions<DabblerSecurityDbContext> options)
        : DabblerSecurityDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            foreach (var entity in modelBuilder.Model.GetEntityTypes().Where(e => e.IsTemporal()))
            {
                var period = new[] { entity.GetPeriodStartPropertyName()!, entity.GetPeriodEndPropertyName()! };
                entity.SetIsTemporal(false);
                foreach (var name in period)
                {
                    entity.RemoveProperty(name);
                }
            }
        }
    }
}
