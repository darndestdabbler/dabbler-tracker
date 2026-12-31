namespace Dabbler.Tracker.Domain.Forms;

/// <summary>One request for one person to fill in one form version.</summary>
public class FormAssignment
{
    public const int MaxReasonLength = 1000;

    public int Id { get; set; }

    /// <summary>The form's organization.</summary>
    public int OrganizationId { get; set; }

    public int FormVersionId { get; set; }

    /// <summary>The Dabbler.Security user who is asked.</summary>
    public int UserId { get; set; }

    /// <summary>The work item the form is about, if any.</summary>
    public int? WorkItemId { get; set; }

    /// <summary>The item's revision the questions are based on; set only with <see cref="WorkItemId"/>.</summary>
    public int? BaseRevisionId { get; set; }

    /// <summary>The item's refinement round that the form was sent for, if any.</summary>
    public int? RefinementRoundId { get; set; }

    /// <summary>
    /// The deployment that a testing form is about: the answers say nothing of
    /// another one. Null for any other form.
    /// </summary>
    public int? DeploymentId { get; set; }

    /// <summary>The Dabbler.Security user who asked.</summary>
    public int AssignedByUserId { get; set; }

    public DateTime AssignedAtUtc { get; set; }

    /// <summary>When it was cancelled; null unless it was. It takes no answers after that.</summary>
    public DateTime? CancelledAtUtc { get; private set; }

    /// <summary>The Dabbler.Security user who cancelled it; null unless it was.</summary>
    public int? CancelledByUserId { get; private set; }

    /// <summary>Why it was cancelled; null unless it was.</summary>
    public string? CancellationReason { get; private set; }

    /// <summary>
    /// Goes up when the form is submitted and when it is cancelled, so that of
    /// the two at the same moment one is refused.
    /// </summary>
    public int RowVersion { get; private set; }

    /// <summary>Why the person can no longer save, submit or be sent the form; null when they can.</summary>
    public string? ReasonToRefuseAnswers => CancelledAtUtc is null ? null : "This form was cancelled.";

    /// <summary>
    /// Takes note that the form is submitted. Returns why it cannot be, or null
    /// when it did.
    /// </summary>
    public string? NoteSubmission()
    {
        if (ReasonToRefuseAnswers is { } reason)
        {
            return reason;
        }

        RowVersion++;
        return null;
    }

    /// <summary>
    /// Cancels it, which needs to know its answers so far, or that there are
    /// none. Returns why not, or null when it did.
    /// </summary>
    public string? Cancel(FormResponse? response, string reason, int userId, DateTime atUtc)
    {
        if (response?.Status == FormResponseStatus.Submitted)
        {
            return "This form was already submitted. Correct its answers instead.";
        }

        if (CancelledAtUtc is not null)
        {
            return "This form was already cancelled.";
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return "Say why the form is cancelled.";
        }

        CancelledAtUtc = atUtc;
        CancelledByUserId = userId;
        CancellationReason = reason.Trim();
        RowVersion++;
        return null;
    }
}
