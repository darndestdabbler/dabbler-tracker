using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Xunit;

namespace Dabbler.Tracker.EndToEnd;

/// <summary>
/// Signing in by 6-digit code, against the running app and Mailpit's HTTP API.
/// TRACKER_BASE_URL and MAILPIT_URL name them; the defaults are the local ports.
/// </summary>
public sealed partial class LoginTests : IAsyncLifetime
{
    private const string AdminEmail = "admin@local.test";

    private static readonly string BaseUrl =
        (Environment.GetEnvironmentVariable("TRACKER_BASE_URL") ?? "http://localhost:5010").TrimEnd('/');

    private static readonly Uri MailpitUrl =
        new(Environment.GetEnvironmentVariable("MAILPIT_URL") ?? "http://localhost:8025");

    private readonly HttpClient _mailpit = new() { BaseAddress = MailpitUrl, Timeout = TimeSpan.FromSeconds(10) };
    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;

    public async Task InitializeAsync()
    {
        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync();
    }

    public async Task DisposeAsync()
    {
        await _browser.DisposeAsync();
        _playwright.Dispose();
        _mailpit.Dispose();
    }

    [Fact]
    public async Task SignedOutUser_SignsInWithCodeFromMail_AndSeesThemselvesFromTheApi()
    {
        var page = await _browser.NewPageAsync();
        page.SetDefaultTimeout(30_000);
        Assertions.SetDefaultExpectTimeout(30_000);

        await page.GotoAsync($"{BaseUrl}/");
        await page.WaitForURLAsync(new Regex("/login"));
        await WaitForBlazorAsync(page);

        var previous = await NewestMessageIdAsync();
        await page.Locator("input[type='email']").FillAsync(AdminEmail);
        await page.GetByRole(AriaRole.Button, new() { Name = "Send sign-in link" }).ClickAsync();

        var code = await ReadCodeAsync(previous);
        await page.Locator("input[maxlength='6']").FillAsync(code);
        await page.GetByRole(AriaRole.Button, new() { Name = "Verify code" }).ClickAsync();

        await page.WaitForURLAsync($"{BaseUrl}/");
        await WaitForBlazorAsync(page);
        await Assertions.Expect(page.GetByTestId("api-user")).ToContainTextAsync(AdminEmail);
    }

    /// <summary>
    /// Dabbler.Testing.Blazor sets data-blazor-ready once the interactive circuit
    /// has rendered, so input is not typed into a page that cannot hear it yet.
    /// </summary>
    private static Task WaitForBlazorAsync(IPage page) =>
        Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("data-blazor-ready", "true");

    /// <summary>The newest 6-digit code mailed to the admin after <paramref name="previousId"/>.</summary>
    private async Task<string> ReadCodeAsync(string? previousId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            var newest = await NewestMessageIdAsync();
            if (newest is not null && newest != previousId)
            {
                var message = await _mailpit.GetFromJsonAsync<MailpitMessage>($"api/v1/message/{newest}");
                var match = CodePattern().Match(message!.Html);
                Assert.True(match.Success, "The sign-in mail carries no 6-digit code.");
                return match.Groups[1].Value;
            }

            await Task.Delay(250);
        }

        throw new TimeoutException($"No sign-in mail reached {AdminEmail} in Mailpit within 30 seconds.");
    }

    private async Task<string?> NewestMessageIdAsync()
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
