using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>
/// A build that was deployed. Url is where people open it, if it has an
/// address, and CommitSha is what it was built from. ItemNumbers says which of the project's items have
/// their work in it.
/// </summary>
public record RecordDeploymentRequest(
    [Required] DeploymentEnvironment? Environment,
    [StringLength(2000)] string? Url,
    [Required, StringLength(100)] string BuildVersion,
    [Required] string CommitSha,
    [Required] DateTimeOffset? DeployedAt,
    [Required] IReadOnlyList<int> ItemNumbers);

/// <summary>A recorded deployment, with the numbers of the items it carries.</summary>
public record DeploymentDto(
    int Id,
    DeploymentEnvironment Environment,
    string? Url,
    string BuildVersion,
    string CommitSha,
    DateTime DeployedAtUtc,
    IReadOnlyList<int> ItemNumbers);

/// <summary>Where a build was put. Domain has the same environments, by the same names.</summary>
[JsonConverter(typeof(DeploymentEnvironmentJsonConverter))]
public enum DeploymentEnvironment
{
    Test,
    Production
}

/// <summary>Writes an environment as its name, and refuses a number, which might name none.</summary>
public sealed class DeploymentEnvironmentJsonConverter()
    : JsonStringEnumConverter<DeploymentEnvironment>(namingPolicy: null, allowIntegerValues: false);
