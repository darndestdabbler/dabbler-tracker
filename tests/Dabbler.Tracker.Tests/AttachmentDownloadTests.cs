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

        var file = Assert.IsType<FileContentHttpResult>(await GetAsync());

        Assert.Equal([1, 2, 3], file.FileContents.ToArray());
        Assert.Equal(("image/png", "screen.png"), (file.ContentType, file.FileDownloadName));
        Assert.Equal("nosniff", _http.Response.Headers.XContentTypeOptions);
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

        var file = Assert.IsType<FileContentHttpResult>(
            await AttachmentDownload.GetFromLinkAsync(4, new TrackerApiClient(_api), _http));

        Assert.Equal([1, 2, 3], file.FileContents.ToArray());
        Assert.Equal("GET api/attachment-links/4?expires=5&key=k&signature=a%2Bb%3D", Assert.Single(_api.Requests));
    }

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

    private Task<IResult> GetAsync() => AttachmentDownload.GetAsync(7, 12, 4, new TrackerApiClient(_api), _http);
}
