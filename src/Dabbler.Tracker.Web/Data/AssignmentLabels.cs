using Dabbler.Tracker.Shared.Forms;

namespace Dabbler.Tracker.Web.Data;

/// <summary>What an assignment asks and how far it is, as people read them.</summary>
public static class AssignmentLabels
{
    public static string Label(this AssignmentState state) =>
        state == AssignmentState.NotOpened ? "Not opened" : state.ToString();

    /// <summary>Such as "Clarify round 2".</summary>
    public static string Label(this AssignmentRoundDto round) => round.Kind switch
    {
        RoundKind.Clarify => $"Clarify round {round.Number}",
        RoundKind.Verify => $"Testing round {round.Number}",
        _ => $"Analyst's check {round.Number}"
    };

    /// <summary>The state and since when, such as "Draft, saved 30 Dec 2026, 14:05 UTC".</summary>
    public static string Progress(this ProjectAssignmentDto assignment) =>
        assignment.Cancellation is { } cancelled
            ? $"Cancelled {Format(cancelled.CancelledAtUtc)}, by {cancelled.CancelledByName}"
            : Progress(assignment.State, assignment.Response);

    public static string Progress(AssignmentState state, FormResponseDto? response) =>
        response is null ? state.Label()
        : response.SubmittedAtUtc is { } submittedAt ? $"Submitted {Format(submittedAt)}"
        : $"Draft, saved {Format(response.SavedAtUtc)}";

    public static string Format(DateTime utc) => $"{utc:d MMM yyyy, HH:mm} UTC";
}
