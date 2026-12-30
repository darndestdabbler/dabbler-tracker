using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.Playwright;
using Xunit;

namespace Dabbler.Tracker.EndToEnd;

/// <summary>
/// One requirement from the intake page to Done, against the running app. The
/// admin plays every part: PM, the person who is asked, and tester. What no page
/// offers yet goes to the Api, as Web would send it. TRACKER_API_URL and
/// TRACKER_INTERNAL_API_KEY name it; the defaults are those of development.
/// </summary>
[Collection(RunningApp.AdminMailbox)]
public sealed partial class MvpLoopTests : IDisposable
{
    private const string Criterion = "The file has every row of the list";

    private readonly HttpClient _api = new()
    {
        BaseAddress = new Uri(Environment.GetEnvironmentVariable("TRACKER_API_URL") ?? "http://localhost:5020"),
        Timeout = TimeSpan.FromSeconds(30)
    };

    // Set once the requirement is there.
    private string _project = "";
    private string _item = "";

    public MvpLoopTests()
    {
        _api.DefaultRequestHeaders.Add(
            "X-Internal-Api-Key",
            Environment.GetEnvironmentVariable("TRACKER_INTERNAL_API_KEY") ?? "dev-internal-key-dabbler.tracker");
        // Web seeds the admin as the first user.
        _api.DefaultRequestHeaders.Add("X-App-User-Id", "1");
    }

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task ARequirement_GoesFromIntakeToDone_WithOneFailedTestingRound()
    {
        Assert.Contains(RunningApp.AdminEmail, await _api.GetStringAsync("api/me"));
        await using var app = await RunningApp.OpenAsync();
        var page = await app.NewPageAsync();
        await app.SignInAsync(page);

        await SubmitRequirementAsync(page);
        await ClarifyAsync(app, page);
        await MoveAsync(WorkItemStage.Develop);

        // The first build fails, and the item goes back.
        await DevelopAsync("run-1", "Adds the export.");
        await DeployAsync(DeploymentEnvironment.Test, "1.0");
        await MoveAsync(WorkItemStage.Verify);
        await TestAsync(page, "1.0", passes: false);
        var sentBack = await SignOffAsync(round: 1, FailureDestination.Develop);
        Assert.Equal((RefinementOutcome.SentBack, WorkItemStage.Develop), (sentBack.Outcome, sentBack.Stage));
        await ExpectOnItemPageAsync(
            page, "Develop", $"Testing build 1.0. Failed: {Criterion} (The last row is missing)");

        // What was good enough for the first build is not for the second.
        Assert.Equal(HttpStatusCode.Conflict, (await TryMoveAsync(WorkItemStage.Verify)).StatusCode);
        await DevelopAsync("run-2", "Exports the last row too.");
        await DeployAsync(DeploymentEnvironment.Test, "1.1");
        await MoveAsync(WorkItemStage.Verify);
        Assert.Equal(HttpStatusCode.Conflict, (await TryMoveAsync(WorkItemStage.Deploy)).StatusCode);
        await TestAsync(page, "1.1", passes: true);
        Assert.Equal(RefinementOutcome.Accepted, (await SignOffAsync(round: 2)).Outcome);

        await MoveAsync(WorkItemStage.Deploy);
        await DeployAsync(DeploymentEnvironment.Production, "1.1");
        await MoveAsync(WorkItemStage.Done);
        await ExpectOnItemPageAsync(page, "Done", "Build 1.1 to Production");
    }

    /// <summary>Creates a project and submits a requirement in it, on their pages.</summary>
    private async Task SubmitRequirementAsync(IPage page)
    {
        await RunningApp.GoToAsync(page, "/projects");
        await page.Locator("#new-project-name").FillAsync($"MVP loop {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Create project" }).ClickAsync();
        await page.GetByTestId("new-item").ClickAsync();

        await page.GetByRole(AriaRole.Radio, new() { Name = "Requirement: something is needed" }).CheckAsync();
        await page.Locator("#title").FillAsync("Export the list");
        await page.Locator("#description").FillAsync("As a CSV file.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Submit" }).ClickAsync();
        await page.WaitForURLAsync(ItemAddress());

        var path = new Uri(page.Url).AbsolutePath;
        _item = $"api{path}";
        _project = _item[.._item.IndexOf("/items/", StringComparison.Ordinal)];
    }

    /// <summary>
    /// Asks what the requirement is, answers from the mailed link, and approves
    /// it. The form comes from outside the app, so no AI is asked.
    /// </summary>
    private async Task ClarifyAsync(RunningApp app, IPage page)
    {
        var item = await ItemAsync();
        await OkAsync(_api.PutAsJsonAsync(_item, new EditWorkItemRequest(
            item.RowVersion, item.Title, "", item.CurrentRevision.SpecificationMarkdown, [new(null, Criterion)])));
        await MoveAsync(WorkItemStage.Clarify);

        await page.ReloadAsync();
        await RunningApp.WaitForBlazorAsync(page);
        var request = page.GetByTestId("request-clarification");
        await request.GetByRole(AriaRole.Checkbox).CheckAsync();
        await request.GetByRole(AriaRole.Button, new() { Name = "Request clarification" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("review")).ToBeVisibleAsync();
        await OkAsync(_api.PutAsJsonAsync(_item + "/rounds/1/draft", new SubmitFormDraftRequest(ClarifyForm())));

        var previous = await app.NewestMessageIdAsync();
        await page.GetByTestId("review").ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Send", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Send form" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("mails")).ToContainTextAsync("the link was mailed");

        var link = FormLinkPattern().Match(await app.ReadMailAsync(previous));
        Assert.True(link.Success, "The mail carries no form link.");
        var recipient = await app.NewPageAsync();
        await recipient.GotoAsync(WebUtility.HtmlDecode(link.Value));
        await RunningApp.WaitForBlazorAsync(recipient);
        previous = await app.NewestMessageIdAsync();
        await recipient.GetByTestId("send-code").ClickAsync();
        await recipient.Locator("#form-link-code").FillAsync(await app.ReadCodeAsync(previous));
        await recipient.GetByRole(AriaRole.Button, new() { Name = "Open the form" }).ClickAsync();
        var form = recipient.FrameLocator("iframe");
        foreach (var number in Enumerable.Range(1, 3))
        {
            await form.GetByLabel($"Question {number}").FillAsync("As written");
        }

        await SubmitAsync(recipient);

        await RunningApp.GoToAsync(page, _item["api".Length..] + "/rounds/1/proposal");
        await page.GetByRole(AriaRole.Button, new() { Name = "No change needed" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog)
            .GetByRole(AriaRole.Button, new() { Name = "No change needed" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("decided")).ToContainTextAsync("no change is needed");
    }

    /// <summary>Stands in for a dabbler run on the item's spec pack.</summary>
    private async Task DevelopAsync(string runId, string changeSummary)
    {
        var pack = await _api.GetFromJsonAsync<SpecPackDto>(_item + "/spec-pack?repository=acme/website");
        await OkAsync(_api.PostAsJsonAsync(_item + "/development-runs", new ImportDevelopmentRunRequest(
            pack!.CorrelationId, runId, "acme/website", [27], DevelopmentRunOutcome.Passed, "Verified", "main",
            ["78dd8ee"], changeSummary)));
    }

    /// <summary>
    /// Records a deployment at the moment of the latest run's import: the Api's
    /// own time, because a container's clock is not always the one here.
    /// </summary>
    private async Task DeployAsync(DeploymentEnvironment environment, string buildVersion)
    {
        var runs = await _api.GetFromJsonAsync<List<DevelopmentRunDto>>(_item + "/development-runs");
        var deployedAt = new DateTimeOffset(DateTime.SpecifyKind(runs!.Max(r => r.ImportedAtUtc), DateTimeKind.Utc));
        await OkAsync(_api.PostAsJsonAsync(_project + "/deployments", new RecordDeploymentRequest(
            environment, "https://test.example.com", buildVersion, "78dd8ee", deployedAt,
            [(await ItemAsync()).Number])));
    }

    /// <summary>Asks the admin to test the latest build, and fills in the form in the browser.</summary>
    private async Task TestAsync(IPage page, string buildVersion, bool passes)
    {
        var response = await OkAsync(_api.PostAsJsonAsync(_item + "/testing-rounds", new RequestTestingRequest([1])));
        var sent = Assert.Single((await response.Content.ReadFromJsonAsync<List<SentFormDto>>())!);
        await RunningApp.GoToAsync(page, $"/assignments/{sent.Assignment.Id}");
        var form = page.FrameLocator("iframe");
        await Assertions.Expect(form.GetByText($"Open build {buildVersion}")).ToBeVisibleAsync();
        await form.GetByLabel(passes ? "Pass" : "Fail", new() { Exact = true }).CheckAsync();
        if (!passes)
        {
            await form.GetByLabel("Notes").FillAsync("The last row is missing");
            await form.GetByLabel("Screenshot").FillAsync("export.gif");
            await page.Locator("#files").SetInputFilesAsync(new FilePayload
            {
                Name = "export.gif",
                MimeType = "image/gif",
                Buffer = Encoding.ASCII.GetBytes("GIF89a")
            });
            await Assertions.Expect(page.GetByTestId("attached")).ToContainTextAsync("export.gif");
        }

        await SubmitAsync(page);
    }

    private static async Task SubmitAsync(IPage page)
    {
        await page.GetByRole(AriaRole.Button, new() { Name = "Submit" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("submitted")).ToBeVisibleAsync();
    }

    private async Task<SignedOffDto> SignOffAsync(int round, FailureDestination? failures = null)
    {
        var response = await OkAsync(_api.PostAsJsonAsync(
            $"{_item}/testing-rounds/{round}/sign-off",
            new SignOffRequest((await ItemAsync()).RowVersion, failures)));
        return (await response.Content.ReadFromJsonAsync<SignedOffDto>())!;
    }

    private async Task ExpectOnItemPageAsync(IPage page, string stage, string inTimeline)
    {
        await RunningApp.GoToAsync(page, _item["api".Length..]);
        await Assertions.Expect(page.GetByTestId("facts")).ToContainTextAsync(stage);
        await Assertions.Expect(page.GetByText(inTimeline)).ToBeVisibleAsync();
    }

    private async Task<WorkItemDto> ItemAsync() => (await _api.GetFromJsonAsync<WorkItemDto>(_item))!;

    private Task MoveAsync(WorkItemStage to) => OkAsync(TryMoveAsync(to));

    private async Task<HttpResponseMessage> TryMoveAsync(WorkItemStage to) => await _api.PostAsJsonAsync(
        _item + "/transition", new TransitionWorkItemRequest((await ItemAsync()).RowVersion, to, null, null));

    private static async Task<HttpResponseMessage> OkAsync(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return response;
    }

    private static JsonElement ClarifyForm() => JsonSerializer.SerializeToElement(new
    {
        formTitle = "About the export",
        sections = new[]
        {
            new
            {
                sectionId = "questions",
                sectionTitle = "Questions",
                sectionType = "standard",
                fields = Enumerable.Range(1, 3).Select(number => new
                {
                    fieldId = $"question-{number}",
                    fieldLabel = $"Question {number}",
                    fieldType = "text",
                    required = true
                })
            }
        }
    });

    [GeneratedRegex(@"/projects/\d+/items/\d+$")]
    private static partial Regex ItemAddress();

    [GeneratedRegex(@"https?://[^""<\s]+/form-link#[^""<\s]+")]
    private static partial Regex FormLinkPattern();
}
