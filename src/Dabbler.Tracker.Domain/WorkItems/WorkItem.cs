using Dabbler.Tracker.Domain.Projects;

namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>
/// A requirement, an issue or a task of a project. What it asks for is in
/// its revisions.
/// </summary>
public class WorkItem
{
    public const int MaxTagLength = 50;

    private readonly List<WorkItemRevision> _revisions = [];

    private WorkItem()
    {
    }

    public int Id { get; private init; }

    /// <summary>The project's organization.</summary>
    public int OrganizationId { get; private init; }

    public int ProjectId { get; private init; }

    public WorkItemType Type { get; private init; }

    /// <summary>Counts through the project's items of every type.</summary>
    public int Number { get; private init; }

    /// <summary>What people call the item, such as REQ-12 or ISS-40.</summary>
    public string Key => $"{Prefix}-{Number}";

    public string Title { get; private set; } = "";

    /// <summary>
    /// The item's place among the project's requirements, or among its
    /// issues, with 1 first. A task has none.
    /// </summary>
    public int? PriorityRank { get; private init; }

    /// <summary>Lower case, and each one once.</summary>
    public List<string> Tags { get; private set; } = [];

    /// <summary>The Dabbler.Security user who created the item.</summary>
    public int ReporterUserId { get; private init; }

    /// <summary>The requirement or issue that a task is part of; null for the others.</summary>
    public int? ParentItemId { get; private init; }

    public int CurrentRevisionNumber { get; private set; }

    /// <summary>Goes up with every change, so that a change made from an old copy is noticed.</summary>
    public int RowVersion { get; private set; }

    /// <summary>All of them, when the item was loaded with them.</summary>
    public IReadOnlyList<WorkItemRevision> Revisions => _revisions.AsReadOnly();

    public WorkItemRevision CurrentRevision => _revisions.Single(r => r.RevisionNumber == CurrentRevisionNumber);

    private string Prefix => Type switch
    {
        WorkItemType.Requirement => "REQ",
        WorkItemType.Issue => "ISS",
        _ => "TASK"
    };

    /// <summary>The new item with its first revision, or null and the reason.</summary>
    public static WorkItem? Create(
        Project project,
        WorkItemType type,
        int number,
        int? priorityRank,
        WorkItem? parent,
        WorkItemContent content,
        int reporterUserId,
        DateTime createdAtUtc,
        out string? error)
    {
        error = ReasonToRefuseParent(project, type, parent);
        if (error is not null)
        {
            return null;
        }

        var item = new WorkItem
        {
            OrganizationId = project.OrganizationId,
            ProjectId = project.Id,
            Type = type,
            Number = number,
            PriorityRank = type == WorkItemType.Task ? null : priorityRank,
            ReporterUserId = reporterUserId,
            ParentItemId = parent?.Id
        };
        error = item.AddRevision(previous: null, content, reporterUserId, createdAtUtc);
        return error is null ? item : null;
    }

    /// <summary>
    /// Adds the item's next revision, which needs the item's revisions
    /// loaded. Returns why not, or null when it did.
    /// </summary>
    public string? Edit(WorkItemContent content, int editedByUserId, DateTime editedAtUtc) =>
        AddRevision(CurrentRevision, content, editedByUserId, editedAtUtc);

    /// <summary>Replaces the tags. Returns why not, or null when it did.</summary>
    public string? SetTags(IEnumerable<string> tags)
    {
        var normalized = tags
            .Select(tag => tag.Trim().ToLowerInvariant())
            .Where(tag => tag.Length > 0)
            .Distinct()
            .ToList();
        if (normalized.Any(tag => tag.Length > MaxTagLength))
        {
            return $"A tag has at most {MaxTagLength} characters.";
        }

        Tags = normalized;
        RowVersion++;
        return null;
    }

    private static string? ReasonToRefuseParent(Project project, WorkItemType type, WorkItem? parent) =>
        type != WorkItemType.Task
            ? parent is null ? null : "Only a task has a parent."
            : parent is null || parent.Type == WorkItemType.Task || parent.ProjectId != project.Id
                ? "A task needs a requirement or an issue of the same project as its parent."
                : null;

    private string? AddRevision(
        WorkItemRevision? previous, WorkItemContent content, int userId, DateTime createdAtUtc)
    {
        var revision = WorkItemRevision.Next(
            OrganizationId, previous, content, userId, createdAtUtc, out var error);
        if (revision is null)
        {
            return error;
        }

        _revisions.Add(revision);
        Title = content.Title;
        CurrentRevisionNumber = revision.RevisionNumber;
        RowVersion++;
        return null;
    }
}
