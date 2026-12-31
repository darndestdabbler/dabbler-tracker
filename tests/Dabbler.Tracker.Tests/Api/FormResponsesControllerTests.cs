using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Signing;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Drafting;
using Dabbler.Tracker.Shared;
using Dabbler.Tracker.Shared.Forms;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

public sealed class FormResponsesControllerTests : IDisposable
{
    private const string First = """{"status":"in-progress","n":1.0}""";
    private const string Second = """{"status":"submitted","n":2}""";

    private readonly TrackerApiFactory _api = new();
    private readonly FormAssignment _assignment;
    private readonly HttpClient _client;

    public FormResponsesControllerTests()
    {
        _assignment = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        _client = _api.CreateClientFor(TrackerApiFactory.Developer);
    }

    public void Dispose()
    {
        _client.Dispose();
        _api.Dispose();
    }

    [Fact]
    public async Task SaveDraft_StoresTheAnswersWithTheirMetadata()
    {
        var saved = await StoreAsync("save-draft", First, lastSaved: null);

        var stored = Assert.Single(Stored());
        Assert.Equal(new FormResponseDto(stored.SavedAtUtc, null), saved);
        Assert.Equal(First, stored.DataJson);
        Assert.Equal(FormResponseStatus.Draft, stored.Status);
        Assert.Equal(TrackerApiFactory.OrganizationA, stored.OrganizationId);
        Assert.Equal(_api.ProjectA.Id, stored.ProjectId);
        Assert.Equal(_assignment.Id, stored.FormAssignmentId);
        Assert.Equal(1, stored.FormVersionNumber);
        Assert.Equal(TrackerApiFactory.Developer, stored.UserId);
        Assert.Equal("developer@example.test", stored.UserEmail);
        Assert.Null(stored.Signature);
    }

    [Fact]
    public async Task SaveDraft_Again_ReplacesTheAnswers()
    {
        var saved = await StoreAsync("save-draft", First, lastSaved: null);

        await StoreAsync("save-draft", Second, saved.SavedAtUtc);

        Assert.Equal(Second, Assert.Single(Stored()).DataJson);
    }

    [Theory]
    [InlineData("save-draft")]
    [InlineData("submit")]
    public async Task ACopyOlderThanTheStoredDraft_Is409(string action)
    {
        var saved = await StoreAsync("save-draft", First, lastSaved: null);
        await StoreAsync("save-draft", First, saved.SavedAtUtc);

        foreach (var lastSaved in new DateTime?[] { null, saved.SavedAtUtc })
        {
            var response = await PostAsync(action, Second, lastSaved);

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Contains("another window", (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
        }

        Assert.Equal(First, Assert.Single(Stored()).DataJson);
    }

    [Fact]
    public async Task SaveDraft_AfterThePurgeDeletedIt_StoresItAgain()
    {
        var saved = await StoreAsync("save-draft", First, lastSaved: null);
        _api.Business(db => db.FormResponses.IgnoreQueryFilters().ExecuteDelete());

        await StoreAsync("save-draft", Second, saved.SavedAtUtc);

        Assert.Equal(Second, Assert.Single(Stored()).DataJson);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Submit_StoresAndSignsTheAnswers(bool fromADraft)
    {
        DateTime? lastSaved = fromADraft ? (await StoreAsync("save-draft", First, null)).SavedAtUtc : null;

        var submitted = await StoreAsync("submit", Second, lastSaved);

        var stored = Assert.Single(Stored());
        Assert.Equal(new FormResponseDto(stored.SavedAtUtc, stored.SubmittedAtUtc), submitted);
        Assert.NotNull(stored.SubmittedAtUtc);
        Assert.Equal(Second, stored.DataJson);
        Assert.Equal(FormResponseStatus.Submitted, stored.Status);
        // As read back from the database, which keeps the signed time exactly.
        Assert.True(stored.Verify(_api.Services.GetRequiredService<ISignatureService>()));
    }

    [Fact]
    public async Task Submit_AnswersThatBreakTheFormsRules_Is400_NamingEachField()
    {
        // The submitted copy says that the name is not required.
        const string answers = """
            {"sections":[
              {"sectionId":"about","fields":[{"fieldId":"name","required":false,"value":""}]},
              {"sectionId":"references","rows":[{"email":"a@example.test"},{"email":""}]}]}
            """;
        var assignment = _api.AssignForm(
            _api.ProjectA, TrackerApiFactory.Developer, definitionJson: TrackerApiFactory.FormWithRules);

        var response = await _client.PostAsync(
            $"api/form-assignments/{assignment.Id}/response/submit", Body(answers, lastSaved: null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors;
        Assert.Equal(2, errors.Count);
        Assert.Equal(["About you, Full name: This field is required."], errors["about.name"]);
        Assert.Equal(["References, row 2, Email: This field is required."], errors["references.1.email"]);
        Assert.Empty(Stored());
    }

    [Fact]
    public async Task ADraft_MayBreakTheFormsRules_UntilItIsSubmitted()
    {
        const string blank = """{"sections":[{"sectionId":"about","fields":[{"fieldId":"name","value":""}]}]}""";
        var assignment = _api.AssignForm(
            _api.ProjectA, TrackerApiFactory.Developer, definitionJson: TrackerApiFactory.FormWithRules);
        var url = $"api/form-assignments/{assignment.Id}/response";

        var saved = await _client.PostAsync($"{url}/save-draft", Body(blank, lastSaved: null));
        var lastSaved = (await saved.Content.ReadFromJsonAsync<FormResponseDto>())!.SavedAtUtc;
        var refused = await _client.PostAsync($"{url}/submit", Body(blank, lastSaved));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(FormResponseStatus.Draft, Assert.Single(Stored()).Status);

        var submitted = await _client.PostAsync(
            $"{url}/submit", Body(blank.Replace("\"\"", "\"Ada\""), lastSaved));

        Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
        Assert.Equal(FormResponseStatus.Submitted, Assert.Single(Stored()).Status);
    }

    [Theory]
    [InlineData(TestingFormDrafter.Fail)]
    [InlineData(TestingFormDrafter.ChangeRequest)]
    public async Task ATestingForm_ThatDidNotPass_NeedsItsScreenshotAttached(string result)
    {
        var (url, criterionId) = AssignTestingForm();
        var data = Answers(criterionId, result, " Screen.gif ");
        await AssertNoImageAsync(await _client.PostAsync(url + "/submit", Body(data, lastSaved: null)));

        var saved = await _client.PostAsync(url + "/save-draft", Body(data, lastSaved: null));
        var lastSaved = (await saved.Content.ReadFromJsonAsync<FormResponseDto>())!.SavedAtUtc;
        await AttachAsync(url, "other.gif", "GIF89a");
        await AttachAsync(url, "screen.gif", TrackerApiFactory.FormWithRules);
        await AssertNoImageAsync(await _client.PostAsync(url + "/submit", Body(data, lastSaved)));
        await AttachAsync(url, "screen.gif", "GIF89a");

        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsync(url + "/submit", Body(data, lastSaved))).StatusCode);

        async Task AssertNoImageAsync(HttpResponseMessage response)
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var errors = (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors;
            Assert.Equal(
                ["Criterion 1, Screenshot: no image named \"Screen.gif\" is attached."],
                Assert.Single(errors).Value);
        }
    }

    [Fact]
    public async Task ATestingForm_ThatPassed_NeedsNoScreenshot_EvenIfOneWasNamedBefore()
    {
        var (url, criterionId) = AssignTestingForm();

        var response = await _client.PostAsync(
            url + "/submit", Body(Answers(criterionId, TestingFormDrafter.Pass, "screen.gif"), lastSaved: null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>Asks the developer to test an item with one criterion.</summary>
    private (string Url, Guid CriterionId) AssignTestingForm() => _api.Business(db =>
    {
        var now = DateTime.UtcNow;
        var item = WorkItem.Create(
            _api.ProjectA, WorkItemType.Requirement, 1, 1, null,
            new WorkItemContent("Export", "", "", [(null, "Exports")]), TrackerApiFactory.Pm, now, out _)!;
        db.Add(item);
        db.SaveChanges();
        var deployment = Deployment.Record(
            _api.ProjectA,
            new DeploymentDetails(DeploymentEnvironment.Test, "https://example.com", "1.0", "78dd8ee", now),
            [item], TrackerApiFactory.Pm, now, out _)!;
        db.Add(deployment);
        db.SaveChanges();

        var form = TestingFormDrafter.Draft(item, item.CurrentRevision, "", deployment);
        var assignmentId = _api.AssignForm(
            _api.ProjectA, TrackerApiFactory.Developer, definitionJson: form.GetRawText()).Id;
        var assignment = db.FormAssignments.IgnoreQueryFilters().Single(a => a.Id == assignmentId);
        assignment.WorkItemId = item.Id;
        assignment.BaseRevisionId = item.CurrentRevision.Id;
        assignment.DeploymentId = deployment.Id;
        db.SaveChanges();
        return ($"api/form-assignments/{assignmentId}/response", item.CurrentRevision.AcceptanceCriteria[0].Id);
    });

    private static string Answers(Guid criterionId, string result, string screenshot) =>
        JsonSerializer.Serialize(new
        {
            sections = new[]
            {
                new
                {
                    sectionId = "criterion-1",
                    fields = new[]
                    {
                        new { fieldId = TestingFormDrafter.ResultFieldId(criterionId), value = result },
                        new { fieldId = TestingFormDrafter.NotesFieldId(criterionId), value = "It stops" },
                        new { fieldId = TestingFormDrafter.ScreenshotFieldId(criterionId), value = screenshot }
                    }
                }
            }
        });

    private async Task AttachAsync(string url, string name, string content)
    {
        using var file = new MultipartFormDataContent
        {
            { new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(content)), "file", name }
        };
        (await _client.PostAsync(url + "/attachments", file)).EnsureSuccessStatusCode();
    }

    [Theory]
    [InlineData("save-draft")]
    [InlineData("submit")]
    public async Task ASubmittedResponse_IsReadOnly(string action)
    {
        var submitted = await StoreAsync("submit", First, lastSaved: null);

        var response = await PostAsync(action, Second, submitted.SavedAtUtc);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(
            "This form was already submitted.",
            (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
        Assert.Equal(First, Assert.Single(Stored()).DataJson);
    }

    [Theory]
    [InlineData("save-draft", "[]", "The answers must be a JSON object.")]
    [InlineData("submit", "[]", "The answers must be a JSON object.")]
    [InlineData("submit", """{"a":1,"a":2}""", "cannot be signed")]
    public async Task AnswersThatCannotBeStored_Are400(string action, string data, string reason)
    {
        var response = await PostAsync(action, data, lastSaved: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Contains(reason, Assert.Single(problem!.Errors["Data"]));
        Assert.Empty(Stored());
    }

    [Theory]
    [InlineData("save-draft", TrackerApiFactory.Pm)]
    [InlineData("save-draft", TrackerApiFactory.PmInB)]
    [InlineData("submit", TrackerApiFactory.Pm)]
    [InlineData("submit", TrackerApiFactory.PmInB)]
    public async Task AnotherPersonsAssignment_Is404(string action, int userId)
    {
        using var client = _api.CreateClientFor(userId);

        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(action, First, null, client)).StatusCode);
        Assert.Empty(Stored());
    }

    [Theory]
    [InlineData("save-draft")]
    [InlineData("submit")]
    public async Task AfterLeavingTheProject_Is404(string action)
    {
        _api.Business(db => db.ProjectMembers.IgnoreQueryFilters()
            .Where(m => m.UserId == TrackerApiFactory.Developer).ExecuteDelete());

        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(action, First, null)).StatusCode);
        Assert.Empty(Stored());
    }

    [Theory]
    [InlineData("save-draft")]
    [InlineData("submit")]
    public async Task ASessionLimitedToOneAssignment_AnswersThatOneOnly(string action)
    {
        var another = _api.AssignForm(_api.ProjectA, TrackerApiFactory.Developer);
        _client.DefaultRequestHeaders.Add(ApiHeaders.FormAssignmentId, _assignment.Id.ToString());

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await _client.PostAsync(
                $"api/form-assignments/{another.Id}/response/{action}", Body(First, null))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(action, First, null)).StatusCode);
    }

    [Theory]
    [InlineData("save-draft")]
    [InlineData("submit")]
    public Task InAnArchivedProject_IsRefused_UntilItIsRestored(string action) =>
        _api.AssertRefusedUntilRestoredAsync(() => PostAsync(action, First, null), () => Assert.Empty(Stored()));

    private async Task<FormResponseDto> StoreAsync(string action, string data, DateTime? lastSaved)
    {
        var response = await PostAsync(action, data, lastSaved);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<FormResponseDto>())!;
    }

    private Task<HttpResponseMessage> PostAsync(
        string action, string data, DateTime? lastSaved, HttpClient? client = null) =>
        (client ?? _client).PostAsync(
            $"api/form-assignments/{_assignment.Id}/response/{action}", Body(data, lastSaved));

    // Not serialized from an object, which could not repeat a property name.
    private static StringContent Body(string data, DateTime? lastSaved) => new(
        $$"""{"data":{{data}},"lastSavedAtUtc":{{JsonSerializer.Serialize(lastSaved)}}}""",
        System.Text.Encoding.UTF8,
        "application/json");

    private List<FormResponse> Stored() =>
        _api.Business(db => db.FormResponses.IgnoreQueryFilters().AsNoTracking().ToList());
}
