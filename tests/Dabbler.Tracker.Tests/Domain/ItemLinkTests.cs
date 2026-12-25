using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Xunit;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class ItemLinkTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Create_LinksTheSourceToTheTarget()
    {
        var link = ItemLink.Create(Item(1, 1), Item(1, 2), ItemLinkType.Blocks, 10, Now, out var error)!;

        Assert.Null(error);
        Assert.Equal((3, ItemLinkType.Blocks), (link.OrganizationId, link.Type));
        Assert.Equal((10, Now), (link.CreatedByUserId, link.CreatedAtUtc));
    }

    [Theory]
    [InlineData(1, 1, "An item cannot be linked to itself.")]
    [InlineData(2, 5, "Only items of the same project can be linked.")]
    public void Create_IsRefused_ForTheItemItself_AndForAnotherProjects(int projectId, int number, string expected)
    {
        Assert.Null(ItemLink.Create(Item(1, 1), Item(projectId, number), ItemLinkType.RelatesTo, 10, Now, out var error));

        Assert.Equal(expected, error);
    }

    [Theory]
    [InlineData(ItemLinkType.Against, WorkItemType.Issue)]
    [InlineData(ItemLinkType.Changes, WorkItemType.Requirement)]
    public void Create_AgainstOrChanges_IsForOneTypeOfSource_AndARequirementOnly(
        ItemLinkType type, WorkItemType allowedSource)
    {
        foreach (var source in Enum.GetValues<WorkItemType>())
        {
            foreach (var target in Enum.GetValues<WorkItemType>())
            {
                var link = ItemLink.Create(Item(1, 1, source), Item(1, 2, target), type, 10, Now, out var error);

                var isAllowed = source == allowedSource && target == WorkItemType.Requirement;
                Assert.Equal(isAllowed, link is not null);
                Assert.Equal(isAllowed, error is null);
            }
        }
    }

    private static WorkItem Item(int projectId, int number, WorkItemType type = WorkItemType.Issue)
    {
        var project = new Project { Id = projectId, OrganizationId = 3, Name = "Website" };
        return WorkItem.Create(
            project, type, number, 1, type == WorkItemType.Task ? Item(projectId, 99) : null,
            new WorkItemContent("Export fails", "", "", []), 10, Now, out _)!;
    }
}
