using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Xunit;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class DevelopmentRunTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    private static readonly DevelopmentRunResults Results = new(
        " s24-a ", " acme/website ", [24, 25], DevelopmentRunOutcome.Passed, " Verified ", " main ",
        [" 78DD8EE "], " Exports CSV ");

    [Fact]
    public void Import_KeepsTheResults_AndAddsThemToTheItemsHistory()
    {
        var item = InDevelop();
        var rowVersion = item.RowVersion;

        var run = DevelopmentRun.Import(item, " p3-REQ-12-r1 ", Results, 11, Now, out var error)!;

        Assert.Null(error);
        Assert.Equal((1, "s24-a", "acme/website"), (run.OrganizationId, run.RunId, run.Repository));
        Assert.Equal([24, 25], run.SessionNumbers);
        Assert.Equal((DevelopmentRunOutcome.Passed, "Verified"), (run.Outcome, run.VerdictSummary));
        Assert.Equal(("main", "Exports CSV"), (run.Branch, run.ChangeSummary));
        Assert.Equal(["78dd8ee"], run.CommitShas);
        Assert.Equal((11, Now), (run.ImportedByUserId, run.ImportedAtUtc));
        var imported = item.Events[^1];
        Assert.Equal(
            (WorkItemEventKind.Imported, "Run s24-a passed, on revision 1", 11),
            (imported.Kind, imported.Reason, imported.UserId));
        Assert.Equal(rowVersion, item.RowVersion);
    }

    [Fact]
    public void Import_OfAFailedRun_NeedsNoCommit() => Assert.NotNull(DevelopmentRun.Import(
        InDevelop(), "p3-REQ-12-r1", Results with { Outcome = DevelopmentRunOutcome.Failed, CommitShas = [] },
        11, Now, out _));

    [Fact]
    public void Import_WithWrongResults_IsRefused_AndAddsNoHistory()
    {
        var item = InDevelop();
        var events = item.Events.Count;

        AssertRefused("The correlation id is not one of REQ-12's.", "p3-REQ-12-r2", Results);
        AssertRefused("The correlation id is not one of REQ-12's.", "p4-REQ-12-r1", Results);
        const string sessions = "A run needs the numbers of its sessions, which start at 1.";
        AssertRefused(sessions, "p3-REQ-12-r1", Results with { SessionNumbers = [] });
        AssertRefused(sessions, "p3-REQ-12-r1", Results with { SessionNumbers = [0] });
        const string commits = "A commit is named by its SHA: 7 to 64 hexadecimal digits.";
        AssertRefused(commits, "p3-REQ-12-r1", Results with { CommitShas = ["78dd8e"] });
        AssertRefused(commits, "p3-REQ-12-r1", Results with { CommitShas = ["78dd8ee", "latest-one"] });
        Assert.Equal(events, item.Events.Count);

        void AssertRefused(string expected, string correlationId, DevelopmentRunResults results)
        {
            Assert.Null(DevelopmentRun.Import(item, correlationId, results, 11, Now, out var error));
            Assert.Equal(expected, error);
        }
    }

    [Fact]
    public void ReasonToRefuse_IsThereOutsideDevelop_AndImportKeepsToIt()
    {
        var item = InDevelop();
        Assert.Null(DevelopmentRun.ReasonToRefuse(item));
        Assert.Null(item.Transition(WorkItemStage.Clarify, null, "A gap", 11, Now));

        Assert.NotNull(DevelopmentRun.ReasonToRefuse(item));
        Assert.Null(DevelopmentRun.Import(item, "p3-REQ-12-r1", Results, 11, Now, out var error));
        Assert.Equal(DevelopmentRun.ReasonToRefuse(item), error);
    }

    private static WorkItem InDevelop()
    {
        var item = WorkItem.Create(
            new Project { Id = 3, OrganizationId = 1, Name = "Website" }, WorkItemType.Requirement, 12, 1, null,
            new WorkItemContent("Export", "", "", [(null, "It is a file")]), 10, Now, out _)!;
        item.ApproveCurrentRevision(10, Now);
        Assert.Null(item.Transition(WorkItemStage.Develop, null, "It is clear", 10, Now));
        return item;
    }
}
