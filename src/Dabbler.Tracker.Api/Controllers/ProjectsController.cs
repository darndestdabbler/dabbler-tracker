using Dabbler.Security.Authorization;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Projects;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;
using SharedProjectRole = Dabbler.Tracker.Shared.Projects.ProjectRole;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>The projects the caller is a member of, and those a SystemAdmin can step in on.</summary>
[ApiController]
[Route(ApiRoutes.Projects)]
public class ProjectsController(TrackerDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<ProjectDto>> List(CancellationToken ct)
    {
        var userId = User.UserId();
        var rows = await db.Projects
            .Where(project => db.ProjectMembers.Any(m => m.ProjectId == project.Id && m.UserId == userId))
            .OrderBy(project => project.IsArchived).ThenBy(project => project.Name)
            .Select(project => new
            {
                project,
                members = db.ProjectMembers.Where(m => m.ProjectId == project.Id).ToList()
            })
            .ToListAsync(ct);

        return rows.Select(row => ToDto(row.project, row.members)).ToList();
    }

    [HttpGet("{projectId:int}")]
    public async Task<ActionResult<ProjectDto>> Get(int projectId, CancellationToken ct)
    {
        if (await db.FindMembershipAsync(projectId, User, ct) is null)
        {
            return NotFound();
        }

        var project = await db.Projects.SingleAsync(p => p.Id == projectId, ct);
        return ToDto(project, await db.ProjectMembers.Where(m => m.ProjectId == projectId).ToListAsync(ct));
    }

    /// <summary>Creates a project in the caller's active organization, with the caller as its first PM.</summary>
    [HttpPost]
    public async Task<ActionResult<ProjectDto>> Create(ProjectNameRequest request, CancellationToken ct)
    {
        if (db.ActiveOrganizationId is not { } organizationId)
        {
            return Problem(
                "You are not in an organization, and a project belongs to one.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        // Two saves, because the membership needs the project's new id.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var project = new Project { OrganizationId = organizationId, Name = request.Name.Trim() };
        db.Add(project);
        await db.SaveChangesAsync(ct);

        var membership = new ProjectMember
        {
            OrganizationId = project.OrganizationId,
            ProjectId = project.Id,
            UserId = User.UserId(),
            Roles = [ProjectRole.PM]
        };
        db.Add(membership);
        await db.SaveChangesAsync(ct);

        await transaction.CommitAsync(ct);

        return CreatedAtAction(nameof(Get), new { projectId = project.Id }, ToDto(project, [membership]));
    }

    [HttpPut("{projectId:int}")]
    public async Task<ActionResult> Rename(int projectId, ProjectNameRequest request, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        var project = await db.Projects.SingleAsync(p => p.Id == projectId, ct);
        project.Name = request.Name.Trim();
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Keeps the project to be read, and refuses changes to it and to what it holds.</summary>
    [HttpPost("{projectId:int}/archive")]
    [AllowOnArchivedProject]
    public Task<ActionResult> Archive(int projectId, CancellationToken ct) =>
        SetArchivedAsync(projectId, true, ct);

    /// <summary>Brings an archived project back, as it was.</summary>
    [HttpPost("{projectId:int}/restore")]
    [AllowOnArchivedProject]
    public Task<ActionResult> Restore(int projectId, CancellationToken ct) =>
        SetArchivedAsync(projectId, false, ct);

    private async Task<ActionResult> SetArchivedAsync(int projectId, bool isArchived, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        var project = await db.Projects.SingleAsync(p => p.Id == projectId, ct);
        project.IsArchived = isArchived;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>
    /// The projects of the caller's active organization that they can step in
    /// on: those they are not a PM of, and none for anyone but a SystemAdmin.
    /// </summary>
    [HttpGet("step-in")]
    public async Task<IReadOnlyList<StepInProjectDto>> ListToStepIn(CancellationToken ct)
    {
        if (!User.IsInRole(BakedInRoles.SystemAdmin))
        {
            return [];
        }

        var userId = User.UserId();
        return await ActiveOrganizationsProjects
            .Where(project => !db.ProjectMembers.Any(m =>
                m.ProjectId == project.Id && m.UserId == userId && m.Roles.Contains(ProjectRole.PM)))
            .OrderBy(project => project.IsArchived).ThenBy(project => project.Name)
            .Select(project => new StepInProjectDto(project.Id, project.Name, project.IsArchived))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Makes a SystemAdmin a PM of the project, as when its own PM is ill or
    /// has left. Other roles they have on it stay. An archived project takes
    /// it too, or nobody could restore one that has no PM.
    /// </summary>
    [HttpPost("{projectId:int}/step-in")]
    [AllowOnArchivedProject]
    public async Task<ActionResult> StepIn(int projectId, CancellationToken ct)
    {
        if (!User.IsInRole(BakedInRoles.SystemAdmin))
        {
            return Problem(
                "Only a SystemAdmin can step in as a project's PM.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (await ActiveOrganizationsProjects.SingleOrDefaultAsync(p => p.Id == projectId, ct) is not { } project)
        {
            return NotFound();
        }

        var membership = await db.FindMembershipAsync(projectId, User, ct);
        if (membership is null)
        {
            db.Add(new ProjectMember
            {
                OrganizationId = project.OrganizationId,
                ProjectId = projectId,
                UserId = User.UserId(),
                Roles = [ProjectRole.PM]
            });
        }
        else if (!membership.Roles.Contains(ProjectRole.PM))
        {
            membership.Roles = [.. membership.Roles, ProjectRole.PM];
        }

        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Named here, because the context shows a SystemAdmin every organization's projects.</summary>
    private IQueryable<Project> ActiveOrganizationsProjects =>
        db.Projects.Where(p => p.OrganizationId == db.ActiveOrganizationId);

    /// <summary>The project as the caller, who is one of its members, sees it.</summary>
    private ProjectDto ToDto(Project project, IReadOnlyList<ProjectMember> members)
    {
        var caller = members.Single(m => m.UserId == User.UserId());
        return new ProjectDto(
            project.Id,
            project.Name,
            project.IsArchived,
            ToShared(caller.Roles),
            ToShared(caller.ActingRoles(members)),
            ProjectMember.DevelopersServeAsPm(members));
    }

    private static List<SharedProjectRole> ToShared(IEnumerable<ProjectRole> roles) =>
        roles.Select(role => Enum.Parse<SharedProjectRole>(role.ToString())).ToList();
}
