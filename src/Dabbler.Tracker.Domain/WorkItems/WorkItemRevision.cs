namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>
/// What an item asked for at one moment. Nothing changes it once it is
/// saved: a change to the item is a new revision.
/// </summary>
public class WorkItemRevision
{
    private readonly List<AcceptanceCriterion> _acceptanceCriteria = [];

    private WorkItemRevision()
    {
    }

    public int Id { get; private init; }

    /// <summary>The item's organization.</summary>
    public int OrganizationId { get; private init; }

    public int WorkItemId { get; private init; }

    /// <summary>1 for an item's first revision, and one more for each after it.</summary>
    public int RevisionNumber { get; private init; }

    public string Summary { get; private init; } = "";

    public string SpecificationMarkdown { get; private init; } = "";

    public IReadOnlyList<AcceptanceCriterion> AcceptanceCriteria => _acceptanceCriteria.AsReadOnly();

    /// <summary>The Dabbler.Security user who wrote it.</summary>
    public int CreatedByUserId { get; private init; }

    public DateTime CreatedAtUtc { get; private init; }

    /// <summary>
    /// The revision that follows <paramref name="previous"/>, or an item's
    /// first. Null and the reason when a criterion's id is not one of the
    /// previous revision's, or is there twice.
    /// </summary>
    internal static WorkItemRevision? Next(
        int organizationId,
        WorkItemRevision? previous,
        WorkItemContent content,
        int createdByUserId,
        DateTime createdAtUtc,
        out string? error)
    {
        var keptIds = content.AcceptanceCriteria.Where(c => c.Id is not null).Select(c => c.Id!.Value).ToList();
        var knownIds = previous?.AcceptanceCriteria.Select(c => c.Id) ?? [];
        error =
            keptIds.Except(knownIds).Any() ? "An acceptance criterion has an id that the current revision does not hold."
            : keptIds.Distinct().Count() < keptIds.Count ? "Two acceptance criteria have the same id."
            : null;
        if (error is not null)
        {
            return null;
        }

        var revision = new WorkItemRevision
        {
            OrganizationId = organizationId,
            RevisionNumber = (previous?.RevisionNumber ?? 0) + 1,
            Summary = content.Summary,
            SpecificationMarkdown = content.SpecificationMarkdown,
            CreatedByUserId = createdByUserId,
            CreatedAtUtc = createdAtUtc
        };
        revision._acceptanceCriteria.AddRange(content.AcceptanceCriteria.Select(
            c => new AcceptanceCriterion(c.Id ?? Guid.NewGuid(), c.Text)));
        return revision;
    }
}

/// <summary>
/// What a person writes about an item. A criterion they keep has its id, and
/// a new one has none.
/// </summary>
public record WorkItemContent(
    string Title,
    string Summary,
    string SpecificationMarkdown,
    IReadOnlyList<(Guid? Id, string Text)> AcceptanceCriteria);
