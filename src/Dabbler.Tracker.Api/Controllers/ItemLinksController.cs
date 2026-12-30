using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ItemLinkType = Dabbler.Tracker.Domain.WorkItems.ItemLinkType;
using SharedItemLinkType = Dabbler.Tracker.Shared.WorkItems.ItemLinkType;
using SharedWorkItemStage = Dabbler.Tracker.Shared.WorkItems.WorkItemStage;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// The links between a work item and others of its project, which every
/// member sees, adds and removes. A link changes neither item.
/// </summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/items/{number:int}/links")]
public class ItemLinksController(TrackerDbContext db) : ControllerBase
{
    /// <summary>The links from the item and to it, first to last.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ItemLinkDto>>> List(int projectId, int number, CancellationToken ct)
    {
        if (await FindItemAsync(projectId, number, ct) is not { } item)
        {
            return NotFound();
        }

        var links = await LinksOf(item).AsNoTracking().OrderBy(l => l.Id).ToListAsync(ct);
        var otherIds = links.Select(link => OtherItemId(link, item)).ToList();
        var others = await db.WorkItems.AsNoTracking()
            .Where(i => otherIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, ct);
        return links
            .Select(link =>
            {
                var other = others[OtherItemId(link, item)];
                return new ItemLinkDto(
                    link.Id,
                    Enum.Parse<SharedItemLinkType>(link.Type.ToString()),
                    link.SourceItemId == item.Id,
                    other.Number,
                    other.Key,
                    other.Title,
                    Enum.Parse<SharedWorkItemStage>(other.Stage.ToString()));
            })
            .ToList();
    }

    [HttpPost]
    public async Task<ActionResult> Add(int projectId, int number, AddItemLinkRequest request, CancellationToken ct)
    {
        if (await FindItemAsync(projectId, number, ct) is not { } source)
        {
            return NotFound();
        }

        var target = await FindItemAsync(projectId, request.TargetNumber, ct);
        var error = "The project has no item with this number.";
        var type = Enum.Parse<ItemLinkType>(request.Type!.Value.ToString());
        var link = target is null
            ? null
            : ItemLink.Create(source, target, type, User.UserId(), DateTime.UtcNow, out error);
        if (link is null)
        {
            ModelState.AddModelError(nameof(request.TargetNumber), error!);
            return ValidationProblem();
        }

        // In either direction: two items cannot each duplicate or block the other.
        if (await LinksOf(source).AnyAsync(
            l => l.Type == type && (l.SourceItemId == target!.Id || l.TargetItemId == target.Id), ct))
        {
            return AlreadyLinked();
        }

        db.Add(link);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The same link was added between the check above and this save.
            return AlreadyLinked();
        }

        return NoContent();
    }

    /// <summary>Removes a link, from whichever of its two items.</summary>
    [HttpDelete("{id:int}")]
    public async Task<ActionResult> Remove(int projectId, int number, int id, CancellationToken ct)
    {
        if (await FindItemAsync(projectId, number, ct) is not { } item)
        {
            return NotFound();
        }

        return await LinksOf(item).Where(l => l.Id == id).ExecuteDeleteAsync(ct) == 0 ? NotFound() : NoContent();
    }

    /// <summary>Null when the caller is not on the project, or it has no such item.</summary>
    private async Task<WorkItem?> FindItemAsync(int projectId, int number, CancellationToken ct) =>
        await db.FindMembershipAsync(projectId, User, ct) is null
            ? null
            : await db.WorkItems.SingleOrDefaultAsync(i => i.ProjectId == projectId && i.Number == number, ct);

    private IQueryable<ItemLink> LinksOf(WorkItem item) =>
        db.ItemLinks.Where(l => l.SourceItemId == item.Id || l.TargetItemId == item.Id);

    private static int OtherItemId(ItemLink link, WorkItem item) =>
        link.SourceItemId == item.Id ? link.TargetItemId : link.SourceItemId;

    private ObjectResult AlreadyLinked() => Problem(
        "These two items already have a link of this type.", statusCode: StatusCodes.Status409Conflict);
}
