namespace Dabbler.Tracker.Domain.Projects;

/// <summary>
/// One person's membership of one project. The roles belong to the
/// membership, so a person can hold several at once, and different ones on
/// another project.
/// </summary>
public class ProjectMember
{
    public int Id { get; set; }

    /// <summary>The project's organization.</summary>
    public int OrganizationId { get; set; }

    public int ProjectId { get; set; }

    /// <summary>The Dabbler.Security user.</summary>
    public int UserId { get; set; }

    public List<ProjectRole> Roles { get; set; } = [];
}
