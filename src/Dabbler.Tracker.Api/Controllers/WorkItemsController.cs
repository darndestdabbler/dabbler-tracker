using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SharedWorkItemType = Dabbler.Tracker.Shared.WorkItems.WorkItemType;
using WorkItemType = Dabbler.Tracker.Domain.WorkItems.WorkItemType;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// The requirements, issues and tasks of one project. Every member sees and
/// creates them; a PM, a BA or the person who reported an item changes it.
/// </summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/items")]
public class WorkItemsController(TrackerDbContext db) : ControllerBase
{
    /// <summary>The project's items, type by type, each in its order of priority.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<WorkItemSummaryDto>>> List(int projectId, CancellationToken ct)
    {
        if (await db.FindMembershipAsync(projectId, User, ct) is null)
        {
            return NotFound();
        }

        var items = await db.WorkItems.AsNoTracking().Where(i => i.ProjectId == projectId).ToListAsync(ct);
        return items
            .OrderBy(i => i.Type).ThenBy(i => i.PriorityRank).ThenBy(i => i.Number)
            .Select(i => new WorkItemSummaryDto(i.Number, i.Key, ToShared(i.Type), i.Title, i.PriorityRank, i.Tags))
            .ToList();
    }

    [HttpGet("{number:int}")]
    public async Task<ActionResult<WorkItemDto>> Get(int projectId, int number, CancellationToken ct)
    {
        if (await db.FindMembershipAsync(projectId, User, ct) is null
            || await FindAsync(projectId, number, ct) is not { } item)
        {
            return NotFound();
        }

        return await ToDtoAsync(item, ct);
    }

    /// <summary>Creates an item with its first revision, last in the order of priority.</summary>
    [HttpPost]
    public async Task<ActionResult<WorkItemDto>> Create(
        int projectId, CreateWorkItemRequest request, CancellationToken ct)
    {
        if (await db.FindMembershipAsync(projectId, User, ct) is null)
        {
            return NotFound();
        }

        WorkItem? parent = null;
        if (request.ParentNumber is { } parentNumber)
        {
            parent = await FindAsync(projectId, parentNumber, ct);
            if (parent is null)
            {
                ModelState.AddModelError(nameof(request.ParentNumber), "The project has no item with this number.");
                return ValidationProblem();
            }
        }

        var project = await db.Projects.SingleAsync(p => p.Id == projectId, ct);
        var type = Enum.Parse<WorkItemType>(request.Type!.Value.ToString());
        var items = db.WorkItems.Where(i => i.ProjectId == projectId);
        var lastNumber = await items.MaxAsync(i => (int?)i.Number, ct) ?? 0;
        var lastRank = await items.Where(i => i.Type == type).MaxAsync(i => i.PriorityRank, ct) ?? 0;
        var item = WorkItem.Create(
            project,
            type,
            lastNumber + 1,
            lastRank + 1,
            parent,
            ToContent(request.Title, request.Summary, request.SpecificationMarkdown, request.AcceptanceCriteria),
            User.UserId(),
            DateTime.UtcNow,
            out var error);
        if (item is null)
        {
            return Refused(error!);
        }

        db.Add(item);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another item took the number between the read above and this save.
            return Problem(
                "Another item was created at the same moment. Try again.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return CreatedAtAction(nameof(Get), new { projectId, number = item.Number }, await ToDtoAsync(item, ct));
    }

    /// <summary>
    /// Saves a draft item's next revision. Nothing approves an item yet, so
    /// every item is a draft.
    /// </summary>
    [HttpPut("{number:int}")]
    public Task<ActionResult<WorkItemDto>> Edit(
        int projectId, int number, EditWorkItemRequest request, CancellationToken ct) =>
        ChangeAsync(
            projectId,
            number,
            request.RowVersion,
            item => item.Edit(
                ToContent(request.Title, request.Summary, request.SpecificationMarkdown, request.AcceptanceCriteria),
                User.UserId(),
                DateTime.UtcNow),
            ct);

    /// <summary>Replaces the item's tags, which are not part of a revision.</summary>
    [HttpPut("{number:int}/tags")]
    public Task<ActionResult<WorkItemDto>> SetTags(
        int projectId, int number, SetWorkItemTagsRequest request, CancellationToken ct) =>
        ChangeAsync(projectId, number, request.RowVersion, item => item.SetTags(request.Tags), ct);

    /// <summary>Makes the change, which returns the reason when it refuses.</summary>
    private async Task<ActionResult<WorkItemDto>> ChangeAsync(
        int projectId, int number, int rowVersion, Func<WorkItem, string?> change, CancellationToken ct)
    {
        var membership = await db.FindMembershipAsync(projectId, User, ct);
        if (membership is null || await FindAsync(projectId, number, ct) is not { } item)
        {
            return NotFound();
        }

        if (item.ReporterUserId != membership.UserId
            && !membership.Roles.Contains(ProjectRole.PM)
            && !membership.Roles.Contains(ProjectRole.BA))
        {
            return Problem(
                "Only a PM or BA of the project, or the person who reported the item, can do this.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (item.RowVersion != rowVersion)
        {
            return ChangedElsewhere();
        }

        if (change(item) is { } error)
        {
            return Refused(error);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another change came between the read above and this save: the
            // RowVersion moved on, or the next revision is already there.
            return ChangedElsewhere();
        }

        return await ToDtoAsync(item, ct);
    }

    private Task<WorkItem?> FindAsync(int projectId, int number, CancellationToken ct) =>
        db.WorkItems.Include(i => i.Revisions)
            .SingleOrDefaultAsync(i => i.ProjectId == projectId && i.Number == number, ct);

    private ActionResult Refused(string error)
    {
        ModelState.AddModelError("", error);
        return ValidationProblem();
    }

    private ObjectResult ChangedElsewhere() => Problem(
        "This item was changed since you opened it. Reload it to continue from there.",
        statusCode: StatusCodes.Status409Conflict);

    private static WorkItemContent ToContent(
        string title, string summary, string specificationMarkdown, IEnumerable<AcceptanceCriterionInput> criteria) =>
        new(title.Trim(), summary, specificationMarkdown, criteria.Select(c => (c.Id, c.Text)).ToList());

    private async Task<WorkItemDto> ToDtoAsync(WorkItem item, CancellationToken ct)
    {
        int? parentNumber = item.ParentItemId is null
            ? null
            : await db.WorkItems.Where(i => i.Id == item.ParentItemId).Select(i => i.Number).SingleAsync(ct);
        var revision = item.CurrentRevision;
        return new WorkItemDto(
            item.Number,
            item.Key,
            ToShared(item.Type),
            item.Title,
            item.PriorityRank,
            item.Tags,
            parentNumber,
            item.ReporterUserId,
            item.RowVersion,
            new WorkItemRevisionDto(
                revision.RevisionNumber,
                revision.Summary,
                revision.SpecificationMarkdown,
                revision.AcceptanceCriteria.Select(c => new AcceptanceCriterionDto(c.Id, c.Text)).ToList(),
                revision.CreatedByUserId,
                revision.CreatedAtUtc));
    }

    private static SharedWorkItemType ToShared(WorkItemType type) =>
        Enum.Parse<SharedWorkItemType>(type.ToString());
}
