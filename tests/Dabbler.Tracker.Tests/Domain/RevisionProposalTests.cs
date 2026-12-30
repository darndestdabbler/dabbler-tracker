using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Xunit;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class RevisionProposalTests
{
    [Fact]
    public void ApplyTo_JoinsWhatStaysAndWhatIsNew_AndKeepsTheTitleTheSummaryAndTheIds()
    {
        var item = WorkItem.Create(
            new Project { Id = 1, OrganizationId = 3, Name = "Website" }, WorkItemType.Requirement, 1, 1, null,
            new WorkItemContent("Export", "Get the data out", "One\nTwo\nThree", [(null, "Kept"), (null, "Gone")]),
            10, DateTime.UtcNow, out _)!;
        var kept = item.CurrentRevision.AcceptanceCriteria[0].Id;
        var gone = item.CurrentRevision.AcceptanceCriteria[1].Id;
        AnswerReference[] answers = [new(5, "q1")];
        var proposal = new RevisionProposal(
            1,
            null,
            [
                new("One", "One", []), new("Two", null, answers), new("Three", "3\n", answers),
                new(null, "Four", answers)
            ],
            [new("Kept", "Reworded", answers, kept), new("Gone", null, answers, gone), new(null, "Added", answers)]);

        var content = proposal.ApplyTo(item);

        Assert.Equal(("Export", "Get the data out"), (content.Title, content.Summary));
        Assert.Equal("One\n3\n\nFour", content.SpecificationMarkdown);
        Assert.Equal([(kept, "Reworded"), (null, "Added")], content.AcceptanceCriteria);
    }
}
