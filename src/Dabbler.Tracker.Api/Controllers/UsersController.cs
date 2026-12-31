using System.Linq.Expressions;
using Dabbler.Security.Authorization;
using Dabbler.Security.Data;
using Dabbler.Security.Entities;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Users;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Shared.Users;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>Everyone who can sign in, or could, for a SystemAdmin.</summary>
[ApiController]
[Route(ApiRoutes.Users)]
public class UsersController(
    TrackerDbContext db, DabblerSecurityDbContext security, PiiDeletionService pii) : ControllerBase
{
    private static readonly Expression<Func<AppUser, UserDto>> ToDto = user => new UserDto(
        user.Id,
        user.DisplayName,
        user.Email,
        user.IsActive,
        user.Roles.Where(r => r.DeletedAt == null).Select(r => r.Role!.Name).ToList());

    /// <summary>All users but those whose personal data was deleted.</summary>
    private IQueryable<AppUser> Users => security.AppUsers.Where(user => user.DeletedAt == null);

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<UserDto>>> List(CancellationToken ct) =>
        RefuseUnlessSystemAdmin() is { } refusal
            ? refusal
            : await Users.OrderBy(user => user.DisplayName).ThenBy(user => user.Email).Select(ToDto).ToListAsync(ct);

    [HttpGet("{userId:int}")]
    public async Task<ActionResult<UserDetailsDto>> Get(int userId, CancellationToken ct)
    {
        if (RefuseUnlessSystemAdmin() is { } refusal)
        {
            return refusal;
        }

        if (await Users.Where(user => user.Id == userId).Select(ToDto).SingleOrDefaultAsync(ct) is not { } user)
        {
            return NotFound();
        }

        var projects = await db.ProjectMembers
            .Where(member => member.UserId == userId)
            .Join(db.Projects, member => member.ProjectId, project => project.Id, (member, project) => new
            {
                project.Id, project.Name, project.IsArchived, member.Roles
            })
            .OrderBy(project => project.IsArchived).ThenBy(project => project.Name)
            .ToListAsync(ct);

        return new UserDetailsDto(user, projects
            .Select(project => new UserProjectDto(
                project.Id,
                project.Name,
                project.IsArchived,
                project.Roles.Select(role => Enum.Parse<ProjectRole>(role.ToString())).ToList()))
            .ToList());
    }

    /// <summary>
    /// Changes a user's name, and whether they can sign in. Someone who is
    /// deactivated is refused from their next request on, and all they did stays.
    /// </summary>
    [HttpPut("{userId:int}")]
    public async Task<ActionResult> Change(int userId, ChangeUserRequest request, CancellationToken ct)
    {
        if (RefuseUnlessSystemAdmin() is { } refusal)
        {
            return refusal;
        }

        if (await Users.SingleOrDefaultAsync(user => user.Id == userId, ct) is not { } user)
        {
            return NotFound();
        }

        // So that there is always a SystemAdmin who can sign in.
        if (userId == User.UserId() && request.IsActive == false)
        {
            return Problem("You cannot deactivate yourself.", statusCode: StatusCodes.Status400BadRequest);
        }

        user.DisplayName = request.Name.Trim();
        user.IsActive = request.IsActive!.Value;
        await security.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>
    /// Deletes what identifies a person, for good. The person does this
    /// themselves, or a SystemAdmin does it for them.
    /// </summary>
    [HttpDelete("{userId:int}/personal-data")]
    public async Task<ActionResult> DeletePersonalData(int userId, CancellationToken ct)
    {
        if (User.UserId() != userId && !User.IsInRole(BakedInRoles.SystemAdmin))
        {
            return Problem(
                "Only a SystemAdmin can delete someone else's personal data.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        return await pii.DeleteAsync(userId, User.UserId(), ct) ? NoContent() : NotFound();
    }

    private ObjectResult? RefuseUnlessSystemAdmin() => User.IsInRole(BakedInRoles.SystemAdmin)
        ? null
        : Problem("Only a SystemAdmin can see and change users.", statusCode: StatusCodes.Status403Forbidden);
}
