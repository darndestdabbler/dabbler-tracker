using System.Security.Claims;
using Bunit;
using Dabbler.Tracker.Web.Components.Shared;
using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class AccessDeniedCardTests : BunitContext, IAsyncLifetime
{
    public AccessDeniedCardTests()
    {
        Services.AddMudServices();
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.GetRequiredService<NavigationManager>().NavigateTo("/projects/7?tab=board");
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void ASessionThatAFormLinkOpened_IsToldItIsForOneForm_AndLinkedToItAndToTheLogin()
    {
        var card = RenderFor(new Claim(FormLinkSession.AssignmentClaimType, "5"));

        Assert.Contains("this sign-in is for that one form only", card.Markup);
        Assert.DoesNotContain("your administrator", card.Markup);
        Assert.Equal("/assignments/5", card.Find("[data-testid=access-denied-form-link]").GetAttribute("href"));
        Assert.Equal(
            "/login?returnUrl=%2Fprojects%2F7%3Ftab%3Dboard",
            card.Find("[data-testid=access-denied-sign-in]").GetAttribute("href"));
        Assert.Empty(card.FindAll("[data-testid=access-denied-back-button]"));
    }

    [Fact]
    public void AnyoneElse_IsSentToTheAdministrator_AndBackToHome()
    {
        var card = RenderFor();

        Assert.Contains("please request it from your administrator", card.Markup);
        Assert.DoesNotContain("one form only", card.Markup);
        Assert.Empty(card.FindAll("[data-testid=access-denied-form-link], [data-testid=access-denied-sign-in]"));
        card.Find("[data-testid=access-denied-back-button]").Click();
        Assert.Equal("http://localhost/", Services.GetRequiredService<NavigationManager>().Uri);
    }

    private IRenderedComponent<AccessDeniedCard> RenderFor(params Claim[] claims) =>
        Render<AccessDeniedCard>(parameters => parameters.Add(
            card => card.User, new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies"))));
}
