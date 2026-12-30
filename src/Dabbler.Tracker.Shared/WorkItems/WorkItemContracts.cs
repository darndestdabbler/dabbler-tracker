using System.ComponentModel.DataAnnotations;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>
/// An item as a list shows it. Key is what people call it, such as REQ-12.
/// PriorityRank is its place among the project's requirements, or among its
/// issues, and null for a task. BlockedReason is null when the item is not
/// blocked, and DeferredReason when it is not deferred. Origin is null for an
/// item that is not a requirement, and Verification for one that is not an
/// inferred requirement at Done. IsOverdue is true once DueDate has passed, in
/// UTC, on an item that is not Done or Closed. LastChangedAtUtc is when the
/// latest entry was added to its history. RowVersion goes back with a change to
/// it, and Moves is as in <see cref="WorkItemActionsDto"/>.
/// </summary>
public record WorkItemSummaryDto(
    int Number,
    string Key,
    WorkItemType Type,
    string Title,
    WorkItemStage Stage,
    string? BlockedReason,
    string? DeferredReason,
    int? PriorityRank,
    IReadOnlyList<string> Tags,
    int RowVersion,
    IReadOnlyList<WorkItemMoveDto> Moves,
    RequirementOrigin? Origin = null,
    RequirementVerification? Verification = null,
    ItemAssigneeDto? Assignee = null,
    DateOnly? DueDate = null,
    bool IsOverdue = false,
    DateTime LastChangedAtUtc = default);

/// <summary>What a list of items can be sorted by.</summary>
public enum WorkItemSort
{
    Number,
    Title,
    Stage,
    Priority,
    Assignee,
    DueDate,
    LastChange
}

/// <summary>The member of the project who is to see to an item.</summary>
public record ItemAssigneeDto(int UserId, string Name);

/// <summary>
/// Which of a project's items to list, sent as the request's query string.
/// An item is listed when it matches all that is asked for.
/// </summary>
public record WorkItemQuery
{
    /// <summary>
    /// Only the items whose title, summary or specification, as they are now,
    /// contains this text, in any case, or whose key or number it is.
    /// </summary>
    public string? Text { get; init; }

    /// <summary>Only the items that the person who asks reported.</summary>
    public bool Mine { get; init; }

    /// <summary>Only the items that this person reported.</summary>
    public int? ReporterUserId { get; init; }

    /// <summary>The first and the last day, in UTC, on which the items to list were reported.</summary>
    public DateOnly? ReportedFrom { get; init; }

    public DateOnly? ReportedTo { get; init; }

    /// <summary>
    /// The first and the last day, in UTC, on which the items to list last
    /// changed, which is when the latest entry was added to their history.
    /// </summary>
    public DateOnly? ChangedFrom { get; init; }

    public DateOnly? ChangedTo { get; init; }

    /// <summary>Only the items whose assignee is the person who asks.</summary>
    public bool AssignedToMe { get; init; }

    /// <summary>Only the items whose assignee is this person.</summary>
    public int? AssigneeUserId { get; init; }

    /// <summary>Only the items without an assignee.</summary>
    public bool Unassigned { get; init; }

    /// <summary>Only the items whose due date has passed, in UTC, and that are not Done or Closed.</summary>
    public bool Overdue { get; init; }

    /// <summary>Only the items with a question to the person who asks that they have not answered.</summary>
    public bool QuestionsForMe { get; init; }

    public WorkItemType? Type { get; init; }

    public WorkItemStage? Stage { get; init; }

    /// <summary>The first and the last priority rank to list. A task has no rank, so either one leaves it out.</summary>
    public int? PriorityFrom { get; init; }

    public int? PriorityTo { get; init; }

    /// <summary>An item needs every one of them. Null, not empty, without any: MVC does not fill in an empty list.</summary>
    public IReadOnlyList<string?>? Tags { get; init; }

    public RequirementOrigin? Origin { get; init; }

    public RequirementVerification? Verification { get; init; }

    /// <summary>
    /// Only the items that should name a requirement and do not: an issue that
    /// is Against none, and a stated requirement that Changes none.
    /// </summary>
    public bool NoRequirement { get; init; }

    /// <summary>Deferred items are left out unless this is asked for.</summary>
    public bool IncludeDeferred { get; init; }

    /// <summary>
    /// Null for type by type, each in its order of priority. An item without
    /// what is sorted by comes last, in either direction.
    /// </summary>
    public WorkItemSort? Sort { get; init; }

    public bool Descending { get; init; }

    /// <summary>The page to list, with 1 first. It counts only with a PageSize.</summary>
    [Range(1, 1_000_000)]
    public int Page { get; init; } = 1;

    /// <summary>How many items a page has. Null lists them all.</summary>
    [Range(1, 200)]
    public int? PageSize { get; init; }
}

/// <summary>
/// An item with its current revision. RowVersion goes back with a change to
/// it. BlockedReason is null when the item is not blocked, and
/// DeferredReason when it is not deferred. Origin is null for an item that is
/// not a requirement, Verification for one that is not an inferred requirement
/// at Done, and Evidence for one that is not inferred. IsApproved is about the
/// current revision. IsOverdue is as in <see cref="WorkItemSummaryDto"/>.
/// </summary>
public record WorkItemDto(
    int Number,
    string Key,
    WorkItemType Type,
    string Title,
    WorkItemStage Stage,
    WorkItemResolution? Resolution,
    string? BlockedReason,
    string? DeferredReason,
    int? PriorityRank,
    IReadOnlyList<string> Tags,
    int? ParentNumber,
    int ReporterUserId,
    int RowVersion,
    WorkItemRevisionDto CurrentRevision,
    RequirementOrigin? Origin = null,
    RequirementVerification? Verification = null,
    IReadOnlyList<RequirementEvidenceDto>? Evidence = null,
    bool IsApproved = false,
    ItemAssigneeDto? Assignee = null,
    DateOnly? DueDate = null,
    bool IsOverdue = false);

/// <summary>
/// What the person who asks may do on an item now. Moves are the stages they
/// may send it to; a gate can still refuse one, and says what it wants.
/// </summary>
public record WorkItemActionsDto(
    bool CanEdit,
    IReadOnlyList<WorkItemMoveDto> Moves,
    bool CanBlock,
    bool CanUnblock,
    bool CanDefer,
    bool CanResume,
    bool CanDelete,
    bool CanAssign = false);

public record WorkItemMoveDto(WorkItemStage To, bool NeedsReason);

/// <summary>A task of a requirement or an issue. Moves is as in <see cref="WorkItemActionsDto"/>.</summary>
public record ItemTaskDto(WorkItemDto Item, IReadOnlyList<WorkItemMoveDto> Moves);

/// <summary>A file that an inferred requirement was read from, by its path in the application's repository, and what is there.</summary>
public record RequirementEvidenceDto(string SourcePath, string Note);

public record WorkItemRevisionDto(
    int RevisionNumber,
    string Summary,
    string SpecificationMarkdown,
    IReadOnlyList<AcceptanceCriterionDto> AcceptanceCriteria,
    int CreatedByUserId,
    DateTime CreatedAtUtc);

public record AcceptanceCriterionDto(Guid Id, string Text);

/// <summary>A criterion to save. Id is that of a criterion the item already has, and null for a new one.</summary>
public record AcceptanceCriterionInput(Guid? Id, [Required] string Text);

/// <summary>
/// A new item. ParentNumber is for a task, and names the requirement or issue
/// it is part of. AssigneeUserId and DueDate are as in
/// <see cref="AssignWorkItemRequest"/>, for those who may assign.
/// </summary>
public record CreateWorkItemRequest(
    [Required] WorkItemType? Type,
    int? ParentNumber,
    [Required, StringLength(200)] string Title,
    [Required(AllowEmptyStrings = true)] string Summary,
    [Required(AllowEmptyStrings = true)] string SpecificationMarkdown,
    [Required] IReadOnlyList<AcceptanceCriterionInput> AcceptanceCriteria,
    int? AssigneeUserId = null,
    DateOnly? DueDate = null);

/// <summary>All that the item's next revision holds. RowVersion is that of the copy the edit was made from.</summary>
public record EditWorkItemRequest(
    int RowVersion,
    [Required, StringLength(200)] string Title,
    [Required(AllowEmptyStrings = true)] string Summary,
    [Required(AllowEmptyStrings = true)] string SpecificationMarkdown,
    [Required] IReadOnlyList<AcceptanceCriterionInput> AcceptanceCriteria);

/// <summary>Approves an item's current revision in Backlog. RowVersion is that of the copy the person read.</summary>
public record ApproveWorkItemRequest(int RowVersion);

/// <summary>
/// Confirms an inferred requirement, or says that what it describes is not
/// intended. RowVersion is that of the copy the person read.
/// </summary>
public record VerifyRequirementRequest(int RowVersion);

/// <summary>All of the item's tags. RowVersion is that of the copy the change was made from.</summary>
public record SetWorkItemTagsRequest(int RowVersion, [Required] IReadOnlyList<string> Tags);

/// <summary>
/// Who is to see to the item, a member of its project, and by when. Null for
/// either one takes it away. RowVersion is that of the copy the change was made from.
/// </summary>
public record AssignWorkItemRequest(int RowVersion, int? AssigneeUserId, DateOnly? DueDate);

/// <summary>
/// A move to another stage. Resolution is for closing the item, and needed
/// then; Reason is needed to go back, or to skip Clarify.
/// </summary>
public record TransitionWorkItemRequest(
    int RowVersion,
    [Required] WorkItemStage? To,
    WorkItemResolution? Resolution,
    [StringLength(1000)] string? Reason);

/// <summary>Blocks or defers an item.</summary>
public record FlagWorkItemRequest(int RowVersion, [Required, StringLength(1000)] string Reason);

/// <summary>Unblocks or resumes an item.</summary>
public record UnflagWorkItemRequest(int RowVersion, [StringLength(1000)] string? Reason);
