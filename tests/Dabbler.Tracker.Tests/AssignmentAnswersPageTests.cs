using System.Net;
using Bunit;
using Dabbler.Tracker.Shared.Attachments;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Components.Shared;
using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class AssignmentAnswersPageTests : BunitContext, IAsyncLifetime
{
    private const string Get = "GET api/projects/7/assignments/5";
    private const string Definition = """{"formTitle":"Export questions"}""";
    private const string Answers = """{"formTitle":"Export questions","n":1.0}""";

    private static readonly DateTime Sent = new(2026, 12, 29, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Saved = new(2026, 12, 30, 14, 5, 0, DateTimeKind.Utc);

    private readonly FakeTrackerApi _api = new();

    public AssignmentAnswersPageTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void ShowsTheFormAsItsPersonFilledItIn_ReadOnly_WithItsFiles()
    {
        _api.Answer(Get, new ProjectAssignmentAnswersDto(
            new(5, "Export questions", false, new(1, "REQ-1", "Export"), new(RoundKind.Clarify, 2), new(11, "Bob"), Sent,
                AssignmentState.Submitted, new(Saved, Saved)),
            Definition, Answers, [new AttachmentDto(4, "screen.png", "image/png", 2000, "")]));

        var page = RenderPage("?State=Submitted");

        Assert.Equal("Export questions", page.Find("h1").TextContent);
        var about = page.Find("[data-testid=about]").TextContent;
        Assert.Contains("REQ-1 Export", about);
        Assert.Contains("Clarify round 2", about);
        Assert.Contains("Sent to Bob on 29 Dec 2026, 09:00 UTC", about);
        Assert.Contains("Submitted 30 Dec 2026, 14:05 UTC", page.Find("[data-testid=state]").TextContent);
        var host = page.FindComponent<RendererHost>().Instance;
        Assert.Equal((Definition, Answers, true), (host.DefinitionJson, host.DraftJson, host.ReadOnly));
        Assert.Empty(page.FindAll("button"));
        var file = page.Find("[data-testid=files] a");
        Assert.Equal(("screen.png", "/projects/7/assignments/5/attachments/4"), (file.TextContent, file.GetAttribute("href")));
        Assert.Equal("/projects/7/assignments?State=Submitted", page.Find("a").GetAttribute("href"));
    }

    [Fact]
    public void AnAssignmentWithoutAnswers_ShowsTheBlankForm_AndSaysSo()
    {
        _api.Answer(Get, new ProjectAssignmentAnswersDto(
            new(5, "Survey", false, null, null, new(11, "Bob"), Sent, AssignmentState.NotOpened, null),
            Definition, null, []));

        var page = RenderPage();

        Assert.Matches(@"Not opened\.\s+The form below is blank", page.Find("[data-testid=state]").TextContent);
        Assert.Null(page.FindComponent<RendererHost>().Instance.DraftJson);
        Assert.Empty(page.FindAll("[data-testid=files]"));
    }

    [Fact]
    public void WhenTheApiRefuses_ThePageShowsOnlyTheReason()
    {
        _api.Refuse(Get, HttpStatusCode.Forbidden, new { detail = "Only a PM can." });

        var page = RenderPage();

        Assert.Contains("Only a PM can.", page.Find("[data-testid=error]").TextContent);
        Assert.Empty(page.FindComponents<RendererHost>());
    }

    private IRenderedComponent<AssignmentAnswersPage> RenderPage(string query = "")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/projects/7/assignments/5" + query);
        return Render<AssignmentAnswersPage>(parameters => parameters
            .Add(p => p.ProjectId, 7)
            .Add(p => p.AssignmentId, 5));
    }
}
