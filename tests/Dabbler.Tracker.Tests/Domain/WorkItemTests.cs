using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Xunit;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class WorkItemTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    private static readonly Project Website = new() { Id = 3, OrganizationId = 1, Name = "Website" };

    private static WorkItem? Create(WorkItemType type, WorkItem? parent, out string? error, Project? project = null) =>
        WorkItem.Create(
            project ?? Website, type, 12, 4, parent, new WorkItemContent("Export", "", "", []), 10, Now, out error);

    private static WorkItem Requirement() => Create(WorkItemType.Requirement, null, out _)!;

    /// <summary>What an item in Develop needs to go to Verify.</summary>
    private static GateEvidence Built(WorkItem item) => new()
    {
        Runs =
        [
            DevelopmentRun.Import(
                item,
                item.CorrelationIdOf(item.CurrentRevision),
                new DevelopmentRunResults(
                    "s25", "acme/website", [25], DevelopmentRunOutcome.Passed, "Verified", "main", ["78dd8ee"], "Exports"),
                11,
                Now,
                out _)!
        ],
        Deployments =
        [
            Deployment.Record(
                Website,
                new DeploymentDetails(DeploymentEnvironment.Test, "https://example.com", "1.4.2", "78dd8ee", Now),
                [item],
                11,
                Now,
                out _)!
        ]
    };

    [Fact]
    public void Create_MakesTheItem_UnderTheProjectsOrganization_WithItsFirstRevision()
    {
        var item = Create(WorkItemType.Requirement, null, out var error);

        Assert.Null(error);
        Assert.NotNull(item);
        Assert.Equal((1, 3), (item.OrganizationId, item.ProjectId));
        Assert.Equal((12, 4, 10), (item.Number, item.PriorityRank, item.ReporterUserId));
        Assert.Equal(("Export", 1), (item.Title, item.RowVersion));
        Assert.Same(Assert.Single(item.Revisions), item.CurrentRevision);
        Assert.Equal((WorkItemStage.Backlog, null), (item.Stage, item.Resolution));
        var created = Assert.Single(item.Events);
        Assert.Equal((1, WorkItemEventKind.Created), (created.OrganizationId, created.Kind));
        Assert.Equal((10, Now), (created.UserId, created.AtUtc));
    }

    [Theory]
    [InlineData(WorkItemType.Requirement, "REQ-12")]
    [InlineData(WorkItemType.Issue, "ISS-12")]
    public void Key_NamesTheTypeAndTheNumber(WorkItemType type, string expected) =>
        Assert.Equal(expected, Create(type, null, out _)!.Key);

    [Fact]
    public void CorrelationIdOf_NamesTheProjectTheItemAndTheRevision()
    {
        var item = Requirement();
        item.Edit(new WorkItemContent("Export", "", "", []), 11, Now);

        Assert.Equal(["p3-REQ-12-r1", "p3-REQ-12-r2"], item.Revisions.Select(item.CorrelationIdOf));
    }

    [Fact]
    public void Create_ATask_KeepsItsParent_AndHasNoPriorityRank()
    {
        var task = Create(WorkItemType.Task, Requirement(), out var error);

        Assert.Null(error);
        Assert.Equal("TASK-12", task!.Key);
        Assert.NotNull(task.ParentItemId);
        Assert.Null(task.PriorityRank);
    }

    [Fact]
    public void Create_ATask_WithoutARequirementOrIssueOfItsProject_IsRefused()
    {
        var task = Create(WorkItemType.Task, Requirement(), out _);
        var elsewhere = Create(
            WorkItemType.Issue, null, out _, new Project { Id = 4, OrganizationId = 1, Name = "Other" });

        foreach (var parent in new[] { null, task, elsewhere })
        {
            Assert.Null(Create(WorkItemType.Task, parent, out var error));
            Assert.Contains("parent", error);
        }
    }

    [Theory]
    [InlineData(WorkItemType.Requirement)]
    [InlineData(WorkItemType.Issue)]
    public void Create_AnythingElse_WithAParent_IsRefused(WorkItemType type)
    {
        Assert.Null(Create(type, Requirement(), out var error));
        Assert.Equal("Only a task has a parent.", error);
    }

    [Fact]
    public void Edit_AddsARevision_AndLeavesTheEarlierOneAsItWas()
    {
        var item = Requirement();
        var first = item.CurrentRevision;

        var error = item.Edit(new WorkItemContent("Export to CSV", "Why", "How", []), 11, Now.AddDays(1));

        Assert.Null(error);
        Assert.Equal(("Export to CSV", 2, 2), (item.Title, item.CurrentRevisionNumber, item.RowVersion));
        Assert.Equal([1, 2], item.Revisions.Select(r => r.RevisionNumber));
        Assert.Equal("How", item.CurrentRevision.SpecificationMarkdown);
        Assert.Equal("", first.SpecificationMarkdown);
    }

    [Fact]
    public void Edit_WhenRefused_ChangesNothing()
    {
        var item = Requirement();

        var error = item.Edit(new WorkItemContent("Other", "", "", [(Guid.NewGuid(), "Unknown")]), 11, Now);

        Assert.NotNull(error);
        Assert.Equal(("Export", 1, 1), (item.Title, item.CurrentRevisionNumber, item.RowVersion));
        Assert.Single(item.Revisions);
    }

    [Fact]
    public void SetTags_KeepsEachTagOnce_InLowerCase_AndAddsNoRevision()
    {
        var item = Requirement();

        var error = item.SetTags([" UI ", "ui", "Reports", " "]);

        Assert.Null(error);
        Assert.Equal(["ui", "reports"], item.Tags);
        Assert.Equal(2, item.RowVersion);
        Assert.Single(item.Revisions);
    }

    [Fact]
    public void NormalizeTags_LeavesOutBlankOnes_AndRepeats() =>
        Assert.Equal(["ui", "reports"], WorkItem.NormalizeTags([" UI ", null, "Reports", " ", "ui"]));

    [Fact]
    public void SetTags_WithATagThatIsTooLong_IsRefused_AndChangesNothing()
    {
        var item = Requirement();
        item.SetTags(["ui"]);

        var error = item.SetTags([new string('a', WorkItem.MaxTagLength + 1)]);

        Assert.NotNull(error);
        Assert.Equal(["ui"], item.Tags);
        Assert.Equal(2, item.RowVersion);
    }

    [Fact]
    public void ApproveCurrentRevision_ApprovesOnlyWhatTheItemAsksForNow()
    {
        var item = Requirement();

        item.ApproveCurrentRevision(11, Now);
        item.Edit(new WorkItemContent("Export to CSV", "", "", []), 11, Now);

        Assert.Equal((1, 2), (item.ApprovedRevisionNumber, item.CurrentRevisionNumber));
        var approved = item.Events[^1];
        Assert.Equal((WorkItemEventKind.Approved, "Revision 1"), (approved.Kind, approved.Reason));
        Assert.Equal((11, Now), (approved.UserId, approved.AtUtc));
        Assert.Equal(3, item.RowVersion);
    }

    [Fact]
    public void RevisionToDevelop_IsTheApprovedOne_OrTheCurrentOneWhenNoneIs()
    {
        var item = Requirement();
        Assert.Null(item.Edit(new WorkItemContent("Export", "", "As CSV", []), 10, Now));
        Assert.Equal(2, item.RevisionToDevelop.RevisionNumber);

        item.ApproveCurrentRevision(10, Now);
        Assert.Null(item.Edit(new WorkItemContent("Export", "", "As PDF", []), 10, Now));

        Assert.Equal((3, 2), (item.CurrentRevisionNumber, item.RevisionToDevelop.RevisionNumber));
    }

    [Fact]
    public void Transition_MovesTheItem_AndRecordsWhoWhenAndWhy()
    {
        var item = Requirement();

        var error = item.Transition(WorkItemStage.Clarify, null, " Asked for often ", 11, Now.AddDays(1));

        Assert.Null(error);
        Assert.Equal((WorkItemStage.Clarify, 2), (item.Stage, item.RowVersion));
        var moved = item.Events[^1];
        Assert.Equal((WorkItemEventKind.Transitioned, "Asked for often"), (moved.Kind, moved.Reason));
        Assert.Equal((11, Now.AddDays(1)), (moved.UserId, moved.AtUtc));
        Assert.Equal((WorkItemStage.Backlog, WorkItemStage.Clarify), (moved.FromStage, moved.ToStage));
    }

    [Fact]
    public void Transition_ToClosed_KeepsTheResolution()
    {
        var item = Requirement();

        Assert.Null(item.Transition(WorkItemStage.Closed, WorkItemResolution.Duplicate, null, 11, Now));

        Assert.Equal((WorkItemStage.Closed, WorkItemResolution.Duplicate), (item.Stage, item.Resolution));
        Assert.Null(item.Events[^1].Reason);
    }

    [Fact]
    public void Transition_BackToClarify_MakesTheApprovalStale_AndBackToDevelopDoesNot()
    {
        var item = Requirement();
        item.Edit(new WorkItemContent("Export", "", "", [(null, "It is a file")]), 11, Now);
        item.Transition(WorkItemStage.Clarify, null, null, 11, Now);
        item.ApproveCurrentRevision(11, Now);
        Assert.NotNull(item.Transition(WorkItemStage.Develop, null, null, 11, Now, new GateEvidence { AwaitsAnswers = true }));
        Assert.Null(item.Transition(WorkItemStage.Develop, null, null, 11, Now));
        Assert.Null(item.Transition(WorkItemStage.Verify, null, null, 11, Now, Built(item)));

        Assert.Null(item.Transition(WorkItemStage.Develop, null, "It fails", 11, Now));
        Assert.Equal(2, item.ApprovedRevisionNumber);

        Assert.Null(item.Transition(WorkItemStage.Clarify, null, "A gap", 11, Now));
        Assert.Null(item.ApprovedRevisionNumber);
    }

    [Fact]
    public void Transition_WhenRefused_ChangesNothing()
    {
        var item = Requirement();

        Assert.NotNull(item.Transition(WorkItemStage.Done, null, null, 11, Now));

        Assert.Equal((WorkItemStage.Backlog, 1), (item.Stage, item.RowVersion));
        Assert.Single(item.Events);
    }

    [Fact]
    public void Block_AndUnblock_SetAndClearTheReason_AndTheItemCanStillMove()
    {
        var item = Requirement();

        Assert.Null(item.Block(" Waiting for a key ", 11, Now));
        Assert.Equal("Waiting for a key", item.BlockedReason);
        Assert.Equal("The item is already blocked.", item.Block("Again", 11, Now));
        Assert.Null(item.Transition(WorkItemStage.Clarify, null, null, 11, Now));

        Assert.Null(item.Unblock(null, 11, Now));
        Assert.Null(item.BlockedReason);
        Assert.Equal("The item is not blocked.", item.Unblock(null, 11, Now));
        Assert.Equal(4, item.RowVersion);
        Assert.Equal(
            [WorkItemEventKind.Created, WorkItemEventKind.Blocked, WorkItemEventKind.Transitioned,
                WorkItemEventKind.Unblocked],
            item.Events.Select(e => e.Kind));
    }

    [Fact]
    public void Defer_KeepsTheItemInItsStage_UntilResume()
    {
        var item = Requirement();

        Assert.Null(item.Defer(" Next year ", 11, Now));
        Assert.Equal("Next year", item.DeferredReason);
        Assert.Equal("The item is already deferred.", item.Defer("Again", 11, Now));
        Assert.Contains("deferred", item.Transition(WorkItemStage.Clarify, null, null, 11, Now));
        Assert.Equal(WorkItemStage.Backlog, item.Stage);

        Assert.Null(item.Resume("It is next year", 11, Now));
        Assert.Null(item.DeferredReason);
        Assert.Equal("The item is not deferred.", item.Resume(null, 11, Now));
        Assert.Null(item.Transition(WorkItemStage.Clarify, null, null, 11, Now));
        Assert.Equal(
            [null, "Next year", "It is next year", null], item.Events.Select(e => e.Reason));
        Assert.Equal((WorkItemEventKind.Deferred, WorkItemEventKind.Resumed), (item.Events[1].Kind, item.Events[2].Kind));
    }

    [Fact]
    public void Block_AndDefer_WithoutAReason_OrOnAnItemThatHasEnded_AreRefused()
    {
        var item = Requirement();

        Assert.NotNull(item.Block(" ", 11, Now));
        Assert.NotNull(item.Defer(" ", 11, Now));
        item.Transition(WorkItemStage.Closed, WorkItemResolution.WontDo, null, 11, Now);
        Assert.NotNull(item.Block("Stuck", 11, Now));
        Assert.NotNull(item.Defer("Later", 11, Now));

        Assert.Equal((null, null), (item.BlockedReason, item.DeferredReason));
        Assert.Equal(2, item.Events.Count);
    }
}
