using System.Net;
using Bunit;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class AssignmentPageTests : BunitContext, IAsyncLifetime
{
    private readonly FakeTrackerApi _api = new();

    public AssignmentPageTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void ShowsTheFormAndItsProject()
    {
        _api.Answer("GET api/form-assignments/5", new AssignedFormDto(5, "Feedback", "Website"));

        var page = RenderPage();

        Assert.Equal("Feedback", page.Find("h1").TextContent);
        Assert.Equal("Website", page.Find("[data-testid=project]").TextContent);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "not found")]
    [InlineData(HttpStatusCode.Forbidden, "refused the request (403)")]
    public void AnAssignmentTheApiRefuses_ShowsOnlyTheReason(HttpStatusCode status, string reason)
    {
        _api.Answer("GET api/form-assignments/5", status: status);

        var page = RenderPage();

        Assert.Contains(reason, page.Find("[data-testid=error]").TextContent);
        Assert.Empty(page.FindAll("h1"));
    }

    [Fact]
    public void NeedsASignedInUser_ButNoRole()
    {
        var authorize = Assert.Single(
            typeof(AssignmentPage).GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
                .Cast<AuthorizeAttribute>());

        Assert.Null(authorize.Policy);
        Assert.Null(authorize.Roles);
    }

    private IRenderedComponent<AssignmentPage> RenderPage() =>
        Render<AssignmentPage>(parameters => parameters.Add(page => page.AssignmentId, 5));
}
