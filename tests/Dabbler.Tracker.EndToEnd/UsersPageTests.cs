using Microsoft.Playwright;
using Xunit;

namespace Dabbler.Tracker.EndToEnd;

/// <summary>A user from their creation to the deletion of their personal data, against the running app.</summary>
[Collection(RunningApp.AdminMailbox)]
public sealed class UsersPageTests
{
    [Fact]
    public async Task AUser_IsAdded_GivenARole_Found_Deactivated_AndTheirDataDeleted()
    {
        await using var app = await RunningApp.OpenAsync();
        var page = await app.NewPageAsync();
        await app.SignInAsync(page);
        var name = $"User {DateTime.UtcNow:yyyyMMddHHmmss}";
        var email = $"{name.Replace(' ', '-').ToLowerInvariant()}@local.test";

        await page.GetByTestId("nav-drawer").GetByRole(AriaRole.Link, new() { Name = "Users" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "New User" }).ClickAsync();
        await page.GetByLabel("Email Address").FillAsync(email);
        await page.GetByLabel("Display Name").FillAsync(name);
        await page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await page.WaitForURLAsync($"{RunningApp.BaseUrl}/admin/users");
        await FindAsync(page, email);
        await page.GetByRole(AriaRole.Link, new() { Name = name }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("address")).ToHaveTextAsync(email);
        var address = new Uri(page.Url).AbsolutePath;

        try
        {
            await page.GetByRole(AriaRole.Link, new() { Name = "Change roles" }).ClickAsync();
            foreach (var change in new[] { "assigned", "removed", "assigned" })
            {
                await page.GetByRole(AriaRole.Button, new() { Name = "SystemAdmin" }).ClickAsync();
                await Assertions.Expect(page.Locator(".visually-hidden[role=status]"))
                    .ToHaveTextAsync($"Role 'SystemAdmin' {change}.");
            }

            await RunningApp.GoToAsync(page, address);
            await Assertions.Expect(page.GetByTestId("roles")).ToHaveTextAsync("SystemAdmin");

            await page.GetByRole(AriaRole.Button, new() { Name = "Deactivate" }).ClickAsync();
            await Assertions.Expect(page.GetByTestId("inactive")).ToBeVisibleAsync();
        }
        finally
        {
            // No SystemAdmin is left behind, whatever failed.
            await RunningApp.GoToAsync(page, address);
            await page.GetByRole(AriaRole.Button, new() { Name = "Delete personal data" }).ClickAsync();
            await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Delete" }).ClickAsync();
            await page.WaitForURLAsync($"{RunningApp.BaseUrl}/admin/users");
        }

        await page.Locator("#search-users").FillAsync(email);
        await Assertions.Expect(page.GetByTestId("none-found")).ToBeVisibleAsync();
    }

    /// <summary>The roles and the audit read SQL Server, whose history tables no other test has.</summary>
    [Fact]
    public async Task TheRolesAndTheAudit_Open()
    {
        await using var app = await RunningApp.OpenAsync();
        var page = await app.NewPageAsync();
        await app.SignInAsync(page);

        await RunningApp.GoToAsync(page, "/admin/roles");
        await Assertions.Expect(page.GetByRole(AriaRole.Cell, new() { Name = "SystemAdmin", Exact = true }))
            .ToBeVisibleAsync();

        await RunningApp.GoToAsync(page, "/admin/audit");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Audit Log" })).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#blazor-error-ui")).ToBeHiddenAsync();
    }

    private static async Task FindAsync(IPage page, string search)
    {
        await page.Locator("#search-users").FillAsync(search);
        await Assertions.Expect(page.GetByTestId("found-users").Locator("tbody tr")).ToHaveCountAsync(1);
    }
}
