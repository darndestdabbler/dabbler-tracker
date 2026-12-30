using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace Dabbler.Tracker.EndToEnd;

/// <summary>
/// renderer-bridge.js against the pinned renderer, in a browser. Every file is
/// served from Web's wwwroot by request interception, so no app is running. The
/// page's <c>calls</c> array stands in for the RendererHost component: it
/// records each .NET method the bridge calls.
/// </summary>
public sealed class RendererBridgeTests : IAsyncLifetime
{
    private const string Origin = "https://tracker.test";
    private const string OtherOrigin = "https://elsewhere.test";

    private const string HostPage = """
        <!doctype html>
        <iframe id="renderer" src="/renderer/index.html?embedded=1" allow="fullscreen"></iframe>
        <iframe id="sibling" srcdoc="<p>Another window</p>"></iframe>
        <script type="module">
            import { createHost } from '/js/renderer-bridge.js';
            window.calls = [];
            window.host = createHost(document.getElementById('renderer'), {
                invokeMethodAsync: async (method, ...args) => { window.calls.push({ method, args }); }
            });
        </script>
        """;

    private const string OtherOriginPage = """
        <!doctype html>
        <script>
            parent.postMessage({ type: 'renderer.submitted', protocolVersion: 1, data: {} }, '*');
        </script>
        """;

    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;
    private IPage _page = null!;

    private IFrameLocator Renderer => _page.FrameLocator("#renderer");

    public async Task InitializeAsync()
    {
        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync();
        _page = await _browser.NewPageAsync();
        _page.SetDefaultTimeout(15_000);
        await _page.RouteAsync("**/*", ServeAsync);

        await _page.GotoAsync($"{Origin}/host.html");
        await WaitForCallAsync("RendererReady");
    }

    public async Task DisposeAsync()
    {
        await _browser.DisposeAsync();
        _playwright.Dispose();
    }

    [Fact]
    public async Task Handshake_PutsTheRendererInEmbeddedMode()
    {
        await Assertions.Expect(Renderer.Locator("body.is-embedded")).ToBeAttachedAsync();
        Assert.Equal(["RendererReady"], await CalledMethodsAsync());
    }

    [Fact]
    public async Task LoadForm_ShowsABlankForm()
    {
        var args = await LoadFormAsync(Form("1.0"));

        Assert.Null(args[0].GetString());
        Assert.Null(args[1].GetString());
        await Assertions.Expect(NameField).ToHaveValueAsync("");
    }

    [Fact]
    public async Task LoadForm_WithADraftFromAnOlderVersion_RestoresItAndReportsBothVersions()
    {
        var args = await LoadFormAsync(Form("2.0"), Form("1.0", name: "Ada"), "1.0");

        Assert.Equal("2.0", args[0].GetString());
        Assert.Equal("1.0", args[1].GetString());
        await Assertions.Expect(NameField).ToHaveValueAsync("Ada");
    }

    [Fact]
    public async Task LoadForm_WithNoDefinition_ReportsTheRenderersError()
    {
        await _page.EvaluateAsync("() => host.loadForm('null', null, null)");

        var args = await WaitForCallAsync("RendererError");
        Assert.Equal("INVALID_DEFINITION", args[0].GetString());
    }

    [Fact]
    public async Task AWalkthrough_OpensItsSlideShow_WithAFullScreenButton()
    {
        await LoadFormAsync(WalkthroughForm);

        await Renderer.GetByRole(AriaRole.Button, new() { Name = "View as slide show" }).ClickAsync();

        var slideShow = Renderer.GetByRole(AriaRole.Dialog, new() { Name = "Step 1 of 1" });
        await Assertions.Expect(slideShow.GetByRole(AriaRole.Img, new() { Name = "The list of requests" }))
            .ToBeVisibleAsync();
        await Assertions.Expect(slideShow.GetByRole(AriaRole.Button, new() { Name = "Full screen" }))
            .ToBeVisibleAsync();
    }

    [Fact]
    public async Task AReadOnlyForm_CannotBeChanged_AndItsTabsAndSlideShowStillOpen()
    {
        await _page.EvaluateAsync("form => host.loadForm(form, form, null, true)", FormOfEveryControl);
        await WaitForCallAsync("FormLoaded");

        await Assertions.Expect(NameField).ToHaveValueAsync("Ada");
        await AssertEveryControlIsLockedAsync();

        // The access code is "open". The renderer then draws the form again, with the locked section.
        await Renderer.Locator("#access-code-input").FillAsync("open");
        await Renderer.GetByRole(AriaRole.Button, new() { Name = "Unlock" }).ClickAsync();
        await Assertions.Expect(Renderer.GetByLabel("Secret")).ToHaveValueAsync("Told");
        await AssertEveryControlIsLockedAsync();

        await Renderer.GetByRole(AriaRole.Tab, new() { Name = "Second" }).ClickAsync();
        await Assertions.Expect(Renderer.GetByLabel("On the second tab")).ToBeVisibleAsync();
        await Renderer.GetByRole(AriaRole.Button, new() { Name = "View as slide show" }).ClickAsync();
        await Assertions.Expect(Renderer.GetByRole(AriaRole.Dialog)).ToBeVisibleAsync();
    }

    private async Task AssertEveryControlIsLockedAsync()
    {
        foreach (var name in new[] { "Add Row", "Remove Row", "Accept", "Confirm all reviewed", "No change needed" })
        {
            await Assertions.Expect(Renderer.GetByRole(AriaRole.Button, new() { Name = name })).ToBeDisabledAsync();
        }

        await Assertions.Expect(Renderer.GetByLabel("Submitted By")).ToBeDisabledAsync();
        await Assertions.Expect(Renderer.GetByText("ready to edit")).ToBeHiddenAsync();
        await Assertions.Expect(Renderer.Locator("#form-sections :is(input, select, textarea):enabled")).ToHaveCountAsync(0);
        await Assertions.Expect(Renderer.Locator("#form-sections [contenteditable=true]")).ToHaveCountAsync(0);
        await Assertions.Expect(Renderer.Locator("#form-sections [contenteditable=false]")).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task RequestSaveDraft_HandsOverTheFormAsItStands()
    {
        await LoadFormAsync(Form("1.0"));
        await NameField.FillAsync("Ada");

        await _page.EvaluateAsync("() => host.requestSaveDraft()");

        AssertSavedForm(await WaitForCallAsync("DraftSaved"), "in-progress");
    }

    [Fact]
    public async Task RequestSubmit_HandsOverTheSubmittedForm()
    {
        await LoadFormAsync(Form("1.0"));
        await NameField.FillAsync("Ada");

        await _page.EvaluateAsync("() => host.requestSubmit()");

        AssertSavedForm(await WaitForCallAsync("Submitted"), "submitted");
    }

    [Fact]
    public async Task RequestSubmit_WithARequiredFieldEmpty_ReportsWhatIsMissing()
    {
        await LoadFormAsync(Form("1.0"));

        await _page.EvaluateAsync("() => host.requestSubmit()");

        var args = await WaitForCallAsync("ValidationBlocked");
        Assert.Equal(1, args[1].GetInt32());
        Assert.DoesNotContain("Submitted", await CalledMethodsAsync());
    }

    [Theory]
    [InlineData("sibling", 1)]
    [InlineData("renderer", 2)]
    public async Task MessageFromAnotherWindowOrProtocolVersion_IsIgnored(string frameId, int protocolVersion)
    {
        await PostToHostAsync(frameId, "renderer.submitted", protocolVersion);

        // Messages arrive in order: once this one is in, the first was dropped.
        await PostToHostAsync("renderer", "renderer.formLoaded", 1);
        await WaitForCallAsync("FormLoaded");
        Assert.Equal(["RendererReady", "FormLoaded"], await CalledMethodsAsync());
    }

    [Fact]
    public async Task MessageFromAnotherOrigin_IsIgnored()
    {
        await NavigateRendererAsync($"{OtherOrigin}/");
        await NavigateRendererAsync($"{Origin}/renderer/index.html?embedded=1");

        await _page.WaitForFunctionAsync("() => calls.length > 1");
        Assert.Equal(["RendererReady", "RendererReady"], await CalledMethodsAsync());
    }

    [Fact]
    public async Task Dispose_StopsListening()
    {
        await _page.EvaluateAsync("() => host.dispose()");

        await PostToHostAsync("renderer", "renderer.formLoaded", 1);
        // Posted to the page by itself, so it arrives after the message above.
        await _page.EvaluateAsync("""
            () => new Promise(resolve => {
                addEventListener('message', event => { if (event.data === 'last') resolve(); });
                postMessage('last', location.origin);
            })
            """);
        Assert.Equal(["RendererReady"], await CalledMethodsAsync());
    }

    private ILocator NameField => Renderer.GetByRole(AriaRole.Textbox, new() { Name = "Full name" });

    private const string WalkthroughForm = """
        {
          "formTitle": "Requests",
          "formVersion": "1.0",
          "status": "blank",
          "sections": [ { "sectionId": "flow", "sectionTitle": "The flow", "sectionType": "standard", "fields": [
            { "fieldId": "request-flow", "fieldLabel": "Sending a request", "fieldType": "walkthrough", "steps": [
              { "stepId": "open-list", "title": "Open the list", "image": {
                "src": "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==",
                "alt": "The list of requests" } } ] }
          ] } ]
        }
        """;

    /// <summary>
    /// Each kind of control that changes a form, a tab, a walkthrough, and a
    /// section that the access code "open" opens.
    /// </summary>
    private static readonly string FormOfEveryControl = $$"""
        {
          "formTitle": "Everything",
          "status": "in-progress",
          "accessCode": { "hashAlgorithm": "SHA-256", "hash": "{{Convert.ToHexStringLower(SHA256.HashData("open"u8))}}",
            "lockedSections": [ "secret" ] },
          "sections": [
            { "sectionId": "plain", "sectionTitle": "Plain", "sectionType": "standard", "fields": [
              { "fieldId": "name", "fieldLabel": "Full name", "fieldType": "text", "value": "Ada", "requiresHumanReview": true },
              { "fieldId": "notes", "fieldLabel": "Notes", "fieldType": "textarea",
                "followUp": { "note": "Say more", "addressed": false } },
              { "fieldId": "rich", "fieldLabel": "Rich", "fieldType": "richtext" },
              { "fieldId": "agree", "fieldLabel": "Agree", "fieldType": "checkbox" },
              { "fieldId": "pick", "fieldLabel": "Pick", "fieldType": "select", "options": [ { "value": "a", "label": "A" } ] },
              { "fieldId": "one", "fieldLabel": "One", "fieldType": "radio", "options": [ { "value": "a", "label": "A" } ] },
              { "fieldId": "flow", "fieldLabel": "The flow", "fieldType": "walkthrough", "steps": [
                { "stepId": "first", "title": "Open the list" } ] } ] },
            { "sectionId": "rows", "sectionTitle": "Rows", "sectionType": "repeating",
              "fields": [ { "fieldId": "email", "fieldLabel": "Email", "fieldType": "email" } ],
              "rows": [ { "email": "a@example.test" }, { "email": "b@example.test" } ] },
            { "sectionId": "tabs", "sectionTitle": "Tabs", "sectionType": "tabbed", "tabs": [
              { "tabId": "t1", "tabTitle": "First", "fields": [ { "fieldId": "f1", "fieldLabel": "On the first tab", "fieldType": "text" } ] },
              { "tabId": "t2", "tabTitle": "Second", "fields": [ { "fieldId": "f2", "fieldLabel": "On the second tab", "fieldType": "text" } ] } ] },
            { "sectionId": "secret", "sectionTitle": "Locked", "sectionType": "standard", "fields": [
              { "fieldId": "secret", "fieldLabel": "Secret", "fieldType": "text", "value": "Told" } ] }
          ]
        }
        """;

    /// <summary>A form with one required field, filled in when a name is given.</summary>
    private static string Form(string version, string name = "") => JsonSerializer.Serialize(new
    {
        formTitle = "Contact",
        formVersion = version,
        status = "blank",
        sections = new[]
        {
            new
            {
                sectionId = "contact",
                sectionTitle = "Contact details",
                sectionType = "standard",
                fields = new[]
                {
                    new { fieldId = "name", fieldLabel = "Full name", fieldType = "text", required = true, value = name },
                },
            },
        },
    });

    private async Task<JsonElement> LoadFormAsync(string definition, string? draft = null, string? draftVersion = null)
    {
        await _page.EvaluateAsync(
            "([definition, draft, version]) => host.loadForm(definition, draft, version)",
            new[] { definition, draft, draftVersion });
        return await WaitForCallAsync("FormLoaded");
    }

    private static void AssertSavedForm(JsonElement args, string status)
    {
        using var form = JsonDocument.Parse(args[0].GetString()!);
        Assert.Equal(status, form.RootElement.GetProperty("status").GetString());
        var field = form.RootElement.GetProperty("sections")[0].GetProperty("fields")[0];
        Assert.Equal("Ada", field.GetProperty("value").GetString());
    }

    private Task PostToHostAsync(string frameId, string type, int protocolVersion) =>
        _page.FrameLocator($"#{frameId}").Locator("body").EvaluateAsync(
            "(_, message) => parent.postMessage(message, parent.location.origin)",
            new { type, protocolVersion, data = new { } });

    private Task NavigateRendererAsync(string url) =>
        _page.EvaluateAsync(
            """
            url => new Promise(resolve => {
                const iframe = document.getElementById('renderer');
                iframe.addEventListener('load', resolve, { once: true });
                iframe.src = url;
            })
            """,
            url);

    /// <summary>The arguments of the first call the bridge makes to <paramref name="method"/>.</summary>
    private async Task<JsonElement> WaitForCallAsync(string method)
    {
        var call = await _page.WaitForFunctionAsync(
            "method => window.calls?.find(call => call.method === method)", method);
        return (await call.JsonValueAsync<JsonElement>()).GetProperty("args");
    }

    private Task<string[]> CalledMethodsAsync() =>
        _page.EvaluateAsync<string[]>("() => calls.map(call => call.method)");

    private static async Task ServeAsync(IRoute route)
    {
        var url = new Uri(route.Request.Url);
        if (url.Host == new Uri(OtherOrigin).Host)
        {
            await route.FulfillAsync(new() { ContentType = "text/html", Body = OtherOriginPage });
            return;
        }

        if (url.AbsolutePath == "/host.html")
        {
            await route.FulfillAsync(new() { ContentType = "text/html", Body = HostPage });
            return;
        }

        var file = Path.Combine(WebRoot, url.AbsolutePath.TrimStart('/'));
        await route.FulfillAsync(File.Exists(file) ? new() { Path = file } : new() { Status = 404 });
    }

    private static readonly string WebRoot = FindWebRoot();

    private static string FindWebRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Dabbler.Tracker.slnx")))
        {
            folder = folder.Parent ?? throw new InvalidOperationException("The repository root was not found.");
        }

        return Path.Combine(folder.FullName, "src", "Dabbler.Tracker.Web", "wwwroot");
    }
}
