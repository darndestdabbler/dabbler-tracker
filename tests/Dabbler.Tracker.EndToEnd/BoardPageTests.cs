using Microsoft.Playwright;
using Xunit;

namespace Dabbler.Tracker.EndToEnd;

/// <summary>A card dragged across the board, against the running app.</summary>
[Collection(RunningApp.AdminMailbox)]
public sealed class BoardPageTests
{
    [Fact]
    public async Task ACard_DraggedToAnotherColumn_IsInThatStage()
    {
        await using var app = await RunningApp.OpenAsync();
        var page = await app.NewPageAsync();
        await app.SignInAsync(page);
        await ItemPageTests.SubmitIssueAsync(page, "Board");
        var item = new Uri(page.Url).AbsolutePath;
        await RunningApp.GoToAsync(page, item[..item.IndexOf("/items/", StringComparison.Ordinal)] + "/board");
        var card = page.GetByTestId("card");
        await Assertions.Expect(Column(page, "Backlog").GetByTestId("card")).ToHaveCountAsync(1);

        await card.DragToAsync(Column(page, "Clarify"));

        await Assertions.Expect(page.GetByTestId("moved")).ToHaveTextAsync("ISS-1 is now in Clarify.");
        await Assertions.Expect(Column(page, "Clarify").GetByTestId("card")).ToHaveCountAsync(1);
        await RunningApp.GoToAsync(page, item);
        await Assertions.Expect(page.GetByTestId("facts")).ToContainTextAsync("Clarify");
    }

    private static ILocator Column(IPage page, string stage) => page.Locator($".board-column[aria-labelledby=stage-{stage}]");
}
