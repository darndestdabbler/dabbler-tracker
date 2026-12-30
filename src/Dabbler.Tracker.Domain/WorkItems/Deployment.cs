using Dabbler.Tracker.Domain.Projects;

namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>
/// One build that was put into one environment, and the items it carries.
/// Something else deploys; this is the record of it, so nothing changes it
/// afterwards.
/// </summary>
public class Deployment
{
    public const int MaxUrlLength = 2000;
    public const int MaxBuildVersionLength = 100;

    private readonly List<WorkItem> _items = [];

    private Deployment()
    {
    }

    public int Id { get; private init; }

    /// <summary>The project's organization.</summary>
    public int OrganizationId { get; private init; }

    public int ProjectId { get; private init; }

    public DeploymentEnvironment Environment { get; private init; }

    /// <summary>Where people open what was deployed. Null when it has no address, as a console program has none.</summary>
    public string? Url { get; private init; }

    public string BuildVersion { get; private init; } = "";

    /// <summary>The commit it was built from, in lower case.</summary>
    public string CommitSha { get; private init; } = "";

    public DateTime DeployedAtUtc { get; private init; }

    /// <summary>The Dabbler.Security user who recorded it.</summary>
    public int RecordedByUserId { get; private init; }

    /// <summary>
    /// The items whose work is in the build, when the deployment was loaded
    /// with them. The person who records it says which they are.
    /// </summary>
    public IReadOnlyList<WorkItem> Items => _items.AsReadOnly();

    /// <summary>
    /// The new deployment, which it adds to the history of each of its items.
    /// Null and the reason when it cannot be.
    /// </summary>
    public static Deployment? Record(
        Project project,
        DeploymentDetails details,
        IReadOnlyList<WorkItem> items,
        int userId,
        DateTime atUtc,
        out string? error)
    {
        var url = string.IsNullOrWhiteSpace(details.Url) ? null : details.Url.Trim();
        var commit = DevelopmentRun.NormalizeSha(details.CommitSha);
        error =
            url is not null
                && (!Uri.TryCreate(url, UriKind.Absolute, out var address)
                    || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
                ? "The URL needs to be a full http or https address."
            : !DevelopmentRun.IsSha(commit) ? DevelopmentRun.ShaRule
            : details.DeployedAtUtc > atUtc ? "The time of the deployment is in the future."
            : items.Count == 0 ? "A deployment needs the items it carries."
            : items.Any(item => item.ProjectId != project.Id) ? "A deployment carries only items of its own project."
            : null;
        if (error is not null)
        {
            return null;
        }

        var deployment = new Deployment
        {
            OrganizationId = project.OrganizationId,
            ProjectId = project.Id,
            Environment = details.Environment,
            Url = url,
            BuildVersion = details.BuildVersion.Trim(),
            CommitSha = commit,
            DeployedAtUtc = details.DeployedAtUtc,
            RecordedByUserId = userId
        };
        foreach (var item in items)
        {
            deployment._items.Add(item);
            item.RecordDeployment(deployment, userId, atUtc);
        }

        return deployment;
    }
}

/// <summary>What was deployed, where and when.</summary>
public record DeploymentDetails(
    DeploymentEnvironment Environment, string? Url, string BuildVersion, string CommitSha, DateTime DeployedAtUtc);

public enum DeploymentEnvironment
{
    /// <summary>Where people test a build before it is released.</summary>
    Test,

    Production
}
