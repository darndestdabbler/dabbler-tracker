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

    private static WorkItem Item(int projectId, int number) => WorkItem.Create(
        new Project { Id = projectId, OrganizationId = 3, Name = "Website" }, WorkItemType.Issue, number, 1, null,
        new WorkItemContent("Export fails", "", "", []), 10, Now, out _)!;
}
