using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Forms;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>Who is asked to fill in one version of a form.</summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/forms/{formId:int}/versions/{versionNumber:int}/assignments")]
public class FormAssignmentsController(TrackerDbContext db) : ControllerBase
{
    /// <summary>Asks one member of the project to fill the version in.</summary>
    [HttpPost]
    public async Task<ActionResult<FormAssignmentDto>> Assign(
        int projectId, int formId, int versionNumber, AssignFormRequest request, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmOrBaAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        var version = await db.FormVersions.SingleOrDefaultAsync(
            v => v.FormDefinitionId == formId && v.VersionNumber == versionNumber
                && db.FormDefinitions.Any(f => f.Id == formId && f.ProjectId == projectId),
            ct);
        if (version is null)
        {
            return NotFound();
        }

        if (!await db.ProjectMembers.AnyAsync(m => m.ProjectId == projectId && m.UserId == request.UserId, ct))
        {
            ModelState.AddModelError(nameof(request.UserId), "This person is not on the project.");
            return ValidationProblem();
        }

        var assignment = new FormAssignment
        {
            OrganizationId = version.OrganizationId,
            FormVersionId = version.Id,
            UserId = request.UserId,
            AssignedByUserId = User.UserId(),
            AssignedAtUtc = DateTime.UtcNow
        };
        db.Add(assignment);
        await db.SaveChangesAsync(ct);
        return new FormAssignmentDto(assignment.Id, formId, versionNumber, assignment.UserId);
    }
}
