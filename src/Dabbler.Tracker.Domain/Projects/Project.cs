namespace Dabbler.Tracker.Domain.Projects;

/// <summary>A project, which belongs to exactly one organization.</summary>
public class Project
{
    public int Id { get; set; }

    /// <summary>The Dabbler.Security organization that owns the project.</summary>
    public int OrganizationId { get; set; }

    public required string Name { get; set; }
}
