namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>
/// What the answers of a round would make of an item's revision, for a person
/// to approve. RevisionNumber is the revision it was built on. Note is for that
/// person, such as on answers that contradict each other; null without one.
/// The parts, one after the other, are the whole specification, and all the
/// acceptance criteria.
/// </summary>
public sealed record RevisionProposal(
    int RevisionNumber,
    string? Note,
    IReadOnlyList<ProposedPart> Specification,
    IReadOnlyList<ProposedPart> AcceptanceCriteria)
{
    /// <summary>
    /// The content that the item, which needs its revisions loaded, gets from
    /// the proposal. Its title and summary stay as they are.
    /// </summary>
    public WorkItemContent ApplyTo(WorkItem item) => new(
        item.Title,
        item.CurrentRevision.Summary,
        string.Join('\n', Specification.Select(part => part.After).OfType<string>()),
        AcceptanceCriteria.Where(part => part.After is not null)
            .Select(part => (part.CriterionId, part.After!))
            .ToList());
}

/// <summary>
/// Some lines of a specification, or one criterion, before and after. Before
/// is null for what is added, and After for what is removed. Answers has what
/// is behind a change, and is empty for what stays. CriterionId is that of a
/// criterion the item already has.
/// </summary>
public sealed record ProposedPart(
    string? Before, string? After, IReadOnlyList<AnswerReference> Answers, Guid? CriterionId = null);

/// <summary>One person's answer to one question of a round's form.</summary>
public sealed record AnswerReference(int AssignmentId, string FieldId);
