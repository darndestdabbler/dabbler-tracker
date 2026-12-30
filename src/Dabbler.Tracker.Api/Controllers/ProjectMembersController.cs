using Dabbler.Security.Data;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Projects;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;
using SharedProjectRole = Dabbler.Tracker.Shared.Projects.ProjectRole;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// The people on one project. Every member sees them; only a PM changes
/// them, and a project always keeps a PM, or a developer who serves as one.
/// </summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/members")]
public class ProjectMembersController(TrackerDbContext db, DabblerSecurityDbContext security) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ProjectMemberDto>>> List(int projectId, CancellationToken ct)
    {
        if (await db.FindMembershipAsync(projectId, User, ct) is null)
        {
            return NotFound();
        }

        var members = await MembersAsync(projectId, ct);
        var userIds = members.Select(member => member.UserId).ToList();
        var users = await security.AppUsers.AsNoTracking()
            .Where(user => userIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, ct);

        return members
            .Select(member => new ProjectMemberDto(
                member.UserId,
                users[member.UserId].DisplayName,
                users[member.UserId].Email,
                member.Roles.Select(role => Enum.Parse<SharedProjectRole>(role.ToString())).ToList()))
            .OrderBy(member => member.Name)
            .ToList();
    }

    /// <summary>Adds a person from the project's organization, found by email.</summary>
    [HttpPost]
    public async Task<ActionResult> Add(int projectId, AddProjectMemberRequest request, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        var project = await db.Projects.SingleAsync(p => p.Id == projectId, ct);
        var email = request.Email.Trim().ToLowerInvariant();
        var user = await security.AppUsers.AsNoTracking().SingleOrDefaultAsync(
            u => u.Email == email && u.IsActive && u.DeletedAt == null
                && u.OrganizationMemberships.Any(m =>
                    m.OrganizationId == project.OrganizationId && m.IsActive && m.DeletedAt == null),
            ct);
        if (user is null)
        {
            ModelState.AddModelError(nameof(request.Email), "Nobody in the project's organization has this email.");
            return ValidationProblem();
        }

        if (await db.ProjectMembers.AnyAsync(m => m.ProjectId == projectId && m.UserId == user.Id, ct))
        {
            return Problem("This person is already on the project.", statusCode: StatusCodes.Status409Conflict);
        }

        db.Add(new ProjectMember
        {
            OrganizationId = project.OrganizationId,
            ProjectId = projectId,
            UserId = user.Id,
            Roles = ToDomain(request.Roles)
        });
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPut("{userId:int}")]
    public async Task<ActionResult> ChangeRoles(
        int projectId, int userId, ChangeProjectRolesRequest request, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        var members = await MembersAsync(projectId, ct);
        if (members.SingleOrDefault(m => m.UserId == userId) is not { } member)
        {
            return NotFound();
        }

        member.Roles = ToDomain(request.Roles);
        return await SaveIfAPmRemainsAsync(members, ct);
    }

    /// <summary>Takes the person off the project, and off the items they were to see to.</summary>
    [HttpDelete("{userId:int}")]
    public async Task<ActionResult> Remove(int projectId, int userId, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        var members = await MembersAsync(projectId, ct);
        if (members.SingleOrDefault(m => m.UserId == userId) is not { } member)
        {
            return NotFound();
        }

        members.Remove(member);
        db.Remove(member);
        var assigned = await db.WorkItems
            .Where(i => i.ProjectId == projectId && i.AssigneeUserId == userId).ToListAsync(ct);
        assigned.ForEach(item => item.Assign(null, User.UserId(), DateTime.UtcNow));
        return await SaveIfAPmRemainsAsync(members, ct);
    }

    private Task<List<ProjectMember>> MembersAsync(int projectId, CancellationToken ct) =>
        db.ProjectMembers.Where(m => m.ProjectId == projectId).ToListAsync(ct);

    /// <summary>Without anyone who acts as a PM, nobody could manage the project again.</summary>
    private async Task<ActionResult> SaveIfAPmRemainsAsync(
        IReadOnlyList<ProjectMember> membersAfterTheChange, CancellationToken ct)
    {
        if (!membersAfterTheChange.Any(m => m.ActingRoles(membersAfterTheChange).Contains(ProjectRole.PM)))
        {
            return Problem("A project needs at least one PM or developer.", statusCode: StatusCodes.Status409Conflict);
        }

        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private static List<ProjectRole> ToDomain(IEnumerable<SharedProjectRole> roles) =>
        roles.Distinct().Select(role => Enum.Parse<ProjectRole>(role.ToString())).ToList();
}
