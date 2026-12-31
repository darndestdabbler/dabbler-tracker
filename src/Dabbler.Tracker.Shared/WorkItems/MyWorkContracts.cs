using Dabbler.Tracker.Shared.Forms;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>
/// What is a person's own in all the projects that they are on. Items come by
/// due date, with those without one last; Questions are those that they have
/// not answered yet, first asked first; Forms are those they were asked to fill
/// in and that were not cancelled, last sent first.
/// </summary>
public record MyWorkDto(
    IReadOnlyList<MyItemDto> Assigned,
    IReadOnlyList<MyItemDto> Reported,
    IReadOnlyList<MyQuestionDto> Questions,
    IReadOnlyList<MyFormDto> Forms);

/// <summary>An item of any of the person's projects. IsOverdue is as in <see cref="WorkItemSummaryDto"/>.</summary>
public record MyItemDto(
    int ProjectId,
    string ProjectName,
    int Number,
    string Key,
    string Title,
    WorkItemStage Stage,
    DateOnly? DueDate,
    bool IsOverdue);

/// <summary>A question to the person about the item. Text is Markdown.</summary>
public record MyQuestionDto(MyItemDto Item, string Text, string AskedByName, DateTime AskedAtUtc);

/// <summary>
/// A form that the person was asked to fill in. Item is null for a form that is
/// about no item, and Response while the state is NotOpened.
/// </summary>
public record MyFormDto(
    int AssignmentId,
    string FormName,
    int ProjectId,
    string ProjectName,
    AssignmentItemDto? Item,
    DateTime SentAtUtc,
    AssignmentState State,
    FormResponseDto? Response);
