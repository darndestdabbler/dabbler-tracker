using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Signing;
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
