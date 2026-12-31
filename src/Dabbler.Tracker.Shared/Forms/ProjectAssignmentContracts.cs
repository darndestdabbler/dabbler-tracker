using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dabbler.Tracker.Shared.Attachments;

namespace Dabbler.Tracker.Shared.Forms;

/// <summary>
/// The forms that people were asked to fill in on a project, last sent first.
/// People is everyone who was asked, whatever the list was narrowed to.
/// CanCancel says that the person who asks may cancel those that are not submitted.
/// </summary>
public record ProjectAssignmentsDto(
    string ProjectName,
    IReadOnlyList<AssigneeDto> People,
    IReadOnlyList<ProjectAssignmentDto> Assignments,
    bool CanCancel = false);

public record AssigneeDto(int UserId, string Name);

/// <summary>
/// One assignment of the project. It asks questions, unless IsTest. Item is
/// null for a form that is about no item, and Round for one that no round
/// sent. Response is null while there are no answers, and Cancellation unless
/// the state is Cancelled.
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
    FormResponseDto? Response,
    FormCancellationDto? Cancellation = null);

public record AssignmentItemDto(int Number, string Key, string Title);

public record AssignmentRoundDto(RoundKind Kind, int Number);

/// <summary>
/// An assignment with its form, for someone who may read it but not answer it.
/// DefinitionJson is the blank form, and AnswersJson that form as its person
/// last saved it, or as it was last corrected since; null while there are no
/// answers. Attachments are the files they added. CanCorrect says that the form
/// is submitted and nothing was decided from it yet. LastCorrection is null
/// while nobody corrected it.
/// </summary>
public record ProjectAssignmentAnswersDto(
    ProjectAssignmentDto Assignment,
    string DefinitionJson,
    string? AnswersJson,
    IReadOnlyList<AttachmentDto> Attachments,
    bool CanCorrect = false,
    FormCorrectionDto? LastCorrection = null);

/// <summary>
/// Corrects a submitted form. Data is the whole form as it is to be, and
/// LastCorrectionNumber that of the answers it was made from, or null when they
/// were the person's own.
/// </summary>
public record CorrectFormRequest(
    JsonElement Data,
    [Required, StringLength(CorrectFormRequest.MaxReasonLength)] string Reason,
    int? LastCorrectionNumber)
{
    public const int MaxReasonLength = 1000;
}

/// <summary>Cancels a form that is not submitted.</summary>
public record CancelAssignmentRequest(
    [Required, StringLength(CancelAssignmentRequest.MaxReasonLength)] string Reason)
{
    public const int MaxReasonLength = 1000;
}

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

    Submitted,

    /// <summary>It was cancelled before it was submitted. A draft of it may still be there.</summary>
    Cancelled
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
