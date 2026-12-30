namespace Dabbler.Tracker.Domain.Forms;

/// <summary>
/// A link that lets one person open one assignment without a full sign-in.
/// It can be used again until it expires. The token itself is only in the
/// mail that carried it; this row has its hash.
/// </summary>
public class FormLink
{
    public int Id { get; set; }

    /// <summary>The assignment's organization.</summary>
    public int OrganizationId { get; set; }

    /// <summary>The project the assignment's form belongs to.</summary>
    public int ProjectId { get; set; }

    public int FormAssignmentId { get; set; }

    /// <summary>The Dabbler.Security user the link is for.</summary>
    public int UserId { get; set; }

    /// <summary>The SHA-256 hash of the token.</summary>
    public required byte[] TokenHash { get; set; }

    public DateTime IssuedAtUtc { get; set; }

    public DateTime ExpiresAtUtc { get; set; }
}
