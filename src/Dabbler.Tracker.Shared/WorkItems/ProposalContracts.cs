using System.ComponentModel.DataAnnotations;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>What is proposed in a round; Proposal is null while nothing is.</summary>
public record RoundProposalDto(RevisionProposalDto? Proposal);

/// <summary>
/// A proposed revision, built on the item's revision RevisionNumber. IsOutdated
/// says that the item changed since, so that it has to be proposed again. Note
/// is for the person who decides, and null without one. The parts, one after
/// the other, are the whole specification, and all the acceptance criteria.
/// SpecificationMarkdown is the specification as proposed.
/// </summary>
public record RevisionProposalDto(
    int RevisionNumber,
    bool IsOutdated,
    string? Note,
    IReadOnlyList<ProposedPartDto> Specification,
    IReadOnlyList<ProposedPartDto> AcceptanceCriteria,
    string SpecificationMarkdown);

/// <summary>
/// Some lines of the specification, or one criterion. Before is null for what
/// is added, and After for what is removed. Answers are those behind a change,
/// and empty for what stays. CriterionId is that of a criterion the item has.
/// </summary>
public record ProposedPartDto(
    string? Before, string? After, IReadOnlyList<ProposalAnswerDto> Answers, Guid? CriterionId = null);

/// <summary>
/// One person's answer to one question of the round's form. Step is the title of
/// the walkthrough step that the question was about; null when it was about none.
/// </summary>
public record ProposalAnswerDto(string PersonName, string Question, string Answer, string? Step = null);

/// <summary>
/// Approves a revision in a round: the proposal, or what the person made of it.
/// RowVersion is that of the item as the person saw it.
/// </summary>
public record ApproveRevisionRequest(
    int RowVersion,
    [Required(AllowEmptyStrings = true)] string SpecificationMarkdown,
    [Required] IReadOnlyList<AcceptanceCriterionInput> AcceptanceCriteria);

/// <summary>Approves the item's current revision as it is. RowVersion is that of the item as the person saw it.</summary>
public record NoChangeNeededRequest(int RowVersion);
