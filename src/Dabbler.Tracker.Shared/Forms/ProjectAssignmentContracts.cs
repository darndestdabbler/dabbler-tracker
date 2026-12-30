using System.Text.Json.Serialization;
using Dabbler.Tracker.Shared.Attachments;

namespace Dabbler.Tracker.Shared.Forms;

/// <summary>
/// The forms that people were asked to fill in on a project, last sent first.
/// People is everyone who was asked, whatever the list was narrowed to.
/// </summary>
public record ProjectAssignmentsDto(
    string ProjectName,
    IReadOnlyList<AssigneeDto> People,
    IReadOnlyList<ProjectAssignmentDto> Assignments);

public record AssigneeDto(int UserId, string Name);

/// <summary>
/// One assignment of the project. It asks questions, unless IsTest. Item is
/// null for a form that is about no item, and Round for one that no round
/// sent. Response is null while the state is NotOpened.
/// </summary>
public record ProjectAssignmentDto(
    int Id,
    string FormName,
    bool IsTest,
    AssignmentItemDto? Item,
    AssignmentRoundDto? Round,
    AssigneeDto Assignee,
    DateTime SentAtUtc,
    AssignmentState State,
    FormResponseDto? Response);

public record AssignmentItemDto(int Number, string Key, string Title);

public record AssignmentRoundDto(RoundKind Kind, int Number);

/// <summary>
/// An assignment with its form, for someone who may read it but not answer it.
/// DefinitionJson is the blank form, and AnswersJson that form as its person
/// last saved it, or null while there are no answers. Attachments are the files
/// they added.
/// </summary>
public record ProjectAssignmentAnswersDto(
    ProjectAssignmentDto Assignment,
    string DefinitionJson,
    string? AnswersJson,
    IReadOnlyList<AttachmentDto> Attachments);

/// <summary>Which of a project's assignments to list, sent as the request's query string.</summary>
public record ProjectAssignmentQuery
{
    /// <summary>Only what this person was asked.</summary>
    public int? UserId { get; init; }

    public AssignmentState? State { get; init; }
}

[JsonConverter(typeof(AssignmentStateJsonConverter))]
public enum AssignmentState
{
    /// <summary>
    /// There are no answers. Tracker does not record that someone looked at
    /// the form, and a draft that was deleted for its age leaves nothing.
    /// </summary>
    NotOpened,

    /// <summary>The answers so far were saved.</summary>
    Draft,

    Submitted
}

/// <summary>Writes a state as its name, and refuses a number, which might name none.</summary>
public sealed class AssignmentStateJsonConverter()
    : JsonStringEnumConverter<AssignmentState>(namingPolicy: null, allowIntegerValues: false);

/// <summary>What a round is for. Domain has the same kinds, as RefinementKind, by the same names.</summary>
[JsonConverter(typeof(RoundKindJsonConverter))]
public enum RoundKind
{
    Clarify,
    Verify,
    Check
}

/// <summary>Writes a kind as its name, and refuses a number, which might name none.</summary>
public sealed class RoundKindJsonConverter()
    : JsonStringEnumConverter<RoundKind>(namingPolicy: null, allowIntegerValues: false);
