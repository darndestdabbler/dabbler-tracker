using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class AttachmentDownloadTests
{
    private readonly FakeTrackerApi _api = new();
    private readonly DefaultHttpContext _http = new();

    [Fact]
    public async Task GetAsync_HandsOverTheApisFile_WithItsNameAndType()
    {
        _api.AnswerFile("GET api/projects/7/items/12/attachments/4", [1, 2, 3], "image/png", "screen.png");

        Assert.Equal([1, 2, 3], await BodyOfAsync(await GetAsync()));

        Assert.Equal((200, "image/png", 3L),
            (_http.Response.StatusCode, _http.Response.ContentType, _http.Response.ContentLength));
        Assert.Equal("attachment; filename*=utf-8''screen.png", _http.Response.Headers.ContentDisposition);
        Assert.Equal("nosniff", _http.Response.Headers.XContentTypeOptions);
    }

    [Fact]
    public async Task GetFromLinkAsync_HandsOverThePartThatTheBrowserAsksFor()
    {
        _api.AnswerFile("GET api/attachment-links/4", [2, 3], "video/mp4", "run.mp4", new(1, 2, 3));
        _http.Request.Headers.Range = "bytes=1-";

        var part = await BodyOfAsync(await AttachmentDownload.GetFromLinkAsync(4, new TrackerApiClient(_api), _http));

        Assert.Equal([2, 3], part);
        Assert.Equal("bytes=1-", _api.LastRange);
        Assert.Equal((206, "bytes 1-2/3"), (_http.Response.StatusCode, _http.Response.Headers.ContentRange.ToString()));
    }

    [Fact]
    public async Task GetAsync_WhenTheApiRefuses_Is404WithTheReason()
    {
        var refusal = Assert.IsType<ContentHttpResult>(await GetAsync());

        Assert.Equal(404, refusal.StatusCode);
        Assert.Contains("not found", refusal.ResponseContent);
    }

    [Fact]
    public async Task GetFromLinkAsync_HandsTheLinksQueryToTheApi_AsItIs()
    {
        _api.AnswerFile("GET api/attachment-links/4", [1, 2, 3], "image/png", "screen.png");
        _http.Request.QueryString = new("?expires=5&key=k&signature=a%2Bb%3D");

        var file = await AttachmentDownload.GetFromLinkAsync(4, new TrackerApiClient(_api), _http);

        Assert.Equal([1, 2, 3], await BodyOfAsync(file));
        Assert.Equal("GET api/attachment-links/4?expires=5&key=k&signature=a%2Bb%3D", Assert.Single(_api.Requests));
    }

    [Fact]
    public async Task GetFromAssignmentAsync_HandsOverTheFileOfTheAnswers()
    {
        _api.AnswerFile("GET api/projects/7/assignments/5/attachments/4", [1, 2, 3], "image/png", "screen.png");

        var file = await AttachmentDownload.GetFromAssignmentAsync(7, 5, 4, new TrackerApiClient(_api), _http);

        Assert.Equal([1, 2, 3], await BodyOfAsync(file));
    }

    [Fact]
    public void AssignmentUrl_IsWhereTheRouteIs() =>
        Assert.Equal("/projects/7/assignments/5/attachments/4", AttachmentDownload.AssignmentUrl(7, 5, 4));

    [Fact]
    public void Url_IsWhereTheRouteIs() =>
        Assert.Equal("/projects/7/items/12/attachments/4", AttachmentDownload.Url(7, 12, 4));

    [Theory]
    [InlineData(1, "1 KB")]
    [InlineData(1024, "1 KB")]
    [InlineData(1025, "2 KB")]
    [InlineData(1024 * 1024, "1.0 MB")]
    [InlineData(1_600_000, "1.5 MB")]
    public void SizeLabel_IsInKilobytesOrMegabytes(long byteSize, string expected) =>
        Assert.Equal(expected, AttachmentDownload.SizeLabel(byteSize));

    /// <summary>What the result writes to the browser.</summary>
    private async Task<byte[]> BodyOfAsync(IResult result)
    {
        using var body = new MemoryStream();
        _http.Response.Body = body;
        await result.ExecuteAsync(_http);
        return body.ToArray();
    }

    private Task<IResult> GetAsync() => AttachmentDownload.GetAsync(7, 12, 4, new TrackerApiClient(_api), _http);
}
