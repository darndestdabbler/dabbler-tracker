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
    }

    [Theory]
    [InlineData(WorkItemType.Requirement, "REQ-12")]
    [InlineData(WorkItemType.Issue, "ISS-12")]
    public void Key_NamesTheTypeAndTheNumber(WorkItemType type, string expected) =>
        Assert.Equal(expected, Create(type, null, out _)!.Key);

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
    public void SetTags_WithATagThatIsTooLong_IsRefused_AndChangesNothing()
    {
        var item = Requirement();
        item.SetTags(["ui"]);

        var error = item.SetTags([new string('a', WorkItem.MaxTagLength + 1)]);

        Assert.NotNull(error);
        Assert.Equal(["ui"], item.Tags);
        Assert.Equal(2, item.RowVersion);
    }
}
