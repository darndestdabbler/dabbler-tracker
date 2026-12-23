namespace Dabbler.Tracker.Shared;

/// <summary>Where the Api's actions are, relative to its base URL.</summary>
public static class ApiRoutes
{
    /// <summary>
    /// A project's own actions are at /{projectId}, its members at
    /// /{projectId}/members, and its forms at /{projectId}/forms.
    /// </summary>
    public const string Projects = "api/projects";
}
