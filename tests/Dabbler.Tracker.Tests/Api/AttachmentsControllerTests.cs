using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Dabbler.Tracker.Api.Attachments;
using Dabbler.Tracker.Domain.Attachments;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Attachments;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

public sealed class AttachmentsControllerTests : IDisposable
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private static readonly byte[] Webm = [0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x82, 0x84, .. "webm"u8];

    private readonly TrackerApiFactory _api = new();
    private readonly HttpClient _pm;
    private readonly HttpClient _developer;
    private readonly HttpClient _pmInB;

    public AttachmentsControllerTests()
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
    public async Task AddToItem_StoresTheFile_UnderTheOrganization_ForAnyMember()
    {
        var url = await CreateItemAsync(_pm, _api.ProjectA);

        var added = await AddAsync(_developer, url, "screen.png", Png);

        Assert.Equal(("screen.png", "image/png", Png.Length), (added.FileName, added.ContentType, added.ByteSize));
        var stored = Assert.Single(Stored());
        Assert.Equal((added.Id, added.Sha256), (stored.Id, stored.Sha256));
        Assert.Equal(
            (TrackerApiFactory.OrganizationA, TrackerApiFactory.Developer),
            (stored.OrganizationId, stored.UploadedByUserId));
        Assert.Equal([$"{TrackerApiFactory.OrganizationA}/{stored.StorageId:N}"], _api.StoredFiles());
    }

    [Fact]
    public async Task ListForItem_HasThatItemsFiles_InOrder()
    {
        var url = await CreateItemAsync(_pm, _api.ProjectA);
        var other = await CreateItemAsync(_pm, _api.ProjectA);
        await AddAsync(_pm, url, "b.png", Png);
        await AddAsync(_pm, url, "a.form.json", """{"formTitle":"Intake","sections":[1]}"""u8.ToArray());
        await AddAsync(_pm, other, "other.png", Png);

        var files = await _developer.GetFromJsonAsync<List<AttachmentDto>>(url);

        Assert.Equal(["b.png", "a.form.json"], files!.Select(file => file.FileName));
    }

    [Fact]
    public async Task DownloadFromItem_GivesTheBytes_AsAFileToSave()
    {
        var url = await CreateItemAsync(_pm, _api.ProjectA);
        var added = await AddAsync(_pm, url, "screen.png", Png);

        var response = await _developer.GetAsync($"{url}/{added.Id}");

        Assert.Equal(Png, await response.Content.ReadAsByteArrayAsync());
        Assert.Equal("image/png", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("screen.png", response.Content.Headers.ContentDisposition.FileNameStar);
    }

    [Fact]
    public async Task ADownload_AnswersARangeRequest_WithThatPart()
    {
        var url = await CreateItemAsync(_pm, _api.ProjectA);
        var added = await AddAsync(_pm, url, "run.webm", Webm);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{url}/{added.Id}");
        request.Headers.Range = new(4, 6);

        var response = await _developer.SendAsync(request);

        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        Assert.Equal(Webm[4..7], await response.Content.ReadAsByteArrayAsync());
        Assert.Equal($"bytes 4-6/{Webm.Length}", response.Content.Headers.ContentRange!.ToString());
        Assert.Equal("bytes", response.Headers.AcceptRanges.ToString());
    }

    [Fact]
    public async Task AnItemsFiles_AreHiddenFromOtherOrganizations()
    {
        var url = await CreateItemAsync(_pm, _api.ProjectA);
        var added = await AddAsync(_pm, url, "screen.png", Png);
        var urlInB = await CreateItemAsync(_pmInB, _api.ProjectB);

        // By its own address, and by its id below an item they may see.
        await AssertNotFoundAsync(_pmInB.GetAsync($"{url}/{added.Id}"));
        await AssertNotFoundAsync(_pmInB.GetAsync($"{urlInB}/{added.Id}"));
        await AssertNotFoundAsync(_pmInB.GetAsync(url));
        await AssertNotFoundAsync(SendAsync(_pmInB, url, "screen.png", Png));
        Assert.Empty((await _pmInB.GetFromJsonAsync<List<AttachmentDto>>(urlInB))!);
        Assert.Single(_api.StoredFiles());
    }

    [Fact]
    public async Task AnItemsFiles_AreHiddenFromSomeoneNotOnTheProject()
    {
        using var other = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);
        var url = await CreateItemAsync(_pm, _api.ProjectA);
        var added = await AddAsync(_pm, url, "screen.png", Png);

        await AssertNotFoundAsync(other.GetAsync($"{url}/{added.Id}"));
        await AssertNotFoundAsync(other.GetAsync(url));
        await AssertNotFoundAsync(SendAsync(other, url, "screen.png", Png));
    }

    [Fact]
    public async Task DownloadFromItem_WithAnotherItemsFile_Is404()
    {
        var url = await CreateItemAsync(_pm, _api.ProjectA);
        var other = await CreateItemAsync(_pm, _api.ProjectA);
        var added = await AddAsync(_pm, url, "screen.png", Png);

        await AssertNotFoundAsync(_pm.GetAsync($"{other}/{added.Id}"));
    }

    [Fact]
    public async Task AddToItem_WithAnotherTypeOfFile_Is400_WhateverItIsCalled()
    {
        var url = await CreateItemAsync(_pm, _api.ProjectA);

        var response = await SendAsync(_pm, url, "screen.png", "<html></html>"u8.ToArray());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Contains("screen.png is not", Assert.Single(problem!.Errors["file"]));
        AssertNothingStored();
    }

    [Fact]
    public async Task AFile_MayBeAsLargeAsTheLimit_AndNoLarger()
    {
        var url = await CreateItemAsync(_pm, _api.ProjectA);
        var content = new byte[new AttachmentOptions().MaxImageBytes + 1];
        Png.CopyTo(content, 0);

        var tooLarge = await SendAsync(_pm, url, "screen.png", content);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
        Assert.Equal(
            "A file can have at most 10 MB.", (await tooLarge.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
        AssertNothingStored();

        await AddAsync(_pm, url, "screen.png", content[..^1]);
    }

    [Fact]
    public async Task ARecording_HasALimitOfItsOwn_AndIsHashedAsItIsStored()
    {
        var options = _api.Services.GetRequiredService<IOptions<AttachmentOptions>>().Value;
        (options.MaxImageBytes, options.MaxRecordingBytes) = (100, 1000);
        var url = await CreateItemAsync(_pm, _api.ProjectA);
        var content = new byte[1001];
        Webm.CopyTo(content, 0);

        var tooLarge = await SendAsync(_pm, url, "run.webm", content);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
        Assert.StartsWith(
            "A recording can have at most", (await tooLarge.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
        AssertNothingStored();

        var added = await AddAsync(_pm, url, "run.webm", content[..^1]);
        Assert.Equal(("video/webm", 1000), (added.ContentType, added.ByteSize));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(content[..^1])), added.Sha256);
        Assert.Equal(added.Sha256, Assert.Single(Stored()).Sha256);
    }

    [Fact]
    public async Task Limits_AreThoseOfTheOptions_ForASessionOpenedByAFormLinkToo_ButOnlyThroughWeb()
    {
        var options = _api.Services.GetRequiredService<IOptions<AttachmentOptions>>().Value;
        (options.MaxImageBytes, options.MaxRecordingBytes) = (100, 1000);
        _developer.DefaultRequestHeaders.Add(ApiHeaders.FormAssignmentId, "1");

        Assert.Equal(
            new AttachmentLimitsDto(100, 1000),
            await _developer.GetFromJsonAsync<AttachmentLimitsDto>(ApiRoutes.AttachmentLimits));

        using var outside = _api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await outside.GetAsync(ApiRoutes.AttachmentLimits)).StatusCode);
    }

    [Fact]
    public void ARequest_MayCarryTheLargestRecording()
    {
        var largest = _api.Services.GetRequiredService<IOptions<AttachmentOptions>>().Value.MaxRecordingBytes;

        Assert.True(_api.Services.GetRequiredService<IOptions<FormOptions>>().Value.MultipartBodyLengthLimit > largest);
        Assert.True(
            _api.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.Limits.MaxRequestBodySize > largest);
    }

    [Fact]
    public async Task AddToResponse_StoresTheFile_WhichOnlyThePersonWhoAnswersDownloadsThere()
    {
        var url = await SaveDraftAsync();

        var added = await AddAsync(_developer, url, "screen.png", Png);

        Assert.NotNull(Assert.Single(Stored()).FormResponseId);
        Assert.Equal(Png, await _developer.GetByteArrayAsync($"{url}/{added.Id}"));
        await AssertNotFoundAsync(_pm.GetAsync($"{url}/{added.Id}"));
        await AssertNotFoundAsync(_pmInB.GetAsync($"{url}/{added.Id}"));
        await AssertNotFoundAsync(SendAsync(_pmInB, url, "screen.png", Png));
    }

    [Fact]
    public async Task DownloadFromAssignment_IsForAPmAndASystemAdmin_AndForThatAssignmentsFilesOnly()
    {
        var url = await SaveDraftAsync();
        var added = await AddAsync(_developer, url, "screen.png", Png);
        var other = await SaveDraftAsync();
        var item = await AddAsync(_pm, await CreateItemAsync(_pm, _api.ProjectA), "item.png", Png);
        string FilesOf(string response) =>
            $"{ApiRoutes.Projects}/{_api.ProjectA.Id}/assignments/{response.Split('/')[2]}/attachments";
        using var admin = _api.CreateClientFor(TrackerApiFactory.NotOnTheProject);

        Assert.Equal(Png, await _pm.GetByteArrayAsync($"{FilesOf(url)}/{added.Id}"));
        await AssertNotFoundAsync(_pm.GetAsync($"{FilesOf(other)}/{added.Id}"));
        await AssertNotFoundAsync(_pm.GetAsync($"{FilesOf(url)}/{item.Id}"));
        Assert.Equal(
            HttpStatusCode.Forbidden, (await _developer.GetAsync($"{FilesOf(url)}/{added.Id}")).StatusCode);
        await AssertNotFoundAsync(_pmInB.GetAsync($"{FilesOf(url)}/{added.Id}"));
        await AssertNotFoundAsync(admin.GetAsync($"{FilesOf(url)}/{added.Id}"));

        _api.MakeSystemAdmin(TrackerApiFactory.NotOnTheProject);

        Assert.Equal(Png, await admin.GetByteArrayAsync($"{FilesOf(url)}/{added.Id}"));
    }

    [Fact]
    public async Task AddToResponse_BeforeTheFirstSave_Is404()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);

        await AssertNotFoundAsync(SendAsync(
            _developer, $"{ApiRoutes.FormAssignments}/{assignment.Id}/response/attachments", "screen.png", Png));
    }

    [Fact]
    public async Task AddToResponse_OnceSubmitted_Is409_AndTheFilesStayReadable()
    {
        var url = await SaveDraftAsync();
        var added = await AddAsync(_developer, url, "screen.png", Png);
        _api.Business(db => db.Database.ExecuteSqlRaw("UPDATE FormResponses SET Status = 'Submitted'"));

        var response = await SendAsync(_developer, url, "late.png", Png);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(Png, await _developer.GetByteArrayAsync($"{url}/{added.Id}"));
        Assert.Single(_api.StoredFiles());
    }

    [Fact]
    public async Task ASessionOpenedByAFormLink_ReachesItsOwnResponsesFilesOnly()
    {
        var url = await SaveDraftAsync();
        var itemUrl = await CreateItemAsync(_pm, _api.ProjectA);
        _developer.DefaultRequestHeaders.Add(ApiHeaders.FormAssignmentId, url.Split('/')[2]);

        await AddAsync(_developer, url, "screen.png", Png);

        Assert.Equal(HttpStatusCode.Forbidden, (await _developer.GetAsync(itemUrl)).StatusCode);
    }

    [Fact]
    public async Task DownloadFromLink_GivesThatFile_ToWebWithNobodySignedIn()
    {
        var url = await CreateItemAsync(_pm, _api.ProjectA);
        var added = await AddAsync(_pm, url, "screen.png", Png);
        var other = await AddAsync(_pm, url, "other.png", Png);
        var link = _api.Services.GetRequiredService<AttachmentLinks>().Create(added.Id, DateTime.UtcNow.AddMinutes(1));
        var query = new Uri(link).Query;
        using var web = _api.CreateClientFor(TrackerApiFactory.Pm);
        web.DefaultRequestHeaders.Remove("X-App-User-Id");

        Assert.Equal(Png, await web.GetByteArrayAsync($"{ApiRoutes.AttachmentLinks}/{added.Id}{query}"));
        await AssertNotFoundAsync(web.GetAsync($"{ApiRoutes.AttachmentLinks}/{other.Id}{query}"));

        // Without the signature, and without Web's key.
        await AssertNotFoundAsync(web.GetAsync($"{ApiRoutes.AttachmentLinks}/{added.Id}"));
        using var outside = _api.CreateClient();
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await outside.GetAsync($"{ApiRoutes.AttachmentLinks}/{added.Id}{query}")).StatusCode);
    }

    [Fact]
    public async Task AddingAFile_InAnArchivedProject_IsRefused_UntilItIsRestored()
    {
        var item = await CreateItemAsync(_pm, _api.ProjectA);
        var response = await SaveDraftAsync();

        await _api.AssertRefusedUntilRestoredAsync(
            () => SendAsync(_developer, response, "screen.png", Png), AssertNothingStored);
        await _api.AssertRefusedUntilRestoredAsync(
            () => SendAsync(_developer, item, "screen.png", Png), () => Assert.Single(Stored()));
    }

    /// <summary>A new item of the project, as the address of its files.</summary>
    private static async Task<string> CreateItemAsync(HttpClient client, Project project)
    {
        var items = $"{ApiRoutes.Projects}/{project.Id}/items";
        var response = await client.PostAsJsonAsync(
            items, new CreateWorkItemRequest(WorkItemType.Issue, null, "Export fails", "", "", []));
        response.EnsureSuccessStatusCode();
        return $"{items}/{(await response.Content.ReadFromJsonAsync<WorkItemDto>())!.Number}/attachments";
    }

    /// <summary>A draft by the developer, as the address of its files.</summary>
    private async Task<string> SaveDraftAsync()
    {
        var assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        var response = $"{ApiRoutes.FormAssignments}/{assignment.Id}/response";
        using var answers = JsonDocument.Parse("{}");
        (await _developer.PostAsJsonAsync(
            $"{response}/save-draft", new SaveFormResponseRequest(answers.RootElement, null))).EnsureSuccessStatusCode();
        return $"{response}/attachments";
    }

    private static async Task<AttachmentDto> AddAsync(HttpClient client, string url, string fileName, byte[] content)
    {
        var response = await SendAsync(client, url, fileName, content);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AttachmentDto>())!;
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, string url, string fileName, byte[] content)
    {
        using var form = new MultipartFormDataContent { { new ByteArrayContent(content), "file", fileName } };
        return await client.PostAsync(url, form);
    }

    private static async Task AssertNotFoundAsync(Task<HttpResponseMessage> request) =>
        Assert.Equal(HttpStatusCode.NotFound, (await request).StatusCode);

    private void AssertNothingStored()
    {
        Assert.Empty(Stored());
        Assert.Empty(_api.StoredFiles());
    }

    private List<Attachment> Stored() => _api.Business(db => db.Attachments.IgnoreQueryFilters().ToList());
}
