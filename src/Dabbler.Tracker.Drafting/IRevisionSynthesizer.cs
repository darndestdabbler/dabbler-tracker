using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;

namespace Dabbler.Tracker.Drafting;

/// <summary>Makes a proposed revision from the answers of a round, for a person to approve.</summary>
public interface IRevisionSynthesizer
{
    /// <summary>
    /// A proposal on the item's current revision, in which each change names
    /// at least one of the answers, or why there is none.
    /// </summary>
    Task<RevisionSynthesis> SynthesizeAsync(RevisionRequest request, CancellationToken ct);
}

/// <summary>
/// What a proposal is made from. BaseRevision is the revision that the
/// questions were about, which is no longer the item's current one when the
/// item changed meanwhile. Reason is why the round was opened.
/// </summary>
public sealed record RevisionRequest(
    WorkItem Item, WorkItemRevision BaseRevision, string? Reason, IReadOnlyList<RoundAnswer> Answers);

/// <summary>
/// An answer, in the words of the form, and the project roles of the person who
/// gave it. Step is the title of the walkthrough step that the question was
/// about; null when it was about none.
/// </summary>
public sealed record RoundAnswer(
    AnswerReference Reference, IReadOnlyList<ProjectRole> Roles, string Question, string Answer, string? Step = null);

/// <summary>The proposal; or, when it is null, why there is none.</summary>
public sealed record RevisionSynthesis(RevisionProposal? Proposal, string? Failure);
