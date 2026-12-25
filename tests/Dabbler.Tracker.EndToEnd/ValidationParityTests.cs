using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace Dabbler.Tracker.EndToEnd;

/// <summary>
/// The renderer's half of the parity suite: in Chromium, the pinned renderer
/// gives the recorded errors for each case, and lets a submit through only when
/// there are none. Dabbler.Tracker.Tests holds the Api to the same file.
/// </summary>
public sealed class ValidationParityTests(ValidationParityTests.Chromium chromium)
    : IClassFixture<ValidationParityTests.Chromium>
{
    private const string Origin = "https://tracker.test";

    // Sends the renderer what Web's bridge sends, and waits for one answer.
    private const string HostPage = """
        <!doctype html>
        <iframe id="renderer" src="/renderer.html?embedded=1"></iframe>
        <script>
            window.ask = (message, ...answers) => new Promise(resolve => {
                addEventListener('message', function listen(event) {
                    if (!answers.includes(event.data?.type)) return;
                    removeEventListener('message', listen);
                    resolve(event.data.type);
                });
                document.getElementById('renderer').contentWindow
                    .postMessage({ protocolVersion: 1, ...message }, location.origin);
            });
        </script>
        """;

    private static readonly Dictionary<string, JsonElement> Cases = JsonDocument
        .Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "validation-parity-cases.json")))
        .RootElement.EnumerateArray()
        .ToDictionary(c => c.GetProperty("name").GetString()!);

    public static TheoryData<string> Names => [.. Cases.Keys];

    [Theory]
    [MemberData(nameof(Names))]
    public async Task TheRenderer_FindsTheRecordedErrors(string name)
    {
        var parityCase = Cases[name];
        var expected = parityCase.GetProperty("errors");
        var page = await chromium.Browser.NewPageAsync();
        try
        {
            page.SetDefaultTimeout(15_000);
            await page.RouteAsync("**/*", ServeAsync);
            await page.GotoAsync($"{Origin}/host.html");

            await AskAsync(page, $$"""{ type: 'host.hello', expectedOrigin: location.origin }""", "renderer.ready");
            await AskAsync(
                page,
                $$"""
                { type: 'host.loadForm', definition: {{parityCase.GetProperty("form").GetRawText()}},
                  draftData: {{parityCase.GetProperty("answers").GetRawText()}} }
                """,
                "renderer.formLoaded");

            // state holds the form as the renderer loaded it.
            var errors = await page.FrameLocator("#renderer").Locator("body").EvaluateAsync<string>("""
                () => JSON.stringify(validationCore.validateForm(state.formData).errors
                    .map(e => [e.sectionId, e.tabId, e.rowIndex, e.fieldId, e.kind, e.message]))
                """);
            Assert.Equal(
                JsonSerializer.Serialize(expected),
                JsonSerializer.Serialize(JsonDocument.Parse(errors).RootElement));

            Assert.Equal(
                expected.GetArrayLength() == 0 ? "renderer.submitted" : "renderer.validationBlocked",
                await AskAsync(
                    page, "{ type: 'host.requestSubmit' }", "renderer.submitted", "renderer.validationBlocked"));
        }
        finally
        {
            await page.CloseAsync();
        }
    }

    private static Task<string> AskAsync(IPage page, string message, params string[] answers) =>
        page.EvaluateAsync<string>($"() => ask({message}, ...{JsonSerializer.Serialize(answers)})")
            .WaitAsync(TimeSpan.FromSeconds(15));

    private static Task ServeAsync(IRoute route) => new Uri(route.Request.Url).AbsolutePath switch
    {
        "/host.html" => route.FulfillAsync(new() { ContentType = "text/html", Body = HostPage }),
        "/renderer.html" => route.FulfillAsync(new() { Path = RendererPath }),
        _ => route.FulfillAsync(new() { Status = 404 })
    };

    private static readonly string RendererPath = FindRenderer();

    private static string FindRenderer()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Dabbler.Tracker.slnx")))
        {
            folder = folder.Parent ?? throw new InvalidOperationException("The repository root was not found.");
        }

        return Path.Combine(folder.FullName, "src", "Dabbler.Tracker.Web", "wwwroot", "renderer", "index.html");
    }

    /// <summary>One browser for every case; each case has its own page.</summary>
    public sealed class Chromium : IAsyncLifetime
    {
        private IPlaywright _playwright = null!;

        public IBrowser Browser { get; private set; } = null!;

        public async Task InitializeAsync()
        {
            _playwright = await Playwright.CreateAsync();
            Browser = await _playwright.Chromium.LaunchAsync();
        }

        public async Task DisposeAsync()
        {
            await Browser.DisposeAsync();
            _playwright.Dispose();
        }
    }
}
