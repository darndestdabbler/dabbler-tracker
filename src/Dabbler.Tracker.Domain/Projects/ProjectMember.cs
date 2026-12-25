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

    /// <summary>
    /// Whether the project's developers serve as PM, because it has none. Not
    /// every team can afford one.
    /// </summary>
    public static bool DevelopersServeAsPm(IEnumerable<ProjectMember> projectMembers) =>
        !projectMembers.Any(m => m.Roles.Contains(ProjectRole.PM));

    /// <summary>
    /// The roles that decide what the member may do and is told: their own, and
    /// PM for a developer who serves as one.
    /// </summary>
    public IReadOnlyList<ProjectRole> ActingRoles(IEnumerable<ProjectMember> projectMembers) =>
        Roles.Contains(ProjectRole.Developer) && DevelopersServeAsPm(projectMembers)
            ? [ProjectRole.PM, .. Roles]
            : Roles;
}
