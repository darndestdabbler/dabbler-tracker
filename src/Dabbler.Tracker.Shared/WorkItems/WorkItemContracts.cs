using System.ComponentModel.DataAnnotations;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>
/// An item as a list shows it. Key is what people call it, such as REQ-12.
/// PriorityRank is its place among the project's requirements, or among its
/// issues, and null for a task. BlockedReason is null when the item is not
/// blocked, and DeferredReason when it is not deferred.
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
    IReadOnlyList<string> Tags);

/// <summary>
/// Which of a project's items to list, sent as the request's query string.
/// An item is listed when it matches all that is asked for.
/// </summary>
public record WorkItemQuery
{
    /// <summary>Only the items that the person who asks reported.</summary>
    public bool Mine { get; init; }

    /// <summary>Only the items with a question to the person who asks that they have not answered.</summary>
    public bool QuestionsForMe { get; init; }

    public WorkItemType? Type { get; init; }

    public WorkItemStage? Stage { get; init; }

    /// <summary>The first and the last priority rank to list. A task has no rank, so either one leaves it out.</summary>
    public int? PriorityFrom { get; init; }

    public int? PriorityTo { get; init; }

    /// <summary>An item needs every one of them. Null, not empty, without any: MVC does not fill in an empty list.</summary>
    public IReadOnlyList<string?>? Tags { get; init; }

    /// <summary>Deferred items are left out unless this is asked for.</summary>
    public bool IncludeDeferred { get; init; }
}

/// <summary>
/// An item with its current revision. RowVersion goes back with a change to
/// it. BlockedReason is null when the item is not blocked, and
/// DeferredReason when it is not deferred.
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
    WorkItemRevisionDto CurrentRevision);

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

/// <summary>A new item. ParentNumber is for a task, and names the requirement or issue it is part of.</summary>
public record CreateWorkItemRequest(
    [Required] WorkItemType? Type,
    int? ParentNumber,
    [Required, StringLength(200)] string Title,
    [Required(AllowEmptyStrings = true)] string Summary,
    [Required(AllowEmptyStrings = true)] string SpecificationMarkdown,
    [Required] IReadOnlyList<AcceptanceCriterionInput> AcceptanceCriteria);

/// <summary>All that the item's next revision holds. RowVersion is that of the copy the edit was made from.</summary>
public record EditWorkItemRequest(
    int RowVersion,
    [Required, StringLength(200)] string Title,
    [Required(AllowEmptyStrings = true)] string Summary,
    [Required(AllowEmptyStrings = true)] string SpecificationMarkdown,
    [Required] IReadOnlyList<AcceptanceCriterionInput> AcceptanceCriteria);

/// <summary>
/// Confirms an inferred requirement, or says that what it describes is not
/// intended. RowVersion is that of the copy the person read.
/// </summary>
public record VerifyRequirementRequest(int RowVersion);

/// <summary>All of the item's tags. RowVersion is that of the copy the change was made from.</summary>
public record SetWorkItemTagsRequest(int RowVersion, [Required] IReadOnlyList<string> Tags);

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
