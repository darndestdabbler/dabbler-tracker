using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Xunit;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class WorkItemRevisionTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    private static WorkItemContent Content(params (Guid? Id, string Text)[] criteria) =>
        new("Export", "Why", "# How", criteria);

    private static WorkItem ItemWith(params (Guid? Id, string Text)[] criteria) => WorkItem.Create(
        new Project { Id = 3, OrganizationId = 1, Name = "Website" },
        WorkItemType.Requirement, 1, 1, null, Content(criteria), 10, Now, out _)!;

    [Fact]
    public void TheFirstRevision_HoldsWhatWasWritten_AndGivesEachCriterionAnId()
    {
        var revision = ItemWith((null, "Has a header"), (null, "Opens in Excel")).CurrentRevision;

        Assert.Equal((1, 1), (revision.OrganizationId, revision.RevisionNumber));
        Assert.Equal(("Why", "# How"), (revision.Summary, revision.SpecificationMarkdown));
        Assert.Equal((10, Now), (revision.CreatedByUserId, revision.CreatedAtUtc));
        Assert.Equal(["Has a header", "Opens in Excel"], revision.AcceptanceCriteria.Select(c => c.Text));
        Assert.Equal(2, revision.AcceptanceCriteria.Select(c => c.Id).Except([Guid.Empty]).Count());
    }

    [Fact]
    public void ACriterion_KeepsItsId_WhenItIsRewordedAndMoved()
    {
        var item = ItemWith((null, "Has a header"), (null, "Opens in Excel"));
        var opens = item.CurrentRevision.AcceptanceCriteria[1];

        item.Edit(Content((opens.Id, "Opens in Excel 2024"), (null, "Is UTF-8")), 11, Now);

        var criteria = item.CurrentRevision.AcceptanceCriteria;
        Assert.Equal(new AcceptanceCriterion(opens.Id, "Opens in Excel 2024"), criteria[0]);
        Assert.DoesNotContain(criteria[1].Id, item.Revisions[0].AcceptanceCriteria.Select(c => c.Id));
        Assert.Equal("Opens in Excel", item.Revisions[0].AcceptanceCriteria[1].Text);
    }

    [Fact]
    public void ACriterionId_ThatIsUnknownOrThereTwice_IsRefused()
    {
        var item = ItemWith((null, "Has a header"));
        var id = item.CurrentRevision.AcceptanceCriteria[0].Id;

        Assert.Contains("does not hold", item.Edit(Content((Guid.NewGuid(), "Mine")), 11, Now));
        Assert.Contains("same id", item.Edit(Content((id, "One"), (id, "Two")), 11, Now));
    }

    [Fact]
    public void ASavedRevision_HasNothingThatChangesIt()
    {
        Assert.Empty(typeof(WorkItemRevision).GetConstructors());
        Assert.All(typeof(WorkItemRevision).GetProperties(), property => Assert.Null(property.GetSetMethod()));
        Assert.IsNotType<List<AcceptanceCriterion>>(ItemWith().CurrentRevision.AcceptanceCriteria);
    }
}
