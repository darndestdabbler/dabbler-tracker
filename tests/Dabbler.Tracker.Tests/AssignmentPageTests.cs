using System.Net;
using Bunit;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Components.Shared;
using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class AssignmentPageTests : BunitContext, IAsyncLifetime
{
    private const string Definition = """{"formTitle":"Feedback"}""";
    private const string Answers = """{"formTitle":"Feedback","n":1.0}""";
    private const string Get = "GET api/form-assignments/5";
    private const string SaveDraft = "POST api/form-assignments/5/response/save-draft";
    private const string Submit = "POST api/form-assignments/5/response/submit";

    private static readonly DateTime Saved = new(2026, 12, 23, 14, 5, 0, DateTimeKind.Utc);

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
        _api.Answer(Get, Assigned());

        var page = RenderPage();

        Assert.Equal("Feedback", page.Find("h1").TextContent);
        Assert.Equal("Website", page.Find("[data-testid=project]").TextContent);
        var host = Host(page);
        Assert.Equal(Definition, host.DefinitionJson);
        Assert.Null(host.DraftJson);
        Assert.Empty(page.FindAll("[data-testid=draft-saved]"));
    }

    [Fact]
    public void ASavedDraft_IsResumed()
    {
        _api.Answer(Get, Assigned(Answers, new FormResponseDto(Saved, null)));

        var page = RenderPage();

        Assert.Equal(Answers, Host(page).DraftJson);
        Assert.Contains("23 December 2026 at 14:05 UTC", page.Find("[data-testid=draft-saved]").TextContent);
    }

    [Fact]
    public void ASubmittedForm_ShowsItsReceiptAndNoForm()
    {
        _api.Answer(Get, Assigned(Answers, new FormResponseDto(Saved, Saved)));

        var page = RenderPage();

        Assert.Contains("23 December 2026 at 14:05 UTC", page.Find("[data-testid=submitted]").TextContent);
        Assert.Empty(page.FindComponents<RendererHost>());
    }

    [Fact]
    public async Task SavingTwice_SendsTheTimeOfTheFirstSaveWithTheSecond()
    {
        _api.Answer(Get, Assigned());
        _api.Answer(SaveDraft, new FormResponseDto(Saved, null));
        var page = RenderPage();

        await page.InvokeAsync(() => Host(page).DraftSaved(Answers));
        await page.InvokeAsync(() => Host(page).DraftSaved(Answers));

        Assert.Equal(
            [
                Get,
                $$"""{{SaveDraft}} {"data":{{Answers}},"lastSavedAtUtc":null}""",
                $$"""{{SaveDraft}} {"data":{{Answers}},"lastSavedAtUtc":"2026-12-23T14:05:00Z"}"""
            ],
            _api.Requests);
        Assert.Contains("Draft saved", page.Find("[data-testid=draft-saved]").TextContent);
    }

    [Fact]
    public async Task Submitting_ReplacesTheFormWithTheReceipt()
    {
        _api.Answer(Get, Assigned());
        _api.Answer(Submit, new FormResponseDto(Saved, Saved));
        var page = RenderPage();

        await page.InvokeAsync(() => Host(page).Submitted(Answers));

        Assert.Contains("You submitted this form", page.Find("[data-testid=submitted]").TextContent);
        Assert.Empty(page.FindComponents<RendererHost>());
    }

    [Fact]
    public async Task ARefusedSubmit_KeepsTheFormAndSaysWhy()
    {
        _api.Answer(Get, Assigned());
        _api.Refuse(Submit, HttpStatusCode.Conflict, new { detail = "Saved in another window." });
        var page = RenderPage();
        var host = Host(page);

        await page.InvokeAsync(() => host.Submitted(Answers));

        var message = page.Find("[data-testid=not-stored]").TextContent;
        Assert.Contains("Your answers were not stored. Saved in another window.", message);
        Assert.Same(host, Host(page));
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

    private static AssignedFormDto Assigned(string? answers = null, FormResponseDto? response = null) =>
        new(5, "Feedback", "Website", Definition, answers, response);

    private static RendererHost Host(IRenderedComponent<AssignmentPage> page) =>
        page.FindComponent<RendererHost>().Instance;

    private IRenderedComponent<AssignmentPage> RenderPage() =>
        Render<AssignmentPage>(parameters => parameters.Add(page => page.AssignmentId, 5));
}
