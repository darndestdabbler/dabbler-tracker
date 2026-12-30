using System.Security.Claims;
using Dabbler.Security.Authorization;
using Dabbler.Tracker.Api.ApiTokens;
using Dabbler.Tracker.Domain.Projects;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Data;

/// <summary>Who the caller is, and what they may do on a project.</summary>
public static class ProjectMembershipExtensions
{
    public static int UserId(this ClaimsPrincipal user) =>
        int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    /// <summary>The project of the API token that signed the request in.</summary>
    public static int TokenProjectId(this ClaimsPrincipal caller) =>
        int.Parse(caller.FindFirstValue(ApiTokenAuthenticationHandler.ProjectIdClaimType)!);

    /// <summary>The PM who issued the API token that signed the request in.</summary>
    public static int TokenIssuedByUserId(this ClaimsPrincipal caller) =>
        int.Parse(caller.FindFirstValue(ApiTokenAuthenticationHandler.IssuedByUserIdClaimType)!);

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
    /// The roles the caller acts in on the project, as
    /// <see cref="ProjectMember.ActingRoles"/> has them; null when
    /// <see cref="FindMembershipAsync"/> finds no membership.
    /// </summary>
    public static async Task<IReadOnlyList<ProjectRole>?> FindActingRolesAsync(
        this TrackerDbContext db, int projectId, ClaimsPrincipal user, CancellationToken ct)
    {
        var userId = user.UserId();
        var members = await db.ProjectMembers.AsNoTracking().Where(m => m.ProjectId == projectId).ToListAsync(ct);
        return members.SingleOrDefault(m => m.UserId == userId)?.ActingRoles(members);
    }

    /// <summary>
    /// Null when the caller acts as a PM of the project. Otherwise the refusal:
    /// 404 for someone who is not on the project, so that its existence does
    /// not leak, and 403 for a member without the role.
    /// </summary>
    public static Task<ActionResult?> RefuseUnlessPmAsync(
        this ControllerBase controller, TrackerDbContext db, int projectId, CancellationToken ct) =>
        controller.RefuseUnlessAsync(
            db, projectId, [ProjectRole.PM], "Only a PM of the project can do this.", ct);

    /// <summary>As <see cref="RefuseUnlessPmAsync"/>, for what a BA may do too.</summary>
    public static Task<ActionResult?> RefuseUnlessPmOrBaAsync(
        this ControllerBase controller, TrackerDbContext db, int projectId, CancellationToken ct) =>
        controller.RefuseUnlessAsync(
            db, projectId, [ProjectRole.PM, ProjectRole.BA], "Only a PM or BA of the project can do this.", ct);

    /// <summary>As <see cref="RefuseUnlessPmAsync"/>, for what a BA and a developer may do too.</summary>
    public static Task<ActionResult?> RefuseUnlessPmBaOrDeveloperAsync(
        this ControllerBase controller, TrackerDbContext db, int projectId, CancellationToken ct) =>
        controller.RefuseUnlessAsync(
            db,
            projectId,
            [ProjectRole.PM, ProjectRole.BA, ProjectRole.Developer],
            "Only a PM, BA or developer of the project can do this.",
            ct);

    /// <summary>
    /// As <see cref="RefuseUnlessPmAsync"/>, for what a SystemAdmin may do too,
    /// on or off the project, while it is of their active organization.
    /// </summary>
    public static async Task<ActionResult?> RefuseUnlessPmOrSystemAdminAsync(
        this ControllerBase controller, TrackerDbContext db, int projectId, CancellationToken ct) =>
        controller.User.IsInRole(BakedInRoles.SystemAdmin)
            && await db.Projects.AnyAsync(p => p.Id == projectId && p.OrganizationId == db.ActiveOrganizationId, ct)
            ? null
            : await controller.RefuseUnlessAsync(
                db, projectId, [ProjectRole.PM], "Only a PM of the project or a SystemAdmin can do this.", ct);

    private static async Task<ActionResult?> RefuseUnlessAsync(
        this ControllerBase controller,
        TrackerDbContext db,
        int projectId,
        ProjectRole[] allowed,
        string refusal,
        CancellationToken ct)
    {
        var roles = await db.FindActingRolesAsync(projectId, controller.User, ct);
        if (roles is null)
        {
            return controller.NotFound();
        }

        return roles.Intersect(allowed).Any()
            ? null
            : controller.Problem(refusal, statusCode: StatusCodes.Status403Forbidden);
    }
}
