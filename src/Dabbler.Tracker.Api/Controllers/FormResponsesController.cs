using System.Security.Claims;
using System.Text.Json;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Signing;
using Dabbler.Tracker.Drafting;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Forms;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>The caller's answer to their own assignment, while they are on its project.</summary>
[ApiController]
[Route(ApiRoutes.FormAssignments + "/{assignmentId:int}/response")]
public class FormResponsesController(
    TrackerDbContext db, ISignatureService signatures, FormValidator validator) : ControllerBase
{
    /// <summary>Keeps the answers so far, right or wrong, to be continued later.</summary>
    [HttpPost("save-draft")]
    public Task<ActionResult<FormResponseDto>> SaveDraft(
        int assignmentId, SaveFormResponseRequest request, CancellationToken ct) =>
        StoreAsync(assignmentId, request, submit: false, ct);

    /// <summary>
    /// Signs the answers, once they keep the form's rules. Nothing changes
    /// them afterwards.
    /// </summary>
    [HttpPost("submit")]
    public Task<ActionResult<FormResponseDto>> Submit(
        int assignmentId, SaveFormResponseRequest request, CancellationToken ct) =>
        StoreAsync(assignmentId, request, submit: true, ct);

    private async Task<ActionResult<FormResponseDto>> StoreAsync(
        int assignmentId,
        SaveFormResponseRequest request,
        bool submit,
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

        // Answers that are not an object have no fields to check; Submit refuses them.
        if (submit && request.Data.ValueKind == JsonValueKind.Object)
        {
            foreach (var error in validator.Validate(assigned.version.DefinitionJson, request.Data))
            {
                ModelState.AddModelError(KeyOf(error), $"{error.Label}: {error.Message}");
            }

            if (ModelState.IsValid && assigned.assignment.DeploymentId is not null)
            {
                await CheckScreenshotsAsync(assigned.assignment, assigned.version, response, request.Data, ct);
            }

            if (!ModelState.IsValid)
            {
                return ValidationProblem();
            }
        }

        var isNew = response is null;
        response ??= FormResponse.Start(
            assigned.assignment, assigned.version, assigned.form, User.FindFirstValue(ClaimTypes.Email)!);
        var now = DateTime.UtcNow;
        var reason = submit
            ? response.Submit(request.Data, now, signatures)
            : response.SaveDraft(request.Data, now);
        if (reason is not null)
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

    /// <summary>
    /// Whether each screenshot that a testing form names is an image attached
    /// to the answers. The renderer's rules know nothing of attachments.
    /// </summary>
    private async Task CheckScreenshotsAsync(
        FormAssignment assignment, FormVersion version, FormResponse? response, JsonElement data, CancellationToken ct)
    {
        var responseId = response?.Id;
        var images = await db.Attachments
            .Where(a => a.FormResponseId == responseId && responseId != null && a.ContentType.StartsWith("image/"))
            .Select(a => a.FileName)
            .ToListAsync(ct);
        var answers = AnswerReader.Read(version.DefinitionJson, data.GetRawText())
            .ToDictionary(a => a.FieldId, a => a.Answer);
        var revision = await db.WorkItemRevisions.SingleAsync(r => r.Id == assignment.BaseRevisionId, ct);
        foreach (var (index, criterion) in revision.AcceptanceCriteria.Index())
        {
            // A name that was typed before the result became Pass stays in the answers.
            var name = answers.GetValueOrDefault(TestingFormDrafter.ScreenshotFieldId(criterion.Id), "").Trim();
            if (answers.GetValueOrDefault(TestingFormDrafter.ResultFieldId(criterion.Id)) != TestingFormDrafter.Pass
                && !images.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                ModelState.AddModelError(
                    TestingFormDrafter.ScreenshotFieldId(criterion.Id),
                    $"Criterion {index + 1}, Screenshot: no image named \"{name}\" is attached.");
            }
        }
    }

    /// <summary>Where the error is, such as "about.name", or "references.1.email" in a second row.</summary>
    private static string KeyOf(FormFieldError error) => string.Join('.',
        new[] { error.SectionId, error.TabId, error.RowIndex?.ToString(), error.FieldId }.Where(part => part is not null));

    private ObjectResult SavedElsewhere() => Problem(
        "This form was saved in another window since you opened it. Reload the page to continue from there.",
        statusCode: StatusCodes.Status409Conflict);
}
