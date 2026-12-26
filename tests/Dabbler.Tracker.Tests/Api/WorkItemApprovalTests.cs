using System.Net;
using System.Net.Http.Json;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Xunit;
using ProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>Approving an item in Backlog, without a Clarify round.</summary>
public sealed class WorkItemApprovalTests : IDisposable
{
    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;

    public WorkItemApprovalTests() => _pm = _api.CreateClientFor(TrackerApiFactory.Pm);

    private string Items => $"api/projects/{_api.ProjectA.Id}/items";

    public void Dispose()
    {
        _pm.Dispose();
        _api.Dispose();
    }

    [Theory]
    [InlineData(WorkItemType.Requirement)]
    [InlineData(WorkItemType.Issue)]
    public async Task Approve_ApprovesTheCurrentRevision_AndTheHistorySaysWho(WorkItemType type)
    {
        var item = await CreateAsync(type, "Exports");
        Assert.False(item.IsApproved);

        var approved = await ReadAsync(await ApproveAsync(_pm, item));

        Assert.Equal(
            (true, WorkItemStage.Backlog, item.RowVersion + 1),
            (approved.IsApproved, approved.Stage, approved.RowVersion));
        var last = (await _pm.GetFromJsonAsync<List<TimelineEntryDto>>($"{Items}/{item.Number}/timeline"))![^1];
        Assert.Equal((TimelineEntryKind.Approved, "pm", "Revision 1"), (last.Kind, last.UserName, last.Reason));
        await AssertRefusedAsync("Revision 1 is already approved.", approved);
    }

    [Fact]
    public async Task Approve_CoversNoLaterEdit_WhichNeedsAnApprovalOfItsOwn()
    {
        var item = await ReadAsync(await ApproveAsync(_pm, await CreateAsync(WorkItemType.Issue, "Exports")));

        item = await ReadAsync(await _pm.PutAsJsonAsync($"{Items}/{item.Number}", new EditWorkItemRequest(
            item.RowVersion, "Export", "", "As CSV", [new(null, "Exports")])));

        Assert.False(item.IsApproved);
        Assert.True((await ReadAsync(await ApproveAsync(_pm, item))).IsApproved);
    }

    [Fact]
    public async Task Approve_WithoutACriterion_OfATask_OrInAnotherStage_Is409WithTheReason()
    {
        var bare = await CreateAsync(WorkItemType.Issue);
        var task = await ReadAsync(await _pm.PostAsJsonAsync(Items, new CreateWorkItemRequest(
            WorkItemType.Task, bare.Number, "Export", "", "", [new(null, "Exports")])));
        var clarified = await CreateAsync(WorkItemType.Issue, "Exports");
        clarified = await ReadAsync(await _pm.PostAsJsonAsync(
            $"{Items}/{clarified.Number}/transition",
            new TransitionWorkItemRequest(clarified.RowVersion, WorkItemStage.Clarify, null, null)));

        await AssertRefusedAsync("An item is approved once it has an acceptance criterion.", bare);
        await AssertRefusedAsync("Nobody approves a task.", task);
        await AssertRefusedAsync("Only an item that is in Backlog is approved without a round.", clarified);
    }

    [Fact]
    public async Task Approve_FromAnOutdatedRowVersion_Is409_AndApprovesNothing()
    {
        var item = await CreateAsync(WorkItemType.Issue, "Exports");
        await ReadAsync(await _pm.PutAsJsonAsync(
            $"{Items}/{item.Number}/tags", new SetWorkItemTagsRequest(item.RowVersion, ["ui"])));

        await AssertRefusedAsync("This item was changed since you opened it. Reload it to continue from there.", item);

        Assert.False((await _pm.GetFromJsonAsync<WorkItemDto>($"{Items}/{item.Number}"))!.IsApproved);
    }

    [Fact]
    public async Task Approve_IsForAPmOrBa_AndForADeveloperOnlyWhileTheyServeAsOne()
    {
        using var developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        using var ba = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        var item = await CreateAsync(WorkItemType.Issue, "Exports");
        var second = await CreateAsync(WorkItemType.Issue, "Exports");
        Assert.Equal(HttpStatusCode.Forbidden, (await ApproveAsync(developer, item)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ApproveAsync(ba, item)).StatusCode);

        _api.StaffProjectA(
            (TrackerApiFactory.Developer, ProjectRole.Developer), (TrackerApiFactory.NotOnTheProject, ProjectRole.BA));

        await ReadAsync(await ApproveAsync(developer, item));
        await ReadAsync(await ApproveAsync(ba, second));
    }

    private async Task<WorkItemDto> CreateAsync(WorkItemType type, params string[] criteria) =>
        await ReadAsync(await _pm.PostAsJsonAsync(Items, new CreateWorkItemRequest(
            type, null, "Export", "", "", criteria.Select(text => new AcceptanceCriterionInput(null, text)).ToList())));

    private Task<HttpResponseMessage> ApproveAsync(HttpClient client, WorkItemDto item) =>
        client.PostAsJsonAsync($"{Items}/{item.Number}/approve", new ApproveWorkItemRequest(item.RowVersion));

    private async Task AssertRefusedAsync(string reason, WorkItemDto item)
    {
        var response = await ApproveAsync(_pm, item);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(reason, (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
    }

    private static async Task<WorkItemDto> ReadAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<WorkItemDto>())!;
    }
}
