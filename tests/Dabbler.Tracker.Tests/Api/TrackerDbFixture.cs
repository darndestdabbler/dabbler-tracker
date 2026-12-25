using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dabbler.Security.Authorization;
using Dabbler.Security.Services;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Attachments;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>
/// Tracker's database in SQLite, in memory, with two organizations that
/// each have one project with one member, one form assigned to them, with its
/// link and a draft of their answers, and one work item with an attachment and
/// a comment.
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

        AssignmentA = AddAssignedForm(db, ProjectA, "Form A", MemberA.UserId);
        AssignmentB = AddAssignedForm(db, ProjectB, "Form B", MemberB.UserId);

        var itemA = CreateItem(ProjectA, "Item A");
        var itemB = CreateItem(ProjectB, "Item B");
        db.AddRange(itemA, itemB);
        db.SaveChanges();

        db.AddRange(Attach(itemA, "a.form.json"), Attach(itemB, "b.form.json"));
        db.AddRange(
            Comment.Create(itemA, "About A", null, 10, DateTime.UtcNow),
            Comment.Create(itemB, "About B", null, 20, DateTime.UtcNow));
        db.SaveChanges();
    }

    public Project ProjectA { get; }

    public Project ProjectB { get; }

    public ProjectMember MemberA { get; }

    public ProjectMember MemberB { get; }

    public FormAssignment AssignmentA { get; }

    public FormAssignment AssignmentB { get; }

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

    private static WorkItem CreateItem(Project project, string title) => WorkItem.Create(
        project,
        WorkItemType.Requirement,
        number: 1,
        priorityRank: 1,
        parent: null,
        new WorkItemContent(title, "", "", [(null, "Works")]),
        reporterUserId: 10,
        DateTime.UtcNow,
        out _)!;

    private static Attachment Attach(WorkItem item, string fileName) => Attachment.ForWorkItem(
        item, fileName, new MemoryStream("""{"formTitle":"Sample","sections":[{"name":"a"}]}"""u8.ToArray()), 10, DateTime.UtcNow, out _)!;

    private static FormAssignment AddAssignedForm(TrackerDbContext db, Project project, string name, int userId)
    {
        var form = new FormDefinition
        {
            OrganizationId = project.OrganizationId,
            ProjectId = project.Id,
            Name = name
        };
        db.Add(form);
        db.SaveChanges();

        using var definition = JsonDocument.Parse("""{"formTitle":"Sample","sections":[{"name":"a"}]}""");
        var version = FormVersion.Publish(
            form, 1, FormPurpose.Verify, definition.RootElement, userId, DateTime.UtcNow, out _)!;
        db.Add(version);
        db.SaveChanges();

        var assignment = new FormAssignment
        {
            OrganizationId = project.OrganizationId,
            FormVersionId = version.Id,
            UserId = userId,
            AssignedByUserId = userId,
            AssignedAtUtc = DateTime.UtcNow
        };
        db.Add(assignment);
        db.SaveChanges();

        db.Add(new FormLink
        {
            OrganizationId = project.OrganizationId,
            ProjectId = project.Id,
            FormAssignmentId = assignment.Id,
            UserId = userId,
            TokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(name)),
            IssuedAtUtc = DateTime.UtcNow,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(14)
        });

        var response = FormResponse.Start(assignment, version, form, "member@example.test");
        response.SaveDraft(definition.RootElement, DateTime.UtcNow);
        db.Add(response);
        db.SaveChanges();
        return assignment;
    }

    // HttpContextAccessor shares one context per async flow, so two
    // TrackerDbContexts in one test would see the same user.
    private sealed class FixedHttpContextAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }
}
