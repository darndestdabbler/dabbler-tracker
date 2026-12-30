using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Xunit;

namespace Dabbler.Tracker.EndToEnd;

/// <summary>What a person does to an item on its page, against the running app.</summary>
[Collection(RunningApp.AdminMailbox)]
public sealed partial class ItemPageTests
{
    [Fact]
    public async Task AnIssue_GoesFromBacklogToClosed_OnItsPage()
    {
        await using var app = await RunningApp.OpenAsync();
        var page = await app.NewPageAsync();
        await app.SignInAsync(page);
        await SubmitIssueAsync(page);
        var facts = page.GetByTestId("facts");
        await Assertions.Expect(facts).ToContainTextAsync("Backlog");

        await ButtonOf(page, "Edit").ClickAsync();
        await ButtonOf(page, "Add a criterion").ClickAsync();
        await page.Locator("#item-criterion-1").FillAsync("The file has every row");
        await ButtonOf(page, "Save").ClickAsync();
        await Assertions.Expect(page.GetByTestId("criteria")).ToContainTextAsync("The file has every row");

        // The fast track is offered, and its gate says what it wants.
        await ButtonOf(page, "Move to Develop").ClickAsync();
        await page.Locator("#move-reason").FillAsync("A clear bug");
        await ButtonOf(page, "Confirm").ClickAsync();
        await Assertions.Expect(page.GetByTestId("move-error")).ToContainTextAsync("approved acceptance criteria");

        await ButtonOf(page, "Move to Clarify").ClickAsync();
        await Assertions.Expect(facts).ToContainTextAsync("Clarify");

        await ButtonOf(page, "Close").ClickAsync();
        await page.GetByTestId("move-form").Locator(".mud-select").First.ClickAsync();
        await page.GetByRole(AriaRole.Option, new() { Name = "Won't do" }).ClickAsync();
        await page.Locator("#move-reason").FillAsync("Nobody uses the export");
        await ButtonOf(page, "Confirm").ClickAsync();

        await Assertions.Expect(facts).ToContainTextAsync("Closed: won't do");
        await Assertions.Expect(page.GetByTestId("timeline")).ToContainTextAsync("Nobody uses the export");
        await Assertions.Expect(page.GetByTestId("moves")).ToHaveCountAsync(0);
    }

    /// <summary>Creates a project and submits an issue in it, which leads to the issue's page.</summary>
    private static async Task SubmitIssueAsync(IPage page)
    {
        await RunningApp.GoToAsync(page, "/projects");
        await page.Locator("#new-project-name").FillAsync($"Item page {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}");
        await ButtonOf(page, "Create project").ClickAsync();
        await page.GetByTestId("new-item").ClickAsync();
        await page.GetByRole(AriaRole.Radio, new() { NameRegex = new Regex("^Issue") }).CheckAsync();
        await page.Locator("#title").FillAsync("The export stops halfway");
        await page.Locator("#description").FillAsync("The last rows are missing.");
        await ButtonOf(page, "Submit").ClickAsync();
        await page.WaitForURLAsync(ItemAddress());
    }

    private static ILocator ButtonOf(IPage page, string name) =>
        page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    [GeneratedRegex(@"/projects/\d+/items/\d+$")]
    private static partial Regex ItemAddress();
}
