using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Tracker.Shared.Attachments;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using ProjectRole = Dabbler.Tracker.Domain.Projects.ProjectRole;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>Deleting an item that is still a draft.</summary>
public sealed class WorkItemDeletionTests : IDisposable
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;

    public WorkItemDeletionTests()
    {
        _pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        _developer = _api.CreateClientFor(TrackerApiFactory.Developer);
    }

    private string Items => $"api/projects/{_api.ProjectA.Id}/items";

    public void Dispose()
    {
        _pm.Dispose();
        _developer.Dispose();
        _api.Dispose();
    }

    [Fact]
    public async Task Delete_RemovesADraft_WithItsCommentsItsFilesAndItsLinks_AndNothingElse()
    {
        var item = await CreateAsync(_developer);
        var other = await CreateAsync(_developer);
        foreach (var each in new[] { item, other })
        {
            await AttachAsync(Url(each));
            var question = await AddCommentAsync(each, new("Which one?", AddressedToUserId: TrackerApiFactory.Pm));
            await AddCommentAsync(each, new("The second", ReplyToCommentId: question));
            await AttachAsync($"{Url(each)}/comments/{question}");
        }
        var third = await CreateAsync(_developer);
        await LinkAsync(item, other);
        await LinkAsync(third, item);
        await LinkAsync(third, other);
        Assert.Equal(4, _api.StoredFiles().Count);
        Assert.True((await ActionsAsync(_developer, item)).CanDelete);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(_developer, item)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await _pm.GetAsync(Url(item))).StatusCode);
        Assert.Equal(2, _api.StoredFiles().Count);
        Assert.Equal((2, 2, 2, 2, 2, 1), _api.Business(db => (
            db.WorkItems.IgnoreQueryFilters().Count(),
            db.WorkItemRevisions.IgnoreQueryFilters().Count(),
            db.WorkItemEvents.IgnoreQueryFilters().Count(),
            db.Comments.IgnoreQueryFilters().Count(),
            db.Attachments.IgnoreQueryFilters().Count(),
            db.ItemLinks.IgnoreQueryFilters().Count())));
    }

    [Fact]
    public async Task Delete_OfAnApprovedItem_IsRefused_EvenAfterALaterEdit()
    {
        const string reason = "REQ-1 was approved, so it is kept. Close it instead.";
        var item = await CreateAsync(_pm);
        item = await ReadAsync<WorkItemDto>(await _pm.PostAsJsonAsync(
            $"{Url(item)}/approve", new ApproveWorkItemRequest(item.RowVersion)));
        await AssertKeptAsync(reason, item);

        item = await ReadAsync<WorkItemDto>(await _pm.PutAsJsonAsync(
            Url(item), new EditWorkItemRequest(item.RowVersion, "Export all", "", "", [])));
        await AssertKeptAsync(reason, item);
    }

    [Fact]
    public async Task Delete_OfAnItemThatLeftBacklog_IsRefused()
    {
        var item = await CreateAsync(_pm);
        item = await MoveAsync(item, WorkItemStage.Clarify);

        await AssertKeptAsync("REQ-1 is in Clarify, and only an item in Backlog can be deleted. Close it instead.", item);
    }

    [Fact]
    public async Task ATask_IsDeletedWhileItIsInBacklog_AndItsParentOnlyAfterIt()
    {
        var parent = await CreateAsync(_pm);
        var task = await CreateAsync(_pm, WorkItemType.Task, parent.Number);
        var started = await MoveAsync(await CreateAsync(_pm, WorkItemType.Task, parent.Number), WorkItemStage.Develop);

        await AssertKeptAsync("TASK-3 is in Develop, and only a task in Backlog can be deleted.", started);
        await AssertKeptAsync("REQ-1 has tasks, so it is kept.", parent);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(_pm, task)).StatusCode);
    }

    [Fact]
    public async Task Delete_OfAnItemThatADeploymentCarries_IsRefused()
    {
        var item = await CreateAsync(_pm);
        (await _pm.PostAsJsonAsync($"api/projects/{_api.ProjectA.Id}/deployments", new RecordDeploymentRequest(
            DeploymentEnvironment.Test, "https://example.com", "1.4.2", "78dd8ee", DateTimeOffset.UtcNow, [item.Number])))
            .EnsureSuccessStatusCode();

        await AssertKeptAsync("A deployment carries REQ-1, so it is kept.", item);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Delete_IsRefused_WhileAPublishedFormShowsAFile_OfTheItemOrOfAComment(bool ofAComment)
    {
        var item = await CreateAsync(_pm);
        var owner = ofAComment ? $"{Url(item)}/comments/{await AddCommentAsync(item, new("See"))}" : Url(item);
        var file = await AttachAsync(owner);
        var forms = $"api/projects/{_api.ProjectA.Id}/forms";
        var form = await ReadAsync<FormDto>(await _pm.PostAsJsonAsync(forms, new CreateFormRequest("Export")));
        await ReadAsync<FormVersionDto>(await _pm.PostAsJsonAsync(
            $"{forms}/{form.Id}/versions", new PublishFormVersionRequest(FormPurpose.Clarify, FormThatShows(file.Id))));

        await AssertKeptAsync("A published form shows a file of REQ-1, so it is kept.", item);
        Assert.Single(_api.StoredFiles());
    }

    [Fact]
    public async Task Delete_IsForTheReporterAndAPm_AndForNobodyElse()
    {
        using var ba = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        using var pmInB = _api.CreateClientFor(TrackerApiFactory.PmInB);
        var pms = await CreateAsync(_pm);
        var developers = await CreateAsync(_developer);
        Assert.Equal(HttpStatusCode.NotFound, (await DeleteAsync(ba, pms)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await DeleteAsync(pmInB, pms)).StatusCode);
        _api.StaffProjectA(
            (TrackerApiFactory.Pm, ProjectRole.PM),
            (TrackerApiFactory.Developer, ProjectRole.Developer),
            (TrackerApiFactory.NotOnTheProject, ProjectRole.BA));

        Assert.Equal(HttpStatusCode.Forbidden, (await DeleteAsync(_developer, pms)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await DeleteAsync(ba, pms)).StatusCode);
        Assert.False((await ActionsAsync(ba, pms)).CanDelete);
        Assert.True((await ActionsAsync(_pm, developers)).CanDelete);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(_pm, developers)).StatusCode);
    }

    [Fact]
    public async Task Delete_FromAnOutdatedRowVersion_Is409()
    {
        var item = await CreateAsync(_pm);
        await ReadAsync<WorkItemDto>(await _pm.PutAsJsonAsync(
            $"{Url(item)}/tags", new SetWorkItemTagsRequest(item.RowVersion, ["ui"])));

        Assert.Equal(HttpStatusCode.Conflict, (await DeleteAsync(_pm, item)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _pm.GetAsync(Url(item))).StatusCode);
    }

    private string Url(WorkItemDto item) => $"{Items}/{item.Number}";

    private async Task<WorkItemDto> CreateAsync(
        HttpClient client, WorkItemType type = WorkItemType.Requirement, int? parentNumber = null) =>
        await ReadAsync<WorkItemDto>(await client.PostAsJsonAsync(
            Items, new CreateWorkItemRequest(type, parentNumber, "Export", "", "", [new(null, "Exports")])));

    private async Task<WorkItemDto> MoveAsync(WorkItemDto item, WorkItemStage to) =>
        await ReadAsync<WorkItemDto>(await _pm.PostAsJsonAsync(
            $"{Url(item)}/transition", new TransitionWorkItemRequest(item.RowVersion, to, null, null)));

    private Task<HttpResponseMessage> DeleteAsync(HttpClient client, WorkItemDto item) =>
        client.DeleteAsync($"{Url(item)}?rowVersion={item.RowVersion}");

    private async Task<WorkItemActionsDto> ActionsAsync(HttpClient client, WorkItemDto item) =>
        (await client.GetFromJsonAsync<WorkItemActionsDto>($"{Url(item)}/actions"))!;

    private async Task<int> AddCommentAsync(WorkItemDto item, AddCommentRequest request) =>
        (await ReadAsync<AddedCommentDto>(await _pm.PostAsJsonAsync($"{Url(item)}/comments", request))).Id;

    private async Task LinkAsync(WorkItemDto from, WorkItemDto to) => (await _pm.PostAsJsonAsync(
        $"{Url(from)}/links", new AddItemLinkRequest(ItemLinkType.Blocks, to.Number))).EnsureSuccessStatusCode();

    private async Task<AttachmentDto> AttachAsync(string owner)
    {
        using var form = new MultipartFormDataContent { { new ByteArrayContent(Png), "file", "screen.png" } };
        return await ReadAsync<AttachmentDto>(await _pm.PostAsync($"{owner}/attachments", form));
    }

    /// <summary>The item, as it is now, is not deleted, and its actions do not offer that.</summary>
    private async Task AssertKeptAsync(string reason, WorkItemDto item)
    {
        Assert.False((await ActionsAsync(_pm, item)).CanDelete);
        var response = await DeleteAsync(_pm, item);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(reason, (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
        Assert.Equal(HttpStatusCode.OK, (await _pm.GetAsync(Url(item))).StatusCode);
    }

    /// <summary>A form whose walkthrough shows the image.</summary>
    private static JsonElement FormThatShows(int attachmentId) => JsonElement.Parse($$"""
        {
          "formTitle": "Export",
          "sections": [ { "sectionId": "main", "sectionType": "standard", "fields": [
            { "fieldId": "tour", "fieldLabel": "How it works", "fieldType": "walkthrough", "steps": [
              { "stepId": "s1", "title": "The list", "image": { "src": "attachment:{{attachmentId}}", "alt": "The list" } } ] },
            { "fieldId": "q1", "fieldLabel": "Question 1?", "fieldType": "text" },
            { "fieldId": "q2", "fieldLabel": "Question 2?", "fieldType": "text" },
            { "fieldId": "q3", "fieldLabel": "Question 3?", "fieldType": "text" } ] } ]
        }
        """);

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
