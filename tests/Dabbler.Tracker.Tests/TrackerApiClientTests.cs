using System.Net;
using System.Net.Http.Json;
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
    public async Task GetPageAsync_ReadsTheItems_AndHowManyThereAre()
    {
        _api.AnswerPage("GET api/projects/7/items", ["a", "b"], 12);

        var (items, total) = await _client.GetPageAsync<string>("api/projects/7/items");

        Assert.Equal(["a", "b"], items);
        Assert.Equal(12, total);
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

        using var file = new MemoryStream("{}"u8.ToArray());

        var added = await _client.SendFileAsync(
            "api/projects/7/items/1/attachments", "a.json", file, null, CancellationToken.None);

        Assert.Equal(4, added.Id);
        var request = Assert.Single(_api.Requests);
        Assert.Contains("name=file; filename=a.json", request);
        Assert.Contains("{}", request);
    }

    [Fact]
    public async Task SendFileAsync_SendsEachPartAsItIsRead_WithTheLengthAheadOfIt()
    {
        const int size = 5 * 1024 * 1024;
        var api = new ReadingApi();
        var progress = new List<long>();
        // How far the Api is behind what was read, at most.
        var held = 0L;
        using var file = new GeneratedFile(size, read => held = Math.Max(held, read - api.Received));

        await new TrackerApiClient(api).SendFileAsync("api/files", "run.webm", file, progress.Add, CancellationToken.None);

        Assert.InRange(held, 1, 256 * 1024);
        Assert.InRange(api.Received, size, size + 1024);
        Assert.Equal(api.Received, api.AnnouncedLength);
        Assert.Equal(size, progress[^1]);
        Assert.True(progress.Count > 10);
        Assert.Equal(progress.Order(), progress);
        Assert.Equal(Timeout.InfiniteTimeSpan, api.Client!.Timeout);
    }

    [Fact]
    public async Task SendFileAsync_StopsOnceItIsCancelled()
    {
        using var cancel = new CancellationTokenSource();
        using var file = new GeneratedFile(5 * 1024 * 1024, read =>
        {
            if (read > 1024 * 1024) cancel.Cancel();
        });

        var failure = await Assert.ThrowsAsync<TrackerApiException>(() => new TrackerApiClient(new ReadingApi())
            .SendFileAsync("api/files", "run.webm", file, null, cancel.Token));

        Assert.Equal("This was cancelled.", failure.Message);
        Assert.InRange(file.Position, 1, 2 * 1024 * 1024);
    }

    [Fact]
    public async Task SendFileAsync_OfAFileThatCannotBeRead_SaysSo()
    {
        using var file = new GeneratedFile(1024, _ => throw new InvalidOperationException("Gone."));

        var failure = await Assert.ThrowsAsync<TrackerApiException>(
            () => _client.SendFileAsync("api/files", "run.webm", file, null, CancellationToken.None));

        Assert.Equal("The file could not be read. Remove it and choose it again.", failure.Message);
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

    /// <summary>Counts what it is sent, as it arrives, and keeps none of it.</summary>
    private sealed class ReadingApi : HttpMessageHandler, IHttpClientFactory
    {
        private readonly CountingStream _received = new();

        public long Received => _received.Count;

        public long? AnnouncedLength { get; private set; }

        public HttpClient? Client { get; private set; }

        public HttpClient CreateClient(string name) =>
            Client = new(this, disposeHandler: false) { BaseAddress = new Uri("http://api.test/") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            AnnouncedLength = request.Content!.Headers.ContentLength;
            await request.Content.CopyToAsync(_received, ct);
            return new() { Content = JsonContent.Create(new AttachmentDto(1, "run.webm", "video/webm", 1, "")) };
        }

        private sealed class CountingStream : MemoryStream
        {
            public long Count { get; private set; }

            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
            {
                Count += buffer.Length;
                return ValueTask.CompletedTask;
            }

            // What the form writes around the file comes these ways.
            public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct)
            {
                Count += count;
                return Task.CompletedTask;
            }

            public override void Write(byte[] buffer, int offset, int count) => Count += count;

            public override void Write(ReadOnlySpan<byte> buffer) => Count += buffer.Length;
        }
    }

    /// <summary>A file of zeros, which can be read once, as one in the browser. Each read is told how far it goes.</summary>
    private sealed class GeneratedFile(long length, Action<long> onRead) : Stream
    {
        private long _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position { get => _position; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = (int)Math.Min(count, length - _position);
            onRead(_position += read);
            return read;
        }

        public override void Flush() => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
