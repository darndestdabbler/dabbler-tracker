using System.Security.Claims;
using Dabbler.Security.Data;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Attachments;
using Dabbler.Tracker.Shared.Forms;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>Who is asked to fill in one version of a form.</summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/forms/{formId:int}/versions/{versionNumber:int}/assignments")]
public class FormAssignmentsController(
    TrackerDbContext db,
    DabblerSecurityDbContext security,
    FormLinkService links,
    WalkthroughMedia media) : ControllerBase
{
    /// <summary>
    /// Asks one member of the project to fill the version in, and mails them
    /// their link. A mail that fails does not undo it: the link can be mailed again.
    /// </summary>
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
        await links.NotifyAsync(assignment);
        return new FormAssignmentDto(assignment.Id, formId, versionNumber, assignment.UserId);
    }

    /// <summary>Mails the assignee a link to the form. The sender never sees the link.</summary>
    [HttpPost("{assignmentId:int}/links")]
    public async Task<ActionResult> SendLink(
        int projectId, int formId, int versionNumber, int assignmentId, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmOrBaAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        var assignment = await db.FormAssignments.SingleOrDefaultAsync(
            a => a.Id == assignmentId
                && db.FormVersions.Any(v => v.Id == a.FormVersionId && v.VersionNumber == versionNumber
                    && db.FormDefinitions.Any(f =>
                        f.Id == v.FormDefinitionId && f.Id == formId && f.ProjectId == projectId)),
            ct);
        if (assignment is null)
        {
            return NotFound();
        }

        if (assignment.ReasonToRefuseAnswers is { } cancelled)
        {
            return Problem(cancelled, statusCode: StatusCodes.Status409Conflict);
        }

        return await links.SendAsync(assignment, ct) switch
        {
            FormLinkOutcome.Done => NoContent(),
            FormLinkOutcome.TooMany => Problem(
                "This person was sent too many links. Try again in 15 minutes.",
                statusCode: StatusCodes.Status429TooManyRequests),
            _ => Problem(
                "This person is no longer active, or no longer on the project.",
                statusCode: StatusCodes.Status409Conflict)
        };
    }

    /// <summary>
    /// The caller's own assignment, while they are on its project, with the
    /// form it asks for, stamped with what it was issued for and with links to
    /// the files its walkthroughs show, and what they have saved or submitted,
    /// with its files and with what was corrected since, or that it was cancelled.
    /// </summary>
    [HttpGet("/" + ApiRoutes.FormAssignments + "/{assignmentId:int}")]
    public async Task<ActionResult<AssignedFormDto>> Get(int assignmentId, CancellationToken ct)
    {
        var userId = User.UserId();
        var assigned = await (
            from assignment in db.FormAssignments
            join version in db.FormVersions on assignment.FormVersionId equals version.Id
            join form in db.FormDefinitions on version.FormDefinitionId equals form.Id
            join project in db.Projects on form.ProjectId equals project.Id
            join answer in db.FormResponses on assignment.Id equals answer.FormAssignmentId into answers
            from response in answers.DefaultIfEmpty()
            where assignment.Id == assignmentId && assignment.UserId == userId
                && db.ProjectMembers.Any(m => m.ProjectId == project.Id && m.UserId == userId)
            select new
            {
                Assignment = assignment,
                version.VersionNumber,
                FormId = form.Id,
                ProjectId = project.Id,
                Form = new AssignedFormDto(
                    assignment.Id,
                    form.Name,
                    project.Name,
                    version.DefinitionJson,
                    response == null ? null : response.DataJson,
                    response == null ? null : new FormResponseDto(response.SavedAtUtc, response.SubmittedAtUtc),
                    db.Attachments.Where(a => response != null && a.FormResponseId == response.Id)
                        .OrderBy(a => a.Id)
                        .Select(a => new AttachmentDto(a.Id, a.FileName, a.ContentType, a.ByteSize, a.Sha256))
                        .ToList(),
                    null)
            }).SingleOrDefaultAsync(ct);
        if (assigned is null)
        {
            return NotFound();
        }

        var stamp = new AssignmentStamp(
            assigned.ProjectId,
            assignmentId,
            assigned.FormId,
            assigned.VersionNumber,
            User.FindFirstValue(ClaimTypes.Email)!);
        var definition = await media.LinkAsync(assigned.ProjectId, assigned.Form.DefinitionJson, ct);
        var corrected = await db.FindLastCorrectionAsync(security, assignmentId, ct);
        return assigned.Form with
        {
            DefinitionJson = stamp.ApplyTo(definition),
            AnswersJson = corrected?.AnswersJson ?? assigned.Form.AnswersJson,
            LastCorrection = corrected?.Correction,
            Cancellation = (await security.FindCancellationsAsync([assigned.Assignment], ct)).GetValueOrDefault(assignmentId)
        };
    }
}
