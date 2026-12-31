using Dabbler.Security.Authorization;
using Dabbler.Tracker.Api.ApiTokens;
using Dabbler.Tracker.Domain.Projects;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Data;

/// <summary>Marks an action that an archived project takes, though it is not a GET.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AllowOnArchivedProjectAttribute : Attribute;

/// <summary>
/// Refuses every change to an archived project and to what it holds, before
/// the action runs. It tells only those who may see the project that it is
/// archived; the action itself refuses everyone else.
/// </summary>
public sealed class ArchivedProjectFilter(TrackerDbContext db) : IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var method = context.HttpContext.Request.Method;
        if (!HttpMethods.IsGet(method)
            && !HttpMethods.IsHead(method)
            && !context.ActionDescriptor.EndpointMetadata.OfType<AllowOnArchivedProjectAttribute>().Any()
            && await FindProjectAsync(context) is { ReasonToRefuseChanges: { } reason })
        {
            context.Result = new ObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Detail = reason
            })
            {
                StatusCode = StatusCodes.Status409Conflict
            };
            return;
        }

        await next();
    }

    /// <summary>
    /// The project the request is about: its API token's, the one in its
    /// address, or that of the caller's form assignment in its address. Null
    /// when there is none, or the caller may not see it.
    /// </summary>
    private async Task<Project?> FindProjectAsync(ResourceExecutingContext context)
    {
        var caller = context.HttpContext.User;
        var ct = context.HttpContext.RequestAborted;
        var projects = db.Projects.AsNoTracking();
        if (caller.HasClaim(claim => claim.Type == ApiTokenAuthenticationHandler.ProjectIdClaimType))
        {
            var tokenProjectId = caller.TokenProjectId();
            return await projects.SingleOrDefaultAsync(p => p.Id == tokenProjectId, ct);
        }

        if (RouteId("projectId") is { } projectId)
        {
            projects = projects.Where(p => p.Id == projectId);
        }
        else if (RouteId("assignmentId") is { } assignmentId)
        {
            var assigneeId = caller.UserId();
            projects =
                from assignment in db.FormAssignments
                join version in db.FormVersions on assignment.FormVersionId equals version.Id
                join form in db.FormDefinitions on version.FormDefinitionId equals form.Id
                join project in projects on form.ProjectId equals project.Id
                where assignment.Id == assignmentId && assignment.UserId == assigneeId
                select project;
        }
        else
        {
            return null;
        }

        var userId = caller.UserId();
        var isSystemAdmin = caller.IsInRole(BakedInRoles.SystemAdmin);
        return await projects.SingleOrDefaultAsync(
            p => (isSystemAdmin && p.OrganizationId == db.ActiveOrganizationId)
                || db.ProjectMembers.Any(m => m.ProjectId == p.Id && m.UserId == userId),
            ct);

        int? RouteId(string name) =>
            int.TryParse(context.RouteData.Values[name]?.ToString(), out var id) ? id : null;
    }
}
