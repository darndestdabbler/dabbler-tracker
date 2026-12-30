using System.Net;
using Bunit;
using Dabbler.Tracker.Shared.Attachments;
using Dabbler.Tracker.Web.Components.Shared;
using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class FilePickerTests : BunitContext, IAsyncLifetime
{
    private const string Url = "api/files";

    private readonly FakeTrackerApi _api = new();
    private readonly BunitJSModuleInterop _module;
    private readonly List<FilePicker.ChosenFile> _files = [];
    private string? _error;

    public FilePickerTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;
        _module = JSInterop.SetupModule("./js/paste-files.js");
        _module.Mode = JSRuntimeMode.Loose;
        _api.Answer("POST " + Url, new AttachmentDto(1, "run.webm", "video/webm", 1, ""));
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services can only be disposed of asynchronously, and xUnit
    // would otherwise call Dispose alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void SaysTheApisLimits_AndThoseOfRecordingsOnlyWhereTheyAreAllowed()
    {
        _api.Answer("GET api/attachment-limits", new AttachmentLimitsDto(5 * 1024 * 1024, 50 * 1024 * 1024));

        var withRecordings = Label(RenderPicker(allowRecordings: true));
        var without = RenderPicker(allowRecordings: false);

        Assert.Contains("JSON file of up to 5.0 MB each, or MP4 and WebM recordings of up to 50.0 MB each.", withRecordings);
        Assert.Contains("JSON file of up to 5.0 MB each. At most 10 files.", Label(without));
        Assert.DoesNotContain("video", without.Find("#files").GetAttribute("accept"));
    }

    [Fact]
    public void WithoutTheLimits_NothingCanBeChosen_AndThePageIsToldWhy()
    {
        _api.IsDown = true;

        var picker = RenderPicker();

        Assert.Equal("The Api cannot be reached.", _error);
        Assert.True(picker.Find("#files").HasAttribute("disabled"));
    }

    [Theory]
    [InlineData("video/mp4")]
    [InlineData("video/webm")]
    public async Task ARecording_IsTakenWhereThePageAllowsIt_UpToALimitOfItsOwn(string contentType)
    {
        var picker = RenderPicker();

        await ChooseAsync(picker, new BrowserFile("run", contentType, FakeTrackerApi.Limits.MaxRecordingBytes));
        Assert.Equal("run", Assert.Single(_files).Name);
        Assert.Null(_error);

        await ChooseAsync(picker, new BrowserFile("long", contentType, FakeTrackerApi.Limits.MaxRecordingBytes + 1L));
        Assert.Single(_files);
        Assert.Equal("long is larger than 200.0 MB.", _error);
    }

    [Theory]
    [InlineData(false, "video/webm", "run is a recording, which cannot be attached here.")]
    [InlineData(true, "video/quicktime", "run is not an MP4 or WebM recording.")]
    public async Task AnyOtherRecording_IsRefused(bool allowRecordings, string contentType, string reason)
    {
        var picker = RenderPicker(allowRecordings);

        await ChooseAsync(picker, new BrowserFile("run", contentType, 10));

        Assert.Empty(_files);
        Assert.Equal(reason, _error);
    }

    [Fact]
    public async Task ChoosingAgain_KeepsTheInputThatTheFirstFilesAreAt_UntilTheyAreSent()
    {
        var picker = RenderPicker();

        picker.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("one", "run.webm"));

        Assert.Equal(2, picker.FindAll("input").Count);
        Assert.Equal("files", Assert.Single(picker.FindAll("input:not([hidden])")).Id);
        Assert.Single(_module.Invocations["keepFocus"]);

        await picker.InvokeAsync(() => picker.Instance.SendNextAsync(Url));

        Assert.Empty(_files);
        Assert.Equal("files", Assert.Single(picker.FindAll("input")).Id);
    }

    [Fact]
    public async Task SendNextAsync_ReadsTheFileOnlyNow_AndShowsHowMuchIsSent()
    {
        var file = new BrowserFile("run.webm", "video/webm", 256 * 1024);
        var picker = RenderPicker();
        await ChooseAsync(picker, file);
        Assert.Null(file.Content);
        Assert.Empty(picker.FindAll("[data-testid=sending]"));

        var sending = picker.InvokeAsync(() => picker.Instance.SendNextAsync(Url, "renamed.webm"));
        await file.Content!.LetReadAsync(64 * 1024);
        await file.Content.LetReadAsync(64 * 1024);

        picker.WaitForAssertion(() => Assert.Contains("50%", picker.Find("[data-testid=sending]").TextContent));
        Assert.False(sending.IsCompleted);

        await file.Content.LetReadAsync(128 * 1024);
        await file.Content.LetReadAsync(0);
        await sending.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Contains("filename=renamed.webm", _api.Requests[^1]);
        Assert.Empty(_files);
        Assert.Empty(picker.FindAll("[data-testid=files]"));
    }

    [Fact]
    public async Task Cancel_StopsTheSending_AndKeepsTheFile()
    {
        var file = new BrowserFile("run.webm", "video/webm", 256 * 1024);
        var picker = RenderPicker();
        await ChooseAsync(picker, file);
        var sending = picker.InvokeAsync(() => picker.Instance.SendNextAsync(Url));

        picker.WaitForElement("[data-testid=sending] button").Click();

        var failure = await Assert.ThrowsAsync<TrackerApiException>(() => sending.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal("This was cancelled.", failure.Message);
        Assert.Single(_files);
        picker.WaitForAssertion(() => Assert.Single(picker.FindAll("[aria-label='Remove run.webm']")));
    }

    [Fact]
    public async Task LeavingThePage_StopsTheSending()
    {
        var file = new BrowserFile("run.webm", "video/webm", 256 * 1024);
        var picker = RenderPicker();
        await ChooseAsync(picker, file);
        var sending = picker.InvokeAsync(() => picker.Instance.SendNextAsync(Url));

        await picker.InvokeAsync(() => picker.Instance.DisposeAsync().AsTask());

        await Assert.ThrowsAsync<TrackerApiException>(() => sending.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task SendNextAsync_ThatTheApiRefuses_KeepsTheFile()
    {
        _api.Refuse("POST " + Url, HttpStatusCode.BadRequest, new { detail = "This is no recording." });
        var picker = RenderPicker();
        picker.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("one", "run.webm", contentType: "video/webm"));

        var failure = await Assert.ThrowsAsync<TrackerApiException>(
            () => picker.InvokeAsync(() => picker.Instance.SendNextAsync(Url)));

        Assert.Equal("This is no recording.", failure.Message);
        Assert.Single(_files);
        Assert.Empty(picker.FindAll("[data-testid=sending]"));
    }

    private IRenderedComponent<FilePicker> RenderPicker(bool allowRecordings = true) =>
        Render<FilePicker>(parameters => parameters
            .Add(p => p.Files, _files)
            .Add(p => p.Busy, false)
            .Add(p => p.Error, null)
            .Add(p => p.ErrorChanged, error => _error = error)
            .Add(p => p.AllowRecordings, allowRecordings));

    private static Task ChooseAsync(IRenderedComponent<FilePicker> picker, params IBrowserFile[] files) =>
        picker.InvokeAsync(() =>
            picker.FindComponent<InputFile>().Instance.OnChange.InvokeAsync(new InputFileChangeEventArgs(files)));

    private static string Label(IRenderedComponent<FilePicker> picker) =>
        string.Join(' ', picker.Find("label").TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>A file in the browser, whose content arrives as the test lets it.</summary>
    private sealed class BrowserFile(string name, string contentType, long size) : IBrowserFile
    {
        public string Name => name;

        public DateTimeOffset LastModified => default;

        public long Size => size;

        public string ContentType => contentType;

        /// <summary>Null until the file is read.</summary>
        public HeldStream? Content { get; private set; }

        public Stream OpenReadStream(long maxAllowedSize, CancellationToken cancellationToken) =>
            Content = new HeldStream(size);
    }

    private sealed class HeldStream(long length) : MemoryStream
    {
        private readonly SemaphoreSlim _allowed = new(0);
        private readonly SemaphoreSlim _taken = new(0);
        private int _available;

        public override long Length => length;

        /// <summary>Lets that much arrive, and returns once all of it was read. 0 is the end of the file.</summary>
        public async Task LetReadAsync(int count)
        {
            _available = count;
            _allowed.Release();
            Assert.True(await _taken.WaitAsync(TimeSpan.FromSeconds(10)));
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
            await ReadAsync(buffer.AsMemory(offset, count), ct);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_available == 0) await _allowed.WaitAsync(ct);
            var read = Math.Min(_available, buffer.Length);
            _available -= read;
            if (_available == 0) _taken.Release();
            return read;
        }
    }
}
