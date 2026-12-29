using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared.Attachments;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using WorkItemStage = Dabbler.Tracker.Shared.WorkItems.WorkItemStage;
using WorkItemType = Dabbler.Tracker.Shared.WorkItems.WorkItemType;

namespace Dabbler.Tracker.Tests.Api;

public sealed class CommentsControllerTests : IDisposable
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;
    private readonly HttpClient _pmInB;

    public CommentsControllerTests()
    {
        _pm = _api.CreateClientFor(TrackerApiFactory.Pm);
        _developer = _api.CreateClientFor(TrackerApiFactory.Developer);
        _pmInB = _api.CreateClientFor(TrackerApiFactory.PmInB);
    }

    public void Dispose()
    {
        _pm.Dispose();
        _developer.Dispose();
        _pmInB.Dispose();
        _api.Dispose();
    }

    [Fact]
    public async Task Add_KeepsTheComment_ForAnyMember_AndLeavesTheItemAsItWas()
    {
        var item = await CreateItemAsync(_pm, _api.ProjectA);
        var before = await _pm.GetStringAsync(item);

        var id = await AddAsync(_developer, item, "Looks **good**");

        var comment = Assert.Single(Stored());
        Assert.Equal((id, "Looks **good**"), (comment.Id, comment.Text));
        Assert.Equal(
            (TrackerApiFactory.OrganizationA, TrackerApiFactory.Developer), (comment.OrganizationId, comment.UserId));
        Assert.Equal(before, await _pm.GetStringAsync(item));
    }

    [Theory]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task Add_WithoutText_Is400(string? text)
    {
        var item = await CreateItemAsync(_pm, _api.ProjectA);

        AssertStatus(HttpStatusCode.BadRequest, await _pm.PostAsJsonAsync($"{item}/comments", new { text }));

        Assert.Empty(Stored());
    }

    [Fact]
    public async Task Edit_ReplacesOnesOwnText()
    {
        var item = await CreateItemAsync(_pm, _api.ProjectA);
        var id = await AddAsync(_developer, item, "Looks god");

        AssertStatus(HttpStatusCode.NoContent, await EditAsync(_developer, item, id, "Looks good"));

        var comment = Assert.Single(Stored());
        Assert.Equal("Looks good", comment.Text);
        Assert.NotNull(comment.EditedAtUtc);
    }

    [Fact]
    public async Task SomeoneElsesComment_CannotBeChanged_EvenByAPm()
    {
        var item = await CreateItemAsync(_pm, _api.ProjectA);
        var id = await AddAsync(_developer, item, "Looks good");

        AssertStatus(HttpStatusCode.Forbidden, await EditAsync(_pm, item, id, "Looks bad"));
        AssertStatus(HttpStatusCode.Forbidden, await _pm.DeleteAsync($"{item}/comments/{id}"));
        AssertStatus(HttpStatusCode.Forbidden, await AttachAsync(_pm, item, id));

        Assert.Equal("Looks good", Assert.Single(Stored()).Text);
        Assert.Empty(_api.StoredFiles());
    }

    [Fact]
    public async Task Delete_RemovesTheComment_AndItsFilesOnly()
    {
        var item = await CreateItemAsync(_pm, _api.ProjectA);
        var id = await AddAsync(_pm, item, "See the picture");
        var kept = await AddAsync(_pm, item, "And this one");
        await AttachAsync(_pm, item, id);
        var keptFile = await ReadAsync<AttachmentDto>(await AttachAsync(_pm, item, kept));
        Assert.Equal(2, _api.StoredFiles().Count);

        AssertStatus(HttpStatusCode.NoContent, await _pm.DeleteAsync($"{item}/comments/{id}"));

        Assert.Equal(kept, Assert.Single(Stored()).Id);
        Assert.Single(_api.StoredFiles());
        Assert.Equal(Png, await _pm.GetByteArrayAsync($"{item}/attachments/{keptFile.Id}"));
    }

    [Fact]
    public async Task Delete_IsRefused_WhileAPublishedFormShowsAFileOfTheComment()
    {
        var item = await CreateItemAsync(_pm, _api.ProjectA);
        var shown = await AddAsync(_developer, item, "See the picture");
        var other = await AddAsync(_developer, item, "And this one");
        var file = await ReadAsync<AttachmentDto>(await AttachAsync(_developer, item, shown));
        await AttachAsync(_developer, item, other);
        await PublishAsync(FormThatShows(file.Id));

        var refusal = await _developer.DeleteAsync($"{item}/comments/{shown}");

        AssertStatus(HttpStatusCode.Conflict, refusal);
        Assert.Equal(
            "A published form shows a file of this comment, so the comment cannot be deleted.",
            (await refusal.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
        Assert.Equal(2, _api.StoredFiles().Count);
        AssertStatus(HttpStatusCode.NoContent, await _developer.DeleteAsync($"{item}/comments/{other}"));
        Assert.Equal(Png, await _pm.GetByteArrayAsync($"{item}/attachments/{file.Id}"));
    }

    [Fact]
    public async Task Delete_IsNotRefused_WhileOnlyADraftFormShowsAFileOfTheComment()
    {
        var item = await CreateItemAsync(_pm, _api.ProjectA);
        var id = await AddAsync(_developer, item, "See the picture");
        var file = await ReadAsync<AttachmentDto>(await AttachAsync(_developer, item, id));
        var rowVersion = (await _pm.GetFromJsonAsync<WorkItemDto>(item))!.RowVersion;
        (await _pm.PostAsJsonAsync($"{item}/transition", new TransitionWorkItemRequest(
            rowVersion, WorkItemStage.Clarify, null, "Decided"))).EnsureSuccessStatusCode();
        (await _pm.PostAsJsonAsync($"{item}/rounds", new RequestClarificationRequest(
            [TrackerApiFactory.Developer], null))).EnsureSuccessStatusCode();
        (await _pm.PutAsJsonAsync(
            $"{item}/rounds/1/draft", new SubmitFormDraftRequest(FormThatShows(file.Id)))).EnsureSuccessStatusCode();

        AssertStatus(HttpStatusCode.NoContent, await _developer.DeleteAsync($"{item}/comments/{id}"));

        Assert.Empty(_api.StoredFiles());
    }

    [Fact]
    public async Task ACommentsFile_IsDownloadedFromItsItem_AndIsNotAmongTheItemsOwn()
    {
        var item = await CreateItemAsync(_pm, _api.ProjectA);
        var other = await CreateItemAsync(_pm, _api.ProjectA);
        var id = await AddAsync(_developer, item, "See the picture");

        var file = await ReadAsync<AttachmentDto>(await AttachAsync(_developer, item, id));

        Assert.Equal(Png, await _pm.GetByteArrayAsync($"{item}/attachments/{file.Id}"));
        Assert.Empty((await _pm.GetFromJsonAsync<List<AttachmentDto>>($"{item}/attachments"))!);
        AssertStatus(HttpStatusCode.NotFound, await _pm.GetAsync($"{other}/attachments/{file.Id}"));
    }

    [Fact]
    public async Task ACommentIsReached_ThroughItsOwnItemOnly()
    {
        var item = await CreateItemAsync(_pm, _api.ProjectA);
        var other = await CreateItemAsync(_pm, _api.ProjectA);
        var id = await AddAsync(_pm, item, "Looks good");

        AssertStatus(HttpStatusCode.NotFound, await EditAsync(_pm, other, id, "Moved"));
        AssertStatus(HttpStatusCode.NotFound, await _pm.DeleteAsync($"{other}/comments/{id}"));
        AssertStatus(HttpStatusCode.NotFound, await AttachAsync(_pm, other, id));
    }

    [Theory]
    [InlineData(TrackerApiFactory.PmInB)]
    [InlineData(TrackerApiFactory.NotOnTheProject)]
    public async Task Comments_AreHiddenFromOtherOrganizations_AndFromSomeoneNotOnTheProject(int userId)
    {
        using var outsider = _api.CreateClientFor(userId);
        var item = await CreateItemAsync(_pm, _api.ProjectA);
        var id = await AddAsync(_pm, item, "Looks good");
        var file = await ReadAsync<AttachmentDto>(await AttachAsync(_pm, item, id));

        AssertStatus(
            HttpStatusCode.NotFound,
            await outsider.PostAsJsonAsync($"{item}/comments", new AddCommentRequest("Hello")));
        AssertStatus(HttpStatusCode.NotFound, await EditAsync(outsider, item, id, "Changed"));
        AssertStatus(HttpStatusCode.NotFound, await outsider.DeleteAsync($"{item}/comments/{id}"));
        AssertStatus(HttpStatusCode.NotFound, await AttachAsync(outsider, item, id));
        AssertStatus(HttpStatusCode.NotFound, await outsider.GetAsync($"{item}/attachments/{file.Id}"));

        Assert.Equal("Looks good", Assert.Single(Stored()).Text);
        Assert.Single(_api.StoredFiles());
    }

    [Fact]
    public async Task AnotherOrganizationsComment_IsNotReached_ThroughAnItemOfOnesOwn()
    {
        var item = await CreateItemAsync(_pm, _api.ProjectA);
        var id = await AddAsync(_pm, item, "Looks good");
        var file = await ReadAsync<AttachmentDto>(await AttachAsync(_pm, item, id));
        var inB = await CreateItemAsync(_pmInB, _api.ProjectB);

        AssertStatus(HttpStatusCode.NotFound, await EditAsync(_pmInB, inB, id, "Changed"));
        AssertStatus(HttpStatusCode.NotFound, await _pmInB.DeleteAsync($"{inB}/comments/{id}"));
        AssertStatus(HttpStatusCode.NotFound, await _pmInB.GetAsync($"{inB}/attachments/{file.Id}"));

        Assert.Single(Stored());
        Assert.Single(_api.StoredFiles());
    }

    /// <summary>A new item of the project, as its address.</summary>
    private static async Task<string> CreateItemAsync(HttpClient client, Project project)
    {
        var items = $"api/projects/{project.Id}/items";
        var item = await ReadAsync<WorkItemDto>(await client.PostAsJsonAsync(
            items, new CreateWorkItemRequest(WorkItemType.Issue, null, "Export fails", "", "", [])));
        return $"{items}/{item.Number}";
    }

    private static async Task<int> AddAsync(HttpClient client, string item, string text) =>
        (await ReadAsync<AddedCommentDto>(
            await client.PostAsJsonAsync($"{item}/comments", new AddCommentRequest(text)))).Id;

    private static Task<HttpResponseMessage> EditAsync(HttpClient client, string item, int id, string text) =>
        client.PutAsJsonAsync($"{item}/comments/{id}", new EditCommentRequest(text));

    private static async Task<HttpResponseMessage> AttachAsync(HttpClient client, string item, int id)
    {
        using var form = new MultipartFormDataContent { { new ByteArrayContent(Png), "file", "screen.png" } };
        return await client.PostAsync($"{item}/comments/{id}/attachments", form);
    }

    private async Task PublishAsync(JsonElement definition)
    {
        var forms = $"api/projects/{_api.ProjectA.Id}/forms";
        var form = await ReadAsync<FormDto>(await _pm.PostAsJsonAsync(forms, new CreateFormRequest("Export")));
        await ReadAsync<FormVersionDto>(await _pm.PostAsJsonAsync(
            $"{forms}/{form.Id}/versions", new PublishFormVersionRequest(FormPurpose.Clarify, definition)));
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

    private static void AssertStatus(HttpStatusCode expected, HttpResponseMessage response) =>
        Assert.Equal(expected, response.StatusCode);

    private List<Comment> Stored() => _api.Business(db => db.Comments.IgnoreQueryFilters().ToList());
}
