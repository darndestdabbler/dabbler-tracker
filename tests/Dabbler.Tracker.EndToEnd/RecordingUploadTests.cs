using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dabbler.Tracker.Shared.Attachments;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.Playwright;
using Xunit;

namespace Dabbler.Tracker.EndToEnd;

/// <summary>
/// A screen recording from a comment to the walkthrough of a form that someone
/// opens, against the running app. No page publishes a form of its own, so that
/// goes to the Api, as Web would send it. TRACKER_API_URL and
/// TRACKER_INTERNAL_API_KEY name it; the defaults are those of development.
/// </summary>
[Collection(RunningApp.AdminMailbox)]
public sealed partial class RecordingUploadTests : IDisposable
{
    private const string CountingPage = """
        <!doctype html>
        <h1 id="count">0</h1>
        <script>
            let count = 0;
            setInterval(() => { document.getElementById('count').textContent = ++count; }, 100);
        </script>
        """;

    private readonly HttpClient _api = new()
    {
        BaseAddress = new Uri(Environment.GetEnvironmentVariable("TRACKER_API_URL") ?? "http://localhost:5020"),
        Timeout = TimeSpan.FromSeconds(30)
    };

    private readonly string _folder = Directory.CreateTempSubdirectory("tracker-recording-").FullName;

    public RecordingUploadTests()
    {
        _api.DefaultRequestHeaders.Add(
            "X-Internal-Api-Key",
            Environment.GetEnvironmentVariable("TRACKER_INTERNAL_API_KEY") ?? "dev-internal-key-dabbler.tracker");
        // Web seeds the admin as the first user.
        _api.DefaultRequestHeaders.Add("X-App-User-Id", "1");
    }

    public void Dispose()
    {
        _api.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public async Task ARecordingOfAComment_IsPlayedInAForm_AndMovedToALaterPoint()
    {
        await using var app = await RunningApp.OpenAsync();
        var recording = await app.RecordAsync(CountingPage, TimeSpan.FromSeconds(6), _folder);
        var page = await app.NewPageAsync();
        await app.SignInAsync(page);
        await OpenNewItemAsync(page);
        var poster = Path.Combine(_folder, "poster.png");
        await page.ScreenshotAsync(new() { Path = poster });

        // Two choices: the recording stays in the browser while the poster is chosen.
        await page.Locator("#comment").FillAsync("This is how it goes");
        // The page ignores a file until it knows how large one may be, and Playwright does not wait for that.
        await Assertions.Expect(page.Locator("#files")).ToBeEnabledAsync();
        await page.Locator("#files").SetInputFilesAsync(recording);
        await Assertions.Expect(page.GetByTestId("files")).ToContainTextAsync(".webm");
        await page.Locator("#files").SetInputFilesAsync(poster);
        await Assertions.Expect(page.GetByTestId("files")).ToContainTextAsync("poster.png");
        await page.GetByRole(AriaRole.Button, new() { Name = "Comment", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("attachments")).ToContainTextAsync("poster.png");

        var item = $"api{new Uri(page.Url).AbsolutePath}";
        var timeline = await _api.GetFromJsonAsync<List<TimelineEntryDto>>($"{item}/timeline");
        var files = Assert.Single(timeline!, entry => entry.Comment is not null).Comment!.Attachments;
        var video = Assert.Single(files, file => file.ContentType == "video/webm");
        Assert.Equal(new FileInfo(recording).Length, video.ByteSize);

        var assignment = await PublishAndAssignAsync(
            item[..item.IndexOf("/items/", StringComparison.Ordinal)],
            FormThatShows(video, files.Single(file => file.ContentType == "image/png")));
        await RunningApp.GoToAsync(page, $"/assignments/{assignment.Id}");
        await page.FrameLocator("iframe").GetByRole(AriaRole.Button, new() { Name = "View as slide show" }).ClickAsync();
        var player = page.FrameLocator("iframe").GetByLabel("Recording of step 1");

        await player.EvaluateAsync("player => player.play()");
        await WaitUntilPlayedPastAsync(player, 0.5);

        var length = await player.EvaluateAsync<double>("player => player.duration");
        Assert.True(length > 5, $"The recording is {length} seconds long.");
        await player.EvaluateAsync("""
            player => new Promise(resolve => {
                player.addEventListener('seeked', resolve, { once: true });
                player.currentTime = 4;
            })
            """);
        await WaitUntilPlayedPastAsync(player, 4.2);
        Assert.Null(await player.EvaluateAsync<string?>("player => player.error?.message ?? null"));
    }

    [Fact]
    public async Task SendingALargeFile_ShowsItsProgress_AndCanBeCancelled()
    {
        var large = Path.Combine(_folder, "large.webm");
        await using (var file = File.Create(large))
        {
            file.SetLength(150 * 1024 * 1024);
        }

        await using var app = await RunningApp.OpenAsync();
        var page = await app.NewPageAsync();
        await app.SignInAsync(page);
        await OpenNewItemAsync(page);
        await page.Locator("#comment").FillAsync("This one is long");
        await page.Locator("#files").SetInputFilesAsync(large);
        await Assertions.Expect(page.GetByTestId("files")).ToContainTextAsync("large.webm (150.0 MB)");

        await page.GetByRole(AriaRole.Button, new() { Name = "Comment", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("sending")).ToContainTextAsync(SomeProgress());
        await page.GetByTestId("sending").GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();

        await Assertions.Expect(page.GetByTestId("comment-error")).ToContainTextAsync("This was cancelled.");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Remove large.webm" })).ToBeEnabledAsync();
        await Assertions.Expect(page.GetByTestId("sending")).ToHaveCountAsync(0);
    }

    /// <summary>Creates a project with an item in it, on their pages, and stays on the item's.</summary>
    private static async Task OpenNewItemAsync(IPage page)
    {
        await RunningApp.GoToAsync(page, "/projects");
        await page.Locator("#new-project-name").FillAsync($"Recording {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss.fff}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Create project" }).ClickAsync();
        await page.GetByTestId("new-item").ClickAsync();
        await page.Locator("#title").FillAsync("Export the list");
        await page.GetByRole(AriaRole.Button, new() { Name = "Submit" }).ClickAsync();
        await page.WaitForURLAsync(ItemAddress());
    }

    private async Task<FormAssignmentDto> PublishAndAssignAsync(string project, JsonElement definition)
    {
        var form = await PostAsync<FormDto>($"{project}/forms", new CreateFormRequest("How it goes"));
        var version = await PostAsync<FormVersionDto>(
            $"{project}/forms/{form.Id}/versions", new PublishFormVersionRequest(FormPurpose.Clarify, definition));
        return await PostAsync<FormAssignmentDto>(
            $"{project}/forms/{form.Id}/versions/{version.VersionNumber}/assignments", new AssignFormRequest(1));
    }

    private async Task<T> PostAsync<T>(string url, object body)
    {
        var response = await _api.PostAsJsonAsync(url, body);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static Task WaitUntilPlayedPastAsync(ILocator player, double seconds) => player.EvaluateAsync(
        """
        (player, seconds) => new Promise((resolve, reject) => {
            const giveUp = setTimeout(
                () => reject(new Error(`It is at ${player.currentTime}, and not past ${seconds}.`)), 15000);
            const look = () => {
                if (player.currentTime <= seconds) return;
                clearTimeout(giveUp);
                player.removeEventListener('timeupdate', look);
                resolve();
            };
            player.addEventListener('timeupdate', look);
            look();
        })
        """,
        seconds);

    private static JsonElement FormThatShows(AttachmentDto video, AttachmentDto poster) => JsonSerializer.SerializeToElement(new
    {
        formTitle = "How it goes",
        sections = new[]
        {
            new
            {
                sectionId = "main",
                sectionTitle = "The export",
                sectionType = "standard",
                fields = new[]
                {
                    new
                    {
                        fieldId = "tour",
                        fieldLabel = "How it works",
                        fieldType = "walkthrough",
                        steps = new[]
                        {
                            new
                            {
                                stepId = "s1",
                                title = "Counting",
                                video = new
                                {
                                    src = $"attachment:{video.Id}",
                                    contentType = video.ContentType,
                                    description = "A number that goes up",
                                    poster = new { src = $"attachment:{poster.Id}", alt = "The item" }
                                }
                            }
                        }
                    }
                }
            }
        }
    });

    [GeneratedRegex(@"/projects/\d+/items/\d+$")]
    private static partial Regex ItemAddress();

    [GeneratedRegex(@"[1-9]\d*%")]
    private static partial Regex SomeProgress();
}
