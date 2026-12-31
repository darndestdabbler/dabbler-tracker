using System.Net;
using Bunit;
using Dabbler.Tracker.Shared.Attachments;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Components.Shared;
using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class AssignmentPageTests : BunitContext, IAsyncLifetime
{
    private const string Definition = """{"formTitle":"Feedback"}""";
    private const string Answers = """{"formTitle":"Feedback","n":1.0}""";
    private const string Get = "GET api/form-assignments/5";
    private const string Limits = "GET api/attachment-limits";
    private const string SaveDraft = "POST api/form-assignments/5/response/save-draft";
    private const string Attach = "POST api/form-assignments/5/response/attachments";
    private const string Submit = "POST api/form-assignments/5/response/submit";

    private static readonly DateTime Saved = new(2026, 12, 23, 14, 5, 0, DateTimeKind.Utc);

    private readonly FakeTrackerApi _api = new();
    private readonly BunitJSModuleInterop _bridge;

    public AssignmentPageTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;
        _bridge = JSInterop.SetupModule("./js/renderer-bridge.js").SetupModule("createHost", _ => true);
        _bridge.Mode = JSRuntimeMode.Loose;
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
        Assert.Empty(page.FindAll("[data-testid=corrected]"));
        Assert.Empty(page.FindComponents<RendererHost>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACancelledForm_SaysByWhomWhenAndWhy_AndShowsNoForm(bool hasDraft)
    {
        _api.Answer(Get, Assigned(hasDraft ? Answers : null, hasDraft ? new FormResponseDto(Saved, null) : null) with
        {
            Cancellation = new("Ann", Saved.AddDays(1), "Not needed")
        });

        var page = RenderPage();

        var cancelled = page.Find("[data-testid=cancelled]").TextContent;
        Assert.Contains("Ann cancelled this form on 24 December 2026 at 14:05 UTC", cancelled);
        Assert.Contains("Reason: Not needed", cancelled);
        Assert.Empty(page.FindComponents<RendererHost>());
        Assert.Empty(page.FindComponents<FilePicker>());
    }

    [Fact]
    public void ACorrectedForm_SaysByWhomAndWhen_AndWhy()
    {
        _api.Answer(Get, Assigned(Answers, new FormResponseDto(Saved, Saved)) with
        {
            LastCorrection = new(1, "Ann", Saved.AddDays(1), "You called")
        });

        var page = RenderPage();

        var corrected = page.Find("[data-testid=corrected]").TextContent;
        Assert.Contains("Ann corrected your answers on 24 December 2026 at 14:05 UTC", corrected);
        Assert.Contains("Reason: You called", corrected);
        Assert.Contains("You submitted this form", page.Find("[data-testid=submitted]").TextContent);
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
                Limits,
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

    [Fact]
    public void TheFiles_AreFoldedToOneLine_ThatOpensAndCloses()
    {
        _api.Answer(Get, Assigned(Answers, new FormResponseDto(Saved, null)) with
        {
            Attachments = [new(1, "image.png", "image/png", 3, "")]
        });
        var page = RenderPage();

        Assert.Equal("Files for your answers (1)", page.Find(".fold").TextContent.Trim());
        AssertFilesAreOpen(page, false);

        page.Find(".fold").Click();
        AssertFilesAreOpen(page, true);

        page.Find(".fold").Click();
        AssertFilesAreOpen(page, false);
    }

    [Fact]
    public void AFileThatIsPasted_OpensTheFoldedFiles()
    {
        _api.Answer(Get, Assigned(Answers, new FormResponseDto(Saved, null)));
        _api.Answer(Attach, new AttachmentDto(1, "image.png", "image/png", 3, ""));
        var page = RenderPage();

        Choose(page, "image.png");

        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-testid=attached] li")));
        AssertFilesAreOpen(page, true);
    }

    [Fact]
    public async Task TheFirstFile_IsAttachedOnceTheAnswersSoFarAreSaved()
    {
        _api.Answer(Get, Assigned());
        _api.Answer(SaveDraft, new FormResponseDto(Saved, null));
        _api.Answer(Attach, new AttachmentDto(1, "image.png", "image/png", 3, ""));
        var page = RenderPage();
        await page.InvokeAsync(() => Host(page).FormLoaded(null, null));

        Choose(page, "image.png");

        page.WaitForAssertion(() => _bridge.VerifyInvoke("requestSaveDraft"));
        Assert.Equal([Get, Limits], _api.Requests);

        await page.InvokeAsync(() => Host(page).DraftSaved(Answers));

        Assert.StartsWith(SaveDraft, _api.Requests[2]);
        Assert.StartsWith(Attach, _api.Requests[3]);
        Assert.Contains("image.png", page.Find("[data-testid=attached]").TextContent);
        Assert.Empty(page.FindAll("[data-testid=files]"));
    }

    [Fact]
    public void AFileWithTheNameOfAnother_GetsANameOfItsOwn()
    {
        _api.Answer(Get, Assigned(Answers, new FormResponseDto(Saved, null)) with
        {
            Attachments = [new(1, "image.png", "image/png", 3, ""), new(2, "image-2.png", "image/png", 3, "")]
        });
        _api.Answer(Attach, new AttachmentDto(3, "image-3.png", "image/png", 3, ""));
        var page = RenderPage();

        Choose(page, "image.png");

        page.WaitForAssertion(() => Assert.Equal(3, page.FindAll("[data-testid=attached] li").Count));
        Assert.Contains("filename=image-3.png", _api.Requests[^1]);
    }

    [Fact]
    public void AFileTheApiRefuses_IsKeptWithTheReason()
    {
        _api.Answer(Get, Assigned(Answers, new FormResponseDto(Saved, null)));
        _api.Refuse(Attach, HttpStatusCode.BadRequest, new { detail = "This is not an image." });
        var page = RenderPage();

        Choose(page, "notes.png");

        page.WaitForAssertion(() =>
            Assert.Contains("This is not an image.", page.Find("[data-testid=file-error]").TextContent));
        Assert.Contains("notes.png", page.Find("[data-testid=files]").TextContent);
        Assert.Empty(page.FindAll("[data-testid=attached]"));
    }

    [Fact]
    public void ARecording_CannotBeAttached()
    {
        _api.Answer(Get, Assigned(Answers, new FormResponseDto(Saved, null)));
        var page = RenderPage();

        page.FindComponent<InputFile>().UploadFiles(
            InputFileContent.CreateFromText("one", "run.webm", contentType: "video/webm"));

        Assert.Contains("run.webm is a recording", page.Find("[data-testid=file-error]").TextContent);
        Assert.DoesNotContain(_api.Requests, request => request.StartsWith(Attach));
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
        new(5, "Feedback", "Website", Definition, answers, response, []);

    private static void Choose(IRenderedComponent<AssignmentPage> page, string name) =>
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("one", name));

    private static void AssertFilesAreOpen(IRenderedComponent<AssignmentPage> page, bool open)
    {
        Assert.Equal(open ? "true" : "false", page.Find(".fold").GetAttribute("aria-expanded"));
        Assert.Equal(!open, page.Find("#answer-files").HasAttribute("hidden"));
    }

    private static RendererHost Host(IRenderedComponent<AssignmentPage> page) =>
        page.FindComponent<RendererHost>().Instance;

    private IRenderedComponent<AssignmentPage> RenderPage() =>
        Render<AssignmentPage>(parameters => parameters.Add(page => page.AssignmentId, 5));
}
