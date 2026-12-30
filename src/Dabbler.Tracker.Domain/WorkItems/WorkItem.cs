using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Dabbler.Tracker.Domain.Projects;

namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>
/// A requirement, an issue or a task of a project. What it asks for is in
/// its revisions.
/// </summary>
public class WorkItem
{
    public const int MaxTagLength = 50;

    public const int MaxInferenceKeyLength = 200;

    private readonly List<WorkItemRevision> _revisions = [];
    private readonly List<WorkItemEvent> _events = [];

    private WorkItem()
    {
    }

    public int Id { get; private init; }

    /// <summary>The project's organization.</summary>
    public int OrganizationId { get; private init; }

    public int ProjectId { get; private init; }

    public WorkItemType Type { get; private init; }

    /// <summary>Set for a requirement only.</summary>
    public RequirementOrigin? Origin { get; private init; }

    /// <summary>Where an inferred requirement was read from; empty for every other item.</summary>
    public IReadOnlyList<RequirementEvidence> Evidence { get; private set; } = [];

    /// <summary>
    /// What the program that inferred the requirement calls it, each time it
    /// imports it. Once in a project; null for every other item.
    /// </summary>
    public string? InferenceKey { get; private init; }

    /// <summary>
    /// A hash of the text that was last imported, so that importing it again
    /// changes nothing, even after a person edited the requirement.
    /// </summary>
    public string? ImportedTextHash { get; private set; }

    /// <summary>Counts through the project's items of every type.</summary>
    public int Number { get; private init; }

    /// <summary>What people call the item, such as REQ-12 or ISS-40.</summary>
    public string Key => $"{PrefixOf(Type)}-{Number}";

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

    /// <summary>The member of the project who is to see to the item; null without one.</summary>
    public int? AssigneeUserId { get; private set; }

    /// <summary>The last day on which the item is on time; null without one.</summary>
    public DateOnly? DueDate { get; private set; }

    /// <summary>The requirement or issue that a task is part of; null for the others.</summary>
    public int? ParentItemId { get; private init; }

    public int CurrentRevisionNumber { get; private set; }

    /// <summary>
    /// The revision that a PM or BA approved. Null when there is none, or
    /// when going back to Clarify made the approval stale.
    /// </summary>
    public int? ApprovedRevisionNumber { get; private set; }

    /// <summary>
    /// The revision that a PM or BA verified as what the application does.
    /// Null when there is none, or when a later revision, or a requirement that
    /// changes this one, made it stale.
    /// </summary>
    public int? VerifiedRevisionNumber { get; private set; }

    public WorkItemStage Stage { get; private set; }

    /// <summary>Why the item was closed; null unless it is.</summary>
    public WorkItemResolution? Resolution { get; private set; }

    /// <summary>What the item is stuck on; null when it is not blocked.</summary>
    public string? BlockedReason { get; private set; }

    /// <summary>Why the item is parked; null when it is not deferred.</summary>
    public string? DeferredReason { get; private set; }

    /// <summary>Goes up with every change, so that a change made from an old copy is noticed.</summary>
    public int RowVersion { get; private set; }

    /// <summary>All of them, when the item was loaded with them.</summary>
    public IReadOnlyList<WorkItemRevision> Revisions => _revisions.AsReadOnly();

    public WorkItemRevision CurrentRevision => _revisions.Single(r => r.RevisionNumber == CurrentRevisionNumber);

    /// <summary>
    /// The approved revision, even when a later one is being written, or the
    /// current one when none is approved, because nobody approves a task.
    /// </summary>
    public WorkItemRevision RevisionToDevelop =>
        _revisions.Single(r => r.RevisionNumber == (ApprovedRevisionNumber ?? CurrentRevisionNumber));

    /// <summary>The item's history, when the item was loaded with it.</summary>
    public IReadOnlyList<WorkItemEvent> Events => _events.AsReadOnly();

    /// <summary>
    /// Why the item can no longer be deleted; null while it is a draft, which
    /// is in Backlog and was never approved.
    /// </summary>
    public string? ReasonToKeep =>
        Type == WorkItemType.Task
            ? Stage == WorkItemStage.Backlog ? null : $"{Key} is in {Stage}, and only a task in Backlog can be deleted."
        : Pipeline.IsFinal(Stage) ? $"{Key} is {Stage}, so it is kept."
        : Stage != WorkItemStage.Backlog ? $"{Key} is in {Stage}, and only an item in Backlog can be deleted. Close it instead."
        : ApprovedRevisionNumber is not null ? $"{Key} was approved, so it is kept. Close it instead."
        : null;

    /// <summary>
    /// Why nobody can confirm, correct or reject what the item says the
    /// application does; null when a PM or BA can.
    /// </summary>
    public string? ReasonToRefuseVerification =>
        Origin == RequirementOrigin.Inferred && Stage == WorkItemStage.Done
            ? null
            : "Only an inferred requirement that is Done can be verified.";

    /// <summary>
    /// Why an import leaves the inferred requirement as it is, which needs its
    /// history loaded; null when it can change it. Once a person has verified
    /// it, it is theirs, even when that verification is stale.
    /// </summary>
    public string? ReasonToSkipImport =>
        Stage == WorkItemStage.Closed ? $"{Key} is closed."
        : _events.Any(e => e.Kind is WorkItemEventKind.Confirmed or WorkItemEventKind.Corrected)
            ? $"A PM or BA has verified {Key}."
        : null;

    /// <summary>
    /// Reads a key such as REQ-12, in any case, or a number alone, which gives
    /// no type. Null when the text is neither.
    /// </summary>
    public static (WorkItemType? Type, int Number)? ParseKey(string text)
    {
        var dash = text.IndexOf('-');
        if (!int.TryParse(text[(dash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return null;
        }

        if (dash < 0)
        {
            return (null, number);
        }

        foreach (var type in Enum.GetValues<WorkItemType>())
        {
            if (text[..dash].Equals(PrefixOf(type), StringComparison.OrdinalIgnoreCase))
            {
                return (type, number);
            }
        }

        return null;
    }

    private static string PrefixOf(WorkItemType type) => type switch
    {
        WorkItemType.Requirement => "REQ",
        WorkItemType.Issue => "ISS",
        _ => "TASK"
    };

    /// <summary>
    /// What dabbler is given with a revision to develop, and gives back with
    /// its results, such as p7-REQ-12-r3. No other revision of any item has it.
    /// </summary>
    public string CorrelationIdOf(WorkItemRevision revision) => $"p{ProjectId}-{Key}-r{revision.RevisionNumber}";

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
            Origin = type == WorkItemType.Requirement ? RequirementOrigin.Stated : null,
            Number = number,
            PriorityRank = type == WorkItemType.Task ? null : priorityRank,
            ReporterUserId = reporterUserId,
            ParentItemId = parent?.Id
        };
        error = item.AddRevision(previous: null, content, reporterUserId, createdAtUtc);
        if (error is not null)
        {
            return null;
        }

        item.AddEvent(WorkItemEventKind.Created, reporterUserId, createdAtUtc);
        return item;
    }

    /// <summary>
    /// A requirement that describes what the application already does, so that
    /// it starts at Done and passes no gate. Null and the reason when it is
    /// refused.
    /// </summary>
    public static WorkItem? CreateBaseline(
        Project project,
        WorkItemType type,
        int number,
        int priorityRank,
        string inferenceKey,
        WorkItemContent content,
        IReadOnlyList<RequirementEvidence> evidence,
        int reporterUserId,
        DateTime createdAtUtc,
        out string? error)
    {
        error =
            type != WorkItemType.Requirement ? "Only a requirement describes what the application already does."
            : ReasonToRefuseEvidence(evidence);
        if (error is not null)
        {
            return null;
        }

        var item = new WorkItem
        {
            OrganizationId = project.OrganizationId,
            ProjectId = project.Id,
            Type = type,
            Origin = RequirementOrigin.Inferred,
            Evidence = evidence.ToList(),
            InferenceKey = inferenceKey,
            ImportedTextHash = HashText(content),
            Number = number,
            PriorityRank = priorityRank,
            ReporterUserId = reporterUserId,
            Stage = WorkItemStage.Done
        };
        error = item.AddRevision(previous: null, content, reporterUserId, createdAtUtc);
        if (error is not null)
        {
            return null;
        }

        item.AddEvent(WorkItemEventKind.Baselined, reporterUserId, createdAtUtc);
        return item;
    }

    /// <summary>
    /// Takes what an import says of the inferred requirement now, which needs
    /// its revisions and its history loaded: other text than was last imported
    /// is its next revision, and other evidence replaces what it has. Returns
    /// whether anything changed; when it is refused, the error says why.
    /// </summary>
    public bool ImportAgain(
        WorkItemContent content,
        IReadOnlyList<RequirementEvidence> evidence,
        int userId,
        DateTime atUtc,
        out string? error)
    {
        error = ReasonToSkipImport ?? ReasonToRefuseEvidence(evidence);
        var hash = HashText(content);
        var hasNewText = hash != ImportedTextHash;
        if (error is not null || (!hasNewText && evidence.SequenceEqual(Evidence)))
        {
            return false;
        }

        if (hasNewText)
        {
            error = Edit(content with { AcceptanceCriteria = KeepIds(content.AcceptanceCriteria) }, userId, atUtc);
            if (error is not null)
            {
                return false;
            }

            ImportedTextHash = hash;
        }
        else
        {
            RowVersion++;
        }

        Evidence = evidence.ToList();
        return true;
    }

    /// <summary>
    /// Adds the item's next revision, which needs the item's revisions
    /// loaded. Returns why not, or null when it did.
    /// </summary>
    public string? Edit(WorkItemContent content, int editedByUserId, DateTime editedAtUtc) =>
        AddRevision(CurrentRevision, content, editedByUserId, editedAtUtc);

    /// <summary>The tags as an item keeps them: trimmed, in lower case, each one once, and no blank ones.</summary>
    public static List<string> NormalizeTags(IEnumerable<string?> tags) => tags
        .Where(tag => !string.IsNullOrWhiteSpace(tag))
        .Select(tag => tag!.Trim().ToLowerInvariant())
        .Distinct()
        .ToList();

    /// <summary>Replaces the tags. Returns why not, or null when it did.</summary>
    public string? SetTags(IEnumerable<string> tags)
    {
        var normalized = NormalizeTags(tags);
        if (normalized.Any(tag => tag.Length > MaxTagLength))
        {
            return $"A tag has at most {MaxTagLength} characters.";
        }

        Tags = normalized;
        RowVersion++;
        return null;
    }

    /// <summary>
    /// Makes this member of the project the assignee, or nobody. Returns why
    /// not, or null when it did or when nothing changes.
    /// </summary>
    public string? Assign(ProjectMember? assignee, int userId, DateTime atUtc)
    {
        if (assignee is not null && assignee.ProjectId != ProjectId)
        {
            return "Only a member of the project can be the assignee.";
        }

        if (assignee?.UserId == AssigneeUserId)
        {
            return null;
        }

        AddEvent(
            assignee is null ? WorkItemEventKind.Unassigned : WorkItemEventKind.Assigned,
            userId,
            atUtc,
            assigneeUserId: assignee?.UserId ?? AssigneeUserId);
        AssigneeUserId = assignee?.UserId;
        RowVersion++;
        return null;
    }

    /// <summary>Sets the due date, or takes it away. Setting the one it has changes nothing.</summary>
    public void SetDueDate(DateOnly? dueDate, int userId, DateTime atUtc)
    {
        if (dueDate == DueDate)
        {
            return;
        }

        DueDate = dueDate;
        AddEvent(
            WorkItemEventKind.DueDateChanged,
            userId,
            atUtc,
            dueDate?.ToString("d MMM yyyy", CultureInfo.InvariantCulture) ?? "No due date");
        RowVersion++;
    }

    /// <summary>Whether the due date has passed while there is still something to do.</summary>
    public bool IsOverdueOn(DateOnly today) =>
        DueDate < today && Stage is not (WorkItemStage.Done or WorkItemStage.Closed);

    /// <summary>Approves what the item asks for now. A later edit is not approved by it.</summary>
    public void ApproveCurrentRevision(int userId, DateTime atUtc)
    {
        ApprovedRevisionNumber = CurrentRevisionNumber;
        AddEvent(WorkItemEventKind.Approved, userId, atUtc, $"Revision {CurrentRevisionNumber}");
        RowVersion++;
    }

    /// <summary>
    /// Approves the current revision of an item that needs no Clarify round,
    /// so that it can take the fast track. Returns why not, or null when it did.
    /// </summary>
    public string? ApproveInBacklog(int userId, DateTime atUtc)
    {
        var error =
            Type == WorkItemType.Task ? "Nobody approves a task."
            : Stage != WorkItemStage.Backlog ? "Only an item that is in Backlog is approved without a round."
            : CurrentRevision.AcceptanceCriteria.Count == 0 ? "An item is approved once it has an acceptance criterion."
            : ApprovedRevisionNumber == CurrentRevisionNumber ? $"Revision {CurrentRevisionNumber} is already approved."
            : null;
        if (error is null)
        {
            ApproveCurrentRevision(userId, atUtc);
        }

        return error;
    }

    /// <summary>Verifies the current revision as it is. Returns why not, or null when it did.</summary>
    public string? Confirm(int userId, DateTime atUtc)
    {
        if (ReasonToRefuseVerification is { } error)
        {
            return error;
        }

        if (VerifiedRevisionNumber == CurrentRevisionNumber)
        {
            return $"Revision {CurrentRevisionNumber} is already verified.";
        }

        Verify(WorkItemEventKind.Confirmed, userId, atUtc);
        RowVersion++;
        return null;
    }

    /// <summary>
    /// Adds the item's next revision, as <see cref="Edit"/> does, and verifies
    /// it. Returns why not, or null when it did.
    /// </summary>
    public string? Correct(WorkItemContent content, int userId, DateTime atUtc)
    {
        if ((ReasonToRefuseVerification ?? Edit(content, userId, atUtc)) is { } error)
        {
            return error;
        }

        Verify(WorkItemEventKind.Corrected, userId, atUtc);
        return null;
    }

    /// <summary>
    /// Makes the verification stale, because the application now does what
    /// <paramref name="change"/> asked for. Without one, nothing changes.
    /// </summary>
    public void MakeVerificationStale(WorkItem change, int userId, DateTime atUtc)
    {
        if (VerifiedRevisionNumber is not { } revision)
        {
            return;
        }

        VerifiedRevisionNumber = null;
        AddEvent(
            WorkItemEventKind.VerificationStale, userId, atUtc,
            $"{change.Key} is done and changes this requirement. Revision {revision} needs revising.");
        RowVersion++;
    }

    /// <summary>
    /// Closes the requirement, which needs its revisions loaded, because the
    /// application does what it says and should not. Returns the new issue that
    /// asks for the change, or null and the reason.
    /// </summary>
    public WorkItem? MarkNotIntended(
        Project project, int issueNumber, int issuePriorityRank, int userId, DateTime atUtc, out string? error)
    {
        error = ReasonToRefuseVerification;
        if (error is not null)
        {
            return null;
        }

        // The requirement's criteria are not the issue's: they say what should stop.
        var issue = Create(
            project,
            WorkItemType.Issue,
            issueNumber,
            issuePriorityRank,
            parent: null,
            new WorkItemContent(
                Title, $"The application does what {Key} describes, and should not.", DescribeWithEvidence(), []),
            userId,
            atUtc,
            out error);
        if (issue is null)
        {
            return null;
        }

        Stage = WorkItemStage.Closed;
        Resolution = WorkItemResolution.NotIntended;
        VerifiedRevisionNumber = null;
        AddEvent(WorkItemEventKind.NotIntended, userId, atUtc, $"Split into {issue.Key}");
        RowVersion++;
        return issue;
    }

    /// <summary>
    /// Moves the item to another stage, which needs loaded what
    /// <see cref="Pipeline.ReasonToRefuse"/> does. Returns why not, or null
    /// when it did.
    /// </summary>
    public string? Transition(
        WorkItemStage to,
        WorkItemResolution? resolution,
        string? reason,
        int userId,
        DateTime atUtc,
        GateEvidence? evidence = null)
    {
        if (Pipeline.ReasonToRefuse(this, to, resolution, reason, evidence) is { } error)
        {
            return error;
        }

        var from = Stage;
        Stage = to;
        Resolution = resolution;
        if (to == WorkItemStage.Clarify)
        {
            ApprovedRevisionNumber = null;
        }

        AddEvent(WorkItemEventKind.Transitioned, userId, atUtc, reason, from, to);
        RowVersion++;
        return null;
    }

    /// <summary>Marks the item as stuck, in the stage it is in. Returns why not, or null when it did.</summary>
    public string? Block(string reason, int userId, DateTime atUtc)
    {
        if (ReasonToRefuseFlag(BlockedReason, "blocked", reason) is { } error)
        {
            return error;
        }

        BlockedReason = reason.Trim();
        AddEvent(WorkItemEventKind.Blocked, userId, atUtc, reason);
        RowVersion++;
        return null;
    }

    /// <summary>Returns why not, or null when it did.</summary>
    public string? Unblock(string? reason, int userId, DateTime atUtc)
    {
        if (BlockedReason is null)
        {
            return "The item is not blocked.";
        }

        BlockedReason = null;
        AddEvent(WorkItemEventKind.Unblocked, userId, atUtc, reason);
        RowVersion++;
        return null;
    }

    /// <summary>
    /// Parks the item: it keeps its stage until it is resumed. Returns why
    /// not, or null when it did.
    /// </summary>
    public string? Defer(string reason, int userId, DateTime atUtc)
    {
        if (ReasonToRefuseFlag(DeferredReason, "deferred", reason) is { } error)
        {
            return error;
        }

        DeferredReason = reason.Trim();
        AddEvent(WorkItemEventKind.Deferred, userId, atUtc, reason);
        RowVersion++;
        return null;
    }

    /// <summary>Returns why not, or null when it did.</summary>
    public string? Resume(string? reason, int userId, DateTime atUtc)
    {
        if (DeferredReason is null)
        {
            return "The item is not deferred.";
        }

        DeferredReason = null;
        AddEvent(WorkItemEventKind.Resumed, userId, atUtc, reason);
        RowVersion++;
        return null;
    }

    /// <summary>
    /// Adds a run's import to the history. The item itself does not change, so
    /// a copy that someone is editing stays current.
    /// </summary>
    internal void RecordImport(DevelopmentRun run, WorkItemRevision revision, int userId, DateTime atUtc) =>
        AddEvent(
            WorkItemEventKind.Imported,
            userId,
            atUtc,
            $"Run {run.RunId} {run.Outcome.ToString().ToLowerInvariant()}, on revision {revision.RevisionNumber}");

    /// <summary>Adds a deployment that carries the item to the history, as <see cref="RecordImport"/> does a run.</summary>
    internal void RecordDeployment(Deployment deployment, int userId, DateTime atUtc) =>
        AddEvent(
            WorkItemEventKind.Deployed,
            userId,
            atUtc,
            $"Build {deployment.BuildVersion} to {deployment.Environment}");

    private void Verify(WorkItemEventKind kind, int userId, DateTime atUtc)
    {
        VerifiedRevisionNumber = CurrentRevisionNumber;
        AddEvent(kind, userId, atUtc, $"Revision {CurrentRevisionNumber}");
    }

    /// <summary>All that the current revision says, and where it was read from, as Markdown.</summary>
    private string DescribeWithEvidence()
    {
        var criteria = CurrentRevision.AcceptanceCriteria.Select(c => $"- {OnOneLine(c.Text)}");
        var evidence = Evidence.Select(e =>
            $"- `{OnOneLine(e.SourcePath)}`" + (string.IsNullOrWhiteSpace(e.Note) ? "" : $": {OnOneLine(e.Note)}"));
        string[] parts =
        [
            CurrentRevision.Summary,
            CurrentRevision.SpecificationMarkdown,
            CurrentRevision.AcceptanceCriteria.Count == 0
                ? ""
                : $"## What holds now\n\n{string.Join('\n', criteria)}",
            $"## Where it was read from\n\n{string.Join('\n', evidence)}"
        ];
        return string.Join("\n\n", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    private static string OnOneLine(string text) => text.ReplaceLineEndings(" ");

    private string? ReasonToRefuseFlag(string? current, string flag, string reason) =>
        current is not null ? $"The item is already {flag}."
        : Pipeline.IsFinal(Stage) ? $"An item that is {Stage} cannot be {flag}."
        : string.IsNullOrWhiteSpace(reason) ? $"An item is {flag} with a reason."
        : null;

    private void AddEvent(
        WorkItemEventKind kind,
        int userId,
        DateTime atUtc,
        string? reason = null,
        WorkItemStage? from = null,
        WorkItemStage? to = null,
        int? assigneeUserId = null) =>
        _events.Add(new WorkItemEvent
        {
            OrganizationId = OrganizationId,
            Kind = kind,
            UserId = userId,
            AtUtc = atUtc,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            FromStage = from,
            ToStage = to,
            AssigneeUserId = assigneeUserId
        });

    private static string? ReasonToRefuseEvidence(IReadOnlyList<RequirementEvidence> evidence) =>
        evidence.Count == 0 || evidence.Any(e => string.IsNullOrWhiteSpace(e.SourcePath))
            ? "An inferred requirement names every place it was read from, and at least one."
            : null;

    private static string HashText(WorkItemContent content)
    {
        string[] texts =
        [
            content.Title, content.Summary, content.SpecificationMarkdown,
            .. content.AcceptanceCriteria.Select(c => c.Text)
        ];
        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(texts)));
    }

    /// <summary>The criteria, each with the id of the current one that has the same text, if any.</summary>
    private List<(Guid? Id, string Text)> KeepIds(IReadOnlyList<(Guid? Id, string Text)> criteria)
    {
        var current = CurrentRevision.AcceptanceCriteria.ToList();
        return criteria.Select(criterion =>
        {
            var same = current.Find(c => c.Text == criterion.Text);
            if (same is not null)
            {
                current.Remove(same);
            }

            return (same?.Id, criterion.Text);
        }).ToList();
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
        VerifiedRevisionNumber = null;
        RowVersion++;
        return null;
    }
}
