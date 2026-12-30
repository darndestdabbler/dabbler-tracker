namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>
/// What came of having dabbler develop one revision of an item. It is
/// evidence, so nothing changes it once it is imported.
/// </summary>
public class DevelopmentRun
{
    public const int MaxRunIdLength = 100;
    public const int MaxNameLength = 200;

    internal const string ShaRule = "A commit is named by its SHA: 7 to 64 hexadecimal digits.";

    private DevelopmentRun()
    {
    }

    public int Id { get; private init; }

    /// <summary>The item's organization.</summary>
    public int OrganizationId { get; private init; }

    public int WorkItemId { get; private init; }

    /// <summary>The revision that was developed, which may not be the item's latest.</summary>
    public int WorkItemRevisionId { get; private init; }

    /// <summary>Dabbler's own name for the run. An item has each one once.</summary>
    public string RunId { get; private init; } = "";

    public string Repository { get; private init; } = "";

    /// <summary>The sessions of the repository's session plan that did the work.</summary>
    public List<int> SessionNumbers { get; private init; } = [];

    public DevelopmentRunOutcome Outcome { get; private init; }

    /// <summary>What dabbler's checks and review said.</summary>
    public string VerdictSummary { get; private init; } = "";

    public string Branch { get; private init; } = "";

    /// <summary>In lower case. Empty when nothing was committed.</summary>
    public List<string> CommitShas { get; private init; } = [];

    /// <summary>What changed, for the people who will test it.</summary>
    public string ChangeSummary { get; private init; } = "";

    /// <summary>
    /// The Dabbler.Security user who imported it, or who issued the API token
    /// that did.
    /// </summary>
    public int ImportedByUserId { get; private init; }

    public DateTime ImportedAtUtc { get; private init; }

    /// <summary>Why the item takes no results now; null when it does.</summary>
    public static string? ReasonToRefuse(WorkItem item) =>
        item.Stage == WorkItemStage.Develop ? null : "Results are imported only for an item that is in Develop.";

    /// <summary>
    /// The run as the item's, which needs the item's revisions loaded, and
    /// adds the import to its history. The correlation id is the one of the
    /// spec pack, and says which revision was developed. Null and the reason
    /// when it cannot be.
    /// </summary>
    public static DevelopmentRun? Import(
        WorkItem item,
        string correlationId,
        DevelopmentRunResults results,
        int userId,
        DateTime atUtc,
        out string? error)
    {
        var revision = item.Revisions.SingleOrDefault(r => item.CorrelationIdOf(r) == correlationId.Trim());
        var commits = results.CommitShas.Select(NormalizeSha).ToList();
        error = ReasonToRefuse(item)
            ?? (revision is null ? $"The correlation id is not one of {item.Key}'s."
                : results.SessionNumbers.Count == 0 || results.SessionNumbers.Any(number => number < 1)
                    ? "A run needs the numbers of its sessions, which start at 1."
                : !commits.All(IsSha) ? ShaRule
                : null);
        if (error is not null)
        {
            return null;
        }

        var run = new DevelopmentRun
        {
            OrganizationId = item.OrganizationId,
            WorkItemId = item.Id,
            WorkItemRevisionId = revision!.Id,
            RunId = results.RunId.Trim(),
            Repository = results.Repository.Trim(),
            SessionNumbers = results.SessionNumbers.ToList(),
            Outcome = results.Outcome,
            VerdictSummary = results.VerdictSummary.Trim(),
            Branch = results.Branch.Trim(),
            CommitShas = commits,
            ChangeSummary = results.ChangeSummary.Trim(),
            ImportedByUserId = userId,
            ImportedAtUtc = atUtc
        };
        item.RecordImport(run, revision, userId, atUtc);
        return run;
    }

    internal static string NormalizeSha(string sha) => sha.Trim().ToLowerInvariant();

    internal static bool IsSha(string sha) => sha.Length is >= 7 and <= 64 && sha.All(char.IsAsciiHexDigit);
}

/// <summary>What dabbler reports about a run.</summary>
public record DevelopmentRunResults(
    string RunId,
    string Repository,
    IReadOnlyList<int> SessionNumbers,
    DevelopmentRunOutcome Outcome,
    string VerdictSummary,
    string Branch,
    IReadOnlyList<string> CommitShas,
    string ChangeSummary);

public enum DevelopmentRunOutcome
{
    /// <summary>Dabbler's checks and its review passed.</summary>
    Passed,

    Failed
}
