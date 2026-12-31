using System.ComponentModel.DataAnnotations;
using Dabbler.Tracker.Shared.Projects;

namespace Dabbler.Tracker.Shared.Users;

/// <summary>A user, with their roles in Dabbler.Security, which are not those on a project.</summary>
public record UserDto(int Id, string Name, string Email, bool IsActive, IReadOnlyList<string> Roles);

/// <summary>A user, and every project they are on.</summary>
public record UserDetailsDto(UserDto User, IReadOnlyList<UserProjectDto> Projects);

/// <summary>A project that a user is on, with their roles on it.</summary>
public record UserProjectDto(int ProjectId, string Name, bool IsArchived, IReadOnlyList<ProjectRole> Roles);

/// <summary>A user's name, and whether they can sign in.</summary>
public record ChangeUserRequest([Required, StringLength(200)] string Name, [Required] bool? IsActive);
