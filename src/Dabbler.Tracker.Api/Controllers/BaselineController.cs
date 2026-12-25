using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WorkItemType = Dabbler.Tracker.Domain.WorkItems.WorkItemType;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// Where an outside agent posts what it inferred that the application of its
/// API token's project does. Tracker only stores it: it is untrusted data.
/// </summary>
[ApiController]
[Route(ApiRoutes.Dabbler + "/baseline")]
public class BaselineController(TrackerDbContext db) : ControllerBase
{
    /// <summary>
    /// Imports all of the requirements, or none when one is refused. Posting
    /// them again changes nothing. The answer has them in the order they came.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<IReadOnlyList<ImportedRequirementDto>>> Import(
        ImportBaselineRequest request, CancellationToken ct)
    {
        if (ReasonToRefuse(request) is { } reason)
        {
            ModelState.AddModelError(nameof(request.Requirements), reason);
            return ValidationProblem();
        }

        var projectId = User.TokenProjectId();
        var userId = User.TokenIssuedByUserId();
        var now = DateTime.UtcNow;
        var project = await db.Projects.SingleAsync(p => p.Id == projectId, ct);
        var known = await db.WorkItems.Include(i => i.Revisions).Include(i => i.Events).AsSplitQuery()
            .Where(i => i.ProjectId == projectId && i.InferenceKey != null)
            .ToDictionaryAsync(i => i.InferenceKey!, ct);
        var (number, priorityRank) = await db.FindNextPlaceAsync(projectId, WorkItemType.Requirement, ct);

        var results = new List<ImportedRequirementDto>();
        foreach (var input in request.Requirements)
        {
            var content = new WorkItemContent(
                input!.Title.Trim(),
                input.Summary,
                input.SpecificationMarkdown,
                input.AcceptanceCriteria.Select(text => ((Guid?)null, text!)).ToList());
            var evidence = input.Evidence.Select(e => new RequirementEvidence(e!.SourcePath, e.Note)).ToList();
            string? error = null;
            BaselineImportOutcome outcome;
            if (!known.TryGetValue(input.InferenceKey, out var item))
            {
                item = WorkItem.CreateBaseline(
                    project, WorkItemType.Requirement, number++, priorityRank++, input.InferenceKey, content, evidence,
                    userId, now, out error);
                if (item is not null)
                {
                    db.Add(item);
                }

                outcome = BaselineImportOutcome.Created;
            }
            else if (item.ReasonToSkipImport is not null)
            {
                outcome = BaselineImportOutcome.Skipped;
            }
            else
            {
                outcome = item.ImportAgain(content, evidence, userId, now, out error)
                    ? BaselineImportOutcome.Updated
                    : BaselineImportOutcome.Unchanged;
            }

            if (error is not null)
            {
                ModelState.AddModelError(nameof(request.Requirements), $"{input.InferenceKey}: {error}");
                return ValidationProblem();
            }

            results.Add(new(input.InferenceKey, item!.Number, item.Key, outcome, item.ReasonToSkipImport));
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A requirement changed since it was read, or another item took a number or a key.
            return Problem(
                "The project's items were changed at the same moment, and nothing was imported. Post it again.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return results;
    }

    /// <summary>What the attributes of the request cannot say; null when nothing is wrong.</summary>
    private static string? ReasonToRefuse(ImportBaselineRequest request) =>
        request.Requirements.Any(r => r is null || r.Evidence.Contains(null)) ? "A requirement or its evidence is null."
        : request.Requirements.Any(r => r!.AcceptanceCriteria.Any(string.IsNullOrWhiteSpace))
            ? "An acceptance criterion is blank."
        : request.Requirements.GroupBy(r => r!.InferenceKey).FirstOrDefault(g => g.Count() > 1) is { } repeated
            ? $"The inference key {repeated.Key} is there more than once."
        : null;
}
