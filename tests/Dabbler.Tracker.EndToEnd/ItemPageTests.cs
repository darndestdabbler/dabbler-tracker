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
        await SubmitIssueAsync(page, "Item page");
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

    [Fact]
    public async Task ATask_IsAddedReassignedAndCompleted_OnTheIssuesPage()
    {
        await using var app = await RunningApp.OpenAsync();
        var page = await app.NewPageAsync();
        await app.SignInAsync(page);
        await SubmitIssueAsync(page, "Item page");

        await ButtonOf(page, "Add task").ClickAsync();
        await page.Locator("#task-title").FillAsync("Write the last rows");
        await page.Locator("#task-description").FillAsync("The buffer is not flushed.");
        await page.Locator("#task-due-date").FillAsync("2099-01-08");
        await ButtonOf(page, "Add task").ClickAsync();
        var tasks = page.GetByTestId("tasks");
        await Assertions.Expect(tasks).ToContainTextAsync("TASK-2 Write the last rows");
        await Assertions.Expect(tasks).ToContainTextAsync("Due 8 Jan 2099");
        await Assertions.Expect(tasks.GetByTestId("assignee")).ToHaveTextAsync("Not assigned");
        await Assertions.Expect(page.GetByTestId("tasks-done")).ToContainTextAsync("0 of 1 done");

        await ButtonOf(page, "Reassign TASK-2").ClickAsync();
        await tasks.Locator(".mud-select").First.ClickAsync();
        // The person who created the project is its only member.
        await page.GetByRole(AriaRole.Option).ClickAsync();
        await ButtonOf(page, "Save").ClickAsync();
        await Assertions.Expect(tasks.GetByTestId("assignee")).ToContainTextAsync("Assigned to");
        await Assertions.Expect(tasks).ToContainTextAsync("Due 8 Jan 2099");

        await ButtonOf(page, "Start TASK-2").ClickAsync();
        await Assertions.Expect(page.GetByTestId("task-stage")).ToHaveTextAsync("Develop");
        await ButtonOf(page, "Complete TASK-2").ClickAsync();
        await Assertions.Expect(page.GetByTestId("task-stage")).ToHaveTextAsync("Done");
        await Assertions.Expect(page.GetByTestId("tasks-done")).ToContainTextAsync("1 of 1 done");
    }

    /// <summary>Creates a project, named with the time behind, and submits an issue in it, which leads to the issue's page.</summary>
    internal static async Task SubmitIssueAsync(IPage page, string projectName)
    {
        await RunningApp.GoToAsync(page, "/projects");
        await page.Locator("#new-project-name").FillAsync($"{projectName} {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}");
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
