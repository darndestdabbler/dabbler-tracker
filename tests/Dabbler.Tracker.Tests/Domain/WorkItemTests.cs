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

    private static WorkItem? CreateBaseline(
        WorkItemType type, IReadOnlyList<RequirementEvidence> evidence, out string? error) =>
        WorkItem.CreateBaseline(
            Website, type, 12, 4, "export", new WorkItemContent("Export", "Why", "How", [(null, "Exports")]), evidence, 10,
            Now, out error);

    private static WorkItem Baseline() =>
        CreateBaseline(WorkItemType.Requirement, [new("src/Export.cs", "Writes\nthe file"), new("README.md", "")], out _)!;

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

    [Theory]
    [InlineData("REQ-12", WorkItemType.Requirement)]
    [InlineData("iss-12", WorkItemType.Issue)]
    [InlineData("TASK-12", WorkItemType.Task)]
    [InlineData("12", null)]
    public void ParseKey_ReadsAKeyInAnyCase_OrANumberAlone(string text, WorkItemType? type) =>
        Assert.Equal((type, 12), WorkItem.ParseKey(text));

    [Theory]
    [InlineData("")]
    [InlineData("REQ")]
    [InlineData("REQ-")]
    [InlineData("-12")]
    [InlineData("EPIC-12")]
    [InlineData("REQ-12-1")]
    [InlineData("99999999999")]
    public void ParseKey_OfAnythingElse_IsNull(string text) => Assert.Null(WorkItem.ParseKey(text));

    [Fact]
    public void ReasonToKeep_IsNull_OnlyForADraft()
    {
        Assert.Null(Requirement().ReasonToKeep);
        Assert.Null(Create(WorkItemType.Task, Requirement(), out _)!.ReasonToKeep);

        var approved = Requirement();
        approved.ApproveCurrentRevision(10, Now);
        approved.Edit(new WorkItemContent("Export all", "", "", []), 10, Now);
        Assert.Equal("REQ-12 was approved, so it is kept. Close it instead.", approved.ReasonToKeep);

        var closed = Requirement();
        closed.Transition(WorkItemStage.Closed, WorkItemResolution.WontDo, null, 10, Now);
        Assert.Equal("REQ-12 is Closed, so it is kept.", closed.ReasonToKeep);

        var clarified = Requirement();
        clarified.Transition(WorkItemStage.Clarify, null, null, 10, Now);
        Assert.StartsWith("REQ-12 is in Clarify", clarified.ReasonToKeep);

        var started = Create(WorkItemType.Task, Requirement(), out _)!;
        started.Transition(WorkItemStage.Develop, null, null, 10, Now);
        Assert.Equal("TASK-12 is in Develop, and only a task in Backlog can be deleted.", started.ReasonToKeep);
    }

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

    [Theory]
    [InlineData(WorkItemType.Requirement, RequirementOrigin.Stated)]
    [InlineData(WorkItemType.Issue, null)]
    [InlineData(WorkItemType.Task, null)]
    public void Create_MakesARequirementStated_AndGivesNoOtherItemAnOrigin(
        WorkItemType type, RequirementOrigin? expected)
    {
        var item = Create(type, type == WorkItemType.Task ? Requirement() : null, out _)!;

        Assert.Equal(expected, item.Origin);
        Assert.Empty(item.Evidence);
        Assert.Null(item.VerifiedRevisionNumber);
    }

    [Fact]
    public void CreateBaseline_MakesAnInferredRequirement_AtDone_ThatNobodyHasVerified()
    {
        RequirementEvidence[] evidence = [new("src/Export.cs", "Writes the file"), new("tests/ExportTests.cs", "")];

        var item = CreateBaseline(WorkItemType.Requirement, evidence, out var error);

        Assert.Null(error);
        Assert.Equal((1, 3, "REQ-12"), (item!.OrganizationId, item.ProjectId, item.Key));
        Assert.Equal((4, 10), (item.PriorityRank, item.ReporterUserId));
        Assert.Equal((WorkItemStage.Done, null), (item.Stage, item.Resolution));
        Assert.Equal(RequirementOrigin.Inferred, item.Origin);
        Assert.Equal(evidence, item.Evidence);
        Assert.Equal("export", item.InferenceKey);
        Assert.Equal((1, null, null),
            (item.CurrentRevisionNumber, item.ApprovedRevisionNumber, item.VerifiedRevisionNumber));
        Assert.Equal(("Export", "How"), (item.Title, item.CurrentRevision.SpecificationMarkdown));
        var baselined = Assert.Single(item.Events);
        Assert.Equal((WorkItemEventKind.Baselined, 10, Now), (baselined.Kind, baselined.UserId, baselined.AtUtc));
    }

    [Theory]
    [InlineData(WorkItemType.Issue)]
    [InlineData(WorkItemType.Task)]
    public void CreateBaseline_OfAnythingButARequirement_IsRefused(WorkItemType type)
    {
        Assert.Null(CreateBaseline(type, [new("src/Export.cs", "Writes the file")], out var error));
        Assert.Equal("Only a requirement describes what the application already does.", error);
    }

    [Fact]
    public void CreateBaseline_WithoutAPlaceItWasReadFrom_IsRefused()
    {
        foreach (var evidence in new RequirementEvidence[][] { [], [new("src/Export.cs", ""), new(" ", "Somewhere")] })
        {
            Assert.Null(CreateBaseline(WorkItemType.Requirement, evidence, out var error));
            Assert.Contains("read from", error);
        }
    }

    [Fact]
    public void ImportAgain_OfTheSameText_ChangesNothing_EvenAfterAPersonsEdit()
    {
        var item = Baseline();
        Assert.False(ImportAgain(item, "How", "Exports"));
        Assert.Equal((1, 1), (item.CurrentRevisionNumber, item.RowVersion));

        item.Edit(new WorkItemContent("Export to CSV", "Why", "As CSV", []), 11, Now);

        Assert.False(ImportAgain(item, "How", "Exports"));
        Assert.Equal(("Export to CSV", 2, 2), (item.Title, item.CurrentRevisionNumber, item.RowVersion));
    }

    [Fact]
    public void ImportAgain_OfOtherText_AddsARevision_WhereACriterionThatStaysKeepsItsId()
    {
        var item = Baseline();
        var kept = Assert.Single(item.CurrentRevision.AcceptanceCriteria);

        Assert.True(ImportAgain(item, "As CSV", "Has a header", "Exports", "Exports"));

        Assert.Equal((2, 2, null), (item.CurrentRevisionNumber, item.RowVersion, item.VerifiedRevisionNumber));
        Assert.Equal("As CSV", item.CurrentRevision.SpecificationMarkdown);
        Assert.Equal(["Has a header", "Exports", "Exports"], item.CurrentRevision.AcceptanceCriteria.Select(c => c.Text));
        Assert.Equal(kept, item.CurrentRevision.AcceptanceCriteria[1]);
        Assert.Equal(3, item.CurrentRevision.AcceptanceCriteria.Select(c => c.Id).Distinct().Count());
        Assert.False(ImportAgain(item, "As CSV", "Has a header", "Exports", "Exports"));
        Assert.True(ImportAgain(item, "How", "Exports"));
    }

    [Fact]
    public void ImportAgain_OfOtherEvidenceOnly_ReplacesIt_WithoutARevision()
    {
        var item = Baseline();
        RequirementEvidence[] evidence = [new("src/CsvExport.cs", "Moved")];

        Assert.True(item.ImportAgain(
            new WorkItemContent("Export", "Why", "How", [(null, "Exports")]), evidence, 10, Now, out var error));

        Assert.Null(error);
        Assert.Equal(evidence, item.Evidence);
        Assert.Equal((1, 2), (item.CurrentRevisionNumber, item.RowVersion));
        Assert.False(item.ImportAgain(
            new WorkItemContent("Export", "Why", "Other", []), [], 10, Now, out error));
        Assert.Contains("read from", error);
        Assert.Equal(1, item.CurrentRevisionNumber);
    }

    [Fact]
    public void ReasonToSkipImport_IsThereOnceARequirementWasVerified_AlsoWhenThatIsStale_OrIsClosed()
    {
        var confirmed = Baseline();
        Assert.Null(confirmed.ReasonToSkipImport);
        confirmed.Confirm(11, Now);
        confirmed.Edit(new WorkItemContent("Export", "", "As CSV", []), 11, Now);
        var corrected = Baseline();
        corrected.Correct(new WorkItemContent("Export", "", "As CSV", []), 11, Now);
        var closed = Baseline();
        closed.MarkNotIntended(Website, 13, 1, 11, Now, out _);

        Assert.Equal("A PM or BA has verified REQ-12.", confirmed.ReasonToSkipImport);
        Assert.Equal("A PM or BA has verified REQ-12.", corrected.ReasonToSkipImport);
        Assert.Equal("REQ-12 is closed.", closed.ReasonToSkipImport);
        Assert.All([confirmed, corrected, closed], item =>
        {
            var revision = item.CurrentRevisionNumber;
            Assert.False(item.ImportAgain(
                new WorkItemContent("Other", "", "", []), item.Evidence, 10, Now, out var error));
            Assert.Equal(item.ReasonToSkipImport, error);
            Assert.Equal(revision, item.CurrentRevisionNumber);
        });
    }

    private static bool ImportAgain(WorkItem item, string specification, params string[] criteria) => item.ImportAgain(
        new WorkItemContent("Export", "Why", specification, criteria.Select(text => ((Guid?)null, text)).ToList()),
        item.Evidence, 10, Now, out _);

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

    [Theory]
    [InlineData(WorkItemType.Requirement)]
    [InlineData(WorkItemType.Issue)]
    public void ApproveInBacklog_ApprovesTheCurrentRevision_Once_UntilALaterEdit(WorkItemType type)
    {
        var item = Create(type, null, out _)!;
        item.Edit(new WorkItemContent("Export", "", "", [(null, "Exports")]), 10, Now);

        Assert.Null(item.ApproveInBacklog(11, Now));
        Assert.Equal((2, 11), (item.ApprovedRevisionNumber, item.Events[^1].UserId));
        Assert.Equal("Revision 2 is already approved.", item.ApproveInBacklog(11, Now));

        item.Edit(new WorkItemContent("Export", "", "As CSV", [(null, "Exports")]), 10, Now);
        Assert.Null(item.ApproveInBacklog(11, Now));
        Assert.Equal(3, item.ApprovedRevisionNumber);
    }

    [Fact]
    public void ApproveInBacklog_IsRefused_WithoutACriterion_ForATask_AndInAnotherStage()
    {
        var content = new WorkItemContent("Export", "", "", [(null, "Exports")]);
        var task = Create(WorkItemType.Task, Requirement(), out _)!;
        task.Edit(content, 10, Now);
        var clarified = Requirement();
        clarified.Edit(content, 10, Now);
        clarified.Transition(WorkItemStage.Clarify, null, null, 10, Now);
        WorkItem[] items = [Requirement(), task, clarified];

        Assert.Equal(
            [
                "An item is approved once it has an acceptance criterion.",
                "Nobody approves a task.",
                "Only an item that is in Backlog is approved without a round."
            ],
            items.Select(item => item.ApproveInBacklog(11, Now)));
        Assert.All(items, item => Assert.Null(item.ApprovedRevisionNumber));
    }

    [Fact]
    public void ReasonToRefuseVerification_IsNull_OnlyForAnInferredRequirementThatIsDone()
    {
        var closed = Baseline();
        closed.MarkNotIntended(Website, 13, 1, 11, Now, out _);

        Assert.Null(Baseline().ReasonToRefuseVerification);
        Assert.All(
            [Requirement(), Create(WorkItemType.Issue, null, out _)!, closed],
            item => Assert.Equal(
                "Only an inferred requirement that is Done can be verified.", item.ReasonToRefuseVerification));
    }

    [Fact]
    public void Confirm_VerifiesTheCurrentRevision_Once_AndALaterRevisionMakesItStale()
    {
        var item = Baseline();

        Assert.Null(item.Confirm(11, Now.AddDays(1)));

        Assert.Equal((1, 2, WorkItemStage.Done), (item.VerifiedRevisionNumber, item.RowVersion, item.Stage));
        var confirmed = item.Events[^1];
        Assert.Equal((WorkItemEventKind.Confirmed, "Revision 1"), (confirmed.Kind, confirmed.Reason));
        Assert.Equal((11, Now.AddDays(1)), (confirmed.UserId, confirmed.AtUtc));
        Assert.Equal("Revision 1 is already verified.", item.Confirm(11, Now));

        item.Edit(new WorkItemContent("Export", "", "As CSV", []), 11, Now);
        Assert.Null(item.VerifiedRevisionNumber);
        Assert.Null(item.Confirm(11, Now));
        Assert.Equal(2, item.VerifiedRevisionNumber);
    }

    [Fact]
    public void Correct_AddsARevision_AndVerifiesThatOne()
    {
        var item = Baseline();

        Assert.Null(item.Correct(new WorkItemContent("Export to CSV", "", "As CSV", []), 11, Now));

        Assert.Equal((2, 2, 2), (item.CurrentRevisionNumber, item.VerifiedRevisionNumber, item.RowVersion));
        Assert.Equal(("Export to CSV", "As CSV"), (item.Title, item.CurrentRevision.SpecificationMarkdown));
        Assert.Equal(WorkItemStage.Done, item.Stage);
        Assert.Equal((WorkItemEventKind.Corrected, "Revision 2"), (item.Events[^1].Kind, item.Events[^1].Reason));
    }

    [Fact]
    public void Correct_WhenTheContentIsRefused_LeavesTheEarlierVerification()
    {
        var item = Baseline();
        item.Confirm(11, Now);

        Assert.NotNull(item.Correct(new WorkItemContent("Other", "", "", [(Guid.NewGuid(), "Unknown")]), 11, Now));

        Assert.Equal(("Export", 1, 1), (item.Title, item.CurrentRevisionNumber, item.VerifiedRevisionNumber));
        Assert.Equal(2, item.Events.Count);
    }

    [Fact]
    public void MakeVerificationStale_TakesTheVerificationAway_Once_AndNamesTheChange()
    {
        var item = Baseline();
        var change = WorkItem.Create(
            Website, WorkItemType.Requirement, 40, 5, null, new WorkItemContent("As CSV", "", "", []), 10, Now, out _)!;
        item.MakeVerificationStale(change, 11, Now);
        Assert.Single(item.Events);
        item.Confirm(11, Now);

        item.MakeVerificationStale(change, 11, Now.AddDays(1));
        item.MakeVerificationStale(change, 11, Now.AddDays(2));

        Assert.Equal((null, 1, 3, WorkItemStage.Done),
            (item.VerifiedRevisionNumber, item.CurrentRevisionNumber, item.RowVersion, item.Stage));
        Assert.Equal(3, item.Events.Count);
        var stale = item.Events[^1];
        Assert.Equal((WorkItemEventKind.VerificationStale, 11, Now.AddDays(1)), (stale.Kind, stale.UserId, stale.AtUtc));
        Assert.Equal("REQ-40 is done and changes this requirement. Revision 1 needs revising.", stale.Reason);
        Assert.NotNull(item.ReasonToSkipImport);
        Assert.Null(item.Confirm(11, Now));
    }

    [Fact]
    public void MarkNotIntended_ClosesTheRequirement_AndSplitsAnIssueWithItsTextAndEvidence()
    {
        var item = Baseline();
        item.Confirm(11, Now);

        var issue = item.MarkNotIntended(Website, 13, 2, 11, Now, out var error);

        Assert.Null(error);
        Assert.Equal((WorkItemStage.Closed, WorkItemResolution.NotIntended), (item.Stage, item.Resolution));
        Assert.Equal((null, 3), (item.VerifiedRevisionNumber, item.RowVersion));
        Assert.Equal(
            (WorkItemEventKind.NotIntended, "Split into ISS-13"), (item.Events[^1].Kind, item.Events[^1].Reason));

        Assert.Equal(("ISS-13", "Export", WorkItemStage.Backlog), (issue!.Key, issue.Title, issue.Stage));
        Assert.Equal((2, 11, null), (issue.PriorityRank, issue.ReporterUserId, issue.Origin));
        Assert.Equal(
            "The application does what REQ-12 describes, and should not.", issue.CurrentRevision.Summary);
        Assert.Equal(
            """
            Why

            How

            ## What holds now

            - Exports

            ## Where it was read from

            - `src/Export.cs`: Writes the file
            - `README.md`
            """.ReplaceLineEndings("\n"),
            issue.CurrentRevision.SpecificationMarkdown);
        Assert.Empty(issue.CurrentRevision.AcceptanceCriteria);
    }

    [Fact]
    public void VerifyingAnythingElse_IsRefused_AndChangesNothing()
    {
        var item = Requirement();

        Assert.NotNull(item.Confirm(11, Now));
        Assert.NotNull(item.Correct(new WorkItemContent("Other", "", "", []), 11, Now));
        Assert.Null(item.MarkNotIntended(Website, 13, 1, 11, Now, out var error));

        Assert.NotNull(error);
        Assert.Equal(("Export", 1, WorkItemStage.Backlog), (item.Title, item.RowVersion, item.Stage));
        Assert.Null(item.VerifiedRevisionNumber);
        Assert.Single(item.Events);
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

    [Fact]
    public void Assign_RecordsWhoWasAssigned_AndOnlyWhatChanges()
    {
        var item = Requirement();

        Assert.Null(item.Assign(MemberOf(Website, 12), 11, Now));
        Assert.Null(item.Assign(MemberOf(Website, 12), 11, Now));
        Assert.Equal(12, item.AssigneeUserId);
        Assert.Null(item.Assign(null, 11, Now));
        Assert.Null(item.Assign(null, 11, Now));

        Assert.Null(item.AssigneeUserId);
        Assert.Equal(3, item.RowVersion);
        Assert.Equal(
            [(WorkItemEventKind.Assigned, 11, 12), (WorkItemEventKind.Unassigned, 11, 12)],
            item.Events.Skip(1).Select(e => (e.Kind, e.UserId, e.AssigneeUserId!.Value)));
    }

    [Fact]
    public void Assign_ToAMemberOfAnotherProject_IsRefused()
    {
        var item = Requirement();
        var other = new Project { Id = 4, OrganizationId = 1, Name = "Other" };

        Assert.Equal(
            "Only a member of the project can be the assignee.", item.Assign(MemberOf(other, 12), 11, Now));

        Assert.Equal((null, 1), (item.AssigneeUserId, item.RowVersion));
        Assert.Single(item.Events);
    }

    [Fact]
    public void SetDueDate_RecordsTheDate_AndOnlyWhatChanges()
    {
        var item = Requirement();
        var date = new DateOnly(2027, 1, 8);

        item.SetDueDate(date, 11, Now);
        item.SetDueDate(date, 11, Now);
        Assert.Equal(date, item.DueDate);
        item.SetDueDate(null, 11, Now);

        Assert.Null(item.DueDate);
        Assert.Equal(3, item.RowVersion);
        Assert.Equal(
            [(WorkItemEventKind.DueDateChanged, "8 Jan 2027"), (WorkItemEventKind.DueDateChanged, "No due date")],
            item.Events.Skip(1).Select(e => (e.Kind, e.Reason)));
    }

    [Fact]
    public void IsOverdueOn_IsTrueFromTheDayAfterTheDueDate_UntilTheItemIsClosedOrDone()
    {
        var date = new DateOnly(2027, 1, 8);
        var item = Requirement();
        Assert.False(item.IsOverdueOn(date));
        item.SetDueDate(date, 11, Now);
        var done = Baseline();
        done.SetDueDate(date, 11, Now);

        Assert.False(item.IsOverdueOn(date));
        Assert.True(item.IsOverdueOn(date.AddDays(1)));
        Assert.False(done.IsOverdueOn(date.AddDays(1)));

        item.Transition(WorkItemStage.Closed, WorkItemResolution.WontDo, null, 11, Now);
        Assert.False(item.IsOverdueOn(date.AddDays(1)));
    }

    private static ProjectMember MemberOf(Project project, int userId) => new()
    {
        OrganizationId = project.OrganizationId,
        ProjectId = project.Id,
        UserId = userId,
        Roles = [ProjectRole.EndUser]
    };
}
