using Dabbler.Tracker.Domain.Attachments;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Xunit;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class RunEvidenceTests
{
    private static readonly DateTime Now = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
    private static readonly RunEvidenceDetails Details = new(" list ", 2, " The list ", " Every row is there ");

    private readonly WorkItem _item;
    private readonly DevelopmentRun _run;

    public RunEvidenceTests()
    {
        _item = WorkItem.Create(
            new Project { Id = 3, OrganizationId = 1, Name = "Website" }, WorkItemType.Requirement, 12, 1, null,
            new WorkItemContent("Export", "", "", [(null, "It is a file")]), 10, Now, out _)!;
        _item.ApproveCurrentRevision(10, Now);
        Assert.Null(_item.Transition(WorkItemStage.Develop, null, "It is clear", 10, Now));
        _run = DevelopmentRun.Import(
            _item,
            "p3-REQ-12-r1",
            new DevelopmentRunResults(
                "s45", "acme/website", [45], DevelopmentRunOutcome.Passed, "Verified", "main", ["78dd8ee"], "Exports"),
            11,
            Now,
            out _)!;
    }

    [Theory]
    [InlineData("GIF89a")]
    [InlineData("\0\0\0\u0018ftypisom")]
    public void Record_KeepsWhatAnImageOrARecordingShows(string content)
    {
        var file = Attach(content);
        var criterionId = _item.CurrentRevision.AcceptanceCriteria[0].Id;

        var evidence = Record(Details with { CriterionId = criterionId }, file, out var error)!;

        Assert.Null(error);
        Assert.Equal((1, "list", 2), (evidence.OrganizationId, evidence.Key, evidence.Order));
        Assert.Equal(("The list", "Every row is there"), (evidence.Title, evidence.Caption));
        Assert.Equal(criterionId, evidence.CriterionId);
        Assert.Same(file, evidence.Attachment);
    }

    [Fact]
    public void Record_WithWrongDetails_IsRefused()
    {
        const string key = "Evidence needs a key of at most 100 characters.";
        AssertRefused(key, Details with { Key = " " });
        AssertRefused(key, Details with { Key = new string('k', 101) });
        AssertRefused("The order of evidence starts at 1.", Details with { Order = 0 });
        AssertRefused("Evidence needs a title of at most 200 characters.", Details with { Title = "" });
        AssertRefused("Evidence needs a caption of at most 1000 characters.", Details with { Caption = "" });
        AssertRefused(
            $"Revision 1 has no acceptance criterion with the id {Guid.Empty}.", Details with { CriterionId = Guid.Empty });
        AssertRefused(
            "Evidence is an image or a recording.", Details, """{"formTitle":"A","sections":[{"name":"a"}]}""");

        void AssertRefused(string expected, RunEvidenceDetails details, string content = "GIF89a")
        {
            Assert.Null(Record(details, Attach(content), out var error));
            Assert.Equal(expected, error);
        }
    }

    private RunEvidence? Record(RunEvidenceDetails details, Attachment file, out string? error) =>
        RunEvidence.Record(_run, _item.CurrentRevision, details, file, out error);

    private Attachment Attach(string content) => Attachment.ForWorkItem(
        _item, "list", new MemoryStream(System.Text.Encoding.ASCII.GetBytes(content)), 11, Now, out _)!;
}
