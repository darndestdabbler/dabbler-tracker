using Dabbler.Tracker.Shared.Forms;

namespace Dabbler.Tracker.Api.Forms;

public static class AssignmentStates
{
    /// <summary>How far an assignment is. The response is null when there are no answers.</summary>
    public static AssignmentState Of(FormResponseDto? response, bool isCancelled) =>
        isCancelled ? AssignmentState.Cancelled
        : response is null ? AssignmentState.NotOpened
        : response.SubmittedAtUtc is null ? AssignmentState.Draft
        : AssignmentState.Submitted;
}
