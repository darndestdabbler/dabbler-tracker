using System.Text.Json.Serialization;

namespace Dabbler.Tracker.Shared.Projects;

/// <summary>What a member does on one project. Domain has the same roles, by the same names.</summary>
[JsonConverter(typeof(ProjectRoleJsonConverter))]
public enum ProjectRole
{
    PM,
    BA,
    EndUser,
    Developer
}

/// <summary>Writes a role as its name, and refuses a number, which might name no role.</summary>
public sealed class ProjectRoleJsonConverter()
    : JsonStringEnumConverter<ProjectRole>(namingPolicy: null, allowIntegerValues: false);
