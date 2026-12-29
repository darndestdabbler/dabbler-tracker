using System.ComponentModel.DataAnnotations;

namespace Dabbler.Tracker.Shared.Projects;

/// <summary>
/// A project, with the roles of the person who asked for it. MyActingRoles
/// are the ones that decide what they may do: PM is among them for a developer
/// of a project without a PM, where DevelopersServeAsPm is true.
/// </summary>
public record ProjectDto(
    int Id,
    string Name,
    bool IsArchived,
    IReadOnlyList<ProjectRole> MyRoles,
    IReadOnlyList<ProjectRole> MyActingRoles,
    bool DevelopersServeAsPm);

/// <summary>A project that a SystemAdmin is not a PM of, and can step in on as one.</summary>
public record StepInProjectDto(int Id, string Name, bool IsArchived);

/// <summary>The name of a new project, or the new name of an existing one.</summary>
public record ProjectNameRequest([Required, StringLength(200)] string Name);

public record ProjectMemberDto(int UserId, string Name, string Email, IReadOnlyList<ProjectRole> Roles);

public record AddProjectMemberRequest(
    [Required] string Email,
    [Required, MinLength(1, ErrorMessage = "Choose at least one role.")] IReadOnlyList<ProjectRole> Roles);

public record ChangeProjectRolesRequest(
    [Required, MinLength(1, ErrorMessage = "Choose at least one role.")] IReadOnlyList<ProjectRole> Roles);
