using System.Text.Json;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// The draft form of a Clarify round, for the project's PMs and BAs. A draft
/// takes the place of the one before, and is sent to nobody.
/// </summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/items/{number:int}/rounds/{roundNumber:int}/draft")]
public class DraftingController(TrackerDbContext db, RoundDrafter drafter, WalkthroughMedia media) : ControllerBase
{
    /// <summary>The draft to review; without a definition while there is none.</summary>
    [HttpGet]
    public async Task<ActionResult<FormDraftDto>> Get(
        int projectId, int number, int roundNumber, CancellationToken ct)
    {
        var (_, round, refusal) = await FindRoundAsync(projectId, number, roundNumber, ct);
        return refusal ?? (ActionResult<FormDraftDto>)new FormDraftDto(
            round!.DraftDefinitionJson is { } json ? JsonElement.Parse(json) : null);
    }

    /// <summary>Has the app's AI draft the form.</summary>
    [HttpPost]
    public async Task<ActionResult<FormDraftDto>> Draft(
        int projectId, int number, int roundNumber, CancellationToken ct)
    {
        var (item, round, refusal) = await FindRoundAsync(projectId, number, roundNumber, ct);
        if (refusal is not null)
        {
            return refusal;
        }

        var draft = await drafter.DraftAsync(item!, round!, ct);
        return draft.Definition is { } definition
            ? await SaveAsync(round!, definition, ct)
            : Problem(draft.Failure, statusCode: StatusCodes.Status502BadGateway);
    }

    /// <summary>Takes a draft that an outside agent, or a person, wrote.</summary>
    [HttpPut]
    public async Task<ActionResult<FormDraftDto>> Submit(
        int projectId, int number, int roundNumber, SubmitFormDraftRequest request, CancellationToken ct)
    {
        var (_, round, refusal) = await FindRoundAsync(projectId, number, roundNumber, ct);
        return refusal ?? await SaveAsync(round!, request.Definition, ct);
    }

    /// <summary>
    /// The form on the reviewer's page as the renderer can show it, with links
    /// to the files its walkthroughs name. Nothing is saved.
    /// </summary>
    [HttpPost("preview")]
    [AllowOnArchivedProject]
    public async Task<ActionResult<FormDraftDto>> Preview(
        int projectId, int number, int roundNumber, SubmitFormDraftRequest request, CancellationToken ct)
    {
        var (_, _, refusal) = await FindRoundAsync(projectId, number, roundNumber, ct);
        if (refusal is not null)
        {
            return refusal;
        }

        if (request.Definition.ValueKind != JsonValueKind.Object)
        {
            ModelState.AddModelError(nameof(request.Definition), "definition must be a JSON object.");
            return ValidationProblem();
        }

        return new FormDraftDto(JsonElement.Parse(
            await media.LinkAsync(projectId, request.Definition.GetRawText(), ct)));
    }

    /// <summary>The item with its revisions and the round, or why the caller cannot draft for it.</summary>
    private async Task<(WorkItem? Item, RefinementRound? Round, ActionResult? Refusal)> FindRoundAsync(
        int projectId, int number, int roundNumber, CancellationToken ct)
    {
        if (await this.RefuseUnlessPmOrBaAsync(db, projectId, ct) is { } refusal)
        {
            return (null, null, refusal);
        }

        var item = await db.WorkItems.Include(i => i.Revisions)
            .SingleOrDefaultAsync(i => i.ProjectId == projectId && i.Number == number, ct);
        var round = item is null
            ? null
            : await db.RefinementRounds.Include(r => r.Assignments).SingleOrDefaultAsync(
                r => r.WorkItemId == item.Id && r.Kind == RefinementKind.Clarify && r.RoundNumber == roundNumber, ct);
        if (round is null)
        {
            return (null, null, NotFound());
        }

        return round.ReasonToRefuseDraft() is { } reason
            ? (null, null, Problem(reason, statusCode: StatusCodes.Status409Conflict))
            : (item, round, null);
    }

    private async Task<ActionResult<FormDraftDto>> SaveAsync(
        RefinementRound round, JsonElement definition, CancellationToken ct)
    {
        var errors = round.SaveDraft(definition);
        if (errors.Count > 0)
        {
            foreach (var error in errors)
            {
                ModelState.AddModelError(nameof(SubmitFormDraftRequest.Definition), error);
            }

            return ValidationProblem();
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problem(
                "The round changed while the form was drafted. Reload the item to see it.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return new FormDraftDto(definition);
    }
}
