using System.ComponentModel.DataAnnotations;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.SpecPacks;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WorkItemStage = Dabbler.Tracker.Domain.WorkItems.WorkItemStage;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// The spec pack of an item in Develop, for the project's PMs, BAs and
/// developers. Exporting it changes nothing.
/// </summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/items/{number:int}/spec-pack")]
public class SpecPacksController(TrackerDbContext db, SpecPackExporter exporter) : ControllerBase
{
    [HttpGet]
    public Task<ActionResult<SpecPackDto>> Export(
        int projectId, int number, [Required, StringLength(200)] string repository, CancellationToken ct) =>
        ExportAsync(projectId, number, repository, ct);

    /// <summary>The same pack to read.</summary>
    [HttpGet("markdown")]
    public async Task<ActionResult> ExportMarkdown(
        int projectId, int number, [Required, StringLength(200)] string repository, CancellationToken ct)
    {
        var export = await ExportAsync(projectId, number, repository, ct);
        return export.Value is { } pack
            ? Content(SpecPackExporter.ToMarkdown(pack), "text/markdown; charset=utf-8")
            : export.Result!;
    }

    private async Task<ActionResult<SpecPackDto>> ExportAsync(
        int projectId, int number, string repository, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmBaOrDeveloperAsync(db, projectId, ct) is { } refusal)
        {
            return refusal;
        }

        var item = await db.WorkItems.AsNoTracking().Include(i => i.Revisions)
            .SingleOrDefaultAsync(i => i.ProjectId == projectId && i.Number == number, ct);
        if (item is null)
        {
            return NotFound();
        }

        return item.Stage == WorkItemStage.Develop
            ? await exporter.ExportAsync(item, repository, ct)
            : Problem(
                "A spec pack is exported only for an item that is in Develop.",
                statusCode: StatusCodes.Status409Conflict);
    }
}
