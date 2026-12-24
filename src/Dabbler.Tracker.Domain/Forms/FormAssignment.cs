namespace Dabbler.Tracker.Domain.Forms;

/// <summary>One request for one person to fill in one form version.</summary>
public class FormAssignment
{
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
}
