using System.Net;
using System.Net.Http.Json;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Shared.WorkItems;
using Business = Dabbler.Tracker.Domain.WorkItems;
using BuildToTest = Dabbler.Tracker.Domain.WorkItems.BuildToTest;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

public sealed class WorkItemTransitionsTests : IDisposable
{
    private readonly TrackerApiFactory _api = new();

    private string ItemsUrl => $"api/projects/{_api.ProjectA.Id}/items";

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task Transition_MovesTheItem_AndTheHistorySaysWhoWhenAndWhy()
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        using var developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        var before = DateTime.UtcNow;
        var item = await CreateAsync(developer, criteria: "Exports");

        item = await ReadAsync(await MoveAsync(pm, item, WorkItemStage.Clarify, "Asked for often"));
        Assert.Equal(WorkItemStage.Clarify, item.Stage);
        _api.Business(db =>
        {
            db.WorkItems.IgnoreQueryFilters().Single().ApproveCurrentRevision(TrackerApiFactory.Pm, DateTime.UtcNow);
            return db.SaveChanges();
        });
        item = (await pm.GetFromJsonAsync<WorkItemDto>(Url(item)))!;
        item = await ReadAsync(await MoveAsync(developer, item, WorkItemStage.Develop));
        item = await ReadAsync(await MoveAsync(developer, item, WorkItemStage.Clarify, "A gap"));

        // Every member reads the history.
        var events = await EventsAsync(developer, item);
        Assert.Equal(
            [
                (TimelineEntryKind.Created, TrackerApiFactory.Developer, null, null, null),
                (TimelineEntryKind.Transitioned, TrackerApiFactory.Pm, "Asked for often",
                    WorkItemStage.Backlog, WorkItemStage.Clarify),
                (TimelineEntryKind.Approved, TrackerApiFactory.Pm, "Revision 1", null, null),
                (TimelineEntryKind.Transitioned, TrackerApiFactory.Developer, null,
                    WorkItemStage.Clarify, WorkItemStage.Develop),
                (TimelineEntryKind.Transitioned, TrackerApiFactory.Developer, "A gap",
                    WorkItemStage.Develop, WorkItemStage.Clarify)
            ],
            events.Select(e => (e.Kind, e.UserId, e.Reason, e.FromStage, e.ToStage)));
        Assert.Equal(["developer", "pm", "pm", "developer", "developer"], events.Select(e => e.UserName));
        Assert.All(events, e => Assert.InRange(e.AtUtc, before, DateTime.UtcNow));
    }

    [Fact]
    public async Task TheHistory_StillNamesSomeoneWhoHasLeftTheProject()
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        using var developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        var item = await CreateAsync(developer);
        _api.Business(db => db.ProjectMembers.IgnoreQueryFilters()
            .Where(m => m.UserId == TrackerApiFactory.Developer).ExecuteDelete());

        Assert.Equal("developer", Assert.Single(await EventsAsync(pm, item)).UserName);
    }

    [Fact]
    public async Task Transition_ToClosed_KeepsTheResolution_AndIsTheItemsLastMove()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = await CreateAsync(client);

        item = await ReadAsync(await client.PostAsJsonAsync(
            Url(item, "transition"),
            new TransitionWorkItemRequest(item.RowVersion, WorkItemStage.Closed, WorkItemResolution.WontDo, null)));

        Assert.Equal((WorkItemStage.Closed, WorkItemResolution.WontDo), (item.Stage, item.Resolution));
        await AssertRefusedAsync(
            "REQ-1 cannot go from Closed to Clarify.", await MoveAsync(client, item, WorkItemStage.Clarify));
    }

    [Fact]
    public async Task Transition_ThatThePipelineRefuses_Is409WithTheReason_AndChangesNothing()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = await CreateAsync(client);

        await AssertRefusedAsync(
            "REQ-1 cannot go from Backlog to Done.", await MoveAsync(client, item, WorkItemStage.Done));
        await AssertRefusedAsync(
            "Closing an item needs a resolution.", await MoveAsync(client, item, WorkItemStage.Closed));
        await AssertRefusedAsync(
            "Only an item whose current revision has approved acceptance criteria can skip Clarify.",
            await MoveAsync(client, item, WorkItemStage.Develop, "Clear bug"));

        var stored = await client.GetFromJsonAsync<WorkItemDto>(Url(item));
        Assert.Equal((WorkItemStage.Backlog, item.RowVersion), (stored!.Stage, stored.RowVersion));
        Assert.Single(await EventsAsync(client, item));
    }

    [Fact]
    public async Task Transition_OnTheFastTrack_TakesAnApprovedItemStraightToDevelop()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = await CreateAsync(client, criteria: "Exports");
        item = await ReadAsync(await ApproveAsync(client, item));

        await AssertRefusedAsync(
            "Skipping Clarify needs a reason.", await MoveAsync(client, item, WorkItemStage.Develop));
        item = await ReadAsync(await MoveAsync(client, item, WorkItemStage.Develop, "Clear bug"));

        Assert.Equal(WorkItemStage.Develop, item.Stage);
    }

    [Fact]
    public async Task Transition_ByTheOnlyDeveloper_NeedsNobodyElse_UntilThereIsAPm()
    {
        _api.StaffProjectA((TrackerApiFactory.Developer, ProjectRole.Developer));
        using var client = _api.CreateClientFor(TrackerApiFactory.Developer);
        var item = await CreateAsync(client);

        item = await ReadAsync(await MoveAsync(client, item, WorkItemStage.Clarify));
        item = await ReadAsync(await FlagAsync(client, item, "defer", "Next year"));
        item = await ReadAsync(await UnflagAsync(client, item, "resume"));

        _api.StaffProjectA(
            (TrackerApiFactory.Developer, ProjectRole.Developer), (TrackerApiFactory.Pm, ProjectRole.PM));
        Assert.Equal(HttpStatusCode.Forbidden, (await FlagAsync(client, item, "defer", "Next year")).StatusCode);
    }

    [Fact]
    public async Task Transition_WithoutAPm_IsForTheBaAndTheDeveloper()
    {
        _api.StaffProjectA(
            (TrackerApiFactory.Developer, ProjectRole.Developer),
            (TrackerApiFactory.Pm, ProjectRole.BA),
            (TrackerApiFactory.NotOnTheProject, ProjectRole.EndUser));
        using var endUser = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        var item = await CreateAsync(endUser);

        Assert.Equal(HttpStatusCode.Forbidden, (await MoveAsync(endUser, item, WorkItemStage.Clarify)).StatusCode);
        foreach (var userId in new[] { TrackerApiFactory.Developer, TrackerApiFactory.Pm })
        {
            using var client = _api.CreateClientFor(userId);
            await ReadAsync(await MoveAsync(client, await CreateAsync(endUser), WorkItemStage.Clarify));
        }
    }

    [Fact]
    public async Task Transition_ThroughTheGates_NeedsARunOfTheApprovedRevision_TheItemsDeployments_AndAnAcceptedTest()
    {
        const string noRun =
            "No development run of the approved revision has passed, with commits, since the item last went to Develop.";
        const string noTest = "No test deployment carries the item since it last went to Develop.";
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = await CreateAsync(client, criteria: "Exports");
        var other = await CreateAsync(client);
        await ReadAsync(await client.PutAsJsonAsync(
            Url(item), new EditWorkItemRequest(item.RowVersion, "Export", "", "As CSV", [new(null, "Exports")])));
        _api.Business(db =>
        {
            db.WorkItems.IgnoreQueryFilters().Single(i => i.Number == item.Number)
                .ApproveCurrentRevision(TrackerApiFactory.Pm, DateTime.UtcNow);
            return db.SaveChanges();
        });
        await GoAsync(WorkItemStage.Develop, "Clear bug");

        // Neither a run of an older revision nor another item's deployment is enough.
        await ImportAsync("s25-a", revisionNumber: 1);
        await DeployAsync(DeploymentEnvironment.Test, other);
        await AssertRefusedAsync($"{noRun} {noTest}", await MoveAsync(client, item, WorkItemStage.Verify));

        await ImportAsync("s25-b", revisionNumber: 2);
        await AssertRefusedAsync(noTest, await MoveAsync(client, item, WorkItemStage.Verify));
        await DeployAsync(DeploymentEnvironment.Test, item, other);
        await GoAsync(WorkItemStage.Verify);

        // Sent back, it starts again.
        await GoAsync(WorkItemStage.Develop, "It fails");
        await AssertRefusedAsync($"{noRun} {noTest}", await MoveAsync(client, item, WorkItemStage.Verify));
        await ImportAsync("s25-c", revisionNumber: 2);
        await DeployAsync(DeploymentEnvironment.Test, item);
        await GoAsync(WorkItemStage.Verify);

        const string notTested = "Nobody was asked to test build 1.4.2, the latest test deployment.";
        await AssertRefusedAsync(notTested, await MoveAsync(client, item, WorkItemStage.Deploy));
        (await client.PostAsJsonAsync(Url(item, "testing-rounds"), new RequestTestingRequest([TrackerApiFactory.Pm])))
            .EnsureSuccessStatusCode();
        await AssertRefusedAsync(
            "A testing round of build 1.4.2 is not signed off as accepted.",
            await MoveAsync(client, item, WorkItemStage.Deploy));
        AcceptTest();
        await GoAsync(WorkItemStage.Deploy);
        await AssertRefusedAsync(
            "No production deployment carries the item since it last went to Develop.",
            await MoveAsync(client, item, WorkItemStage.Done));
        await DeployAsync(DeploymentEnvironment.Production, item);
        await GoAsync(WorkItemStage.Done);

        async Task GoAsync(WorkItemStage to, string? reason = null)
        {
            item = (await client.GetFromJsonAsync<WorkItemDto>(Url(item)))!;
            item = await ReadAsync(await MoveAsync(client, item, to, reason));
            Assert.Equal(to, item.Stage);
        }

        // SignOffTests has the action that does this from the answers.
        void AcceptTest() => _api.Business(db =>
        {
            var round = db.RefinementRounds.IgnoreQueryFilters().Include(r => r.Assignments).Single();
            var build = new BuildToTest(
                db.WorkItemRevisions.IgnoreQueryFilters().Single(r => r.Id == round.BaseRevisionId),
                db.DevelopmentRuns.IgnoreQueryFilters().First(),
                db.Deployments.IgnoreQueryFilters().Single(d => d.Id == round.DeploymentId));
            Assert.Null(round.SignOff(build, isAccepted: true, TrackerApiFactory.Pm, DateTime.UtcNow));
            return db.SaveChanges();
        });

        async Task ImportAsync(string runId, int revisionNumber) => (await client.PostAsJsonAsync(
            Url(item, "development-runs"),
            new ImportDevelopmentRunRequest(
                $"p{_api.ProjectA.Id}-{item.Key}-r{revisionNumber}", runId, "acme/website", [25],
                DevelopmentRunOutcome.Passed, "Verified", "main", ["78dd8ee"], "Exports CSV")))
            .EnsureSuccessStatusCode();

        async Task DeployAsync(DeploymentEnvironment environment, params WorkItemDto[] items) =>
            (await client.PostAsJsonAsync(
                $"api/projects/{_api.ProjectA.Id}/deployments",
                new RecordDeploymentRequest(
                    environment, "https://example.com", "1.4.2", "78dd8ee", DateTimeOffset.UtcNow,
                    items.Select(i => i.Number).ToList())))
                .EnsureSuccessStatusCode();
    }

    [Theory]
    [InlineData(ItemLinkType.Changes, true)]
    [InlineData(ItemLinkType.Against, false)]
    [InlineData(ItemLinkType.RelatesTo, false)]
    public async Task Transition_ToDone_MakesTheVerificationStale_OfWhatTheItemChanges_Only(
        ItemLinkType type, bool isStale)
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        AddVerifiedBaselines(2);
        var source = await ReadAsync(await client.PostAsJsonAsync(ItemsUrl, new CreateWorkItemRequest(
            type == ItemLinkType.Against ? WorkItemType.Issue : WorkItemType.Requirement,
            null, "Export as CSV", "", "", [new(null, "Exports")])));
        (await client.PostAsJsonAsync(Url(source, "links"), new AddItemLinkRequest(type, 1))).EnsureSuccessStatusCode();

        // The gates between Develop and Deploy have a test of their own.
        _api.Business(db =>
        {
            db.WorkItems.IgnoreQueryFilters().Single(i => i.Number == source.Number)
                .ApproveCurrentRevision(TrackerApiFactory.Pm, DateTime.UtcNow);
            return db.SaveChanges();
        });
        source = (await client.GetFromJsonAsync<WorkItemDto>(Url(source)))!;
        source = await ReadAsync(await MoveAsync(client, source, WorkItemStage.Develop, "Clear"));
        _api.Business(db => db.WorkItems.IgnoreQueryFilters().Where(i => i.Number == source.Number)
            .ExecuteUpdate(set => set.SetProperty(i => i.Stage, Business.WorkItemStage.Deploy)));
        Assert.Equal(HttpStatusCode.Conflict, (await MoveAsync(client, source, WorkItemStage.Done)).StatusCode);
        Assert.Equal([1, 1], Verified());
        (await client.PostAsJsonAsync(
            $"api/projects/{_api.ProjectA.Id}/deployments",
            new RecordDeploymentRequest(
                DeploymentEnvironment.Production, "https://example.com", "1.4.2", "78dd8ee", DateTimeOffset.UtcNow,
                [source.Number]))).EnsureSuccessStatusCode();

        source = await ReadAsync(await MoveAsync(client, source, WorkItemStage.Done));

        Assert.Equal(WorkItemStage.Done, source.Stage);
        Assert.Equal([isStale ? null : 1, 1], Verified());
        var last = (await client.GetFromJsonAsync<List<TimelineEntryDto>>($"{ItemsUrl}/1/timeline"))![^1];
        Assert.Equal(
            isStale
                ? (TimelineEntryKind.VerificationStale,
                    $"{source.Key} is done and changes this requirement. Revision 1 needs revising.")
                : (TimelineEntryKind.Confirmed, "Revision 1"),
            (last.Kind, last.Reason));

        List<int?> Verified() => _api.Business(db => db.WorkItems.IgnoreQueryFilters()
            .Where(i => i.Number <= 2).OrderBy(i => i.Number).Select(i => i.VerifiedRevisionNumber).ToList());
    }

    private void AddVerifiedBaselines(int count) => _api.Business(db =>
    {
        for (var number = 1; number <= count; number++)
        {
            var item = Business.WorkItem.CreateBaseline(
                _api.ProjectA, Business.WorkItemType.Requirement, number, number, $"export-{number}",
                new Business.WorkItemContent("Export", "", "", []),
                [new("src/Export.cs", "")], TrackerApiFactory.Pm, DateTime.UtcNow, out _)!;
            item.Confirm(TrackerApiFactory.Pm, DateTime.UtcNow);
            db.Add(item);
        }

        return db.SaveChanges();
    });

    [Fact]
    public async Task Defer_KeepsTheItemInItsStage_UntilResume()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = await CreateAsync(client);

        item = await ReadAsync(await FlagAsync(client, item, "defer", "Next year"));
        Assert.Equal(("Next year", WorkItemStage.Backlog), (item.DeferredReason, item.Stage));
        await AssertRefusedAsync(
            "The item is deferred. Resume it before moving it to another stage.",
            await MoveAsync(client, item, WorkItemStage.Clarify));

        item = await ReadAsync(await UnflagAsync(client, item, "resume", "It is next year"));
        Assert.Null(item.DeferredReason);
        await AssertRefusedAsync("The item is not deferred.", await UnflagAsync(client, item, "resume"));
        await ReadAsync(await MoveAsync(client, item, WorkItemStage.Clarify));
        Assert.Equal(
            [
                (TimelineEntryKind.Created, null),
                (TimelineEntryKind.Deferred, "Next year"),
                (TimelineEntryKind.Resumed, "It is next year"),
                (TimelineEntryKind.Transitioned, null)
            ],
            (await EventsAsync(client, item)).Select(e => (e.Kind, e.Reason)));
    }

    [Fact]
    public async Task Block_FlagsTheItem_UntilUnblock()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Developer);
        var item = await CreateAsync(client);

        item = await ReadAsync(await FlagAsync(client, item, "block", "Waiting for a key"));
        Assert.Equal("Waiting for a key", item.BlockedReason);
        await AssertRefusedAsync("The item is already blocked.", await FlagAsync(client, item, "block", "Again"));

        item = await ReadAsync(await UnflagAsync(client, item, "unblock"));
        Assert.Null(item.BlockedReason);
        Assert.Equal(
            [TimelineEntryKind.Created, TimelineEntryKind.Blocked, TimelineEntryKind.Unblocked],
            (await EventsAsync(client, item)).Select(e => e.Kind));
    }

    [Fact]
    public async Task InvalidInput_Is400()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = await CreateAsync(client);
        var tooLong = new string('a', 1001);

        HttpResponseMessage[] responses =
        [
            await client.PostAsJsonAsync(Url(item, "transition"), new { item.RowVersion }),
            await client.PostAsJsonAsync(Url(item, "transition"), new { item.RowVersion, To = "Refine" }),
            await MoveAsync(client, item, WorkItemStage.Clarify, tooLong),
            await FlagAsync(client, item, "defer", " "),
            await FlagAsync(client, item, "block", " "),
            await FlagAsync(client, item, "defer", tooLong)
        ];

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode));
        Assert.Single(await EventsAsync(client, item));
    }

    [Fact]
    public async Task EveryAction_FromAStaleRowVersion_Is409_AndChangesNothing()
    {
        using var client = _api.CreateClientFor(TrackerApiFactory.Pm);
        var stale = await CreateAsync(client);
        await ReadAsync(await MoveAsync(client, stale, WorkItemStage.Clarify));

        var responses = await TryEveryActionAsync(client, stale);

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Conflict, response.StatusCode));
        Assert.Equal(2, (await EventsAsync(client, stale)).Count);
    }

    [Theory]
    [InlineData(TrackerApiFactory.NotOnTheProject)]
    [InlineData(TrackerApiFactory.PmInB)]
    public async Task EveryAction_ForSomeoneNotOnTheProject_Is404(int userId)
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = await CreateAsync(pm);
        using var client = _api.CreateClientFor(userId);

        var responses = await TryEveryActionAsync(client, item);

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Url(item, "timeline"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Url(item, "actions"))).StatusCode);
        Assert.Single(await EventsAsync(pm, item));
    }

    [Fact]
    public async Task ADeveloper_CannotTakeUp_Close_DeferOrResume_AndABaCan()
    {
        AddMember(TrackerApiFactory.NotOnTheProject, ProjectRole.BA);
        using var ba = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        using var developer = _api.CreateClientFor(TrackerApiFactory.Developer);

        // Reporting an item gives no say in where it goes.
        var item = await CreateAsync(developer);
        HttpResponseMessage[] refused =
        [
            await MoveAsync(developer, item, WorkItemStage.Clarify),
            await developer.PostAsJsonAsync(Url(item, "transition"), new TransitionWorkItemRequest(
                item.RowVersion, WorkItemStage.Closed, WorkItemResolution.Rejected, null)),
            await FlagAsync(developer, item, "defer", "Later"),
            await UnflagAsync(developer, item, "resume")
        ];
        Assert.All(refused, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));

        item = await ReadAsync(await FlagAsync(ba, item, "defer", "Later"));
        item = await ReadAsync(await UnflagAsync(ba, item, "resume"));
        await ReadAsync(await MoveAsync(ba, item, WorkItemStage.Clarify));
    }

    [Fact]
    public async Task Actions_AreWhatTheCallersRolesAllow_OnTheItemAsItIs()
    {
        AddMember(TrackerApiFactory.NotOnTheProject, ProjectRole.EndUser);
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        using var developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        using var reporter = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        var item = await CreateAsync(reporter);

        await AssertActionsAsync(pm, "edit block defer | Clarify, Develop with a reason, Closed");
        await AssertActionsAsync(developer, "block |");
        await AssertActionsAsync(reporter, "edit |");

        item = await ReadAsync(await MoveAsync(pm, item, WorkItemStage.Clarify));
        await AssertActionsAsync(developer, "block | Develop");

        item = await ReadAsync(await FlagAsync(pm, item, "block", "No key"));
        item = await ReadAsync(await FlagAsync(pm, item, "defer", "Next year"));
        await AssertActionsAsync(pm, "edit unblock resume |");
        await AssertActionsAsync(developer, "unblock |");

        item = await ReadAsync(await UnflagAsync(pm, item, "unblock"));
        item = await ReadAsync(await UnflagAsync(pm, item, "resume"));
        await ReadAsync(await pm.PostAsJsonAsync(Url(item, "transition"), new TransitionWorkItemRequest(
            item.RowVersion, WorkItemStage.Closed, WorkItemResolution.WontDo, null)));
        await AssertActionsAsync(pm, "edit |");

        async Task AssertActionsAsync(HttpClient client, string expected)
        {
            var actions = (await client.GetFromJsonAsync<WorkItemActionsDto>(Url(item, "actions")))!;
            (bool Can, string Name)[] flags =
            [
                (actions.CanEdit, "edit"), (actions.CanBlock, "block"), (actions.CanUnblock, "unblock"),
                (actions.CanDefer, "defer"), (actions.CanResume, "resume")
            ];
            var moves = actions.Moves.Select(move => move.To + (move.NeedsReason ? " with a reason" : ""));
            Assert.Equal(
                expected,
                $"{string.Join(' ', flags.Where(f => f.Can).Select(f => f.Name))} | {string.Join(", ", moves)}".TrimEnd());
        }
    }

    [Fact]
    public async Task AnEndUser_ReadsTheHistory_AndMovesOrFlagsNothing()
    {
        AddMember(TrackerApiFactory.NotOnTheProject, ProjectRole.EndUser);
        using var endUser = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        var item = await CreateAsync(endUser);

        var responses = await TryEveryActionAsync(endUser, item);

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        Assert.Single(await EventsAsync(endUser, item));
    }

    private void AddMember(int userId, ProjectRole role) => _api.Business(db =>
    {
        db.Add(new ProjectMember
        {
            OrganizationId = TrackerApiFactory.OrganizationA,
            ProjectId = _api.ProjectA.Id,
            UserId = userId,
            Roles = [role]
        });
        return db.SaveChanges();
    });

    private string Url(WorkItemDto item, string? action = null) =>
        $"{ItemsUrl}/{item.Number}" + (action is null ? "" : $"/{action}");

    private async Task<WorkItemDto> CreateAsync(HttpClient client, params string[] criteria) =>
        await ReadAsync(await client.PostAsJsonAsync(ItemsUrl, new CreateWorkItemRequest(
            WorkItemType.Requirement,
            null,
            "Export",
            "",
            "",
            criteria.Select(text => new AcceptanceCriterionInput(null, text)).ToList())));

    private Task<HttpResponseMessage> ApproveAsync(HttpClient client, WorkItemDto item) =>
        client.PostAsJsonAsync(Url(item, "approve"), new ApproveWorkItemRequest(item.RowVersion));

    private Task<HttpResponseMessage> MoveAsync(
        HttpClient client, WorkItemDto item, WorkItemStage to, string? reason = null) =>
        client.PostAsJsonAsync(
            Url(item, "transition"), new TransitionWorkItemRequest(item.RowVersion, to, null, reason));

    private Task<HttpResponseMessage> FlagAsync(HttpClient client, WorkItemDto item, string action, string reason) =>
        client.PostAsJsonAsync(Url(item, action), new FlagWorkItemRequest(item.RowVersion, reason));

    private Task<HttpResponseMessage> UnflagAsync(
        HttpClient client, WorkItemDto item, string action, string? reason = null) =>
        client.PostAsJsonAsync(Url(item, action), new UnflagWorkItemRequest(item.RowVersion, reason));

    private async Task<HttpResponseMessage[]> TryEveryActionAsync(HttpClient client, WorkItemDto item) =>
    [
        await ApproveAsync(client, item),
        await MoveAsync(client, item, WorkItemStage.Clarify),
        await FlagAsync(client, item, "block", "Stuck"),
        await UnflagAsync(client, item, "unblock"),
        await FlagAsync(client, item, "defer", "Later"),
        await UnflagAsync(client, item, "resume")
    ];

    private async Task<List<TimelineEntryDto>> EventsAsync(HttpClient client, WorkItemDto item) =>
        (await client.GetFromJsonAsync<List<TimelineEntryDto>>(Url(item, "timeline")))!;

    private static async Task<WorkItemDto> ReadAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<WorkItemDto>())!;
    }

    private static async Task AssertRefusedAsync(string reason, HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(reason, (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
    }
}
