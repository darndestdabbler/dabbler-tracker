using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Dabbler.Api.Querying;
using Dabbler.Security.Data;
using Dabbler.Tracker.Api.Attachments;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Api.Notifications;
using Dabbler.Tracker.Domain.Attachments;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ItemLinkType = Dabbler.Tracker.Domain.WorkItems.ItemLinkType;
using RequirementOrigin = Dabbler.Tracker.Domain.WorkItems.RequirementOrigin;
using SharedRequirementOrigin = Dabbler.Tracker.Shared.WorkItems.RequirementOrigin;
using SharedWorkItemResolution = Dabbler.Tracker.Shared.WorkItems.WorkItemResolution;
using SharedWorkItemStage = Dabbler.Tracker.Shared.WorkItems.WorkItemStage;
using SharedWorkItemType = Dabbler.Tracker.Shared.WorkItems.WorkItemType;
using WorkItemResolution = Dabbler.Tracker.Domain.WorkItems.WorkItemResolution;
using WorkItemStage = Dabbler.Tracker.Domain.WorkItems.WorkItemStage;
using WorkItemType = Dabbler.Tracker.Domain.WorkItems.WorkItemType;

namespace Dabbler.Tracker.Api.Controllers;

/// <summary>
/// The requirements, issues and tasks of one project. Every member sees and
/// creates them; a PM, a BA or the person who reported an item edits it, and
/// the pipeline says who moves it. A PM, a BA or a developer says who is to see
/// to it and by when. A PM or the person who reported it deletes a draft.
/// </summary>
[ApiController]
[Route(ApiRoutes.Projects + "/{projectId:int}/items")]
public class WorkItemsController(
    TrackerDbContext db,
    DabblerSecurityDbContext security,
    IAttachmentStore store,
    WalkthroughMedia media,
    Notifier notifier) : ControllerBase
{
    private static readonly ProjectRole[] PmOrBa = [ProjectRole.PM, ProjectRole.BA];

    private static readonly ProjectRole[] PmBaOrDeveloper = [ProjectRole.PM, ProjectRole.BA, ProjectRole.Developer];

    private const string NotAMember = "Only a member of the project can be the assignee.";

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    /// <summary>
    /// The project's items that match the query, or the page of them that it
    /// asks for. A header says how many match.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<WorkItemSummaryDto>>> List(
        int projectId, [FromQuery] WorkItemQuery query, CancellationToken ct)
    {
        if (await db.FindActingRolesAsync(projectId, User, ct) is not { } roles)
        {
            return NotFound();
        }

        var userId = User.UserId();
        var matching = db.WorkItems.AsNoTracking()
            .Where(i => i.ProjectId == projectId)
            .ApplyGridCompositeFilter(ToFilter(query, userId));
        if (query.Text?.Trim() is { Length: > 0 } text)
        {
            var key = WorkItem.ParseKey(text);
            var (type, number) = (key?.Type, key?.Number);
            // SQLite, which the tests use, minds the case unless both sides are lowered.
            matching = matching.Where(i =>
                i.Title.ToLower().Contains(text.ToLower())
                || i.Revisions.Any(r => r.RevisionNumber == i.CurrentRevisionNumber
                    && (r.Summary.ToLower().Contains(text.ToLower())
                        || r.SpecificationMarkdown.ToLower().Contains(text.ToLower())))
                || (i.Number == number && (type == null || i.Type == type)));
        }

        if (query.ReportedFrom?.ToDateTime(TimeOnly.MinValue) is { } reportedFrom)
        {
            matching = matching.Where(i => i.Revisions.Any(r => r.RevisionNumber == 1 && r.CreatedAtUtc >= reportedFrom));
        }

        if (query.ReportedTo?.ToDateTime(TimeOnly.MaxValue) is { } reportedTo)
        {
            matching = matching.Where(i => i.Revisions.Any(r => r.RevisionNumber == 1 && r.CreatedAtUtc <= reportedTo));
        }

        // An edit adds a revision, and every other change an event.
        if (query.ChangedFrom?.ToDateTime(TimeOnly.MinValue) is { } changedFrom)
        {
            matching = matching.Where(i =>
                i.Revisions.Any(r => r.CreatedAtUtc >= changedFrom) || i.Events.Any(e => e.AtUtc >= changedFrom));
        }

        if (query.ChangedTo?.ToDateTime(TimeOnly.MaxValue) is { } changedTo)
        {
            matching = matching.Where(i =>
                i.Revisions.All(r => r.CreatedAtUtc <= changedTo) && i.Events.All(e => e.AtUtc <= changedTo));
        }

        if (query.Unassigned)
        {
            matching = matching.Where(i => i.AssigneeUserId == null);
        }

        if (query.Overdue)
        {
            // As WorkItem.IsOverdueOn, which a query cannot call.
            var today = Today;
            matching = matching.Where(i =>
                i.DueDate < today && i.Stage != WorkItemStage.Done && i.Stage != WorkItemStage.Closed);
        }

        if (query.QuestionsForMe)
        {
            matching = matching.Where(i => db.Comments.Any(
                c => c.WorkItemId == i.Id && c.AddressedToUserId == userId && c.AnsweredAtUtc == null));
        }

        foreach (var tag in WorkItem.NormalizeTags(query.Tags ?? []))
        {
            matching = matching.Where(i => i.Tags.Contains(tag));
        }

        if (query.NoRequirement)
        {
            matching = matching.Where(i =>
                (i.Type == WorkItemType.Issue
                    && !db.ItemLinks.Any(l => l.SourceItemId == i.Id && l.Type == ItemLinkType.Against))
                || (i.Origin == RequirementOrigin.Stated
                    && !db.ItemLinks.Any(l => l.SourceItemId == i.Id && l.Type == ItemLinkType.Changes)));
        }

        var verified = matching.WithVerification();
        if (query.Verification is { } verification)
        {
            verified = verified.Where(i => i.Verification == verification);
        }

        var items = await verified
            .Select(i => new
            {
                i.Item,
                i.Verification,
                LastRevisionAtUtc = i.Item.Revisions.Max(r => r.CreatedAtUtc),
                LastEventAtUtc = i.Item.Events.Max(e => e.AtUtc)
            })
            .ToListAsync(ct);
        var assignees = await FindAssigneesAsync(items.Select(i => i.Item), ct);
        var summaries = items
            .OrderBy(i => i.Item.Type).ThenBy(i => i.Item.PriorityRank).ThenBy(i => i.Item.Number)
            .Select(i => new WorkItemSummaryDto(
                i.Item.Number,
                i.Item.Key,
                ToShared(i.Item.Type),
                i.Item.Title,
                ToShared(i.Item.Stage)!.Value,
                i.Item.BlockedReason,
                i.Item.DeferredReason,
                i.Item.PriorityRank,
                i.Item.Tags,
                i.Item.RowVersion,
                MovesFor(i.Item, roles),
                ToShared(i.Item.Origin),
                i.Verification,
                AssigneeOf(i.Item, assignees),
                i.Item.DueDate,
                i.Item.IsOverdueOn(Today),
                i.LastRevisionAtUtc > i.LastEventAtUtc ? i.LastRevisionAtUtc : i.LastEventAtUtc));

        // Not in the database, which has the stages by name, and the assignees' names out of this context's reach.
        var sorted = Sort(summaries, query);
        Response.Headers[ApiHeaders.TotalCount] = items.Count.ToString(CultureInfo.InvariantCulture);
        return (query.PageSize is { } size ? sorted.Skip((query.Page - 1) * size).Take(size) : sorted).ToList();
    }

    /// <summary>
    /// The project's inferred requirements that are Done, which are those that
    /// a PM or BA verifies, whole and in order of priority.
    /// </summary>
    [HttpGet("baseline")]
    public async Task<ActionResult<IReadOnlyList<WorkItemDto>>> Baseline(int projectId, CancellationToken ct)
    {
        if (await db.FindMembershipAsync(projectId, User, ct) is null)
        {
            return NotFound();
        }

        var requirements = await db.WorkItems.AsNoTracking().Include(i => i.Revisions)
            .Where(i => i.ProjectId == projectId)
            .WithVerification()
            .Where(i => i.Verification != null)
            .OrderBy(i => i.Item.PriorityRank).ThenBy(i => i.Item.Number)
            .ToListAsync(ct);
        var assignees = await FindAssigneesAsync(requirements.Select(i => i.Item), ct);
        return requirements
            .Select(i => ToDto(i.Item, parentNumber: null, i.Verification, AssigneeOf(i.Item, assignees)))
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

    /// <summary>What the caller may do on the item now, for a page to offer nothing else.</summary>
    [HttpGet("{number:int}/actions")]
    public async Task<ActionResult<WorkItemActionsDto>> Actions(int projectId, int number, CancellationToken ct)
    {
        var roles = await db.FindActingRolesAsync(projectId, User, ct);
        if (roles is null || await FindAsync(projectId, number, ct) is not { } item)
        {
            return NotFound();
        }

        var isOpen = !Pipeline.IsFinal(item.Stage);
        var mayBlockOrAssign = roles.Intersect(PmBaOrDeveloper).Any();
        var mayDefer = roles.Intersect(PmOrBa).Any();
        return new WorkItemActionsDto(
            IsEditor(item, roles),
            MovesFor(item, roles),
            CanBlock: mayBlockOrAssign && isOpen && item.BlockedReason is null,
            CanUnblock: mayBlockOrAssign && item.BlockedReason is not null,
            CanDefer: mayDefer && isOpen && item.DeferredReason is null,
            CanResume: mayDefer && item.DeferredReason is not null,
            CanDelete: MayDelete(item, roles)
                && await FindReasonToKeepAsync(item, await FindAttachmentsAsync(item, ct), ct) is null,
            CanAssign: mayBlockOrAssign);
    }

    /// <summary>The tasks of a requirement or an issue, the deferred ones too, in order of number.</summary>
    [HttpGet("{number:int}/tasks")]
    public async Task<ActionResult<IReadOnlyList<ItemTaskDto>>> Tasks(int projectId, int number, CancellationToken ct)
    {
        var roles = await db.FindActingRolesAsync(projectId, User, ct);
        if (roles is null || await FindAsync(projectId, number, ct) is not { } parent)
        {
            return NotFound();
        }

        var tasks = await db.WorkItems.AsNoTracking().Include(i => i.Revisions)
            .Where(i => i.ParentItemId == parent.Id)
            .OrderBy(i => i.Number)
            .ToListAsync(ct);
        var assignees = await FindAssigneesAsync(tasks, ct);
        return tasks
            .Select(task => new ItemTaskDto(
                ToDto(task, number, verification: null, AssigneeOf(task, assignees)), MovesFor(task, roles)))
            .ToList();
    }

    /// <summary>
    /// Creates an item with its first revision, last in the order of priority,
    /// and tells its assignee, if it has one.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<WorkItemDto>> Create(
        int projectId, CreateWorkItemRequest request, CancellationToken ct)
    {
        if (await db.FindActingRolesAsync(projectId, User, ct) is not { } roles)
        {
            return NotFound();
        }

        if ((request.AssigneeUserId is not null || request.DueDate is not null)
            && RefuseUnless(roles, PmBaOrDeveloper) is { } refusal)
        {
            return refusal;
        }

        var assignee = await FindMemberAsync(projectId, request.AssigneeUserId, ct);
        if (request.AssigneeUserId is not null && assignee is null)
        {
            return Invalid(NotAMember);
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
        var place = await db.FindNextPlaceAsync(projectId, type, ct);
        var now = DateTime.UtcNow;
        var item = WorkItem.Create(
            project,
            type,
            place.Number,
            place.PriorityRank,
            parent,
            ToContent(request.Title, request.Summary, request.SpecificationMarkdown, request.AcceptanceCriteria),
            User.UserId(),
            now,
            out var error);
        if (item is null)
        {
            return Invalid(error!);
        }

        item.SetDueDate(request.DueDate, User.UserId(), now);
        item.Assign(assignee, User.UserId(), now);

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

        if (assignee is not null)
        {
            await notifier.AssignedAsync(item, User.UserId());
        }

        return CreatedAtAction(nameof(Get), new { projectId, number = item.Number }, await ToDtoAsync(item, ct));
    }

    /// <summary>
    /// Saves the item's next revision. It is a draft: an earlier approval does
    /// not cover it.
    /// </summary>
    [HttpPut("{number:int}")]
    public Task<ActionResult<WorkItemDto>> Edit(
        int projectId, int number, EditWorkItemRequest request, CancellationToken ct) =>
        ChangeAsync(
            projectId,
            number,
            request.RowVersion,
            (item, roles) => RefuseUnlessEditor(item, roles) ?? Invalid(item.Edit(
                ToContent(request.Title, request.Summary, request.SpecificationMarkdown, request.AcceptanceCriteria),
                User.UserId(),
                DateTime.UtcNow)),
            ct);

    /// <summary>Replaces the item's tags, which are not part of a revision.</summary>
    [HttpPut("{number:int}/tags")]
    public Task<ActionResult<WorkItemDto>> SetTags(
        int projectId, int number, SetWorkItemTagsRequest request, CancellationToken ct) =>
        ChangeAsync(
            projectId,
            number,
            request.RowVersion,
            (item, roles) => RefuseUnlessEditor(item, roles) ?? Invalid(item.SetTags(request.Tags)),
            ct);

    /// <summary>Sets who is to see to the item, a member of the project, and by when, and tells a new assignee.</summary>
    [HttpPut("{number:int}/assignment")]
    public async Task<ActionResult<WorkItemDto>> Assign(
        int projectId, int number, AssignWorkItemRequest request, CancellationToken ct)
    {
        var assignee = await FindMemberAsync(projectId, request.AssigneeUserId, ct);
        WorkItem? assigned = null;
        var result = await ChangeAsync(
            projectId,
            number,
            request.RowVersion,
            (item, roles) =>
            {
                if (RefuseUnless(roles, PmBaOrDeveloper) is { } refusal)
                {
                    return refusal;
                }

                if (request.AssigneeUserId is not null && assignee is null)
                {
                    return Invalid(NotAMember);
                }

                if (assignee is not null && assignee.UserId != item.AssigneeUserId)
                {
                    assigned = item;
                }

                var now = DateTime.UtcNow;
                item.SetDueDate(request.DueDate, User.UserId(), now);
                return Invalid(item.Assign(assignee, User.UserId(), now));
            },
            ct);
        if (result.Value is not null && assigned is not null)
        {
            await notifier.AssignedAsync(assigned, User.UserId());
        }

        return result;
    }

    /// <summary>Approves the current revision of a requirement or an issue in Backlog.</summary>
    [HttpPost("{number:int}/approve")]
    public Task<ActionResult<WorkItemDto>> Approve(
        int projectId, int number, ApproveWorkItemRequest request, CancellationToken ct) =>
        ChangeAsync(
            projectId,
            number,
            request.RowVersion,
            (item, roles) => RefuseUnless(roles, PmOrBa)
                ?? NotNow(item.ApproveInBacklog(User.UserId(), DateTime.UtcNow)),
            ct);

    /// <summary>
    /// Moves the item to another stage of the pipeline. Once it is Done, the
    /// verification of each requirement that it changes is stale.
    /// </summary>
    [HttpPost("{number:int}/transition")]
    public async Task<ActionResult<WorkItemDto>> Transition(
        int projectId, int number, TransitionWorkItemRequest request, CancellationToken ct)
    {
        var to = Enum.Parse<WorkItemStage>(request.To!.Value.ToString());
        WorkItemResolution? resolution = request.Resolution is { } value
            ? Enum.Parse<WorkItemResolution>(value.ToString())
            : null;
        var evidence = await FindEvidenceAsync(projectId, number, ct);
        var changed = to == WorkItemStage.Done ? await FindChangedByAsync(projectId, number, ct) : [];
        return await ChangeAsync(
            projectId,
            number,
            request.RowVersion,
            (item, roles) =>
            {
                var now = DateTime.UtcNow;
                var refusal = RefuseUnless(roles, Pipeline.RolesFor(item.Type, item.Stage, to))
                    ?? NotNow(item.Transition(to, resolution, request.Reason, User.UserId(), now, evidence));
                if (refusal is null)
                {
                    changed.ForEach(requirement => requirement.MakeVerificationStale(item, User.UserId(), now));
                }

                return refusal;
            },
            ct);
    }

    /// <summary>Marks the item as stuck, in the stage it is in.</summary>
    [HttpPost("{number:int}/block")]
    public Task<ActionResult<WorkItemDto>> Block(
        int projectId, int number, FlagWorkItemRequest request, CancellationToken ct) =>
        ChangeAsync(
            projectId,
            number,
            request.RowVersion,
            (item, roles) => RefuseUnless(roles, PmBaOrDeveloper)
                ?? NotNow(item.Block(request.Reason, User.UserId(), DateTime.UtcNow)),
            ct);

    [HttpPost("{number:int}/unblock")]
    public Task<ActionResult<WorkItemDto>> Unblock(
        int projectId, int number, UnflagWorkItemRequest request, CancellationToken ct) =>
        ChangeAsync(
            projectId,
            number,
            request.RowVersion,
            (item, roles) => RefuseUnless(roles, PmBaOrDeveloper)
                ?? NotNow(item.Unblock(request.Reason, User.UserId(), DateTime.UtcNow)),
            ct);

    /// <summary>Parks the item: it keeps its stage until it is resumed.</summary>
    [HttpPost("{number:int}/defer")]
    public Task<ActionResult<WorkItemDto>> Defer(
        int projectId, int number, FlagWorkItemRequest request, CancellationToken ct) =>
        ChangeAsync(
            projectId,
            number,
            request.RowVersion,
            (item, roles) => RefuseUnless(roles, PmOrBa)
                ?? NotNow(item.Defer(request.Reason, User.UserId(), DateTime.UtcNow)),
            ct);

    [HttpPost("{number:int}/resume")]
    public Task<ActionResult<WorkItemDto>> Resume(
        int projectId, int number, UnflagWorkItemRequest request, CancellationToken ct) =>
        ChangeAsync(
            projectId,
            number,
            request.RowVersion,
            (item, roles) => RefuseUnless(roles, PmOrBa)
                ?? NotNow(item.Resume(request.Reason, User.UserId(), DateTime.UtcNow)),
            ct);

    /// <summary>
    /// Deletes a draft with its comments, its files and its links. An item that
    /// something else is about is kept, as is one that is no draft any more.
    /// </summary>
    [HttpDelete("{number:int}")]
    public async Task<ActionResult> Delete(int projectId, int number, int rowVersion, CancellationToken ct)
    {
        var roles = await db.FindActingRolesAsync(projectId, User, ct);
        if (roles is null || await FindAsync(projectId, number, ct) is not { } item)
        {
            return NotFound();
        }

        if (!MayDelete(item, roles))
        {
            return Problem(
                "Only a PM of the project, or the person who reported the item, can delete it.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (item.RowVersion != rowVersion)
        {
            return ChangedElsewhere();
        }

        var attachments = await FindAttachmentsAsync(item, ct);
        if (NotNow(await FindReasonToKeepAsync(item, attachments, ct)) is { } refusal)
        {
            return refusal;
        }

        db.RemoveRange(attachments);
        db.RemoveRange(await db.Comments.Where(c => c.WorkItemId == item.Id).ToListAsync(ct));
        db.RemoveRange(await db.ItemLinks
            .Where(l => l.SourceItemId == item.Id || l.TargetItemId == item.Id).ToListAsync(ct));
        db.Remove(item);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The item changed, or something was added to it, between the reads above and this save.
            return ChangedElsewhere();
        }

        attachments.ForEach(attachment => store.Delete(attachment.StoragePath));
        return NoContent();
    }

    /// <summary>Verifies an inferred requirement as it is.</summary>
    [HttpPost("{number:int}/confirm")]
    public Task<ActionResult<WorkItemDto>> Confirm(
        int projectId, int number, VerifyRequirementRequest request, CancellationToken ct) =>
        ChangeAsync(
            projectId,
            number,
            request.RowVersion,
            (item, roles) => RefuseUnless(roles, PmOrBa) ?? NotNow(item.Confirm(User.UserId(), DateTime.UtcNow)),
            ct);

    /// <summary>Saves an inferred requirement's next revision, and verifies that one.</summary>
    [HttpPost("{number:int}/correct")]
    public Task<ActionResult<WorkItemDto>> Correct(
        int projectId, int number, EditWorkItemRequest request, CancellationToken ct) =>
        ChangeAsync(
            projectId,
            number,
            request.RowVersion,
            (item, roles) => RefuseUnless(roles, PmOrBa)
                ?? NotNow(item.ReasonToRefuseVerification)
                ?? Invalid(item.Correct(
                    ToContent(request.Title, request.Summary, request.SpecificationMarkdown, request.AcceptanceCriteria),
                    User.UserId(),
                    DateTime.UtcNow)),
            ct);

    /// <summary>
    /// Closes an inferred requirement, because the application does what it
    /// says and should not, and splits a linked issue that asks for the change.
    /// The item's history and its links name the issue.
    /// </summary>
    [HttpPost("{number:int}/not-intended")]
    public async Task<ActionResult<WorkItemDto>> NotIntended(
        int projectId, int number, VerifyRequirementRequest request, CancellationToken ct)
    {
        var project = await db.Projects.SingleOrDefaultAsync(p => p.Id == projectId, ct);
        var place = await db.FindNextPlaceAsync(projectId, WorkItemType.Issue, ct);
        var now = DateTime.UtcNow;
        WorkItem? requirement = null;
        WorkItem? issue = null;

        // In two saves, because a link needs the id of its issue.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var result = await ChangeAsync(
            projectId,
            number,
            request.RowVersion,
            (item, roles) =>
            {
                if (RefuseUnless(roles, PmOrBa) is { } refusal)
                {
                    return refusal;
                }

                requirement = item;
                issue = item.MarkNotIntended(
                    project!, place.Number, place.PriorityRank, User.UserId(), now, out var error);
                if (issue is not null)
                {
                    db.Add(issue);
                }

                return NotNow(error);
            },
            ct);
        if (result.Value is not null)
        {
            db.Add(ItemLink.Create(issue!, requirement!, ItemLinkType.RelatesTo, User.UserId(), now, out _)!);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        return result;
    }

    /// <summary>The items as the query sorts them; those that are equal in that stay in the order they are in.</summary>
    private static IEnumerable<WorkItemSummaryDto> Sort(IEnumerable<WorkItemSummaryDto> items, WorkItemQuery query)
    {
        Func<WorkItemSummaryDto, object?>? key = query.Sort switch
        {
            WorkItemSort.Number => i => i.Number,
            WorkItemSort.Title => i => i.Title.ToUpperInvariant(),
            WorkItemSort.Stage => i => i.Stage,
            WorkItemSort.Priority => i => i.PriorityRank,
            WorkItemSort.Assignee => i => i.Assignee?.Name.ToUpperInvariant(),
            WorkItemSort.DueDate => i => i.DueDate,
            WorkItemSort.LastChange => i => i.LastChangedAtUtc,
            _ => null
        };
        if (key is null)
        {
            return items;
        }

        var withoutKeyLast = items.OrderBy(i => key(i) is null);
        return query.Descending ? withoutKeyLast.ThenByDescending(key) : withoutKeyLast.ThenBy(key);
    }

    /// <summary>What the query asks of the item's own columns. A grid filter cannot look for its tags or its questions.</summary>
    private static GridCompositeFilter ToFilter(WorkItemQuery query, int userId)
    {
        var filters = new List<GridQueryFilter>();
        if (query.Mine)
        {
            filters.Add(new(nameof(WorkItem.ReporterUserId), "Equals", userId));
        }

        if (query.ReporterUserId is { } reporterUserId)
        {
            filters.Add(new(nameof(WorkItem.ReporterUserId), "Equals", reporterUserId));
        }

        if (query.AssignedToMe)
        {
            filters.Add(new(nameof(WorkItem.AssigneeUserId), "Equals", userId));
        }

        if (query.AssigneeUserId is { } assigneeUserId)
        {
            filters.Add(new(nameof(WorkItem.AssigneeUserId), "Equals", assigneeUserId));
        }

        if (query.Type is { } type)
        {
            filters.Add(new(nameof(WorkItem.Type), "Equals", type.ToString()));
        }

        if (query.Stage is { } stage)
        {
            filters.Add(new(nameof(WorkItem.Stage), "Equals", stage.ToString()));
        }

        if (query.Origin is { } origin)
        {
            filters.Add(new(nameof(WorkItem.Origin), "Equals", origin.ToString()));
        }

        if (query.PriorityFrom is { } from)
        {
            filters.Add(new(nameof(WorkItem.PriorityRank), "GreaterThanOrEqual", from));
        }

        if (query.PriorityTo is { } to)
        {
            filters.Add(new(nameof(WorkItem.PriorityRank), "LessThanOrEqual", to));
        }

        if (!query.IncludeDeferred)
        {
            filters.Add(new(nameof(WorkItem.DeferredReason), "IsEmpty", null));
        }

        return new GridCompositeFilter { Filters = filters };
    }

    /// <summary>
    /// What the pipeline's gates look at. It loads the item's history into the
    /// context as well, where the item that is moved gets it from.
    /// </summary>
    private async Task<GateEvidence> FindEvidenceAsync(int projectId, int number, CancellationToken ct)
    {
        var item = await db.WorkItems.Include(i => i.Events)
            .SingleOrDefaultAsync(i => i.ProjectId == projectId && i.Number == number, ct);
        return item is null
            ? GateEvidence.None
            : await db.FindGateEvidenceAsync(item.Id, ct);
    }

    /// <summary>The requirements that the item has a Changes link to.</summary>
    private Task<List<WorkItem>> FindChangedByAsync(int projectId, int number, CancellationToken ct) => (
        from source in db.WorkItems
        join link in db.ItemLinks on source.Id equals link.SourceItemId
        join target in db.WorkItems on link.TargetItemId equals target.Id
        where source.ProjectId == projectId && source.Number == number && link.Type == ItemLinkType.Changes
        select target).ToListAsync(ct);

    /// <summary>Makes the change, which gets the roles the caller acts in. It returns its refusal, or null when it was made.</summary>
    private async Task<ActionResult<WorkItemDto>> ChangeAsync(
        int projectId,
        int number,
        int rowVersion,
        Func<WorkItem, IReadOnlyList<ProjectRole>, ActionResult?> change,
        CancellationToken ct)
    {
        var roles = await db.FindActingRolesAsync(projectId, User, ct);
        if (roles is null || await FindAsync(projectId, number, ct) is not { } item)
        {
            return NotFound();
        }

        if (item.RowVersion != rowVersion)
        {
            return ChangedElsewhere();
        }

        if (change(item, roles) is { } refusal)
        {
            return refusal;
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

    private Task<ProjectMember?> FindMemberAsync(int projectId, int? userId, CancellationToken ct) =>
        db.ProjectMembers.AsNoTracking().SingleOrDefaultAsync(
            m => m.ProjectId == projectId && m.UserId == userId, ct);

    /// <summary>The moves that someone with these roles may make on the item now.</summary>
    private static List<WorkItemMoveDto> MovesFor(WorkItem item, IReadOnlyList<ProjectRole> roles) =>
        Pipeline.MovesOf(item)
            .Where(to => roles.Intersect(Pipeline.RolesFor(item.Type, item.Stage, to)).Any())
            .Select(to => new WorkItemMoveDto(
                ToShared(to)!.Value, Pipeline.NeedsReason(item.Type, item.Stage, to)))
            .ToList();

    private bool IsEditor(WorkItem item, IReadOnlyList<ProjectRole> roles) =>
        item.ReporterUserId == User.UserId() || roles.Intersect(PmOrBa).Any();

    /// <summary>The files of the item and of its comments.</summary>
    private Task<List<Attachment>> FindAttachmentsAsync(WorkItem item, CancellationToken ct) =>
        db.Attachments
            .Where(a => a.WorkItemId == item.Id
                || db.Comments.Any(c => c.Id == a.CommentId && c.WorkItemId == item.Id))
            .ToListAsync(ct);

    /// <summary>Why the item cannot be deleted: it is no draft, or something else is about it. Null when it can.</summary>
    private async Task<string?> FindReasonToKeepAsync(
        WorkItem item, List<Attachment> attachments, CancellationToken ct) =>
        item.ReasonToKeep
            ?? (await db.WorkItems.AnyAsync(i => i.ParentItemId == item.Id, ct)
                ? $"{item.Key} has tasks, so it is kept."
            : await db.Deployments.AnyAsync(d => d.Items.Any(i => i.Id == item.Id), ct)
                ? $"A deployment carries {item.Key}, so it is kept."
            : await media.IsPublishedAsync(item.ProjectId, [.. attachments.Select(a => a.Id)], ct)
                ? $"A published form shows a file of {item.Key}, so it is kept."
            : null);

    private bool MayDelete(WorkItem item, IReadOnlyList<ProjectRole> roles) =>
        item.ReporterUserId == User.UserId() || roles.Contains(ProjectRole.PM);

    private ObjectResult? RefuseUnlessEditor(WorkItem item, IReadOnlyList<ProjectRole> roles) =>
        IsEditor(item, roles)
            ? null
            : Problem(
                "Only a PM or BA of the project, or the person who reported the item, can do this.",
                statusCode: StatusCodes.Status403Forbidden);

    private ObjectResult? RefuseUnless(IReadOnlyList<ProjectRole> roles, IReadOnlyList<ProjectRole> allowed) =>
        roles.Intersect(allowed).Any()
            ? null
            : Problem(
                $"Only a member of the project with one of these roles can do this: {string.Join(", ", allowed)}.",
                statusCode: StatusCodes.Status403Forbidden);

    /// <summary>A 409 with the reason that the item, as it is now, refuses the change; null without one.</summary>
    private ObjectResult? NotNow(string? error) =>
        error is null ? null : Problem(error, statusCode: StatusCodes.Status409Conflict);

    /// <summary>A 400 with what is wrong in the request; null when nothing is.</summary>
    [return: NotNullIfNotNull(nameof(error))]
    private ActionResult? Invalid(string? error)
    {
        if (error is null)
        {
            return null;
        }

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
        var verification = await db.WorkItems.Where(i => i.Id == item.Id)
            .WithVerification().Select(i => i.Verification).SingleAsync(ct);
        return ToDto(item, parentNumber, verification, AssigneeOf(item, await FindAssigneesAsync([item], ct)));
    }

    /// <summary>The names of the items' assignees, by user id.</summary>
    private Task<Dictionary<int, string>> FindAssigneesAsync(IEnumerable<WorkItem> items, CancellationToken ct)
    {
        var userIds = items.Select(i => i.AssigneeUserId).OfType<int>().Distinct().ToList();
        return security.AppUsers.AsNoTracking()
            .Where(user => userIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.DisplayName, ct);
    }

    private static ItemAssigneeDto? AssigneeOf(WorkItem item, Dictionary<int, string> names) =>
        item.AssigneeUserId is { } userId ? new ItemAssigneeDto(userId, names[userId]) : null;

    private static WorkItemDto ToDto(
        WorkItem item, int? parentNumber, RequirementVerification? verification, ItemAssigneeDto? assignee)
    {
        var revision = item.CurrentRevision;
        return new WorkItemDto(
            item.Number,
            item.Key,
            ToShared(item.Type),
            item.Title,
            ToShared(item.Stage)!.Value,
            item.Resolution is { } resolution ? Enum.Parse<SharedWorkItemResolution>(resolution.ToString()) : null,
            item.BlockedReason,
            item.DeferredReason,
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
                revision.CreatedAtUtc),
            ToShared(item.Origin),
            verification,
            item.Origin == RequirementOrigin.Inferred
                ? item.Evidence.Select(e => new RequirementEvidenceDto(e.SourcePath, e.Note)).ToList()
                : null,
            item.ApprovedRevisionNumber == item.CurrentRevisionNumber,
            assignee,
            item.DueDate,
            item.IsOverdueOn(Today));
    }

    private static SharedRequirementOrigin? ToShared(RequirementOrigin? origin) =>
        origin is null ? null : Enum.Parse<SharedRequirementOrigin>(origin.Value.ToString());

    private static SharedWorkItemType ToShared(WorkItemType type) =>
        Enum.Parse<SharedWorkItemType>(type.ToString());

    private static SharedWorkItemStage? ToShared(WorkItemStage? stage) =>
        stage is null ? null : Enum.Parse<SharedWorkItemStage>(stage.Value.ToString());
}
