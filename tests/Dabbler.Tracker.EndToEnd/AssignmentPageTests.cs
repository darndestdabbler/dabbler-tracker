using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Tracker.Shared.Forms;
using Dabbler.Tracker.Shared.Projects;
using Microsoft.Playwright;
using Xunit;

namespace Dabbler.Tracker.EndToEnd;

/// <summary>
/// The page of a form for the person it asks, and for those who run the project,
/// against the running app. The form goes to the Api, as Web would send it. TRACKER_API_URL and
/// TRACKER_INTERNAL_API_KEY name it; the defaults are those of development.
/// </summary>
[Collection(RunningApp.AdminMailbox)]
public sealed class AssignmentPageTests : IDisposable
{
    private const int WindowHeight = 720;

    private readonly HttpClient _api = new()
    {
        BaseAddress = new Uri(Environment.GetEnvironmentVariable("TRACKER_API_URL") ?? "http://localhost:5020"),
        Timeout = TimeSpan.FromSeconds(30)
    };

    public AssignmentPageTests()
    {
        _api.DefaultRequestHeaders.Add(
            "X-Internal-Api-Key",
            Environment.GetEnvironmentVariable("TRACKER_INTERNAL_API_KEY") ?? "dev-internal-key-dabbler.tracker");
        // Web seeds the admin as the first user.
        _api.DefaultRequestHeaders.Add("X-App-User-Id", "1");
    }

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task OnlyTheFormScrolls_WhetherTheFilesAreFoldedOrOpen()
    {
        var assignmentId = await AssignAsync(await CreateProjectAsync("Long form"), "Many questions", FormOf(40));
        await using var app = await RunningApp.OpenAsync();
        var page = await app.NewPageAsync();
        await page.SetViewportSizeAsync(1280, WindowHeight);
        await app.SignInAsync(page);
        await RunningApp.GoToAsync(page, $"/assignments/{assignmentId}");
        await Assertions.Expect(page.FrameLocator("iframe").GetByLabel("Question 40")).ToBeAttachedAsync();

        await AssertOnlyTheFormScrollsAsync(page, leastHeight: 400);

        await page.GetByRole(AriaRole.Button, new() { Name = "Files for your answers" }).ClickAsync();
        await Assertions.Expect(page.Locator("#files")).ToBeVisibleAsync();
        await AssertOnlyTheFormScrollsAsync(page, leastHeight: 200);
    }

    [Fact]
    public async Task APm_FindsAFormInTheQueue_AndReadsIt_WithoutChangingIt()
    {
        var project = await CreateProjectAsync("Queue");
        await AssignAsync(project, "Not answered", FormOf(1));
        var draftId = await AssignAsync(project, "Half answered", FormOf(2));
        await PostAsync<FormResponseDto>(
            $"api/form-assignments/{draftId}/response/save-draft",
            new SaveFormResponseRequest(FormOf(2, "Every week"), LastSavedAtUtc: null));
        await using var app = await RunningApp.OpenAsync();
        var page = await app.NewPageAsync();
        await app.SignInAsync(page);
        await RunningApp.GoToAsync(page, $"/projects/{project.Id}");

        await page.GetByRole(AriaRole.Link, new() { Name = "Assignments" }).ClickAsync();
        var rows = page.GetByTestId("assignments").Locator("tbody tr");
        await Assertions.Expect(rows).ToHaveCountAsync(2);
        await page.Locator(".assignment-filter", new() { HasText = "State" }).ClickAsync();
        await page.Locator(".mud-popover-open").GetByText("Draft", new() { Exact = true }).ClickAsync();
        await Assertions.Expect(rows).ToHaveCountAsync(1);
        await page.GetByRole(AriaRole.Link, new() { Name = "Half answered" }).ClickAsync();

        var answer = page.FrameLocator("iframe").GetByLabel("Question 1");
        await Assertions.Expect(answer).ToHaveValueAsync("Every week");
        await Assertions.Expect(answer).ToBeDisabledAsync();
        await Assertions.Expect(page.FrameLocator("iframe").GetByLabel("Question 2")).ToBeDisabledAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Submit" })).ToHaveCountAsync(0);

        // The list is still narrowed on the way back.
        await page.GetByRole(AriaRole.Link, new() { Name = "Back to the assignments" }).ClickAsync();
        await Assertions.Expect(rows).ToHaveCountAsync(1);
    }

    private static async Task AssertOnlyTheFormScrollsAsync(IPage page, float leastHeight)
    {
        Assert.Equal(WindowHeight, await page.EvaluateAsync<int>("() => document.scrollingElement.scrollHeight"));
        var form = (await page.Locator("iframe").BoundingBoxAsync())!;
        Assert.True(form.Height >= leastHeight, $"The form is {form.Height} pixels high.");
        Assert.True(form.Y + form.Height <= WindowHeight, $"The form ends at {form.Y + form.Height}.");

        // The form's own scrollbar leads to its last question, and the page stays where it is.
        var last = page.FrameLocator("iframe").GetByLabel("Question 40");
        await last.ScrollIntoViewIfNeededAsync();
        await Assertions.Expect(last).ToBeInViewportAsync();
        Assert.Equal(0, await page.EvaluateAsync<int>("() => window.scrollY"));
    }

    private Task<ProjectDto> CreateProjectAsync(string name) => PostAsync<ProjectDto>(
        "api/projects", new ProjectNameRequest($"{name} {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss.fff}"));

    /// <summary>Asks the admin to fill in a new form of the project.</summary>
    private async Task<int> AssignAsync(ProjectDto project, string name, JsonElement definition)
    {
        var forms = $"api/projects/{project.Id}/forms";
        var form = await PostAsync<FormDto>(forms, new CreateFormRequest(name));
        var version = await PostAsync<FormVersionDto>(
            $"{forms}/{form.Id}/versions", new PublishFormVersionRequest(FormPurpose.Clarify, definition));
        var assignment = await PostAsync<FormAssignmentDto>(
            $"{forms}/{form.Id}/versions/{version.VersionNumber}/assignments", new AssignFormRequest(1));
        return assignment.Id;
    }

    private async Task<T> PostAsync<T>(string url, object body)
    {
        var response = await _api.PostAsJsonAsync(url, body);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>A form with this many questions, the first of them answered when an answer is given.</summary>
    private static JsonElement FormOf(int questions, string firstAnswer = "") => JsonSerializer.SerializeToElement(new
    {
        formTitle = "Questions",
        sections = new[]
        {
            new
            {
                sectionId = "questions",
                sectionTitle = "Questions",
                sectionType = "standard",
                fields = Enumerable.Range(1, questions).Select(number => new
                {
                    fieldId = $"question-{number}",
                    fieldLabel = $"Question {number}",
                    fieldType = "text",
                    value = number == 1 ? firstAnswer : ""
                })
            }
        }
    });
}
