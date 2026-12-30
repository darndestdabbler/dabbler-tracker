using System.Text.Json;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Xunit;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class RefinementRoundTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void RequestClarification_OpensARound_AndAsksEachPersonOnce()
    {
        var round = RefinementRound.RequestClarification(
            Item(WorkItemStage.Clarify), 1, [11, 12, 11], " ", 10, Now, out var error)!;

        Assert.Null(error);
        Assert.Equal((3, RefinementKind.Clarify, 1), (round.OrganizationId, round.Kind, round.RoundNumber));
        Assert.Equal([11, 12], round.RecipientUserIds);
        Assert.Equal((10, Now), (round.RequestedByUserId, round.RequestedAtUtc));
        Assert.Null(round.Reason);
        Assert.Null(round.Outcome);
        Assert.Empty(round.Assignments);
    }

    [Fact]
    public void RequestClarification_IsRefused_OutsideClarify()
    {
        Assert.Null(RefinementRound.RequestClarification(
            Item(WorkItemStage.Backlog), 1, [11], null, 10, Now, out var error));

        Assert.Equal("Clarification is requested only for an item that is in Clarify.", error);
    }

    [Fact]
    public void RequestClarification_IsRefused_WithNobodyToAsk()
    {
        Assert.Null(RefinementRound.RequestClarification(
            Item(WorkItemStage.Clarify), 1, [], null, 10, Now, out var error));

        Assert.Equal("Choose at least one person to ask.", error);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    public void AThirdRound_AndEachAfterIt_NeedsAReason(int roundNumber, bool needsReason)
    {
        var item = Item(WorkItemStage.Clarify);

        var without = RefinementRound.RequestClarification(item, roundNumber, [11], " ", 10, Now, out var error);
        var with = RefinementRound.RequestClarification(item, roundNumber, [11], " New scope ", 10, Now, out _);

        Assert.Equal(needsReason, RefinementRound.NeedsReason(roundNumber));
        Assert.Equal(needsReason, without is null);
        Assert.Equal(needsReason ? "This item had 2 rounds or more. Another one needs a reason." : null, error);
        Assert.Equal("New scope", with!.Reason);
    }

    [Fact]
    public void RequestClarificationInDevelop_BlocksTheItem_AndAsksAboutTheRevisionToDevelop()
    {
        var item = Built().Item;
        item.Edit(new WorkItemContent("Export", "", "Later", []), 10, Now);
        // The database gives a revision its id.
        foreach (var revision in item.Revisions)
        {
            typeof(WorkItemRevision).GetProperty(nameof(WorkItemRevision.Id))!
                .SetValue(revision, revision.RevisionNumber + 100);
        }

        var round = RefinementRound.RequestClarificationInDevelop(
            item, 3, [11, 11], " Which rows? ", 10, Now, out var error)!;

        Assert.Null(error);
        Assert.Equal((WorkItemStage.Develop, "Which rows?"), (item.Stage, item.BlockedReason));
        Assert.Equal(2, item.ApprovedRevisionNumber);
        Assert.Equal((RefinementKind.Clarify, 3, 102), (round.Kind, round.RoundNumber, round.BaseRevisionId));
        Assert.Equal([11], round.RecipientUserIds);
        Assert.Equal("Which rows?", round.Reason);
        Assert.Null(round.ReasonToRefuseDraft());
    }

    [Fact]
    public void RequestClarificationInDevelop_IsRefused_ForATask_OutsideDevelop_AndWhenBlocked()
    {
        var project = new Project { Id = 1, OrganizationId = 3, Name = "Website" };
        var task = WorkItem.Create(
            project, WorkItemType.Task, 2, null, Item(WorkItemStage.Clarify),
            new WorkItemContent("Write it", "", "", []), 10, Now, out _)!;
        task.Transition(WorkItemStage.Develop, null, null, 10, Now);
        var inClarify = Item(WorkItemStage.Clarify);
        var blocked = Built().Item;
        blocked.Block("No test data", 10, Now);

        Assert.StartsWith("A task is not clarified.", Refusal(task));
        Assert.Equal("A question is raised only about an item that is in Develop.", Refusal(inClarify));
        Assert.Equal("The item is already blocked.", Refusal(blocked));
        Assert.Equal((null, null, "No test data"), (task.BlockedReason, inClarify.BlockedReason, blocked.BlockedReason));

        static string? Refusal(WorkItem item)
        {
            Assert.Null(RefinementRound.RequestClarificationInDevelop(
                item, 1, [11], "Which rows?", 10, Now, out var error));
            return error;
        }
    }

    [Fact]
    public void Approve_MakesTheProposalTheItemsApprovedRevision_AndClosesTheRound()
    {
        var (item, round) = Proposed();
        var later = Now.AddDays(1);

        Assert.Null(round.ReasonToRefuseApproval(item));
        Assert.Null(round.Approve(item, round.Proposal!.ApplyTo(item), 12, later));

        Assert.Equal((2, 2), (item.CurrentRevisionNumber, item.ApprovedRevisionNumber));
        Assert.Equal("As a CSV file", item.CurrentRevision.SpecificationMarkdown);
        Assert.Equal("It opens in Excel", Assert.Single(item.CurrentRevision.AcceptanceCriteria).Text);
        Assert.Equal((12, later), (item.CurrentRevision.CreatedByUserId, item.CurrentRevision.CreatedAtUtc));
        Assert.Same(item.CurrentRevision, round.ProposedRevision);
        Assert.Equal(
            (RefinementOutcome.Accepted, 12, later), (round.Outcome, round.DecidedByUserId, round.DecidedAtUtc));
        Assert.Equal(WorkItemEventKind.Approved, item.Events[^1].Kind);
    }

    [Theory]
    [InlineData("As a CSV file", "It opens", RefinementOutcome.AcceptedWithEdits)]
    [InlineData("As a PDF", "It opens in Excel", RefinementOutcome.AcceptedWithEdits)]
    [InlineData("As a CSV file", "It opens in Excel", RefinementOutcome.Accepted)]
    public void Approve_TellsAnEditFromTheProposalAsItIs(
        string specification, string criterion, RefinementOutcome expected)
    {
        var (item, round) = Proposed();

        Assert.Null(round.Approve(item, new("Export", "", specification, [(null, criterion)]), 10, Now));

        Assert.Equal(expected, round.Outcome);
        Assert.Equal(specification, item.CurrentRevision.SpecificationMarkdown);
    }

    [Fact]
    public void Approve_IsRefused_WithoutAProposal_AndWhenTheItemChangedSince()
    {
        var item = Item(WorkItemStage.Clarify);
        var round = RefinementRound.RequestClarification(item, 1, [11], null, 10, Now, out _)!;
        var content = new WorkItemContent("Export", "", "New", []);
        Assert.Equal("There is no proposed revision to approve.", round.Approve(item, content, 10, Now));

        Assert.Null(round.Propose(item, Proposal()));
        item.Edit(new("Export", "", "Edited", []), 10, Now);
        Assert.Equal(
            "The item changed since this was proposed. Have it proposed again, on revision 2.",
            round.Approve(item, content, 10, Now));

        Assert.Equal((2, null), (item.CurrentRevisionNumber, item.ApprovedRevisionNumber));
        Assert.Null(round.Outcome);
    }

    [Fact]
    public void Approve_WithACriterionTheItemDoesNotHave_IsRefused_AndLeavesTheRoundOpen()
    {
        var (item, round) = Proposed();

        Assert.Contains("an id that", round.Approve(item, new("Export", "", "", [(Guid.NewGuid(), "x")]), 10, Now));

        Assert.Equal((1, null), (item.CurrentRevisionNumber, item.ApprovedRevisionNumber));
        Assert.Null(round.Outcome);
    }

    [Fact]
    public void ApproveWithoutChange_ApprovesTheCurrentRevision_AndClosesTheRound()
    {
        var (item, round) = Proposed();

        Assert.Null(round.ApproveWithoutChange(item, 12, Now));

        Assert.Equal((1, 1), (item.CurrentRevisionNumber, item.ApprovedRevisionNumber));
        Assert.Equal((RefinementOutcome.NoChangeNeeded, 12), (round.Outcome, round.DecidedByUserId));
        Assert.Null(round.ProposedRevision);
    }

    [Fact]
    public void ARoundOfAnItemThatLeftClarify_TakesNoProposal_AndIsNotApproved()
    {
        const string refused = "A round is decided only while the item is in Clarify.";
        var (item, round) = Proposed();
        item.Transition(WorkItemStage.Closed, WorkItemResolution.WontDo, null, 10, Now);

        Assert.Equal(refused, round.Propose(item, Proposal()));
        Assert.Equal(refused, round.Approve(item, round.Proposal!.ApplyTo(item), 10, Now));
        Assert.Equal(refused, round.ApproveWithoutChange(item, 10, Now));
        Assert.Null(round.Outcome);
    }

    [Theory]
    [InlineData(RefinementOutcome.Accepted)]
    [InlineData(RefinementOutcome.AcceptedWithEdits)]
    public void Decide_DoesNotAcceptWhatWasNotApproved(RefinementOutcome outcome)
    {
        var (_, round) = Proposed();

        Assert.Equal("There is no proposed revision to approve.", round.Decide(outcome, 10, Now));

        Assert.Null(round.Outcome);
    }

    [Theory]
    [InlineData(RefinementOutcome.NoChangeNeeded)]
    [InlineData(RefinementOutcome.Abandoned)]
    public void Decide_ClosesARound_WithoutAProposal(RefinementOutcome outcome)
    {
        var round = Open();

        Assert.Null(round.Decide(outcome, 10, Now));

        Assert.Equal(outcome, round.Outcome);
    }

    [Fact]
    public void ADecidedRound_StaysAsItIs()
    {
        const string refused = "This round was already decided.";
        var (item, round) = Proposed();
        var proposal = round.Proposal!;
        round.Decide(RefinementOutcome.NoChangeNeeded, 10, Now);

        Assert.Equal(refused, round.Propose(item, Proposal()));
        Assert.Equal(refused, round.Approve(item, proposal.ApplyTo(item), 11, Now));
        Assert.Equal(refused, round.ApproveWithoutChange(item, 11, Now));
        Assert.Equal(refused, round.Decide(RefinementOutcome.Abandoned, 11, Now));

        Assert.Same(proposal, round.Proposal);
        Assert.Equal((1, null), (item.CurrentRevisionNumber, item.ApprovedRevisionNumber));
        Assert.Equal((RefinementOutcome.NoChangeNeeded, 10), (round.Outcome, round.DecidedByUserId));
    }

    [Fact]
    public void SaveDraft_KeepsAValidDefinition_InPlaceOfTheOneBefore()
    {
        var round = Open();

        Assert.Empty(round.SaveDraft(Draft("First", questions: 3)));
        Assert.Empty(round.SaveDraft(Draft("Second", questions: 4)));
        Assert.Contains("has 2", Assert.Single(round.SaveDraft(Draft("Third", questions: 2))));

        Assert.Equal(Draft("Second", questions: 4).GetRawText(), round.DraftDefinitionJson);
    }

    [Fact]
    public void CorrectAnswers_DropsTheProposal_AndCountsTheCorrection()
    {
        var (item, round) = Proposed();

        Assert.Null(round.CorrectAnswers());
        Assert.Null(round.CorrectAnswers());

        Assert.Null(round.Proposal);
        Assert.Equal(2, round.CorrectionCount);
        Assert.Equal("There is no proposed revision to approve.", round.ReasonToRefuseApproval(item));
        Assert.Null(round.Propose(item, Proposal()));
    }

    [Fact]
    public void CorrectAnswers_IsRefused_OnceTheRoundIsDecided()
    {
        var (_, round) = Proposed();
        round.Decide(RefinementOutcome.Abandoned, 10, Now);

        Assert.Equal("This round was already decided.", round.CorrectAnswers());

        Assert.NotNull(round.Proposal);
        Assert.Equal(0, round.CorrectionCount);
    }

    [Fact]
    public void SaveDraft_IsRefused_OnceTheRoundIsDecided()
    {
        var round = Open();
        Assert.Null(round.ReasonToRefuseDraft());
        round.Decide(RefinementOutcome.Abandoned, 10, Now);

        Assert.Equal("This round was already decided.", round.ReasonToRefuseDraft());
        Assert.Equal(["This round was already decided."], round.SaveDraft(Draft("Late", questions: 3)));
        Assert.Null(round.DraftDefinitionJson);
    }

    [Fact]
    public void Send_AsksEachRecipient_AboutTheBaseRevision_AndLetsGoOfTheDraft()
    {
        var item = Item(WorkItemStage.Clarify);
        var round = RefinementRound.RequestClarification(item, 1, [11, 12], null, 10, Now, out _)!;
        round.SaveDraft(Draft("Export", questions: 3));

        Assert.Null(round.ReasonToRefuseSending(item));
        Assert.Null(round.Send(item, Version(), 13, Now.AddHours(1)));

        Assert.Equal([11, 12], round.Assignments.Select(a => a.UserId));
        Assert.All(round.Assignments, assignment =>
        {
            Assert.Equal(3, assignment.OrganizationId);
            Assert.Equal((round.WorkItemId, round.BaseRevisionId), (assignment.WorkItemId, assignment.BaseRevisionId));
            Assert.Equal((13, Now.AddHours(1)), (assignment.AssignedByUserId, assignment.AssignedAtUtc));
        });
        Assert.Null(round.DraftDefinitionJson);
        Assert.Equal("The form of this round was already sent.", round.Send(item, Version(), 13, Now));
        Assert.Equal(2, round.Assignments.Count);
    }

    [Fact]
    public void Send_IsRefused_WithoutADraft_OutsideClarify_AndOnceDecided()
    {
        var item = Item(WorkItemStage.Clarify);
        var round = RefinementRound.RequestClarification(item, 1, [11], null, 10, Now, out _)!;
        Assert.Equal("This round has no draft form yet.", round.Send(item, Version(), 10, Now));

        round.SaveDraft(Draft("Export", questions: 3));
        Assert.Equal(
            "The form is sent only while the item is in Clarify.",
            round.Send(Item(WorkItemStage.Backlog), Version(), 10, Now));

        round.Decide(RefinementOutcome.Abandoned, 10, Now);
        Assert.Equal("This round was already decided.", round.Send(item, Version(), 10, Now));
        Assert.Empty(round.Assignments);
        Assert.NotNull(round.DraftDefinitionJson);
    }

    [Theory]
    [InlineData(true, RefinementOutcome.Accepted)]
    [InlineData(false, RefinementOutcome.SentBack)]
    public void SignOff_ClosesATestingRound_Once(bool isAccepted, RefinementOutcome expected)
    {
        var (item, build) = Built();
        var round = RefinementRound.RequestTesting(item, build, 1, [11], Version(), 10, Now);

        Assert.Null(round.SignOff(build, isAccepted, 12, Now.AddHours(1)));

        Assert.Equal((expected, 12, Now.AddHours(1)), (round.Outcome, round.DecidedByUserId, round.DecidedAtUtc));
        Assert.Equal("This round was already decided.", round.SignOff(build, !isAccepted, 13, Now.AddHours(2)));
        Assert.Equal((expected, 12), (round.Outcome, round.DecidedByUserId));
    }

    [Fact]
    public void SignOff_IsRefused_ForARoundAboutAnotherBuild()
    {
        var (item, build) = Built();
        var round = RefinementRound.RequestTesting(item, build, 1, [11], Version(), 10, Now);

        Assert.Equal(
            "This round is about an earlier build. Have build 1.4.2 tested instead.",
            round.SignOff(Built(deploymentId: 43).Build, true, 10, Now));
        Assert.Null(round.Outcome);
    }

    [Fact]
    public void RequestTesting_AsksEachPersonOnce_AboutTheBuild()
    {
        var (item, build) = Built();

        var round = RefinementRound.RequestTesting(item, build, 2, [11, 12, 11], Version(), 10, Now);

        Assert.Equal((3, RefinementKind.Verify, 2), (round.OrganizationId, round.Kind, round.RoundNumber));
        Assert.Equal((10, Now), (round.RequestedByUserId, round.RequestedAtUtc));
        Assert.Equal([11, 12], round.RecipientUserIds);
        Assert.Equal([(11, 42), (12, 42)], round.Assignments.Select(a => (a.UserId, a.DeploymentId!.Value)));
        Assert.Equal(42, round.DeploymentId);
        Assert.Null(Open().DeploymentId);
    }

    [Fact]
    public void RequestCheck_AsksOnePerson_AboutTheRun_AndNoDeployment()
    {
        var (item, build) = Built(runId: 7);

        var round = RefinementRound.RequestCheck(item, build.Run, 2, 11, Version(), 10, Now);

        Assert.Equal((3, RefinementKind.Check, 2), (round.OrganizationId, round.Kind, round.RoundNumber));
        Assert.Equal((10, Now), (round.RequestedByUserId, round.RequestedAtUtc));
        Assert.Equal([11], round.RecipientUserIds);
        Assert.Equal(11, Assert.Single(round.Assignments).UserId);
        Assert.Equal(((int?)7, (int?)null), (round.DevelopmentRunId, round.DeploymentId));
    }

    [Theory]
    [InlineData(true, RefinementOutcome.Accepted)]
    [InlineData(false, RefinementOutcome.SentBack)]
    public void CloseCheck_ClosesTheRoundOnce(bool looksRight, RefinementOutcome expected)
    {
        var (item, build) = Built(runId: 7);
        var round = RefinementRound.RequestCheck(item, build.Run, 1, 11, Version(), 10, Now);

        Assert.Null(round.CloseCheck(build.Run, looksRight, 12, Now));

        Assert.Equal((expected, 12, Now), (round.Outcome, round.DecidedByUserId, round.DecidedAtUtc));
        Assert.Equal("This round was already decided.", round.CloseCheck(build.Run, looksRight, 12, Now));
    }

    [Fact]
    public void CloseCheck_OfAnEarlierRun_IsRefused()
    {
        var (item, build) = Built(runId: 7);
        var round = RefinementRound.RequestCheck(item, build.Run, 1, 11, Version(), 10, Now);

        Assert.Equal(
            "This check is about an earlier run. Have run s26 checked instead.",
            round.CloseCheck(Built(runId: 8).Build.Run, true, 10, Now));
        Assert.Null(round.Outcome);
    }

    /// <summary>An item that was developed, and the build of it.</summary>
    private static (WorkItem Item, BuildToTest Build) Built(int deploymentId = 42, int runId = 0)
    {
        var item = Item(WorkItemStage.Clarify);
        item.Edit(new WorkItemContent("Export", "", "", [(null, "Exports")]), 10, Now);
        item.ApproveCurrentRevision(10, Now);
        Assert.Null(item.Transition(WorkItemStage.Develop, null, null, 10, Now));
        // The database gives a deployment and a run their ids.
        var deployment = Deployment.Record(
            new Project { Id = 1, OrganizationId = 3, Name = "Website" },
            new DeploymentDetails(DeploymentEnvironment.Test, "https://example.com", "1.4.2", "78dd8ee", Now),
            [item], 10, Now, out _)!;
        typeof(Deployment).GetProperty(nameof(Deployment.Id))!.SetValue(deployment, deploymentId);
        var run = DevelopmentRun.Import(
            item, item.CorrelationIdOf(item.CurrentRevision),
            new DevelopmentRunResults(
                "s26", "acme/website", [26], DevelopmentRunOutcome.Passed, "", "main", ["78dd8ee"], ""),
            10, Now, out _)!;
        typeof(DevelopmentRun).GetProperty(nameof(DevelopmentRun.Id))!.SetValue(run, runId);
        return (item, new BuildToTest(item.CurrentRevision, run, deployment));
    }

    private static FormVersion Version() => FormVersion.Publish(
        new FormDefinition { OrganizationId = 3, ProjectId = 1, Name = "Export" }, 1, FormPurpose.Clarify,
        Draft("Export", questions: 3), 10, Now, out _)!;

    private static JsonElement Draft(string title, int questions) => JsonSerializer.SerializeToElement(new
    {
        formTitle = title,
        sections = new[]
        {
            new
            {
                sectionId = "questions",
                sectionType = "standard",
                fields = Enumerable.Range(1, questions).Select(
                    n => new { fieldId = $"q{n}", fieldLabel = $"Question {n}", fieldType = "text" })
            }
        }
    });

    private static RevisionProposal Proposal() => new(
        1, null, [new("", "As a CSV file", [new(5, "q1")])], [new(null, "It opens in Excel", [new(5, "q2")])]);

    /// <summary>An item in Clarify, and its round with a proposal.</summary>
    private static (WorkItem Item, RefinementRound Round) Proposed()
    {
        var item = Item(WorkItemStage.Clarify);
        var round = RefinementRound.RequestClarification(item, 1, [11], null, 10, Now, out _)!;
        Assert.Null(round.Propose(item, Proposal()));
        return (item, round);
    }

    private static RefinementRound Open() =>
        RefinementRound.RequestClarification(Item(WorkItemStage.Clarify), 1, [11], null, 10, Now, out _)!;

    private static WorkItem Item(WorkItemStage stage)
    {
        var item = WorkItem.Create(
            new Project { Id = 1, OrganizationId = 3, Name = "Website" }, WorkItemType.Requirement, 1, 1, null,
            new WorkItemContent("Export", "", "", []), 10, Now, out _)!;
        if (stage != WorkItemStage.Backlog)
        {
            Assert.Null(item.Transition(stage, null, null, 10, Now));
        }

        return item;
    }
}
