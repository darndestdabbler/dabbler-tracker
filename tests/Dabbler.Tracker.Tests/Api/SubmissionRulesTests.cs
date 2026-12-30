using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dabbler.Tracker.Shared.Forms;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Dabbler.Tracker.Tests.Api;

/// <summary>
/// That a correction keeps the rules that a submission does. What the rules are
/// is in FormResponsesControllerTests; the screenshots of a corrected test are
/// in SignOffTests.
/// </summary>
public sealed class SubmissionRulesTests : IDisposable
{
    private const string Good = """
        { "sections": [
          { "sectionId": "about", "fields": [{ "fieldId": "name", "value": "Ada" }] },
          { "sectionId": "references", "rows": [{ "email": "a@example.test" }] } ] }
        """;

    private readonly TrackerApiFactory _api = new();

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task CheckAsync_RefusesTheSameAnswers_WhenTheyAreSubmitted_AndWhenTheyAreCorrected()
    {
        var assignment = _api.AssignForm(
            _api.ProjectA, TrackerApiFactory.Pm, definitionJson: TrackerApiFactory.FormWithRules);
        using var pm = _api.CreateClientFor(TrackerApiFactory.Pm);

        var submitted = await ErrorsAsync(await SubmitAsync(Good.Replace("Ada", "")));
        Assert.Contains("about.name", submitted.Keys);
        var stored = await SubmitAsync(Good);
        Assert.True(stored.IsSuccessStatusCode, await stored.Content.ReadAsStringAsync());

        Assert.Equal(submitted, await ErrorsAsync(await CorrectAsync(Good.Replace("Ada", ""))));
        Assert.Equal(HttpStatusCode.NoContent, (await CorrectAsync(Good.Replace("Ada", "Bob"))).StatusCode);

        Task<HttpResponseMessage> SubmitAsync(string json) => pm.PostAsJsonAsync(
            $"api/form-assignments/{assignment.Id}/response/submit",
            new SaveFormResponseRequest(JsonElement.Parse(json), LastSavedAtUtc: null));

        Task<HttpResponseMessage> CorrectAsync(string json) => pm.PostAsJsonAsync(
            $"api/projects/{_api.ProjectA.Id}/assignments/{assignment.Id}/corrections",
            new CorrectFormRequest(JsonElement.Parse(json), "They called", LastCorrectionNumber: null));
    }

    private static async Task<IDictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors;
    }
}
