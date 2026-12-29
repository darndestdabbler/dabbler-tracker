using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.Playwright;
using Xunit;

namespace Dabbler.Tracker.EndToEnd;

/// <summary>
/// The part of docs/walkthrough.md that brings in an application with nothing
/// written down: what was inferred from samples/csv-parser is imported with a
/// project's token, and a PM goes through it. TRACKER_API_URL names the Api;
/// the default is that of development.
/// </summary>
[Collection(RunningApp.AdminMailbox)]
public sealed class BaselineWalkthroughTests
{
    private const string Confirmed = "The file starts with a fixed header";
    private const string SkippedRow = "A row with an invalid date of birth is skipped";

    [Fact]
    public async Task TheSampleBaseline_IsImported_AndTheSkippedRowBecomesAnIssue()
    {
        await using var app = await RunningApp.OpenAsync();
        var page = await app.NewPageAsync();
        await app.SignInAsync(page);
        await RunningApp.GoToAsync(page, "/projects");
        await page.Locator("#new-project-name").FillAsync($"CSV parser {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Create project" }).ClickAsync();
        await page.GetByTestId("api-tokens").ClickAsync();

        var imported = await ImportAsync(await IssueTokenAsync(page));
        Assert.All(imported, requirement => Assert.Equal(BaselineImportOutcome.Created, requirement.Outcome));

        await page.GetByRole(AriaRole.Link, new() { Name = "Back to the project" }).ClickAsync();
        await page.GetByTestId("baseline").ClickAsync();
        await ExpectTabAsync(page, $"Not yet verified ({imported.Count})");

        await Requirement(page, Confirmed).GetByRole(AriaRole.Button, new() { Name = "Confirm" }).ClickAsync();
        await ExpectTabAsync(page, "Verified (1)");

        await Requirement(page, SkippedRow).GetByRole(AriaRole.Button, new() { Name = "Not intended" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Close and make an issue" }).ClickAsync();
        await ExpectTabAsync(page, $"Not yet verified ({imported.Count - 2})");

        await page.GetByRole(AriaRole.Link, new() { Name = "Back to the project" }).ClickAsync();
        await page.GetByTestId("work-items").ClickAsync();
        var backlog = page.GetByRole(AriaRole.Region, new() { Name = "Backlog" });
        await backlog.GetByRole(AriaRole.Link, new() { Name = SkippedRow }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("facts")).ToContainTextAsync("Issue · Backlog");
        await Assertions.Expect(page.GetByTestId("specification"))
            .ToContainTextAsync("CsvParser.Parser/PersonCsvParser.cs");

        var requirement = imported.Single(r => r.InferenceKey == "rows/invalid-date");
        await Assertions.Expect(page.GetByTestId("links")).ToContainTextAsync($"{requirement.Key} {SkippedRow}");
    }

    private static async Task<string> IssueTokenAsync(IPage page)
    {
        await page.Locator("#token-name").FillAsync("The agent that reads the code");
        await page.GetByRole(AriaRole.Button, new() { Name = "Issue token" }).ClickAsync();
        return await page.Locator("#issued-token").InputValueAsync();
    }

    /// <summary>Posts the batch as it is on disk, as an agent would.</summary>
    private static async Task<List<ImportedRequirementDto>> ImportAsync(string token)
    {
        using var api = new HttpClient
        {
            BaseAddress = new Uri(Environment.GetEnvironmentVariable("TRACKER_API_URL") ?? "http://localhost:5020"),
            Timeout = TimeSpan.FromSeconds(30)
        };
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var batch = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "csv-parser-baseline.json"));
        var response = await api.PostAsync(
            "api/dabbler/baseline", new StringContent(batch, Encoding.UTF8, "application/json"));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<List<ImportedRequirementDto>>())!;
    }

    private static ILocator Requirement(IPage page, string title) =>
        page.GetByTestId("requirement").Filter(new() { HasText = title });

    private static Task ExpectTabAsync(IPage page, string label) =>
        Assertions.Expect(page.GetByRole(AriaRole.Tab, new() { Name = label, Exact = true })).ToBeVisibleAsync();
}
