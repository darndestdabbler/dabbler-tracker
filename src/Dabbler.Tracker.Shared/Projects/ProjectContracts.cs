using System.ComponentModel.DataAnnotations;

namespace Dabbler.Tracker.Shared.Projects;

/// <summary>A project, with the roles of the person who asked for it.</summary>
public record ProjectDto(int Id, string Name, bool IsArchived, IReadOnlyList<ProjectRole> MyRoles);

/// <summary>The name of a new project, or the new name of an existing one.</summary>
public record ProjectNameRequest([Required, StringLength(200)] string Name);

public record ProjectMemberDto(int UserId, string Name, string Email, IReadOnlyList<ProjectRole> Roles);

public record AddProjectMemberRequest(
    [Required] string Email,
    [Required, MinLength(1, ErrorMessage = "Choose at least one role.")] IReadOnlyList<ProjectRole> Roles);

public record ChangeProjectRolesRequest(
    [Required, MinLength(1, ErrorMessage = "Choose at least one role.")] IReadOnlyList<ProjectRole> Roles);
