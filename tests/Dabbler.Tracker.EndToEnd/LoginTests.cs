using Microsoft.Playwright;
using Xunit;

namespace Dabbler.Tracker.EndToEnd;

/// <summary>Signing in by 6-digit code, against the running app.</summary>
[Collection(RunningApp.AdminMailbox)]
public sealed class LoginTests
{
    [Fact]
    public async Task SignedOutUser_SignsInWithCodeFromMail_AndSeesThemselvesFromTheApi()
    {
        await using var app = await RunningApp.OpenAsync();
        var page = await app.NewPageAsync();

        await app.SignInAsync(page);

        await Assertions.Expect(page.GetByTestId("api-user")).ToContainTextAsync(RunningApp.AdminEmail);
    }
}
