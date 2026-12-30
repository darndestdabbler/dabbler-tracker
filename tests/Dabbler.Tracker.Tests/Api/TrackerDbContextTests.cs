using System.Text.Json;
using Dabbler.Security.Authorization;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Attachments;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.Signing;
using Dabbler.Tracker.Domain.WorkItems;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

public sealed class TrackerDbContextTests(TrackerDbFixture fixture) : IClassFixture<TrackerDbFixture>
{
    [Theory]
    [InlineData(TrackerDbFixture.OrganizationA, "Project A")]
    [InlineData(TrackerDbFixture.OrganizationB, "Project B")]
    public async Task Projects_InOneOrganization_LeavesOutTheOthers(int organizationId, string expected)
    {
        using var db = fixture.CreateContext(organizationId);

        var project = Assert.Single(await db.Projects.ToListAsync());

        Assert.Equal(expected, project.Name);
    }

    [Theory]
    [InlineData(TrackerDbFixture.OrganizationA, 10)]
    [InlineData(TrackerDbFixture.OrganizationB, 20)]
    public async Task ProjectMembers_InOneOrganization_LeavesOutTheOthers(int organizationId, int expectedUserId)
    {
        using var db = fixture.CreateContext(organizationId);

        var member = Assert.Single(await db.ProjectMembers.ToListAsync());

        Assert.Equal(expectedUserId, member.UserId);
    }

    [Theory]
    [InlineData(TrackerDbFixture.OrganizationA, "Form A", 10)]
    [InlineData(TrackerDbFixture.OrganizationB, "Form B", 20)]
    public async Task Forms_InOneOrganization_LeaveOutTheOthers(
        int organizationId, string expectedName, int expectedUserId)
    {
        using var db = fixture.CreateContext(organizationId);

        var form = Assert.Single(await db.FormDefinitions.ToListAsync());
        var version = Assert.Single(await db.FormVersions.ToListAsync());
        var assignment = Assert.Single(await db.FormAssignments.ToListAsync());
        var link = Assert.Single(await db.FormLinks.ToListAsync());
        var response = Assert.Single(await db.FormResponses.ToListAsync());

        Assert.Equal(expectedName, form.Name);
        Assert.Equal(form.Id, version.FormDefinitionId);
        Assert.Equal(version.Id, assignment.FormVersionId);
        Assert.Equal(expectedUserId, assignment.UserId);
        Assert.Equal(assignment.Id, link.FormAssignmentId);
        Assert.Equal(assignment.Id, response.FormAssignmentId);
    }

    [Theory]
    [InlineData(TrackerDbFixture.OrganizationA, "Item A")]
    [InlineData(TrackerDbFixture.OrganizationB, "Item B")]
    public async Task WorkItems_InOneOrganization_LeaveOutTheOthers(int organizationId, string expected)
    {
        using var db = fixture.CreateContext(organizationId);

        var item = Assert.Single(await db.WorkItems.ToListAsync());
        var revision = Assert.Single(await db.WorkItemRevisions.ToListAsync());
        var created = Assert.Single(await db.WorkItemEvents.ToListAsync());

        Assert.Equal(expected, item.Title);
        Assert.Equal(item.Id, revision.WorkItemId);
        Assert.Equal((item.Id, WorkItemEventKind.Created), (created.WorkItemId, created.Kind));
        Assert.Equal("Works", Assert.Single(revision.AcceptanceCriteria).Text);
    }

    [Fact]
    public async Task WorkItems_KeepTheirOrigin_AndTheirEvidence()
    {
        using var own = new TrackerDbFixture();
        using var db = own.CreateContext(TrackerDbFixture.OrganizationA);
        RequirementEvidence[] evidence = [new("src/Export.cs", "Writes the \"file\""), new("tests/ExportTests.cs", "")];
        db.Add(WorkItem.CreateBaseline(
            own.ProjectA, WorkItemType.Requirement, 2, 2, "export", new WorkItemContent("Export", "", "", []), evidence,
            10, DateTime.UtcNow, out _)!);
        db.Add(WorkItem.Create(
            own.ProjectA, WorkItemType.Issue, 3, 1, null, new WorkItemContent("Broken", "", "", []), 10,
            DateTime.UtcNow, out _)!);
        await db.SaveChangesAsync();

        using var again = own.CreateContext(TrackerDbFixture.OrganizationA);
        var baseline = await again.WorkItems.SingleAsync(i => i.Origin == RequirementOrigin.Inferred);
        Assert.Equal((2, WorkItemStage.Done, null), (baseline.Number, baseline.Stage, baseline.VerifiedRevisionNumber));
        Assert.Equal(evidence, baseline.Evidence);
        Assert.Equal("export", baseline.InferenceKey);
        Assert.False(baseline.ImportAgain(new WorkItemContent("Export", "", "", []), evidence, 10, DateTime.UtcNow, out _));
        var issue = await again.WorkItems.SingleAsync(i => i.Number == 3);
        Assert.Null(issue.Origin);
        Assert.Empty(issue.Evidence);
    }

    [Fact]
    public async Task AnInferenceKey_IsOnceInAProject()
    {
        using var own = new TrackerDbFixture();
        using var db = own.CreateContext(TrackerDbFixture.OrganizationA);
        foreach (var number in new[] { 2, 3 })
        {
            db.Add(WorkItem.CreateBaseline(
                own.ProjectA, WorkItemType.Requirement, number, number, "export",
                new WorkItemContent("Export", "", "", []), [new("src/Export.cs", "")], 10, DateTime.UtcNow, out _)!);
        }

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Theory]
    [InlineData(TrackerDbFixture.OrganizationA, "a.form.json")]
    [InlineData(TrackerDbFixture.OrganizationB, "b.form.json")]
    public async Task Attachments_InOneOrganization_LeaveOutTheOthers(int organizationId, string expected)
    {
        using var db = fixture.CreateContext(organizationId);

        var attachment = Assert.Single(await db.Attachments.ToListAsync());

        Assert.Equal(expected, attachment.FileName);
        Assert.Equal((await db.WorkItems.SingleAsync()).Id, attachment.WorkItemId);
    }

    [Theory]
    [InlineData(TrackerDbFixture.OrganizationA, "About A")]
    [InlineData(TrackerDbFixture.OrganizationB, "About B")]
    public async Task Comments_InOneOrganization_LeaveOutTheOthers(int organizationId, string expected)
    {
        using var db = fixture.CreateContext(organizationId);

        var comment = Assert.Single(await db.Comments.ToListAsync());

        Assert.Equal(expected, comment.Text);
        Assert.Equal((await db.WorkItems.SingleAsync()).Id, comment.WorkItemId);
    }

    [Fact]
    public async Task ItemLinks_AreSeenInTheirOrganizationOnly_AndOnlyOnce()
    {
        // Its own database, because it needs a second item.
        using var own = new TrackerDbFixture();
        using var db = own.CreateContext(TrackerDbFixture.OrganizationA);
        var item = await db.WorkItems.SingleAsync();
        var other = WorkItem.Create(
            own.ProjectA, WorkItemType.Issue, 2, 1, null, new WorkItemContent("Other", "", "", []), 10,
            DateTime.UtcNow, out _)!;
        db.Add(other);
        await db.SaveChangesAsync();
        db.Add(ItemLink.Create(item, other, ItemLinkType.Blocks, 10, DateTime.UtcNow, out _)!);
        await db.SaveChangesAsync();

        using var inB = own.CreateContext(TrackerDbFixture.OrganizationB);
        using var nowhere = own.CreateContext(organizationId: null, BakedInRoles.User);
        using var admin = own.CreateContext(TrackerDbFixture.OrganizationB, BakedInRoles.SystemAdmin);
        Assert.Equal((item.Id, other.Id), (await db.ItemLinks.Select(l => new { l.SourceItemId, l.TargetItemId })
            .ToListAsync()).Select(l => (l.SourceItemId, l.TargetItemId)).Single());
        Assert.Empty(await inB.ItemLinks.ToListAsync());
        Assert.Empty(await nowhere.ItemLinks.ToListAsync());
        Assert.Single(await admin.ItemLinks.ToListAsync());

        db.Add(ItemLink.Create(item, other, ItemLinkType.Blocks, 10, DateTime.UtcNow, out _)!);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task RefinementRounds_AreSeenInTheirOrganizationOnly_WithTheirAssignments()
    {
        using var own = new TrackerDbFixture();
        using var db = own.CreateContext(TrackerDbFixture.OrganizationA);
        var opened = await OpenRoundAsync(db);
        (await db.FormAssignments.SingleAsync()).RefinementRoundId = opened.Id;
        await db.SaveChangesAsync();

        using var again = own.CreateContext(TrackerDbFixture.OrganizationA);
        using var inB = own.CreateContext(TrackerDbFixture.OrganizationB);
        using var nowhere = own.CreateContext(organizationId: null, BakedInRoles.User);
        using var admin = own.CreateContext(TrackerDbFixture.OrganizationB, BakedInRoles.SystemAdmin);
        var round = await again.RefinementRounds.Include(r => r.Assignments).SingleAsync();
        Assert.Equal((await again.WorkItemRevisions.SingleAsync()).Id, round.BaseRevisionId);
        Assert.Equal([10, 11], round.RecipientUserIds);
        Assert.Equal(own.AssignmentA.Id, Assert.Single(round.Assignments).Id);
        Assert.Empty(await inB.RefinementRounds.ToListAsync());
        Assert.Empty(await nowhere.RefinementRounds.ToListAsync());
        Assert.Single(await admin.RefinementRounds.ToListAsync());
    }

    [Fact]
    public async Task RefinementRounds_WithANumberTheItemAlreadyHas_AreRefused()
    {
        using var own = new TrackerDbFixture();
        using var db = own.CreateContext(TrackerDbFixture.OrganizationA);
        await OpenRoundAsync(db);

        await Assert.ThrowsAsync<DbUpdateException>(() => OpenRoundAsync(db));
    }

    [Fact]
    public async Task RefinementRounds_DecidedFromAStaleCopy_AreRefused()
    {
        using var own = new TrackerDbFixture();
        using var first = own.CreateContext(TrackerDbFixture.OrganizationA);
        using var second = own.CreateContext(TrackerDbFixture.OrganizationA);
        var round = await OpenRoundAsync(first);
        var stale = await second.RefinementRounds.SingleAsync();

        round.Decide(RefinementOutcome.NoChangeNeeded, 10, DateTime.UtcNow);
        await first.SaveChangesAsync();
        stale.Decide(RefinementOutcome.Abandoned, 10, DateTime.UtcNow);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task RefinementRounds_KeepTheirDraft_AndRefuseOneMadeFromAStaleCopy()
    {
        using var own = new TrackerDbFixture();
        using var first = own.CreateContext(TrackerDbFixture.OrganizationA);
        using var second = own.CreateContext(TrackerDbFixture.OrganizationA);
        var round = await OpenRoundAsync(first);
        var stale = await second.RefinementRounds.SingleAsync();

        Assert.Empty(round.SaveDraft(Draft("First")));
        await first.SaveChangesAsync();
        Assert.Empty(stale.SaveDraft(Draft("Second")));

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
        using var again = own.CreateContext(TrackerDbFixture.OrganizationA);
        Assert.Equal(Draft("First").GetRawText(), (await again.RefinementRounds.SingleAsync()).DraftDefinitionJson);
    }

    [Fact]
    public async Task RefinementRounds_WhoseFormWasSent_TakeNoDraft()
    {
        using var own = new TrackerDbFixture();
        using var db = own.CreateContext(TrackerDbFixture.OrganizationA);
        var opened = await OpenRoundAsync(db);
        (await db.FormAssignments.SingleAsync()).RefinementRoundId = opened.Id;
        await db.SaveChangesAsync();

        using var again = own.CreateContext(TrackerDbFixture.OrganizationA);
        var round = await again.RefinementRounds.Include(r => r.Assignments).SingleAsync();

        Assert.Equal(["The form of this round was already sent."], round.SaveDraft(Draft("Late")));
        Assert.Null(round.DraftDefinitionJson);
    }

    [Fact]
    public async Task RefinementRounds_AreSentOnce_WhenTwoPeopleSendAtTheSameMoment()
    {
        using var own = new TrackerDbFixture();
        using var first = own.CreateContext(TrackerDbFixture.OrganizationA);
        using var second = own.CreateContext(TrackerDbFixture.OrganizationA);
        var round = await OpenRoundAsync(first);
        round.SaveDraft(Draft("Export"));
        await first.SaveChangesAsync();
        var stale = await second.RefinementRounds.Include(r => r.Assignments).SingleAsync();
        var version = await first.FormVersions.SingleAsync();
        var before = await first.FormAssignments.CountAsync();

        Assert.Null(round.Send(await first.WorkItems.SingleAsync(), version, 10, DateTime.UtcNow));
        await first.SaveChangesAsync();
        Assert.Null(stale.Send(await second.WorkItems.SingleAsync(), version, 10, DateTime.UtcNow));

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
        using var again = own.CreateContext(TrackerDbFixture.OrganizationA);
        Assert.Equal(before + 2, await again.FormAssignments.CountAsync());
    }

    [Fact]
    public async Task RefinementRounds_KeepTheirProposal_AndNameTheRevisionItBecame_InOneSave()
    {
        using var own = new TrackerDbFixture();
        using var db = own.CreateContext(TrackerDbFixture.OrganizationA);
        var round = await OpenRoundAsync(db);
        var item = await db.WorkItems.Include(i => i.Revisions).SingleAsync();
        var criterion = item.CurrentRevision.AcceptanceCriteria[0];
        round.Propose(item, new RevisionProposal(
            1, "Look", [new(null, "New", [new(7, "q1")])], [new(criterion.Text, null, [new(7, "q2")], criterion.Id)]));

        Assert.Null(round.Approve(item, round.Proposal!.ApplyTo(item), 10, DateTime.UtcNow));
        await db.SaveChangesAsync();

        using var again = own.CreateContext(TrackerDbFixture.OrganizationA);
        var stored = await again.RefinementRounds.SingleAsync();
        Assert.Equal((1, "Look"), (stored.Proposal!.RevisionNumber, stored.Proposal.Note));
        var part = Assert.Single(stored.Proposal.Specification);
        Assert.Equal((null, "New"), (part.Before, part.After));
        Assert.Equal(new AnswerReference(7, "q1"), Assert.Single(part.Answers));
        Assert.Equal(criterion.Id, Assert.Single(stored.Proposal.AcceptanceCriteria).CriterionId);
        var revision = await again.WorkItemRevisions.SingleAsync(r => r.Id == stored.ProposedRevisionId);
        Assert.Equal((2, "New"), (revision.RevisionNumber, revision.SpecificationMarkdown));
    }

    [Fact]
    public async Task RefinementRounds_DecidedOrProposedFromACopyBeforeACorrection_AreRefused()
    {
        using var own = new TrackerDbFixture();
        using var first = own.CreateContext(TrackerDbFixture.OrganizationA);
        using var second = own.CreateContext(TrackerDbFixture.OrganizationA);
        using var third = own.CreateContext(TrackerDbFixture.OrganizationA);
        var round = await OpenRoundAsync(first);
        var toDecide = await second.RefinementRounds.SingleAsync();
        var toPropose = await third.RefinementRounds.SingleAsync();
        var item = await third.WorkItems.Include(i => i.Revisions).SingleAsync();

        Assert.Null(round.CorrectAnswers());
        await first.SaveChangesAsync();
        Assert.Null(toDecide.Decide(RefinementOutcome.NoChangeNeeded, 10, DateTime.UtcNow));
        Assert.Null(toPropose.Propose(item, new RevisionProposal(1, null, [], [])));

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => third.SaveChangesAsync());
    }

    [Fact]
    public async Task FormCorrections_AreSeenInTheirOrganizationOnly_AndOneOfTwoAtOnceIsRefused()
    {
        using var own = new TrackerDbFixture();
        using var first = own.CreateContext(TrackerDbFixture.OrganizationA);
        using var second = own.CreateContext(TrackerDbFixture.OrganizationA);
        var response = await first.FormResponses.Include(r => r.Corrections).SingleAsync();
        Assert.Null(response.Submit(Draft("Own"), DateTime.UtcNow, new Unsigned()));
        await first.SaveChangesAsync();
        var stale = await second.FormResponses.Include(r => r.Corrections).SingleAsync();

        Assert.Null(Correct(response, "First"));
        await first.SaveChangesAsync();
        Assert.Null(Correct(stale, "At once"));
        await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());
        Assert.Null(Correct(response, "Second"));
        await first.SaveChangesAsync();

        using var again = own.CreateContext(TrackerDbFixture.OrganizationA);
        var stored = await again.FormResponses.Include(r => r.Corrections).SingleAsync();
        Assert.Equal([(1, "First"), (2, "Second")], stored.Corrections.Select(c => (c.Number, c.Reason)));
        Assert.Equal(Draft("Second").GetRawText(), stored.LatestDataJson);
        Assert.Equal(Draft("Own").GetRawText(), stored.DataJson);
        using var inB = own.CreateContext(TrackerDbFixture.OrganizationB);
        Assert.Empty(await inB.FormCorrections.ToListAsync());

        static string? Correct(FormResponse response, string reason) => response.Correct(
            Draft(reason), reason, 10, "pm@example.test", DateTime.UtcNow, new Unsigned());
    }

    /// <summary>For answers whose signature does not matter.</summary>
    private sealed class Unsigned : ISignatureService
    {
        public string ActiveKeyId => "none";

        public string Sign(ReadOnlySpan<byte> data) => "";

        public bool Verify(ReadOnlySpan<byte> data, string signature, string keyId) => false;

        public SigningJwk GetActivePublicKeyJwk() => throw new NotSupportedException();

        public IReadOnlyList<SigningJwk> GetPublishedPublicKeyJwks() => [];
    }

    private static JsonElement Draft(string title) => JsonSerializer.SerializeToElement(new
    {
        formTitle = title,
        sections = new[]
        {
            new
            {
                sectionId = "questions",
                sectionType = "standard",
                fields = Enumerable.Range(1, 3).Select(
                    n => new { fieldId = $"q{n}", fieldLabel = $"Question {n}", fieldType = "text" })
            }
        }
    });

    /// <summary>Saves the first round of the organization's item, which it moves to Clarify.</summary>
    private static async Task<RefinementRound> OpenRoundAsync(TrackerDbContext db)
    {
        var item = await db.WorkItems.Include(i => i.Revisions).SingleAsync();
        item.Transition(WorkItemStage.Clarify, null, null, 10, DateTime.UtcNow);
        var round = RefinementRound.RequestClarification(item, 1, [10, 11], null, 10, DateTime.UtcNow, out _)!;
        db.Add(round);
        await db.SaveChangesAsync();
        return round;
    }

    [Fact]
    public async Task DevelopmentRuns_AreSeenInTheirOrganizationOnly_AndEachOnceForAnItem()
    {
        using var db = fixture.CreateContext(TrackerDbFixture.OrganizationA);
        var item = WorkItem.Create(
            fixture.ProjectA, WorkItemType.Issue, 40, 40, null, new WorkItemContent("Built", "", "", [(null, "Works")]),
            10, DateTime.UtcNow, out _)!;
        item.ApproveCurrentRevision(10, DateTime.UtcNow);
        item.Transition(WorkItemStage.Develop, null, "It is clear", 10, DateTime.UtcNow);
        using var transaction = await db.Database.BeginTransactionAsync();
        db.Add(item);
        await db.SaveChangesAsync();

        db.Add(Import());
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var run = await db.DevelopmentRuns.SingleAsync();
        Assert.Equal((item.Id, item.CurrentRevision.Id), (run.WorkItemId, run.WorkItemRevisionId));
        Assert.Equal([24, 25], run.SessionNumbers);
        Assert.Equal(["78dd8ee"], run.CommitShas);
        using (var other = fixture.CreateContext(TrackerDbFixture.OrganizationB))
        {
            Assert.Empty(await other.DevelopmentRuns.ToListAsync());
        }

        db.Add(Import());
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        DevelopmentRun Import() => DevelopmentRun.Import(
            item,
            item.CorrelationIdOf(item.CurrentRevision),
            new DevelopmentRunResults(
                "s24", "acme/website", [24, 25], DevelopmentRunOutcome.Passed, "Verified", "main", ["78dd8ee"], "Built"),
            10,
            DateTime.UtcNow,
            out _)!;
    }

    [Fact]
    public async Task RunEvidence_IsSeenInItsOrganizationOnly_AndEachKeyOnceForARun()
    {
        using var db = fixture.CreateContext(TrackerDbFixture.OrganizationA);
        var item = WorkItem.Create(
            fixture.ProjectA, WorkItemType.Issue, 41, 41, null, new WorkItemContent("Shown", "", "", [(null, "Works")]),
            10, DateTime.UtcNow, out _)!;
        item.ApproveCurrentRevision(10, DateTime.UtcNow);
        item.Transition(WorkItemStage.Develop, null, "It is clear", 10, DateTime.UtcNow);
        using var transaction = await db.Database.BeginTransactionAsync();
        db.Add(item);
        await db.SaveChangesAsync();
        var run = DevelopmentRun.Import(
            item,
            item.CorrelationIdOf(item.CurrentRevision),
            new DevelopmentRunResults(
                "s45", "acme/website", [45], DevelopmentRunOutcome.Passed, "Verified", "main", ["78dd8ee"], "Built"),
            10,
            DateTime.UtcNow,
            out _)!;
        db.Add(run);
        await db.SaveChangesAsync();

        db.Add(Show());
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var evidence = await db.RunEvidence.Include(e => e.Attachment).SingleAsync();
        Assert.Equal((run.Id, "list", 2), (evidence.DevelopmentRunId, evidence.Key, evidence.Order));
        Assert.Equal((item.Id, "list.gif"), (evidence.Attachment.WorkItemId, evidence.Attachment.FileName));
        using (var other = fixture.CreateContext(TrackerDbFixture.OrganizationB))
        {
            Assert.Empty(await other.RunEvidence.ToListAsync());
        }

        db.Add(Show());
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        RunEvidence Show() => RunEvidence.Record(
            run,
            item.CurrentRevision,
            new RunEvidenceDetails("list", 2, "The list", "Every row"),
            Attachment.ForWorkItem(item, "list.gif", new MemoryStream("GIF89a"u8.ToArray()), 10, DateTime.UtcNow, out _)!,
            out _)!;
    }

    [Fact]
    public async Task Deployments_AreSeenInTheirOrganizationOnly_WithTheItemsTheyCarry()
    {
        using var db = fixture.CreateContext(TrackerDbFixture.OrganizationA);
        using var transaction = await db.Database.BeginTransactionAsync();
        var item = await db.WorkItems.SingleAsync();
        foreach (var environment in Enum.GetValues<DeploymentEnvironment>())
        {
            db.Add(Deployment.Record(
                fixture.ProjectA,
                new DeploymentDetails(environment, "https://example.com", "1.4.2", "78dd8ee", DateTime.UtcNow),
                [item],
                10,
                DateTime.UtcNow,
                out _)!);
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var deployments = await db.Deployments.Include(d => d.Items).OrderBy(d => d.Id).ToListAsync();
        Assert.Equal(
            [DeploymentEnvironment.Test, DeploymentEnvironment.Production], deployments.Select(d => d.Environment));
        Assert.All(deployments, d => Assert.Equal(item.Id, Assert.Single(d.Items).Id));
        using var other = fixture.CreateContext(TrackerDbFixture.OrganizationB);
        Assert.Empty(await other.Deployments.ToListAsync());
    }

    [Fact]
    public async Task ApiTokens_AreSeenInTheirOrganizationOnly()
    {
        using var own = new TrackerDbFixture();
        using var db = own.CreateContext(TrackerDbFixture.OrganizationA);
        db.Add(new ApiToken
        {
            OrganizationId = TrackerDbFixture.OrganizationA,
            ProjectId = own.ProjectA.Id,
            Name = "dabbler",
            TokenHash = [1],
            IssuedByUserId = 10,
            IssuedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        using var inB = own.CreateContext(TrackerDbFixture.OrganizationB);
        using var nowhere = own.CreateContext(organizationId: null, BakedInRoles.User);
        using var admin = own.CreateContext(TrackerDbFixture.OrganizationB, BakedInRoles.SystemAdmin);
        Assert.Single(await db.ApiTokens.ToListAsync());
        Assert.Empty(await inB.ApiTokens.ToListAsync());
        Assert.Empty(await nowhere.ApiTokens.ToListAsync());
        Assert.Single(await admin.ApiTokens.ToListAsync());
    }

    [Fact]
    public async Task Comments_AnsweredFromAStaleCopy_AreRefused()
    {
        using var own = new TrackerDbFixture();
        using var first = own.CreateContext(TrackerDbFixture.OrganizationA);
        using var second = own.CreateContext(TrackerDbFixture.OrganizationA);
        first.Add(Comment.Create(await first.WorkItems.SingleAsync(), "Which one?", 11, 10, DateTime.UtcNow));
        await first.SaveChangesAsync();
        var question = await first.Comments.SingleAsync(c => c.AddressedToUserId == 11);
        var stale = await second.Comments.SingleAsync(c => c.AddressedToUserId == 11);

        question.Reply("This one", 11, DateTime.UtcNow, out _);
        await first.SaveChangesAsync();
        stale.Reply("That one", 11, DateTime.UtcNow, out _);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task Find_WithAnotherOrganizationsId_ReturnsNull()
    {
        using var db = fixture.CreateContext(TrackerDbFixture.OrganizationA);

        Assert.Null(await db.Projects.FindAsync(fixture.ProjectB.Id));
        Assert.Null(await db.ProjectMembers.FindAsync(fixture.MemberB.Id));
        Assert.Null(await db.FormAssignments.FindAsync(fixture.AssignmentB.Id));
    }

    [Fact]
    public async Task Queries_WithNoActiveOrganization_ReturnNothing()
    {
        using var db = fixture.CreateContext(organizationId: null, BakedInRoles.User);

        Assert.Empty(await db.Projects.ToListAsync());
        Assert.Empty(await db.ProjectMembers.ToListAsync());
        Assert.Empty(await db.FormDefinitions.ToListAsync());
        Assert.Empty(await db.FormVersions.ToListAsync());
        Assert.Empty(await db.FormAssignments.ToListAsync());
        Assert.Empty(await db.FormLinks.ToListAsync());
        Assert.Empty(await db.FormResponses.ToListAsync());
        Assert.Empty(await db.WorkItems.ToListAsync());
        Assert.Empty(await db.WorkItemRevisions.ToListAsync());
        Assert.Empty(await db.WorkItemEvents.ToListAsync());
        Assert.Empty(await db.Attachments.ToListAsync());
        Assert.Empty(await db.Comments.ToListAsync());
    }

    [Fact]
    public async Task Queries_AsSystemAdmin_ReturnEveryOrganizations()
    {
        using var db = fixture.CreateContext(TrackerDbFixture.OrganizationA, BakedInRoles.SystemAdmin);

        Assert.Equal(2, await db.Projects.CountAsync());
        Assert.Equal(2, await db.ProjectMembers.CountAsync());
        Assert.Equal(2, await db.FormDefinitions.CountAsync());
        Assert.Equal(2, await db.FormVersions.CountAsync());
        Assert.Equal(2, await db.FormAssignments.CountAsync());
        Assert.Equal(2, await db.FormLinks.CountAsync());
        Assert.Equal(2, await db.FormResponses.CountAsync());
        Assert.Equal(2, await db.WorkItems.CountAsync());
        Assert.Equal(2, await db.WorkItemRevisions.CountAsync());
        Assert.Equal(2, await db.WorkItemEvents.CountAsync());
        Assert.Equal(2, await db.Attachments.CountAsync());
        Assert.Equal(2, await db.Comments.CountAsync());
    }

    [Fact]
    public async Task FormResponses_SavedFromAStaleCopy_AreRefused()
    {
        using var answers = JsonDocument.Parse("{}");
        using var first = fixture.CreateContext(TrackerDbFixture.OrganizationA);
        using var second = fixture.CreateContext(TrackerDbFixture.OrganizationA);
        var response = await first.FormResponses.SingleAsync();
        var stale = await second.FormResponses.SingleAsync();

        response.SaveDraft(answers.RootElement, response.SavedAtUtc.AddMinutes(1));
        await first.SaveChangesAsync();
        stale.SaveDraft(answers.RootElement, stale.SavedAtUtc.AddMinutes(2));

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task WorkItems_SavedFromAStaleCopy_AreRefused()
    {
        using var first = fixture.CreateContext(TrackerDbFixture.OrganizationA);
        using var second = fixture.CreateContext(TrackerDbFixture.OrganizationA);
        var item = await first.WorkItems.SingleAsync();
        var stale = await second.WorkItems.SingleAsync();

        item.SetTags(["ui"]);
        await first.SaveChangesAsync();
        stale.SetTags(["reports"]);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task WorkItems_WithANumberTheirProjectAlreadyHas_AreRefused()
    {
        using var db = fixture.CreateContext(TrackerDbFixture.OrganizationA);

        db.Add(WorkItem.Create(
            fixture.ProjectA, WorkItemType.Issue, 1, 1, null, new WorkItemContent("Again", "", "", []), 10,
            DateTime.UtcNow, out _)!);

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task ProjectMembers_KeepEveryRole()
    {
        using var db = fixture.CreateContext(TrackerDbFixture.OrganizationA);

        var member = await db.ProjectMembers.SingleAsync();

        Assert.Equal([ProjectRole.PM, ProjectRole.Developer], member.Roles);
    }
}
