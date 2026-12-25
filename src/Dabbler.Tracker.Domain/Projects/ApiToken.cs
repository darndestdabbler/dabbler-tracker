namespace Dabbler.Tracker.Domain.Projects;

/// <summary>
/// Lets dabbler, or another program, reach one project without a person's
/// sign-in, until a PM revokes it. The token itself is shown once, to the PM
/// who issued it; this row has its hash.
/// </summary>
public class ApiToken
{
    public const int MaxNameLength = 100;

    public int Id { get; set; }

    /// <summary>The project's organization.</summary>
    public int OrganizationId { get; set; }

    public int ProjectId { get; set; }

    /// <summary>What the token is for, in the PM's words.</summary>
    public required string Name { get; set; }

    /// <summary>The SHA-256 hash of the token.</summary>
    public required byte[] TokenHash { get; set; }

    public int IssuedByUserId { get; set; }

    public DateTime IssuedAtUtc { get; set; }

    public int? RevokedByUserId { get; set; }

    /// <summary>When the token stopped working; null while it works.</summary>
    public DateTime? RevokedAtUtc { get; set; }
}
