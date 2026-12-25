using System.Net;
using AngleSharp.Dom;
using Bunit;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Data;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class ApiTokensPageTests : BunitContext, IAsyncLifetime
{
    private const string Tokens = "api/projects/7/api-tokens";

    private static readonly DateTime Issued = new(2026, 12, 24, 9, 5, 0, DateTimeKind.Utc);

    private readonly FakeTrackerApi _api = new();

    public ApiTokensPageTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;

        _api.Answer($"GET {Tokens}", new List<ApiTokenDto>
        {
            new(2, "Build server", Issued, null),
            new(1, "Old laptop", Issued, Issued.AddHours(1))
        });
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    // MudBlazor's dialog service can only be disposed of asynchronously, and
    // xUnit would otherwise call Dispose alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void Tokens_AreListed_AndOnlyAnActiveOneCanBeRevoked()
    {
        var page = RenderPage();

        Assert.Equal(
            ["Build server", "Old laptop"], page.FindAll("tbody td:first-child").Select(cell => cell.TextContent));
        Assert.Equal(
            ["Active", "Revoked 24 Dec 2026, 10:05 UTC"],
            page.FindAll("tbody td:nth-child(3)").Select(cell => cell.TextContent));
        Assert.Single(page.FindAll("tbody button"));
        Assert.Single(page.FindAll("button[aria-label='Revoke Build server']"));
        Assert.Empty(page.FindAll("#issued-token"));
    }

    [Fact]
    public void AProjectWithoutTokens_SaysSo()
    {
        _api.Answer($"GET {Tokens}", new List<ApiTokenDto>());

        var page = RenderPage();

        Assert.Single(page.FindAll("[data-testid=no-tokens]"));
    }

    [Fact]
    public void SomeoneTheApiRefuses_SeesOnlyTheReason()
    {
        _api.Refuse($"GET {Tokens}", HttpStatusCode.Forbidden,
            new { detail = "Only a PM of the project can do this." });

        var page = RenderPage();

        Assert.Contains("Only a PM", Error(page));
        Assert.Empty(page.FindAll("form"));
    }

    [Fact]
    public async Task Issue_SendsTheName_AndShowsTheTokenOnce()
    {
        _api.Answer($"POST {Tokens}", new IssuedApiTokenDto("the-token"));
        var page = RenderPage();
        Assert.True(Button(page, "Issue token").HasAttribute("disabled"));

        await IssueAsync(page);

        Assert.Contains($$"""POST {{Tokens}} {"name":"dabbler"}""", _api.Requests);
        Assert.Equal("the-token", page.Find("#issued-token").GetAttribute("value"));
        Assert.Equal("", page.Find("#token-name").GetAttribute("value") ?? "");
        Assert.DoesNotContain("the-token", RenderPage().Markup);
    }

    [Fact]
    public async Task Issue_StillShowsTheToken_WhenTheListCannotBeReadAgain()
    {
        _api.Answer($"POST {Tokens}", new IssuedApiTokenDto("the-token"));
        var page = RenderPage();
        _api.Answer($"GET {Tokens}", status: HttpStatusCode.InternalServerError);

        await IssueAsync(page);

        Assert.Equal("the-token", page.Find("#issued-token").GetAttribute("value"));
        Assert.NotEmpty(Error(page));
    }

    [Fact]
    public async Task Issue_WhenRefused_ShowsTheReason_AndKeepsTheName()
    {
        _api.Refuse($"POST {Tokens}", HttpStatusCode.Forbidden,
            new { detail = "Only a PM of the project can do this." });
        var page = RenderPage();

        await IssueAsync(page);

        Assert.Contains("Only a PM", Error(page));
        Assert.Equal("dabbler", page.Find("#token-name").GetAttribute("value"));
        Assert.Empty(page.FindAll("#issued-token"));
    }

    [Theory]
    [InlineData("Revoke", true)]
    [InlineData("Cancel", false)]
    public async Task Revoke_AsksFirst(string answer, bool revokes)
    {
        _api.Answer($"POST {Tokens}/2/revoke", status: HttpStatusCode.NoContent);
        var dialogs = Render<MudDialogProvider>();
        var page = RenderPage();

        var revoking = page.Find("button[aria-label='Revoke Build server']").ClickAsync(new());
        dialogs.WaitForElement(".mud-dialog");
        await Button(dialogs, answer).ClickAsync(new());
        await revoking;

        Assert.Equal(revokes, _api.Requests.Contains($"POST {Tokens}/2/revoke"));
    }

    private IRenderedComponent<ApiTokensPage> RenderPage() =>
        Render<ApiTokensPage>(parameters => parameters.Add(p => p.ProjectId, 7));

    private static async Task IssueAsync(IRenderedComponent<ApiTokensPage> page)
    {
        await page.Find("#token-name").InputAsync("dabbler");
        await page.Find("[data-testid=issue]").SubmitAsync();
    }

    private static IElement Button<T>(IRenderedComponent<T> component, string label)
        where T : Microsoft.AspNetCore.Components.IComponent =>
        component.FindAll("button").Single(button => button.TextContent.Trim() == label);

    private static string Error(IRenderedComponent<ApiTokensPage> page) =>
        page.Find("[data-testid=error]").TextContent;
}
