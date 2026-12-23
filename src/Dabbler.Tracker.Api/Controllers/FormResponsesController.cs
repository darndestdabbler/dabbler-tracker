using System.Security.Claims;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Signing;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Forms;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>The caller's answer to their own assignment, while they are on its project.</summary>
[ApiController]
[Route(ApiRoutes.FormAssignments + "/{assignmentId:int}/response")]
public class FormResponsesController(TrackerDbContext db, ISignatureService signatures) : ControllerBase
{
    /// <summary>Keeps the answers so far, to be continued later.</summary>
    [HttpPost("save-draft")]
    public Task<ActionResult<FormResponseDto>> SaveDraft(
        int assignmentId, SaveFormResponseRequest request, CancellationToken ct) =>
        StoreAsync(assignmentId, request, (response, now) => response.SaveDraft(request.Data, now), ct);

    /// <summary>Signs the answers. Nothing changes them afterwards.</summary>
    [HttpPost("submit")]
    public Task<ActionResult<FormResponseDto>> Submit(
        int assignmentId, SaveFormResponseRequest request, CancellationToken ct) =>
        StoreAsync(assignmentId, request, (response, now) => response.Submit(request.Data, now, signatures), ct);

    private async Task<ActionResult<FormResponseDto>> StoreAsync(
        int assignmentId,
        SaveFormResponseRequest request,
        Func<FormResponse, DateTime, string?> store,
        CancellationToken ct)
    {
        var userId = User.UserId();
        var assigned = await (
            from assignment in db.FormAssignments
            join version in db.FormVersions on assignment.FormVersionId equals version.Id
            join form in db.FormDefinitions on version.FormDefinitionId equals form.Id
            where assignment.Id == assignmentId && assignment.UserId == userId
                && db.ProjectMembers.Any(m => m.ProjectId == form.ProjectId && m.UserId == userId)
            select new { assignment, version, form }).SingleOrDefaultAsync(ct);
        if (assigned is null)
        {
            return NotFound();
        }

        var response = await db.FormResponses.SingleOrDefaultAsync(r => r.FormAssignmentId == assignmentId, ct);
        if (response?.Status == FormResponseStatus.Submitted)
        {
            return Problem("This form was already submitted.", statusCode: StatusCodes.Status409Conflict);
        }

        // A draft that was purged while the form was open is simply saved again.
        if (response is not null && response.SavedAtUtc != request.LastSavedAtUtc)
        {
            return SavedElsewhere();
        }

        var isNew = response is null;
        response ??= FormResponse.Start(
            assigned.assignment, assigned.version, assigned.form, User.FindFirstValue(ClaimTypes.Email)!);
        if (store(response, DateTime.UtcNow) is { } reason)
        {
            ModelState.AddModelError(nameof(request.Data), reason);
            return ValidationProblem();
        }

        if (isNew)
        {
            db.Add(response);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (isNew || ex is DbUpdateConcurrencyException)
        {
            // Another save came between the read above and this one. For a new
            // response, the index that allows one per assignment refuses it.
            return SavedElsewhere();
        }

        return new FormResponseDto(response.SavedAtUtc, response.SubmittedAtUtc);
    }

    private ObjectResult SavedElsewhere() => Problem(
        "This form was saved in another window since you opened it. Reload the page to continue from there.",
        statusCode: StatusCodes.Status409Conflict);
}
