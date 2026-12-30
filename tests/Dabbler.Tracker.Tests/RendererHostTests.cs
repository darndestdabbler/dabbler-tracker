using AngleSharp.Dom;
using Bunit;
using Dabbler.Tracker.Web.Components.Shared;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

/// <summary>
/// The component around the renderer's iframe. The bridge module is faked here;
/// RendererBridgeTests, in the browser tests, runs the real one.
/// </summary>
public sealed class RendererHostTests : BunitContext
{
    private const string Definition = """{"formTitle":"Contact"}""";
    private const string SavedForm = """{"formTitle":"Contact","status":"in-progress"}""";

    private readonly BunitJSModuleInterop _bridge;

    public RendererHostTests()
    {
        Services.AddMudServices();
        JSInterop.Mode = JSRuntimeMode.Loose;
        _bridge = JSInterop.SetupModule("./js/renderer-bridge.js").SetupModule("createHost", _ => true);
        _bridge.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void Iframe_ShowsThePinnedRendererInEmbeddedMode()
    {
        var host = RenderHost();

        Assert.Equal("renderer/index.html?embedded=1", host.Find("iframe").GetAttribute("src"));
    }

    [Fact]
    public void Iframe_LetsTheSlideShowFillTheScreen() =>
        Assert.Equal("fullscreen", RenderHost().Find("iframe").GetAttribute("allow"));

    [Fact]
    public async Task APreview_ShowsTheForm_WithoutButtons()
    {
        var host = Render<RendererHost>(parameters => parameters
            .Add(p => p.DefinitionJson, Definition)
            .Add(p => p.Preview, true));

        await host.InvokeAsync(host.Instance.RendererReady);

        Assert.Equal(Definition, _bridge.VerifyInvoke("loadForm").Arguments[0]);
        Assert.Empty(host.FindAll("button"));
    }

    [Fact]
    public async Task AReadOnlyForm_IsLoadedAsOne_WithoutButtons()
    {
        var host = Render<RendererHost>(parameters => parameters
            .Add(p => p.DefinitionJson, Definition)
            .Add(p => p.DraftJson, SavedForm)
            .Add(p => p.ReadOnly, true));

        await host.InvokeAsync(host.Instance.RendererReady);

        Assert.Equal([Definition, SavedForm, null, true], _bridge.VerifyInvoke("loadForm").Arguments);
        Assert.Empty(host.FindAll("button"));
    }

    [Fact]
    public async Task AFormWithoutDrafts_HasOneButton_ThatSubmitsIt()
    {
        var host = Render<RendererHost>(parameters => parameters
            .Add(p => p.DefinitionJson, Definition)
            .Add(p => p.SubmitOnlyAs, "Store the correction"));
        await host.InvokeAsync(() => host.Instance.FormLoaded(null, null));

        Assert.Equal("Store the correction", Assert.Single(host.FindAll("button")).TextContent.Trim());
        await Button(host, "Store the correction").ClickAsync(new());

        _bridge.VerifyInvoke("requestSubmit");
    }

    [Fact]
    public async Task RendererReady_LoadsTheFormAndTheDraft()
    {
        var host = Render<RendererHost>(parameters => parameters
            .Add(p => p.DefinitionJson, Definition)
            .Add(p => p.DraftJson, SavedForm)
            .Add(p => p.DraftFormVersion, "1.0"));

        await host.InvokeAsync(host.Instance.RendererReady);

        Assert.Equal([Definition, SavedForm, "1.0", false], _bridge.VerifyInvoke("loadForm").Arguments);
    }

    [Fact]
    public async Task FormLoaded_EnablesTheButtons()
    {
        var host = RenderHost();
        Assert.True(Button(host, "Save draft").HasAttribute("disabled"));
        Assert.True(Button(host, "Submit").HasAttribute("disabled"));

        await host.InvokeAsync(() => host.Instance.FormLoaded(null, null));

        Assert.False(Button(host, "Save draft").HasAttribute("disabled"));
        Assert.False(Button(host, "Submit").HasAttribute("disabled"));
        Assert.Empty(host.FindAll("[data-testid=version-mismatch]"));
    }

    [Fact]
    public async Task RequestSaveDraftAsync_AsksTheRenderer_OnceTheFormIsLoaded()
    {
        var host = RenderHost();
        await host.InvokeAsync(host.Instance.RequestSaveDraftAsync);
        _bridge.VerifyNotInvoke("requestSaveDraft");

        await host.InvokeAsync(() => host.Instance.FormLoaded(null, null));
        await host.InvokeAsync(host.Instance.RequestSaveDraftAsync);

        _bridge.VerifyInvoke("requestSaveDraft");
    }

    [Fact]
    public async Task FormLoaded_WithADraftFromAnotherVersion_NamesBothVersions()
    {
        var host = RenderHost();

        await host.InvokeAsync(() => host.Instance.FormLoaded("2.0", "1.0"));

        var banner = host.Find("[data-testid=version-mismatch]").TextContent;
        Assert.Contains("started on version 1.0", banner);
        Assert.Matches(@"now\s+version 2\.0", banner);
    }

    [Theory]
    [InlineData("Save draft", "requestSaveDraft")]
    [InlineData("Submit", "requestSubmit")]
    public async Task Button_AsksTheRenderer(string label, string request)
    {
        var host = RenderHost();
        await host.InvokeAsync(() => host.Instance.FormLoaded(null, null));

        await Button(host, label).ClickAsync(new());

        _bridge.VerifyInvoke(request);
    }

    [Fact]
    public async Task DraftSaved_HandsTheFormOver_WithTheButtonsDisabledUntilItIsStored()
    {
        string? received = null;
        var stored = new TaskCompletionSource();
        var host = Render<RendererHost>(parameters => parameters
            .Add(p => p.DefinitionJson, Definition)
            .Add(p => p.OnDraftSaved, form => { received = form; return stored.Task; }));
        await host.InvokeAsync(() => host.Instance.FormLoaded(null, null));

        var saving = host.InvokeAsync(() => host.Instance.DraftSaved(SavedForm));
        host.WaitForAssertion(() => Assert.True(Button(host, "Submit").HasAttribute("disabled")));
        stored.SetResult();
        await saving;

        Assert.Equal(SavedForm, received);
        Assert.False(Button(host, "Submit").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Submitted_HandsTheFormOver()
    {
        string? received = null;
        var host = Render<RendererHost>(parameters => parameters
            .Add(p => p.DefinitionJson, Definition)
            .Add(p => p.OnSubmitted, form => { received = form; }));

        await host.InvokeAsync(() => host.Instance.Submitted(SavedForm));

        Assert.Equal(SavedForm, received);
    }

    [Theory]
    [InlineData(2, 1, "Errors: 2. Required fields missing: 1.")]
    [InlineData(0, 0, "suggested answers still need your review")]
    public async Task ValidationBlocked_SaysWhy(int errors, int missing, string expected)
    {
        var host = RenderHost();

        await host.InvokeAsync(() => host.Instance.ValidationBlocked(errors, missing));

        Assert.Contains(expected, Message(host));
    }

    [Fact]
    public async Task RendererError_ShowsTheCodeAndTheMessage()
    {
        var host = RenderHost();

        await host.InvokeAsync(() => host.Instance.RendererError("INVALID_DEFINITION", "No sections."));

        Assert.Contains("(INVALID_DEFINITION): No sections.", Message(host));
    }

    [Fact]
    public async Task DisposeAsync_StopsTheBridge()
    {
        var host = RenderHost();

        await host.InvokeAsync(async () => await host.Instance.DisposeAsync());

        _bridge.VerifyInvoke("dispose");
    }

    private IRenderedComponent<RendererHost> RenderHost() =>
        Render<RendererHost>(parameters => parameters.Add(p => p.DefinitionJson, Definition));

    private static IElement Button(IRenderedComponent<RendererHost> host, string label) =>
        host.FindAll("button").Single(button => button.TextContent.Trim() == label);

    private static string Message(IRenderedComponent<RendererHost> host) =>
        host.Find("[data-testid=renderer-message]").TextContent;
}
