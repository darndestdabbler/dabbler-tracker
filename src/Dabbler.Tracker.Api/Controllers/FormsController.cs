using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Forms;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FormPurpose = Dabbler.Tracker.Domain.Forms.FormPurpose;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>The forms of one project, which its PMs and BAs create and publish.</summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/forms")]
public class FormsController(TrackerDbContext db, WalkthroughMedia media) : ControllerBase
{
    /// <summary>Creates a form with no version yet.</summary>
    [HttpPost]
    public async Task<ActionResult<FormDto>> Create(int projectId, CreateFormRequest request, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmOrBaAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        var project = await db.Projects.SingleAsync(p => p.Id == projectId, ct);
        var form = new FormDefinition
        {
            OrganizationId = project.OrganizationId,
            ProjectId = projectId,
            Name = request.Name.Trim()
        };
        db.Add(form);
        await db.SaveChangesAsync(ct);
        return new FormDto(form.Id, form.Name);
    }

    /// <summary>Publishes the form's next version, which cannot be edited afterwards.</summary>
    [HttpPost("{formId:int}/versions")]
    public async Task<ActionResult<FormVersionDto>> Publish(
        int projectId, int formId, PublishFormVersionRequest request, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmOrBaAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        var form = await db.FormDefinitions.SingleOrDefaultAsync(
            f => f.Id == formId && f.ProjectId == projectId, ct);
        if (form is null)
        {
            return NotFound();
        }

        var latest = await db.FormVersions
            .Where(v => v.FormDefinitionId == formId)
            .MaxAsync(v => (int?)v.VersionNumber, ct) ?? 0;
        var purpose = request.Purpose!.Value;
        var (definition, mediaErrors) = await media.StampAsync(projectId, request.Definition, ct);
        var version = FormVersion.Publish(
            form,
            latest + 1,
            Enum.Parse<FormPurpose>(purpose.ToString()),
            definition,
            User.UserId(),
            DateTime.UtcNow,
            out var errors);
        if (version is null || mediaErrors.Count > 0)
        {
            foreach (var error in errors.Concat(mediaErrors))
            {
                ModelState.AddModelError(nameof(request.Definition), error);
            }

            return ValidationProblem();
        }

        db.Add(version);
        await db.SaveChangesAsync(ct);
        return new FormVersionDto(formId, version.VersionNumber, purpose);
    }
}
