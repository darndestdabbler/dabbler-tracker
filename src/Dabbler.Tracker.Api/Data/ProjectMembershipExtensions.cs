using System.Security.Claims;
using Dabbler.Tracker.Domain.Projects;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Data;

/// <summary>Who the caller is, and what they may do on a project.</summary>
public static class ProjectMembershipExtensions
{
    public static int UserId(this ClaimsPrincipal user) =>
        int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    /// <summary>
    /// The caller's membership of the project; null when they have none, or
    /// when the project is another organization's.
    /// </summary>
    public static Task<ProjectMember?> FindMembershipAsync(
        this TrackerDbContext db, int projectId, ClaimsPrincipal user, CancellationToken ct)
    {
        var userId = user.UserId();
        return db.ProjectMembers.SingleOrDefaultAsync(
            m => m.ProjectId == projectId && m.UserId == userId, ct);
    }

    /// <summary>
    /// Null when the caller is a PM of the project. Otherwise the refusal:
    /// 404 for someone who is not on the project, so that its existence does
    /// not leak, and 403 for a member without the role.
    /// </summary>
    public static async Task<ActionResult?> RefuseUnlessPmAsync(
        this ControllerBase controller, TrackerDbContext db, int projectId, CancellationToken ct)
    {
        var membership = await db.FindMembershipAsync(projectId, controller.User, ct);
        if (membership is null)
        {
            return controller.NotFound();
        }

        return membership.Roles.Contains(ProjectRole.PM)
            ? null
            : controller.Problem("Only a PM of the project can do this.", statusCode: StatusCodes.Status403Forbidden);
    }
}
