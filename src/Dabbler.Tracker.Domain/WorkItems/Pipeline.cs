using Dabbler.Tracker.Domain.Projects;

namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>
/// The moves between stages: which there are, who may make each, and what
/// must hold first.
/// </summary>
public static class Pipeline
{
    private const string NoTestDeployment = "No test deployment carries the item since it last went to Develop.";

    private static readonly (WorkItemStage From, WorkItemStage To)[] TaskMoves =
    [
        (WorkItemStage.Backlog, WorkItemStage.Develop),
        (WorkItemStage.Develop, WorkItemStage.Done)
    ];

    private static readonly (WorkItemStage From, WorkItemStage To)[] ForwardMoves =
    [
        (WorkItemStage.Backlog, WorkItemStage.Clarify),
        (WorkItemStage.Clarify, WorkItemStage.Develop),
        (WorkItemStage.Develop, WorkItemStage.Verify),
        (WorkItemStage.Verify, WorkItemStage.Deploy),
        (WorkItemStage.Deploy, WorkItemStage.Done)
    ];

    private static readonly (WorkItemStage From, WorkItemStage To)[] BackwardMoves =
    [
        (WorkItemStage.Develop, WorkItemStage.Clarify),
        (WorkItemStage.Verify, WorkItemStage.Clarify),
        (WorkItemStage.Verify, WorkItemStage.Develop)
    ];

    private static readonly (WorkItemStage From, WorkItemStage To) FastTrack =
        (WorkItemStage.Backlog, WorkItemStage.Develop);

    /// <summary>Whether an item in this stage has ended.</summary>
    public static bool IsFinal(WorkItemStage stage) => stage is WorkItemStage.Done or WorkItemStage.Closed;

    /// <summary>
    /// The project roles that may make a move. A PM or BA decides that a
    /// requirement or an issue is taken up, or closed.
    /// </summary>
    public static IReadOnlyList<ProjectRole> RolesFor(WorkItemType type, WorkItemStage from, WorkItemStage to) =>
        type != WorkItemType.Task && (from == WorkItemStage.Backlog || to == WorkItemStage.Closed)
            ? [ProjectRole.PM, ProjectRole.BA]
            : [ProjectRole.PM, ProjectRole.BA, ProjectRole.Developer];

    /// <summary>
    /// The stages the item can be moved to from where it is, whatever their
    /// gates still want. A deferred item is resumed first.
    /// </summary>
    public static IEnumerable<WorkItemStage> MovesOf(WorkItem item) =>
        item.DeferredReason is null
            ? Enum.GetValues<WorkItemStage>().Where(to => Exists(item.Type, (item.Stage, to)))
            : [];

    /// <summary>Whether the move is made only with a reason: going back, or skipping Clarify.</summary>
    public static bool NeedsReason(WorkItemType type, WorkItemStage from, WorkItemStage to) =>
        type != WorkItemType.Task && (BackwardMoves.Contains((from, to)) || (from, to) == FastTrack);

    /// <summary>
    /// Why the item cannot make this move, or null when it can. A move to
    /// Develop needs the item's revisions loaded, and one to Verify, Deploy or
    /// Done its history too.
    /// </summary>
    public static string? ReasonToRefuse(
        WorkItem item, WorkItemStage to, WorkItemResolution? resolution, string? reason, GateEvidence? evidence = null)
    {
        evidence ??= GateEvidence.None;
        var move = (From: item.Stage, To: to);
        if (item.DeferredReason is not null)
        {
            return "The item is deferred. Resume it before moving it to another stage.";
        }

        if (!Exists(item.Type, move))
        {
            return $"{item.Key} cannot go from {move.From} to {move.To}.";
        }

        if ((to == WorkItemStage.Closed) != (resolution is not null))
        {
            return resolution is null ? "Closing an item needs a resolution." : "Only a closed item has a resolution.";
        }

        if (resolution == WorkItemResolution.NotIntended)
        {
            return "Only an inferred requirement is not intended, and that is not a move to another stage.";
        }

        if (item.Type == WorkItemType.Task)
        {
            return null;
        }

        if (BackwardMoves.Contains(move) && string.IsNullOrWhiteSpace(reason))
        {
            return $"Going back from {move.From} to {move.To} needs a reason.";
        }

        return move == FastTrack ? ReasonToRefuseFastTrack(item, reason)
            : move == (WorkItemStage.Clarify, WorkItemStage.Develop) ? ReasonToStayInClarify(item, evidence)
            : move == (WorkItemStage.Develop, WorkItemStage.Verify) ? ReasonToStayInDevelop(item, evidence)
            : move == (WorkItemStage.Verify, WorkItemStage.Deploy) ? ReasonToStayInVerify(item, evidence)
            : move == (WorkItemStage.Deploy, WorkItemStage.Done) ? ReasonToStayInDeploy(item, evidence)
            : null;
    }

    /// <summary>
    /// What there is to test of an item in Verify: what the gate from Develop
    /// asked for, the latest of each. Null and the reason when there is
    /// nothing. Needs the item's revisions and history loaded.
    /// </summary>
    public static BuildToTest? FindBuildToTest(WorkItem item, GateEvidence evidence, out string? error)
    {
        var revision = ApprovedRevision(item);
        var run = Latest(CommittedRuns(item, evidence));
        var deployment = LatestTestDeployment(item, evidence);
        error =
            item.Stage != WorkItemStage.Verify ? "Testing is requested only for an item that is in Verify."
            : ReasonToStayInDevelop(item, evidence)
                ?? (revision!.AcceptanceCriteria.Count == 0 ? "The approved revision has no acceptance criteria to test." : null);
        return error is null ? new BuildToTest(revision!, run!, deployment!) : null;
    }

    /// <summary>
    /// The run whose evidence an analyst checks of an item in Verify: the
    /// latest that passed, with commits or without. Null and the reason when
    /// there is none. Needs the item's revisions and history loaded.
    /// </summary>
    public static DevelopmentRun? FindRunToCheck(WorkItem item, GateEvidence evidence, out string? error)
    {
        var run = Latest(PassedRuns(item, evidence));
        error =
            item.Stage != WorkItemStage.Verify ? "An analyst's check is made only of an item that is in Verify."
            : run is null
                ? "No development run of the approved revision has passed since the item last went to Develop."
            : ApprovedRevision(item)!.AcceptanceCriteria.Count == 0 ? "The approved revision has no acceptance criteria to check."
            : null;
        return error is null ? run : null;
    }

    private static bool Exists(WorkItemType type, (WorkItemStage From, WorkItemStage To) move) =>
        type == WorkItemType.Task
            ? TaskMoves.Contains(move)
            : ForwardMoves.Contains(move)
                || BackwardMoves.Contains(move)
                || move == FastTrack
                || (move.To == WorkItemStage.Closed && !IsFinal(move.From));

    private static string? ReasonToStayInClarify(WorkItem item, GateEvidence evidence)
    {
        var reasons = new List<string>();
        if (evidence.AwaitsAnswers)
        {
            reasons.Add("Someone has not answered a clarification round that is still open.");
        }

        if (item.ApprovedRevisionNumber != item.CurrentRevisionNumber)
        {
            reasons.Add("The current revision is not approved.");
        }

        if (item.CurrentRevision.AcceptanceCriteria.Count == 0)
        {
            reasons.Add("The current revision has no acceptance criteria.");
        }

        return reasons.Count == 0 ? null : string.Join(' ', reasons);
    }

    private static string? ReasonToStayInDevelop(WorkItem item, GateEvidence evidence)
    {
        var reasons = new List<string>();
        if (!CommittedRuns(item, evidence).Any())
        {
            reasons.Add(
                "No development run of the approved revision has passed, with commits, since the item last went to Develop.");
        }

        if (!Deployments(item, evidence, DeploymentEnvironment.Test).Any())
        {
            reasons.Add(NoTestDeployment);
        }

        return reasons.Count == 0 ? null : string.Join(' ', reasons);
    }

    /// <summary>What was said about an earlier deployment does not count for the latest.</summary>
    private static string? ReasonToStayInVerify(WorkItem item, GateEvidence evidence)
    {
        if (LatestTestDeployment(item, evidence) is not { } deployment)
        {
            return NoTestDeployment;
        }

        var rounds = evidence.TestingRounds.Where(r => r.DeploymentId == deployment.Id && !r.AsksNobody).ToList();
        return rounds.Count == 0 ? $"Nobody was asked to test build {deployment.BuildVersion}, the latest test deployment."
            : rounds.Any(r => r.Outcome != RefinementOutcome.Accepted)
                ? $"A testing round of build {deployment.BuildVersion} is not signed off as accepted."
            : null;
    }

    private static string? ReasonToStayInDeploy(WorkItem item, GateEvidence evidence) =>
        Deployments(item, evidence, DeploymentEnvironment.Production).Any()
            ? null
            : "No production deployment carries the item since it last went to Develop.";

    private static WorkItemRevision? ApprovedRevision(WorkItem item) =>
        item.Revisions.SingleOrDefault(r => r.RevisionNumber == item.ApprovedRevisionNumber);

    /// <summary>The runs that passed with the approved revision since the item last went to Develop.</summary>
    private static IEnumerable<DevelopmentRun> PassedRuns(WorkItem item, GateEvidence evidence) =>
        evidence.Runs.Where(run =>
            run.WorkItemRevisionId == ApprovedRevision(item)?.Id
            && run.Outcome == DevelopmentRunOutcome.Passed
            && run.ImportedAtUtc >= LastSentToDevelop(item));

    /// <summary>The passed runs that there can be a build of.</summary>
    private static IEnumerable<DevelopmentRun> CommittedRuns(WorkItem item, GateEvidence evidence) =>
        PassedRuns(item, evidence).Where(run => run.CommitShas.Count > 0);

    private static DevelopmentRun? Latest(IEnumerable<DevelopmentRun> runs) =>
        runs.OrderBy(r => r.ImportedAtUtc).ThenBy(r => r.Id).LastOrDefault();

    /// <summary>A deployment from before the item was sent back does not have what was changed since.</summary>
    private static IEnumerable<Deployment> Deployments(
        WorkItem item, GateEvidence evidence, DeploymentEnvironment environment) =>
        evidence.Deployments.Where(d => d.Environment == environment && d.DeployedAtUtc >= LastSentToDevelop(item));

    private static Deployment? LatestTestDeployment(WorkItem item, GateEvidence evidence) =>
        Deployments(item, evidence, DeploymentEnvironment.Test)
            .OrderBy(d => d.DeployedAtUtc).ThenBy(d => d.Id).LastOrDefault();

    private static DateTime? LastSentToDevelop(WorkItem item) =>
        item.Events.Where(e => e.ToStage == WorkItemStage.Develop).Max(e => (DateTime?)e.AtUtc);

    private static string? ReasonToRefuseFastTrack(WorkItem item, string? reason) =>
        item.ApprovedRevisionNumber != item.CurrentRevisionNumber
            || item.CurrentRevision.AcceptanceCriteria.Count == 0
            ? "Only an item whose current revision has approved acceptance criteria can skip Clarify."
            : string.IsNullOrWhiteSpace(reason) ? "Skipping Clarify needs a reason." : null;
}

/// <summary>A revision that was developed, the run that did it, and the test deployment that has it.</summary>
public record BuildToTest(WorkItemRevision Revision, DevelopmentRun Run, Deployment Deployment);
