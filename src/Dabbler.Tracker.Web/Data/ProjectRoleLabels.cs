using Dabbler.Tracker.Shared.Projects;

namespace Dabbler.Tracker.Web.Data;

/// <summary>Project roles as people read them.</summary>
public static class ProjectRoleLabels
{
    public static string Label(this ProjectRole role) =>
        role == ProjectRole.EndUser ? "End user" : role.ToString();
}
