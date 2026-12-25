using System.Text.Json;
using Dabbler.Tracker.Api.Attachments;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Drafting;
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
public class DraftingController(TrackerDbContext db, IFormDrafter drafter, IAttachmentStore store) : ControllerBase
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

        var draft = await drafter.DraftAsync(await DescribeAsync(item!, round!, ct), ct);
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

    /// <summary>
    /// Only what drafting needs: people are named by their roles, and an
    /// answer is without the block that says whom its form was issued to.
    /// </summary>
    private async Task<FormDraftRequest> DescribeAsync(WorkItem item, RefinementRound round, CancellationToken ct)
    {
        var members = await db.ProjectMembers.AsNoTracking()
            .Where(m => m.ProjectId == item.ProjectId && round.RecipientUserIds.Contains(m.UserId))
            .OrderBy(m => m.UserId)
            .ToListAsync(ct);

        var earlier = await db.RefinementRounds.AsNoTracking()
            .Where(r => r.WorkItemId == item.Id
                && r.Kind == RefinementKind.Clarify && r.RoundNumber < round.RoundNumber)
            .Include(r => r.Assignments)
            .OrderBy(r => r.RoundNumber)
            .ToListAsync(ct);
        var assignmentIds = earlier.SelectMany(r => r.Assignments).Select(a => a.Id).ToList();
        var responses = await db.FormResponses.AsNoTracking()
            .Where(r => assignmentIds.Contains(r.FormAssignmentId) && r.SubmittedAtUtc != null)
            .OrderBy(r => r.Id)
            .ToListAsync(ct);

        var responseIds = responses.Select(r => r.Id).ToList();
        var attachments = await db.Attachments.AsNoTracking()
            .Where(a => a.WorkItemId == item.Id
                || (a.FormResponseId != null && responseIds.Contains(a.FormResponseId.Value)))
            .OrderBy(a => a.Id)
            .ToListAsync(ct);
        var files = new List<DraftingFile>();
        foreach (var attachment in attachments)
        {
            var content = new byte[attachment.ByteSize];
            await using var stream = store.OpenRead(attachment.StoragePath);
            await stream.ReadExactlyAsync(content, ct);
            files.Add(new DraftingFile(attachment.FileName, attachment.ContentType, content));
        }

        return new FormDraftRequest(
            item,
            item.Revisions.Single(r => r.Id == round.BaseRevisionId),
            round.Reason,
            members.Select(m => (IReadOnlyList<ProjectRole>)m.Roles).ToList(),
            earlier.Select(r => new EarlierRound(
                r.RoundNumber,
                r.Reason,
                r.Outcome,
                responses.Where(response => r.Assignments.Any(a => a.Id == response.FormAssignmentId))
                    .Select(response => SectionsOf(response.DataJson))
                    .ToList())).ToList(),
            files);
    }

    private static JsonElement SectionsOf(string answersJson)
    {
        using var answers = JsonDocument.Parse(answersJson);
        return answers.RootElement.TryGetProperty("sections", out var sections)
            ? sections.Clone()
            : JsonSerializer.SerializeToElement(Array.Empty<object>());
    }
}
