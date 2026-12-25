using System.Net;
using Dabbler.Tracker.Shared.Attachments;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Web.Data;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class TrackerApiClientTests
{
    private readonly FakeTrackerApi _api = new();
    private readonly TrackerApiClient _client;

    public TrackerApiClientTests() => _client = new TrackerApiClient(_api);

    [Fact]
    public async Task GetAsync_ReadsTheAnswer()
    {
        _api.Answer("GET api/projects/7", new ProjectDto(7, "Seven", false, [ProjectRole.EndUser], [ProjectRole.EndUser], false));

        var project = await _client.GetAsync<ProjectDto>("api/projects/7");

        Assert.Equal("Seven", project.Name);
        Assert.Equal([ProjectRole.EndUser], project.MyRoles);
    }

    [Fact]
    public async Task SendAsync_SendsTheBody_AndReadsTheAnswer()
    {
        _api.Answer("POST api/projects", new ProjectDto(8, "Eight", false, [ProjectRole.PM], [ProjectRole.PM], false));

        var project = await _client.SendAsync<ProjectDto>(
            HttpMethod.Post, "api/projects", new ProjectNameRequest("Eight"));

        Assert.Equal(8, project.Id);
        Assert.Equal(["""POST api/projects {"name":"Eight"}"""], _api.Requests);
    }

    [Fact]
    public async Task SendAsync_AcceptsAnAnswerWithNoBody()
    {
        _api.Answer("DELETE api/projects/7/members/3", status: HttpStatusCode.NoContent);

        await _client.SendAsync(HttpMethod.Delete, "api/projects/7/members/3");

        Assert.Equal(["DELETE api/projects/7/members/3"], _api.Requests);
    }

    [Fact]
    public async Task SendFileAsync_SendsTheFileWithItsName_AndReadsTheAnswer()
    {
        _api.Answer("POST api/projects/7/items/1/attachments", new AttachmentDto(4, "a.json", "application/json", 2, "x"));

        var added = await _client.SendFileAsync("api/projects/7/items/1/attachments", "a.json", "{}"u8.ToArray());

        Assert.Equal(4, added.Id);
        var request = Assert.Single(_api.Requests);
        Assert.Contains("name=file; filename=a.json", request);
        Assert.Contains("{}", request);
    }

    [Fact]
    public async Task GetFileAsync_GivesTheApisAnswer()
    {
        _api.AnswerFile("GET api/files/4", [1, 2, 3], "image/png", "é.png");

        using var file = await _client.GetFileAsync("api/files/4", null, CancellationToken.None);

        Assert.Equal([1, 2, 3], await file.Content.ReadAsByteArrayAsync());
        Assert.Equal("é.png", file.Content.Headers.ContentDisposition!.FileNameStar);
        Assert.Null(_api.LastRange);
    }

    [Fact]
    public async Task GetFileAsync_AsksForTheRange()
    {
        _api.AnswerFile("GET api/files/4", [2, 3], "video/mp4", "run.mp4", new(1, 2, 3));

        using var file = await _client.GetFileAsync("api/files/4", "bytes=1-", CancellationToken.None);

        Assert.Equal("bytes=1-", _api.LastRange);
        Assert.Equal(HttpStatusCode.PartialContent, file.StatusCode);
    }

    [Fact]
    public async Task GetFileAsync_WithARangeTheFileDoesNotHave_IsNoFailure()
    {
        _api.Answer("GET api/files/4", status: HttpStatusCode.RequestedRangeNotSatisfiable);

        using var file = await _client.GetFileAsync("api/files/4", "bytes=9-", CancellationToken.None);

        Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, file.StatusCode);
    }

    [Fact]
    public async Task Refusal_WithADetail_ShowsIt()
    {
        _api.Refuse("GET api/projects", HttpStatusCode.Forbidden, new { title = "Forbidden", detail = "Only a PM." });

        Assert.Equal("Only a PM.", await FailureAsync());
    }

    [Fact]
    public async Task Refusal_WithFieldErrors_ShowsThem()
    {
        _api.Refuse("GET api/projects", HttpStatusCode.BadRequest, new
        {
            title = "Invalid",
            errors = new Dictionary<string, string[]> { ["Name"] = ["No name."], ["Roles"] = ["No role."] }
        });

        Assert.Equal("No name. No role.", await FailureAsync());
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "This was not found, or you do not have access to it.")]
    [InlineData(HttpStatusCode.Unauthorized, "The Api refused the request (401).")]
    public async Task Refusal_WithoutAReason_SaysWhatHappened(HttpStatusCode status, string expected)
    {
        _api.Answer("GET api/projects", status: status);

        Assert.Equal(expected, await FailureAsync());
    }

    [Fact]
    public async Task UnreachableApi_SaysSo()
    {
        _api.IsDown = true;

        Assert.Equal("The Api cannot be reached.", await FailureAsync());
    }

    private async Task<string> FailureAsync() =>
        (await Assert.ThrowsAsync<TrackerApiException>(
            () => _client.GetAsync<List<ProjectDto>>("api/projects"))).Message;
}
