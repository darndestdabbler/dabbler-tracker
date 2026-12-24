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

    [Theory]
    [InlineData(RefinementOutcome.Accepted)]
    [InlineData(RefinementOutcome.AcceptedWithEdits)]
    public void Decide_AcceptsOnlyAProposedRevision(RefinementOutcome outcome)
    {
        var round = Open();

        Assert.Equal("There is no proposed revision to accept.", round.Decide(outcome, 10, Now));
        Assert.Null(round.Outcome);

        Assert.Null(round.Propose(5));
        Assert.Null(round.Decide(outcome, 10, Now));
        Assert.Equal((5, outcome), (round.ProposedRevisionId, round.Outcome));
        Assert.Equal((10, Now), (round.DecidedByUserId, round.DecidedAtUtc));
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
        var round = Open();
        round.Decide(RefinementOutcome.NoChangeNeeded, 10, Now);

        Assert.Equal("This round was already decided.", round.Propose(5));
        Assert.Equal("This round was already decided.", round.Decide(RefinementOutcome.Abandoned, 11, Now));

        Assert.Null(round.ProposedRevisionId);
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
