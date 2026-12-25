using System.Net;
using System.Net.Http.Json;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using ItemLinkType = Dabbler.Tracker.Shared.WorkItems.ItemLinkType;
using RequirementOrigin = Dabbler.Tracker.Shared.WorkItems.RequirementOrigin;
using WorkItemResolution = Dabbler.Tracker.Shared.WorkItems.WorkItemResolution;
using WorkItemStage = Dabbler.Tracker.Shared.WorkItems.WorkItemStage;
using WorkItemType = Dabbler.Tracker.Domain.WorkItems.WorkItemType;

namespace Dabbler.Tracker.Tests.Api;

public sealed class RequirementVerificationTests : IDisposable
{
    private readonly TrackerApiFactory _api = new();

    private string ItemsUrl => $"api/projects/{_api.ProjectA.Id}/items";

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task Confirm_VerifiesTheCurrentRevision_AndTheHistorySaysWho()
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = AddBaseline();

        var confirmed = await ReadAsync(await ConfirmAsync(pm, item));

        Assert.Equal((WorkItemStage.Done, item.RowVersion + 1), (confirmed.Stage, confirmed.RowVersion));
        Assert.Equal(1, Stored(item.Number).VerifiedRevisionNumber);
        Assert.Equal(
            [(TimelineEntryKind.Baselined, "pm", null), (TimelineEntryKind.Confirmed, "pm", "Revision 1")],
            await HistoryAsync(pm, item.Number));
    }

    [Fact]
    public async Task Correct_SavesARevision_AndVerifiesThatOne()
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = AddBaseline();

        var corrected = await ReadAsync(await CorrectAsync(pm, item));

        Assert.Equal(("Export to CSV", WorkItemStage.Done), (corrected.Title, corrected.Stage));
        Assert.Equal((2, "As CSV"),
            (corrected.CurrentRevision.RevisionNumber, corrected.CurrentRevision.SpecificationMarkdown));
        Assert.Equal(2, Stored(item.Number).VerifiedRevisionNumber);
        Assert.Equal(
            (TimelineEntryKind.Corrected, "pm", "Revision 2"), (await HistoryAsync(pm, item.Number))[^1]);
    }

    [Fact]
    public async Task Correct_WithACriterionTheRequirementDoesNotHave_Is400_AndChangesNothing()
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = AddBaseline();

        var response = await CorrectAsync(pm, item, new AcceptanceCriterionInput(Guid.NewGuid(), "Unknown"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal((1, null), (Stored(item.Number).CurrentRevisionNumber, Stored(item.Number).VerifiedRevisionNumber));
    }

    [Fact]
    public async Task AnEdit_AfterAConfirm_MakesTheVerificationStale()
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        var confirmed = await ReadAsync(await ConfirmAsync(pm, AddBaseline()));

        await ReadAsync(await pm.PutAsJsonAsync(
            $"{ItemsUrl}/{confirmed.Number}",
            new EditWorkItemRequest(confirmed.RowVersion, "Export", "", "As PDF", [])));

        Assert.Null(Stored(confirmed.Number).VerifiedRevisionNumber);
    }

    [Fact]
    public async Task AnItem_SaysItsOriginItsEvidence_AndHowFarItsVerificationIs()
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        var url = $"{ItemsUrl}/{AddBaseline().Number}";

        var item = (await pm.GetFromJsonAsync<WorkItemDto>(url))!;
        Assert.Equal(
            (RequirementOrigin.Inferred, RequirementVerification.NotYetVerified), (item.Origin, item.Verification));
        Assert.Equal([new RequirementEvidenceDto("src/Export.cs", "The writer")], item.Evidence);

        item = await ReadAsync(await pm.PostAsJsonAsync($"{url}/confirm", new VerifyRequirementRequest(item.RowVersion)));
        Assert.Equal(RequirementVerification.Verified, item.Verification);

        item = await ReadAsync(await pm.PutAsJsonAsync(
            url, new EditWorkItemRequest(item.RowVersion, "Export", "", "As PDF", [])));
        Assert.Equal(RequirementVerification.ToRevise, item.Verification);

        item = await ReadAsync(await pm.PostAsJsonAsync(
            $"{url}/not-intended", new VerifyRequirementRequest(item.RowVersion)));
        Assert.Null(item.Verification);
        Assert.Single(item.Evidence!);
        var issue = (await pm.GetFromJsonAsync<WorkItemDto>($"{ItemsUrl}/2"))!;
        Assert.Equal((null, null, null), (issue.Origin, issue.Verification, issue.Evidence));
    }

    [Fact]
    public async Task NotIntended_ClosesTheRequirement_AndSplitsALinkedIssueInBacklog()
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        var item = AddBaseline();

        var closed = await ReadAsync(await NotIntendedAsync(pm, item));

        Assert.Equal((WorkItemStage.Closed, WorkItemResolution.NotIntended), (closed.Stage, closed.Resolution));
        Assert.Equal(
            (TimelineEntryKind.NotIntended, "pm", "Split into ISS-2"), (await HistoryAsync(pm, item.Number))[^1]);
        var link = Assert.Single((await pm.GetFromJsonAsync<List<ItemLinkDto>>($"{ItemsUrl}/{item.Number}/links"))!);
        Assert.Equal((ItemLinkType.RelatesTo, false, "ISS-2"), (link.Type, link.IsFromHere, link.Key));

        var issue = (await pm.GetFromJsonAsync<WorkItemDto>($"{ItemsUrl}/2"))!;
        Assert.Equal(("Export", WorkItemStage.Backlog, 1), (issue.Title, issue.Stage, issue.PriorityRank));
        Assert.Contains("Writes a file", issue.CurrentRevision.SpecificationMarkdown);
        Assert.Contains("- `src/Export.cs`: The writer", issue.CurrentRevision.SpecificationMarkdown);
    }

    [Fact]
    public async Task AnyItemThatIsNotAnInferredRequirementAtDone_Is409_AndStaysAsItWas()
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        var closed = AddBaseline();
        await ReadAsync(await NotIntendedAsync(pm, closed));
        var stated = Add((project, number) => WorkItem.Create(
            project, WorkItemType.Requirement, number, 2, null, new WorkItemContent("Import", "", "", []),
            TrackerApiFactory.Pm, DateTime.UtcNow, out _)!);

        foreach (var item in new[] { Stored(closed.Number), stated })
        {
            foreach (var response in await TryEveryActionAsync(pm, item))
            {
                Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
                Assert.Equal(
                    "Only an inferred requirement that is Done can be verified.",
                    (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
            }

            Assert.Equal(item.RowVersion, Stored(item.Number).RowVersion);
        }

        // The requirement, the issue that was split off, and the stated one.
        Assert.Equal(3, _api.Business(db => db.WorkItems.IgnoreQueryFilters().Count()));
    }

    [Fact]
    public async Task AStaleCopy_Is409_AndChangesNothing()
    {
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        var stale = AddBaseline();
        await ReadAsync(await ConfirmAsync(pm, stale));

        var responses = await TryEveryActionAsync(pm, stale);

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Conflict, response.StatusCode));
        Assert.Equal(stale.RowVersion + 1, Stored(stale.Number).RowVersion);
        Assert.Equal(1, _api.Business(db => db.WorkItems.IgnoreQueryFilters().Count()));
    }

    [Theory]
    [InlineData(ProjectRole.Developer, HttpStatusCode.Forbidden)]
    [InlineData(ProjectRole.EndUser, HttpStatusCode.Forbidden)]
    [InlineData(null, HttpStatusCode.NotFound)]
    public async Task SomeoneWhoIsNotAPmOrBa_IsRefused(ProjectRole? role, HttpStatusCode expected)
    {
        AddMember(role);
        using var client = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        var item = AddBaseline();

        var responses = await TryEveryActionAsync(client, item);

        Assert.All(responses, response => Assert.Equal(expected, response.StatusCode));
        Assert.Equal(item.RowVersion, Stored(item.Number).RowVersion);
        Assert.Equal(1, _api.Business(db => db.WorkItems.IgnoreQueryFilters().Count()));
    }

    [Fact]
    public async Task ABa_VerifiesToo()
    {
        AddMember(ProjectRole.BA);
        using var ba = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);

        await ReadAsync(await ConfirmAsync(ba, AddBaseline()));
        await ReadAsync(await CorrectAsync(ba, AddBaseline()));
        await ReadAsync(await NotIntendedAsync(ba, AddBaseline()));
    }

    private void AddMember(ProjectRole? role) => _api.Business(db =>
    {
        if (role is { } held)
        {
            db.Add(new ProjectMember
            {
                OrganizationId = TrackerApiFactory.OrganizationA,
                ProjectId = _api.ProjectA.Id,
                UserId = TrackerApiFactory.NotOnTheProject,
                Roles = [held]
            });
        }

        return db.SaveChanges();
    });

    private WorkItem AddBaseline() => Add((project, number) => WorkItem.CreateBaseline(
        project,
        WorkItemType.Requirement,
        number,
        number,
        $"export-{number}",
        new WorkItemContent("Export", "", "Writes a file", [(null, "Exports")]),
        [new("src/Export.cs", "The writer")],
        TrackerApiFactory.Pm,
        DateTime.UtcNow,
        out _)!);

    private WorkItem Add(Func<Project, int, WorkItem> create) => _api.Business(db =>
    {
        var item = create(_api.ProjectA, db.WorkItems.IgnoreQueryFilters().Count() + 1);
        db.Add(item);
        db.SaveChanges();
        return item;
    });

    private WorkItem Stored(int number) =>
        _api.Business(db => db.WorkItems.IgnoreQueryFilters().AsNoTracking().Single(i => i.Number == number));

    private Task<HttpResponseMessage> ConfirmAsync(HttpClient client, WorkItem item) =>
        client.PostAsJsonAsync($"{ItemsUrl}/{item.Number}/confirm", new VerifyRequirementRequest(item.RowVersion));

    private Task<HttpResponseMessage> CorrectAsync(
        HttpClient client, WorkItem item, params AcceptanceCriterionInput[] criteria) =>
        client.PostAsJsonAsync(
            $"{ItemsUrl}/{item.Number}/correct",
            new EditWorkItemRequest(item.RowVersion, "Export to CSV", "", "As CSV", criteria));

    private Task<HttpResponseMessage> NotIntendedAsync(HttpClient client, WorkItem item) =>
        client.PostAsJsonAsync($"{ItemsUrl}/{item.Number}/not-intended", new VerifyRequirementRequest(item.RowVersion));

    private async Task<HttpResponseMessage[]> TryEveryActionAsync(HttpClient client, WorkItem item) =>
        [await ConfirmAsync(client, item), await CorrectAsync(client, item), await NotIntendedAsync(client, item)];

    private async Task<List<(TimelineEntryKind, string, string?)>> HistoryAsync(HttpClient client, int number) =>
        (await client.GetFromJsonAsync<List<TimelineEntryDto>>($"{ItemsUrl}/{number}/timeline"))!
            .Select(e => (e.Kind, e.UserName, e.Reason)).ToList();

    private static async Task<WorkItemDto> ReadAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<WorkItemDto>())!;
    }
}
