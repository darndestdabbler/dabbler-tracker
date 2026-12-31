using System.Text.Json;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Xunit;
using static Dabbler.Tracker.Domain.WorkItems.WorkItemStage;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class PipelineTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    private static readonly Project Website = new() { Id = 3, OrganizationId = 1, Name = "Website" };

    [Fact]
    public void ARequirementOrAnIssue_HasTheseMoves_AndNoOther()
    {
        (WorkItemStage, WorkItemStage)[] expected =
        [
            (Backlog, Clarify), (Backlog, Develop), (Backlog, Closed),
            (Clarify, Develop), (Clarify, Closed),
            (Develop, Clarify), (Develop, Verify), (Develop, Closed),
            (Verify, Clarify), (Verify, Develop), (Verify, Deploy), (Verify, Closed),
            (Deploy, Done), (Deploy, Closed)
        ];

        Assert.Equal(expected, AllowedMoves(WorkItemType.Requirement));
        Assert.Equal(expected, AllowedMoves(WorkItemType.Issue));
    }

    [Fact]
    public void ATask_GoesFromBacklogToDevelopToDone_AndNowhereElse() =>
        Assert.Equal([(Backlog, Develop), (Develop, Done)], AllowedMoves(WorkItemType.Task));

    [Theory]
    [InlineData(WorkItemType.Issue, Backlog, new[] { Clarify, Develop, Closed })]
    [InlineData(WorkItemType.Issue, Verify, new[] { Clarify, Develop, Deploy, Closed })]
    [InlineData(WorkItemType.Issue, Closed, new WorkItemStage[0])]
    [InlineData(WorkItemType.Task, Backlog, new[] { Develop })]
    public void MovesOf_AreTheStagesTheItemCanGoTo_WhateverTheGatesWant(
        WorkItemType type, WorkItemStage from, WorkItemStage[] expected) =>
        Assert.Equal(expected, Pipeline.MovesOf(ItemIn(from, type)));

    [Fact]
    public void MovesOf_ADeferredItem_AreNone_UntilItIsResumed()
    {
        var item = Item(WorkItemType.Issue);
        item.Defer("Next year", 10, Now);
        Assert.Empty(Pipeline.MovesOf(item));

        item.Resume(null, 10, Now);
        Assert.NotEmpty(Pipeline.MovesOf(item));
    }

    [Fact]
    public void NeedsReason_ForABackwardMove_AndTheFastTrack_ButNotForATask()
    {
        var stages = Enum.GetValues<WorkItemStage>();
        Assert.Equal(
            [(Backlog, Develop), (Develop, Clarify), (Verify, Clarify), (Verify, Develop)],
            from start in stages
            from to in stages
            where Pipeline.NeedsReason(WorkItemType.Issue, start, to)
            select (start, to));
        Assert.False(Pipeline.NeedsReason(WorkItemType.Task, Backlog, Develop));
    }

    [Theory]
    [InlineData(Develop, Clarify)]
    [InlineData(Verify, Clarify)]
    [InlineData(Verify, Develop)]
    public void ABackwardMove_NeedsAReason(WorkItemStage from, WorkItemStage to)
    {
        var item = ItemIn(from, WorkItemType.Issue);

        Assert.Contains("needs a reason", Pipeline.ReasonToRefuse(item, to, null, " "));
        Assert.Null(Pipeline.ReasonToRefuse(item, to, null, "It fails"));
    }

    [Fact]
    public void TheFastTrack_NeedsAnApprovedCurrentRevision_WithACriterion_AndAReason()
    {
        const string notApproved =
            "Only an item whose current revision has approved acceptance criteria can skip Clarify.";
        var item = Item(WorkItemType.Issue, "Exports");
        var withoutCriteria = Item(WorkItemType.Issue);
        withoutCriteria.ApproveCurrentRevision(10, Now);

        Assert.Equal(notApproved, Pipeline.ReasonToRefuse(item, Develop, null, "Clear bug"));
        Assert.Equal(notApproved, Pipeline.ReasonToRefuse(withoutCriteria, Develop, null, "Clear bug"));

        item.ApproveCurrentRevision(10, Now);
        Assert.Equal("Skipping Clarify needs a reason.", Pipeline.ReasonToRefuse(item, Develop, null, null));
        Assert.Null(Pipeline.ReasonToRefuse(item, Develop, null, "Clear bug"));

        item.Edit(new WorkItemContent("Export", "", "", [(null, "Another")]), 10, Now);
        Assert.Equal(notApproved, Pipeline.ReasonToRefuse(item, Develop, null, "Clear bug"));
    }

    [Fact]
    public void ClarifyToDevelop_NeedsEveryAnswer_AndAnApprovedCurrentRevision_WithACriterion()
    {
        const string noAnswer = "Someone has not answered a clarification round that is still open.";
        const string notApproved = "The current revision is not approved.";
        const string noCriteria = "The current revision has no acceptance criteria.";
        var awaiting = new GateEvidence { AwaitsAnswers = true };
        var item = Item(WorkItemType.Issue);
        item.Transition(Clarify, null, null, 10, Now);

        Assert.Equal(
            $"{noAnswer} {notApproved} {noCriteria}",
            Pipeline.ReasonToRefuse(item, Develop, null, null, awaiting));
        item.ApproveCurrentRevision(10, Now);
        Assert.Equal(noCriteria, Pipeline.ReasonToRefuse(item, Develop, null, null));
        item.Edit(new WorkItemContent("Export", "", "", [(null, "Exports")]), 10, Now);
        Assert.Equal(notApproved, Pipeline.ReasonToRefuse(item, Develop, null, null));
        item.ApproveCurrentRevision(10, Now);
        Assert.Equal(noAnswer, Pipeline.ReasonToRefuse(item, Develop, null, null, awaiting));
        Assert.Null(Pipeline.ReasonToRefuse(item, Develop, null, null));

        // Nobody has to answer for an item that is closed.
        Assert.Null(Pipeline.ReasonToRefuse(item, Closed, WorkItemResolution.WontDo, null, awaiting));
    }

    [Fact]
    public void DevelopToVerify_NeedsAPassedRunWithCommits_AndATestDeployment()
    {
        const string noRun =
            "No development run of the approved revision has passed, with commits, since the item last went to Develop.";
        const string noDeployment = "No test deployment carries the item since it last went to Develop.";
        var item = ItemIn(Develop, WorkItemType.Requirement);

        Assert.Equal($"{noRun} {noDeployment}", Refusal([], []));
        Assert.Equal(noRun, Refusal(
            [Run(Now, DevelopmentRunOutcome.Failed), Run(Now, commits: [])], [Deployed(DeploymentEnvironment.Test, Now)]));
        Assert.Equal(noDeployment, Refusal([Run(Now)], [Deployed(DeploymentEnvironment.Production, Now)]));
        Assert.Null(Refusal(
            [Run(Now), Run(Now, DevelopmentRunOutcome.Failed)], [Deployed(DeploymentEnvironment.Test, Now)]));

        string? Refusal(IReadOnlyList<DevelopmentRun> runs, IReadOnlyList<Deployment> deployments) =>
            Pipeline.ReasonToRefuse(
                item, Verify, null, null, new GateEvidence { Runs = runs, Deployments = deployments });
    }

    [Fact]
    public void AnItemThatWasSentBackToDevelop_NeedsANewRun_AndANewDeployment()
    {
        var item = ItemIn(Verify, WorkItemType.Issue);
        var sentBack = Now.AddHours(1);
        Assert.Null(item.Transition(Develop, null, "It fails", 10, sentBack));

        var refusal = Pipeline.ReasonToRefuse(item, Verify, null, null, Enough);
        Assert.Contains("No development run", refusal);
        Assert.Contains("No test deployment", refusal);

        var again = new GateEvidence
        {
            Runs = [Run(sentBack)],
            Deployments =
                [Deployed(DeploymentEnvironment.Test, sentBack), Deployed(DeploymentEnvironment.Production, Now)],
            TestingRounds = [Tested()]
        };
        Assert.Null(item.Transition(Verify, null, null, 10, sentBack, again));
        Assert.Null(item.Transition(Deploy, null, null, 10, sentBack, again));
        Assert.NotNull(Pipeline.ReasonToRefuse(item, Done, null, null, again));
    }

    [Fact]
    public void TheBuildToTest_IsTheLatestRun_AndTheLatestTestDeployment()
    {
        var item = ItemIn(Verify, WorkItemType.Issue);
        var evidence = new GateEvidence
        {
            Runs = [Run(Now.AddHours(1)), Run(Now), Run(Now.AddHours(2), DevelopmentRunOutcome.Failed)],
            Deployments =
            [
                Deployed(DeploymentEnvironment.Test, Now.AddHours(1)),
                Deployed(DeploymentEnvironment.Test, Now),
                Deployed(DeploymentEnvironment.Production, Now.AddHours(2))
            ]
        };

        var build = Pipeline.FindBuildToTest(item, evidence, out var error)!;

        Assert.Null(error);
        Assert.Same(item.CurrentRevision, build.Revision);
        Assert.Same(evidence.Runs[0], build.Run);
        Assert.Same(evidence.Deployments[0], build.Deployment);
    }

    [Fact]
    public void ThereIsNoBuildToTest_OutsideVerify_OrWithoutWhatWasDevelopedSince()
    {
        Assert.Null(Pipeline.FindBuildToTest(ItemIn(Develop, WorkItemType.Issue), Enough, out var error));
        Assert.Equal("Testing is requested only for an item that is in Verify.", error);

        var item = ItemIn(Verify, WorkItemType.Issue);
        Assert.Null(Pipeline.FindBuildToTest(item, Enough with { Deployments = [] }, out error));
        Assert.Equal("No test deployment carries the item since it last went to Develop.", error);

        item.Edit(new WorkItemContent("Export", "", "", []), 10, Now);
        item.ApproveCurrentRevision(10, Now);
        Assert.Null(Pipeline.FindBuildToTest(item, Enough, out error));
        Assert.Equal("The approved revision has no acceptance criteria to test.", error);
    }

    [Fact]
    public void VerifyToDeploy_NeedsEveryRoundOfTheLatestTestDeployment_Accepted()
    {
        const string notTested = "Nobody was asked to test build 1.4.2, the latest test deployment.";
        const string notAccepted = "A testing round of build 1.4.2 is not signed off as accepted.";
        var item = ItemIn(Verify, WorkItemType.Requirement);

        Assert.Equal("No test deployment carries the item since it last went to Develop.",
            Pipeline.ReasonToRefuse(item, Deploy, null, null));
        Assert.Equal(notTested, Refusal());
        // An earlier deployment was accepted, which says nothing about this one.
        Assert.Equal(notTested, Refusal(Tested(deploymentId: 1)));
        Assert.Equal(notAccepted, Refusal(Tested(), Tested(isAccepted: null)));
        Assert.Equal(notAccepted, Refusal(Tested(isAccepted: false)));
        Assert.Null(Refusal(Tested(), Tested(), Tested(deploymentId: 1, isAccepted: null)));

        // A round whose every form was cancelled asked nobody.
        var cancelled = Tested(isAccepted: null);
        Assert.False(cancelled.AsksNobody);
        Assert.Null(cancelled.Assignments.Single().Cancel(null, "Not needed", 10, Now));
        Assert.True(cancelled.AsksNobody);
        Assert.Equal(notTested, Refusal(cancelled));
        Assert.Null(Refusal(cancelled, Tested()));

        string? Refusal(params RefinementRound[] rounds) => Pipeline.ReasonToRefuse(
            item, Deploy, null, null, new GateEvidence
            {
                Deployments =
                [
                    Deployed(DeploymentEnvironment.Test, Now.AddHours(1), id: 2),
                    Deployed(DeploymentEnvironment.Test, Now, id: 1)
                ],
                TestingRounds = rounds
            });
    }

    [Fact]
    public void VerifyToDeploy_IsNotAllowedByAnAnalystsCheck()
    {
        var item = ItemIn(Verify, WorkItemType.Requirement);
        var run = Run(Now);
        var check = RefinementRound.RequestCheck(item, run, 1, 11, Version(), 10, Now);
        Assert.Null(check.CloseCheck(run, looksRight: true, 11, Now));
        Assert.Equal(RefinementOutcome.Accepted, check.Outcome);

        Assert.Equal(
            "Nobody was asked to test build 1.4.2, the latest test deployment.",
            Pipeline.ReasonToRefuse(item, Deploy, null, null, Enough with { TestingRounds = [check] }));
    }

    [Fact]
    public void TheRunToCheck_IsTheLatestThatPassed_OfAnItemInVerify()
    {
        var item = ItemIn(Verify, WorkItemType.Issue);
        var latest = Run(Now.AddHours(1));
        var evidence = Enough with
        {
            Runs = [latest, Run(Now), Run(Now.AddHours(2), DevelopmentRunOutcome.Failed)]
        };

        Assert.Same(latest, Pipeline.FindRunToCheck(item, evidence, out var error));
        Assert.Null(error);

        // A run without commits is checked, but it is no build to test.
        var withoutCommits = Run(Now.AddHours(3), commits: []);
        var later = evidence with { Runs = [.. evidence.Runs, withoutCommits] };
        Assert.Same(withoutCommits, Pipeline.FindRunToCheck(item, later, out _));
        Assert.Same(latest, Pipeline.FindBuildToTest(item, later, out _)!.Run);

        Assert.Null(Pipeline.FindRunToCheck(ItemIn(Develop, WorkItemType.Issue), evidence, out error));
        Assert.Equal("An analyst's check is made only of an item that is in Verify.", error);
        Assert.Null(Pipeline.FindRunToCheck(item, GateEvidence.None, out error));
        Assert.Equal(
            "No development run of the approved revision has passed since the item last went to Develop.",
            error);
        item.Edit(new WorkItemContent("Export", "", "", []), 10, Now);
        item.ApproveCurrentRevision(10, Now);
        Assert.Null(Pipeline.FindRunToCheck(item, evidence, out error));
        Assert.Equal("The approved revision has no acceptance criteria to check.", error);
    }

    [Fact]
    public void DeployToDone_NeedsAProductionDeployment()
    {
        var item = ItemIn(Deploy, WorkItemType.Issue);

        Assert.Equal(
            "No production deployment carries the item since it last went to Develop.",
            Pipeline.ReasonToRefuse(
                item, Done, null, null, new GateEvidence { Deployments = [Deployed(DeploymentEnvironment.Test, Now)] }));
        Assert.Null(Pipeline.ReasonToRefuse(
            item, Done, null, null, new GateEvidence { Deployments = [Deployed(DeploymentEnvironment.Production, Now)] }));
    }

    [Fact]
    public void ATask_NeedsNoRunAndNoDeployment() =>
        Assert.Null(Pipeline.ReasonToRefuse(ItemIn(Develop, WorkItemType.Task), Done, null, null));

    [Fact]
    public void AResolution_IsForClosing_AndClosingNeedsOne()
    {
        var item = Item(WorkItemType.Issue);

        Assert.Contains("needs a resolution", Pipeline.ReasonToRefuse(item, Closed, null, "Old"));
        Assert.Contains("Only a closed item",
            Pipeline.ReasonToRefuse(item, Clarify, WorkItemResolution.Rejected, null));
        Assert.All(
            Enum.GetValues<WorkItemResolution>().Except([WorkItemResolution.NotIntended]),
            resolution => Assert.Null(Pipeline.ReasonToRefuse(item, Closed, resolution, null)));
    }

    [Fact]
    public void NotIntended_IsNoResolutionForAMove_AndABaselineMakesNoMove()
    {
        var baseline = WorkItem.CreateBaseline(
            Website, WorkItemType.Requirement, 1, 1, "export", new WorkItemContent("Export", "", "", []),
            [new("src/Export.cs", "")], 10, Now, out _)!;

        Assert.Contains("not intended",
            Pipeline.ReasonToRefuse(Item(WorkItemType.Requirement), Closed, WorkItemResolution.NotIntended, null));
        Assert.All(Enum.GetValues<WorkItemStage>(), to => Assert.Equal(
            $"REQ-1 cannot go from Done to {to}.",
            Pipeline.ReasonToRefuse(
                baseline, to, to == Closed ? WorkItemResolution.NotIntended : null, "Because", Enough)));
    }

    [Fact]
    public void ADeferredItem_CannotMove_OrBeClosed()
    {
        var item = Item(WorkItemType.Issue);
        item.Defer("Next year", 10, Now);

        Assert.Contains("deferred", Pipeline.ReasonToRefuse(item, Clarify, null, null));
        Assert.Contains("deferred", Pipeline.ReasonToRefuse(item, Closed, WorkItemResolution.WontDo, null));
    }

    [Theory]
    [InlineData(WorkItemType.Requirement, Backlog, Clarify, false)]
    [InlineData(WorkItemType.Issue, Backlog, Develop, false)]
    [InlineData(WorkItemType.Issue, Verify, Closed, false)]
    [InlineData(WorkItemType.Issue, Develop, Verify, true)]
    [InlineData(WorkItemType.Issue, Verify, Develop, true)]
    [InlineData(WorkItemType.Task, Backlog, Develop, true)]
    public void RolesFor_APmOrBaTakesUpAndCloses_AndADeveloperMakesTheOtherMovesToo(
        WorkItemType type, WorkItemStage from, WorkItemStage to, bool developerToo)
    {
        ProjectRole[] expected = developerToo
            ? [ProjectRole.PM, ProjectRole.BA, ProjectRole.Developer]
            : [ProjectRole.PM, ProjectRole.BA];

        Assert.Equal(expected, Pipeline.RolesFor(type, from, to));
    }

    [Theory]
    [InlineData(Deploy, false)]
    [InlineData(Done, true)]
    [InlineData(Closed, true)]
    public void IsFinal_OnlyWhenTheItemHasEnded(WorkItemStage stage, bool expected) =>
        Assert.Equal(expected, Pipeline.IsFinal(stage));

    /// <summary>What an item that was never sent back needs for every gate.</summary>
    private static GateEvidence Enough => new()
    {
        Runs = [Run(Now)],
        Deployments = [Deployed(DeploymentEnvironment.Test, Now), Deployed(DeploymentEnvironment.Production, Now)],
        TestingRounds = [Tested()]
    };

    /// <summary>A round about the deployment, signed off, or still open when nothing says how.</summary>
    private static RefinementRound Tested(int deploymentId = 2, bool? isAccepted = true)
    {
        var item = Item(WorkItemType.Issue, "Exports");
        var build = new BuildToTest(
            item.CurrentRevision, Run(Now), Deployed(DeploymentEnvironment.Test, Now, deploymentId));
        var round = RefinementRound.RequestTesting(item, build, 1, [11], Version(), 10, Now);
        if (isAccepted is { } accepted)
        {
            Assert.Null(round.SignOff(build, accepted, 10, Now));
        }

        return round;
    }

    private static FormVersion Version()
    {
        var form = new FormDefinition { OrganizationId = 1, ProjectId = 3, Name = "Test" };
        using var definition = JsonDocument.Parse("""{"formTitle":"Test","sections":[{"name":"a"}]}""");
        return FormVersion.Publish(form, 1, FormPurpose.Verify, definition.RootElement, 10, Now, out _)!;
    }

    // Nothing here is saved, so every revision has the id 0, and a run made
    // for one item is as good for another.
    private static DevelopmentRun Run(
        DateTime importedAtUtc,
        DevelopmentRunOutcome outcome = DevelopmentRunOutcome.Passed,
        IReadOnlyList<string>? commits = null)
    {
        var item = ItemIn(Develop, WorkItemType.Issue);
        return DevelopmentRun.Import(
            item,
            item.CorrelationIdOf(item.CurrentRevision),
            new DevelopmentRunResults(
                "s25", "acme/website", [25], outcome, "Verified", "main", commits ?? ["78dd8ee"], "Exports"),
            10,
            importedAtUtc,
            out _)!;
    }

    private static Deployment Deployed(DeploymentEnvironment environment, DateTime atUtc, int id = 2)
    {
        var deployment = Deployment.Record(
            Website,
            new DeploymentDetails(environment, "https://example.com", "1.4.2", "78dd8ee", atUtc),
            [Item(WorkItemType.Issue)],
            10,
            atUtc,
            out _)!;
        // The database gives a deployment its id.
        typeof(Deployment).GetProperty(nameof(Deployment.Id))!.SetValue(deployment, id);
        return deployment;
    }

    /// <summary>Every move that an item with all it needs is not refused.</summary>
    private static List<(WorkItemStage, WorkItemStage)> AllowedMoves(WorkItemType type)
    {
        var stages = Enum.GetValues<WorkItemStage>();
        var reachable = type == WorkItemType.Task ? [Backlog, Develop, Done] : stages;
        return (
            from start in reachable
            let item = ItemIn(start, type)
            from to in stages
            where Pipeline.ReasonToRefuse(
                item, to, to == Closed ? WorkItemResolution.Rejected : null, "Because", Enough) is null
            select (start, to)).ToList();
    }

    /// <summary>An item with an approved criterion that has moved to the stage.</summary>
    private static WorkItem ItemIn(WorkItemStage stage, WorkItemType type)
    {
        var item = Item(type, "Exports");
        item.ApproveCurrentRevision(10, Now);
        WorkItemStage[] path = stage switch
        {
            Closed => [Closed],
            Clarify => [Clarify],
            _ when type == WorkItemType.Task => [Develop, Done],
            _ => [Develop, Verify, Deploy, Done]
        };
        foreach (var next in path.TakeWhile(_ => item.Stage != stage))
        {
            Assert.Null(item.Transition(
                next, next == Closed ? WorkItemResolution.Rejected : null, "Because", 10, Now,
                item.Stage is Develop or Verify or Deploy ? Enough : null));
        }

        Assert.Equal(stage, item.Stage);
        // Entering Clarify made the approval stale.
        item.ApproveCurrentRevision(10, Now);
        return item;
    }

    private static WorkItem Item(WorkItemType type, params string[] criteria) => WorkItem.Create(
        Website,
        type,
        1,
        1,
        type == WorkItemType.Task ? Item(WorkItemType.Issue) : null,
        new WorkItemContent("Export", "", "", criteria.Select(text => ((Guid?)null, text)).ToList()),
        10,
        Now,
        out _)!;
}
