using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Projects;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;
using SharedProjectRole = Dabbler.Tracker.Shared.Projects.ProjectRole;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>The projects the caller is a member of.</summary>
[ApiController]
[Route(ApiRoutes.Projects)]
public class ProjectsController(TrackerDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<ProjectDto>> List(CancellationToken ct)
    {
        var userId = User.UserId();
        var rows = await db.ProjectMembers
            .Where(member => member.UserId == userId)
            .Join(db.Projects, member => member.ProjectId, project => project.Id,
                (member, project) => new { member, project })
            .OrderBy(row => row.project.IsArchived).ThenBy(row => row.project.Name)
            .ToListAsync(ct);

        return rows.Select(row => ToDto(row.project, row.member)).ToList();
    }

    [HttpGet("{projectId:int}")]
    public async Task<ActionResult<ProjectDto>> Get(int projectId, CancellationToken ct)
    {
        var membership = await db.FindMembershipAsync(projectId, User, ct);
        if (membership is null)
        {
            return NotFound();
        }

        var project = await db.Projects.SingleAsync(p => p.Id == projectId, ct);
        return ToDto(project, membership);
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

        return CreatedAtAction(nameof(Get), new { projectId = project.Id }, ToDto(project, membership));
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

    [HttpPost("{projectId:int}/archive")]
    public async Task<ActionResult> Archive(int projectId, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        var project = await db.Projects.SingleAsync(p => p.Id == projectId, ct);
        project.IsArchived = true;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private static ProjectDto ToDto(Project project, ProjectMember membership) => new(
        project.Id,
        project.Name,
        project.IsArchived,
        membership.Roles.Select(role => Enum.Parse<SharedProjectRole>(role.ToString())).ToList());
}
