using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Xunit;

namespace Dabbler.Tracker.EndToEnd;

/// <summary>
/// The running app in a browser, and Mailpit's HTTP API, which has the mail it
/// sent. TRACKER_BASE_URL and MAILPIT_URL name them; the defaults are the local
/// ports. Tests that use it share the admin's mailbox, so they are in the
/// collection <see cref="AdminMailbox"/>, which runs them one at a time.
/// </summary>
public sealed partial class RunningApp : IAsyncDisposable
{
    public const string AdminMailbox = "Admin mailbox";
    public const string AdminEmail = "admin@local.test";

    public static readonly string BaseUrl =
        (Environment.GetEnvironmentVariable("TRACKER_BASE_URL") ?? "http://localhost:5010").TrimEnd('/');

    private static readonly Uri MailpitUrl =
        new(Environment.GetEnvironmentVariable("MAILPIT_URL") ?? "http://localhost:8025");

    private readonly HttpClient _mailpit = new() { BaseAddress = MailpitUrl, Timeout = TimeSpan.FromSeconds(10) };
    private readonly IPlaywright _playwright;
    private readonly IBrowser _browser;

    private RunningApp(IPlaywright playwright, IBrowser browser) => (_playwright, _browser) = (playwright, browser);

    public static async Task<RunningApp> OpenAsync()
    {
        Assertions.SetDefaultExpectTimeout(30_000);
        var playwright = await Playwright.CreateAsync();
        return new RunningApp(playwright, await playwright.Chromium.LaunchAsync());
    }

    public async ValueTask DisposeAsync()
    {
        await _browser.DisposeAsync();
        _playwright.Dispose();
        _mailpit.Dispose();
    }

    /// <summary>A page of someone who is not signed in, whatever the other pages are.</summary>
    public async Task<IPage> NewPageAsync()
    {
        var page = await _browser.NewPageAsync();
        page.SetDefaultTimeout(30_000);
        return page;
    }

    /// <summary>
    /// Records a page for as long as the script on it runs, and writes the
    /// recording, a WebM file, into the folder.
    /// </summary>
    public async Task<string> RecordAsync(string html, TimeSpan duration, string folder)
    {
        await using var context = await _browser.NewContextAsync(new() { RecordVideoDir = folder });
        var page = await context.NewPageAsync();
        await page.SetContentAsync(html);
        await page.WaitForTimeoutAsync((float)duration.TotalMilliseconds);
        // The file is complete once the context is closed.
        await context.CloseAsync();
        return await page.Video!.PathAsync();
    }

    /// <summary>Signs the admin in with the 6-digit code from the mail, which leads to the home page.</summary>
    public async Task SignInAsync(IPage page)
    {
        await page.GotoAsync($"{BaseUrl}/");
        await page.WaitForURLAsync(new Regex("/login"));
        await WaitForBlazorAsync(page);

        var previous = await NewestMessageIdAsync();
        await page.Locator("input[type='email']").FillAsync(AdminEmail);
        await page.GetByRole(AriaRole.Button, new() { Name = "Send sign-in link" }).ClickAsync();

        await page.Locator("input[maxlength='6']").FillAsync(await ReadCodeAsync(previous));
        await page.GetByRole(AriaRole.Button, new() { Name = "Verify code" }).ClickAsync();

        await page.WaitForURLAsync($"{BaseUrl}/");
        await WaitForBlazorAsync(page);
    }

    /// <summary>Opens a page of the app, by its path.</summary>
    public static async Task GoToAsync(IPage page, string path)
    {
        await page.GotoAsync(BaseUrl + path);
        await WaitForBlazorAsync(page);
    }

    /// <summary>
    /// Dabbler.Testing.Blazor sets data-blazor-ready once the interactive circuit
    /// has rendered, so input is not typed into a page that cannot hear it yet.
    /// </summary>
    public static Task WaitForBlazorAsync(IPage page) =>
        Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("data-blazor-ready", "true");

    /// <summary>The 6-digit code mailed to the admin after <paramref name="previousId"/>.</summary>
    public async Task<string> ReadCodeAsync(string? previousId)
    {
        var match = CodePattern().Match(await ReadMailAsync(previousId));
        Assert.True(match.Success, "The mail carries no 6-digit code.");
        return match.Groups[1].Value;
    }

    /// <summary>The newest mail to the admin, as HTML, once there is one after <paramref name="previousId"/>.</summary>
    public async Task<string> ReadMailAsync(string? previousId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            var newest = await NewestMessageIdAsync();
            if (newest is not null && newest != previousId)
            {
                return (await _mailpit.GetFromJsonAsync<MailpitMessage>($"api/v1/message/{newest}"))!.Html;
            }

            await Task.Delay(250);
        }

        throw new TimeoutException($"No mail reached {AdminEmail} in Mailpit within 30 seconds.");
    }

    public async Task<string?> NewestMessageIdAsync()
    {
        var query = Uri.EscapeDataString($"to:{AdminEmail}");
        var result = await _mailpit.GetFromJsonAsync<MailpitSearch>($"api/v1/search?query={query}&limit=1");
        return result!.Messages.FirstOrDefault()?.Id;
    }

    [GeneratedRegex(@"<strong>(\d{6})</strong>")]
    private static partial Regex CodePattern();

    private sealed record MailpitSearch([property: JsonPropertyName("messages")] List<MailpitSummary> Messages);

    private sealed record MailpitSummary([property: JsonPropertyName("ID")] string Id);

    private sealed record MailpitMessage([property: JsonPropertyName("HTML")] string Html);
}
