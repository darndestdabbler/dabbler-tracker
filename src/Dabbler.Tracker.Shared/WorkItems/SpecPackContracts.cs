namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>
/// All that dabbler needs to develop one revision of an item. CorrelationId
/// names that revision, is the same on every export, and goes back with the
/// results. Repository is where the work is to be done. Answers are those the
/// revision was built from. The links to the attachments work without signing
/// in until LinksExpireAtUtc.
/// </summary>
public record SpecPackDto(
    string CorrelationId,
    string Repository,
    int ProjectId,
    int Number,
    string Key,
    WorkItemType Type,
    string Title,
    int RevisionNumber,
    string Summary,
    string SpecificationMarkdown,
    IReadOnlyList<AcceptanceCriterionDto> AcceptanceCriteria,
    IReadOnlyList<SpecPackAnswerDto> Answers,
    IReadOnlyList<SpecPackAttachmentDto> Attachments,
    DateTime LinksExpireAtUtc);

/// <summary>An answer that someone gave in a Clarify round, in the words of its form.</summary>
public record SpecPackAnswerDto(int RoundNumber, string Question, string Answer);

/// <summary>A file of the item, or of one of the answers.</summary>
public record SpecPackAttachmentDto(string FileName, string ContentType, int ByteSize, string Sha256, string Url);
