using Bunit;
using Dabbler.Tracker.Web.Components.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Dabbler.Tracker.Tests;

/// <summary>
/// A signed-out user who reaches a protected page is sent to the login page,
/// with that page as the place to return to.
/// </summary>
public sealed class RedirectToLoginTests : BunitContext
{
    [Fact]
    public void SignedOutUser_IsSentToLogin_WithReturnUrl()
    {
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/projects/7?tab=board");

        Render<RedirectToLogin>();

        Assert.Equal(
            "http://localhost/login?returnUrl=%2Fprojects%2F7%3Ftab%3Dboard",
            navigation.Uri);
    }
}
