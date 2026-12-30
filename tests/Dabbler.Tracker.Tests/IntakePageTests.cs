using System.Net;
using Bunit;
using Dabbler.Tracker.Shared.Attachments;
using Dabbler.Tracker.Shared.Projects;
using Dabbler.Tracker.Shared.WorkItems;
using Dabbler.Tracker.Web.Components.Pages;
using Dabbler.Tracker.Web.Data;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class IntakePageTests : BunitContext, IAsyncLifetime
{
    private const string Create = "POST api/projects/7/items";
    private const string Attach = "POST api/projects/7/items/3/attachments";

    private readonly FakeTrackerApi _api = new();

    public IntakePageTests()
    {
        Services.AddMudServices();
        Services.AddSingleton(new TrackerApiClient(_api));
        JSInterop.Mode = JSRuntimeMode.Loose;

        _api.Answer("GET api/projects/7", new ProjectDto(7, "Website", false, [ProjectRole.EndUser], [ProjectRole.EndUser], false));
        _api.Answer(Create, new WorkItemDto(
            3, "ISS-3", WorkItemType.Issue, "Export fails", WorkItemStage.Backlog, null, null, null, 1, [], null, 10, 1,
            new WorkItemRevisionDto(1, "", "", [], 10, DateTime.UtcNow)));
        _api.Answer(Attach, new AttachmentDto(1, "file", "image/png", 1, ""));
    }

    private string Address => Services.GetRequiredService<NavigationManager>().Uri;

    private List<string> Sent => _api.Requests.Where(request => request.StartsWith("POST")).ToList();

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services can only be disposed of asynchronously, and xUnit
    // would otherwise call Dispose alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void AnIssue_IsSubmitted_AndThenShown()
    {
        var page = RenderPage();
        page.Find("#title").Input("Export fails");
        page.Find("#summary").Change("No file arrives");
        page.Find("#description").Change("## Steps");

        page.Find("form").Submit();

        Assert.Equal(
            """
            POST api/projects/7/items {"type":"Issue","parentNumber":null,"title":"Export fails","summary":"No file arrives","specificationMarkdown":"## Steps","acceptanceCriteria":[],"assigneeUserId":null,"dueDate":null}
            """,
            Assert.Single(Sent));
        Assert.Equal("http://localhost/projects/7/items/3", Address);
    }

    [Fact]
    public void ARequirement_IsSubmittedAsOne()
    {
        var page = RenderPage();
        page.FindAll("input[type=radio]")[1].Click();
        page.Find("#title").Input("Export");

        page.Find("form").Submit();

        Assert.Contains("\"type\":\"Requirement\"", Assert.Single(Sent));
    }

    [Fact]
    public void WithoutATitle_NothingCanBeSubmitted()
    {
        var page = RenderPage();

        Assert.True(page.Find("button[type=submit]").HasAttribute("disabled"));

        page.Find("#title").Input("Export fails");

        Assert.False(page.Find("button[type=submit]").HasAttribute("disabled"));
    }

    [Fact]
    public void ChosenFiles_AreAttachedToTheNewItem_InOrder()
    {
        var page = RenderPage();
        page.Find("#title").Input("Export fails");
        Choose(page, ("screen.png", "one"));
        Choose(page, ("intake.form.json", "{}"));
        Assert.Equal(["screen.png (1 KB)", "intake.form.json (1 KB)"], Files(page));

        page.Find("form").Submit();

        page.WaitForAssertion(() => Assert.Equal(3, Sent.Count));
        Assert.StartsWith(Create + " ", Sent[0]);
        Assert.StartsWith(Attach + " ", Sent[1]);
        Assert.Contains("filename=screen.png", Sent[1]);
        Assert.Contains("filename=intake.form.json", Sent[2]);
        Assert.EndsWith("/projects/7/items/3", Address);
    }

    [Fact]
    public void ARecording_IsAttachedLikeAnyFile()
    {
        var page = RenderPage();
        page.Find("#title").Input("Export fails");
        page.FindComponent<InputFile>().UploadFiles(
            InputFileContent.CreateFromText("one", "run.webm", contentType: "video/webm"));

        page.Find("form").Submit();

        page.WaitForAssertion(() => Assert.Contains("filename=run.webm", Sent[^1]));
        Assert.EndsWith("/projects/7/items/3", Address);
    }

    [Fact]
    public void AFileThatWasRemoved_IsNotAttached()
    {
        var page = RenderPage();
        page.Find("#title").Input("Export fails");
        Choose(page, ("screen.png", "one"), ("other.png", "two"));

        page.Find("[aria-label='Remove screen.png']").Click();
        page.Find("form").Submit();

        Assert.Contains("filename=other.png", Assert.Single(Sent, request => request.StartsWith(Attach)));
    }

    [Fact]
    public void ARefusedFile_KeepsThePageOpen_AndDoesNotCreateTheItemAgain()
    {
        var page = RenderPage();
        page.Find("#title").Input("Export fails");
        Choose(page, ("screen.png", "one"));
        _api.Refuse(Attach, HttpStatusCode.BadRequest, new { detail = "screen.png is not an image." });

        page.Find("form").Submit();

        Assert.Equal("screen.png is not an image.", Text(page, "error"));
        Assert.Contains("ISS-3 was created", Text(page, "created"));
        Assert.True(page.Find("#title").HasAttribute("disabled"));

        page.Find("[aria-label='Remove screen.png']").Click();
        page.Find("form").Submit();

        Assert.Single(Sent, request => request.StartsWith(Create + " "));
        Assert.EndsWith("/projects/7/items/3", Address);
    }

    [Fact]
    public void WhenTheItemIsRefused_NoFileIsSent_AndNothingIsLost()
    {
        var page = RenderPage();
        page.Find("#title").Input("Export fails");
        Choose(page, ("screen.png", "one"));
        _api.Refuse(Create, HttpStatusCode.Conflict, new { detail = "Try again." });

        page.Find("form").Submit();

        Assert.Equal("Try again.", Text(page, "error"));
        Assert.Empty(page.FindAll("[data-testid=created]"));
        Assert.Single(Sent);
        Assert.Single(Files(page));
        Assert.Equal("Export fails", page.Find("#title").GetAttribute("value"));
    }

    [Fact]
    public void AFileThatIsTooLarge_IsNotTaken()
    {
        var page = RenderPage();

        page.FindComponent<InputFile>().UploadFiles(
            InputFileContent.CreateFromBinary(new byte[FakeTrackerApi.Limits.MaxImageBytes + 1], "large.png"));

        page.WaitForAssertion(() => Assert.Equal("large.png is larger than 10.0 MB.", Text(page, "error")));
        Assert.Empty(page.FindAll("[data-testid=files]"));
    }

    [Fact]
    public void MoreThanTenFiles_AreNotTaken()
    {
        var page = RenderPage();

        Choose(page, Enumerable.Range(1, 11).Select(n => ($"{n}.png", "x")).ToArray());

        Assert.Equal("At most 10 files can be attached here.", Text(page, "error"));
        Assert.Empty(page.FindAll("[data-testid=files]"));
    }

    [Fact]
    public void PastedFiles_AreForwardedToTheFileInput()
    {
        var module = JSInterop.SetupModule("./js/paste-files.js");
        module.Mode = JSRuntimeMode.Loose;

        RenderPage();

        Assert.Single(module.Invocations["forwardPastedFiles"]);
    }

    [Fact]
    public void AProjectTheApiRefuses_ShowsOnlyTheReason()
    {
        var page = Render<IntakePage>(parameters => parameters.Add(p => p.ProjectId, 99));

        Assert.Contains("not found", Text(page, "error"));
        Assert.Empty(page.FindAll("form"));
    }

    private IRenderedComponent<IntakePage> RenderPage() =>
        Render<IntakePage>(parameters => parameters.Add(p => p.ProjectId, 7));

    private static void Choose(IRenderedComponent<IntakePage> page, params (string Name, string Content)[] files) =>
        page.FindComponent<InputFile>().UploadFiles(
            files.Select(file => InputFileContent.CreateFromText(file.Content, file.Name)).ToArray());

    private static IEnumerable<string> Files(IRenderedComponent<IntakePage> page) =>
        page.FindAll("[data-testid=files] li span:first-child")
            .Where(name => name.ParentElement!.TagName == "LI")
            .Select(name => name.TextContent);

    private static string Text(IRenderedComponent<IntakePage> page, string testId) =>
        page.Find($"[data-testid={testId}]").TextContent.Trim();
}
