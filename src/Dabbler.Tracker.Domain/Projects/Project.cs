namespace Dabbler.Tracker.Domain.Projects;

/// <summary>A project, which belongs to exactly one organization.</summary>
public class Project
{
    public int Id { get; set; }

    /// <summary>The Dabbler.Security organization that owns the project.</summary>
    public int OrganizationId { get; set; }

    public required string Name { get; set; }

    /// <summary>Finished: kept for its history, and listed after the others.</summary>
    public bool IsArchived { get; set; }

    /// <summary>Why neither the project nor what it holds can be changed; null while they can.</summary>
    public string? ReasonToRefuseChanges => IsArchived
        ? "This project is archived, so nothing in it can be changed. A PM of the project can restore it."
        : null;
}
