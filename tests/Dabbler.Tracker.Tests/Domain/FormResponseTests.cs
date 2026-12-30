using System.Text.Json;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Signing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class FormResponseTests : IDisposable
{
    private const string Answers = """{ "sections": [{ "value": 1.0 }], "status": "submitted" }""";

    private static readonly DateTime Saved = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Submitted = Saved.AddHours(1).AddTicks(7);

    private readonly string _keyDirectory = Directory.CreateTempSubdirectory("tracker-signing-").FullName;
    private readonly SignatureService _signatures;

    public FormResponseTests() => _signatures = new SignatureService(
        Options.Create(new SigningOptions { KeyDirectory = _keyDirectory }),
        NullLogger<SignatureService>.Instance);

    public void Dispose()
    {
        _signatures.Dispose();
        Directory.Delete(_keyDirectory, recursive: true);
    }

    [Fact]
    public void Start_TakesItsMetadataFromTheAssignmentAndItsForm()
    {
        var response = Start();

        Assert.Equal(1, response.OrganizationId);
        Assert.Equal(5, response.FormAssignmentId);
        Assert.Equal(7, response.FormDefinitionId);
        Assert.Equal(2, response.FormVersionNumber);
        Assert.Equal(3, response.ProjectId);
        Assert.Equal(40, response.WorkItemId);
        Assert.Equal(10, response.UserId);
        Assert.Equal("ada@example.test", response.UserEmail);
        Assert.Equal(FormResponseStatus.Draft, response.Status);
    }

    [Fact]
    public void SaveDraft_ReplacesTheAnswers_AndSignsNothing()
    {
        var response = Start();

        Assert.Null(response.SaveDraft(Json("""{"a":1}"""), Saved.AddDays(-1)));
        Assert.Null(response.SaveDraft(Json(Answers), Saved));

        Assert.Equal(Answers, response.DataJson);
        Assert.Equal(Saved, response.SavedAtUtc);
        Assert.Equal(FormResponseStatus.Draft, response.Status);
        Assert.Null(response.SubmittedAtUtc);
        Assert.Null(response.Signature);
        Assert.False(response.Verify(_signatures));
    }

    [Fact]
    public void Submit_StoresAndSignsTheAnswers()
    {
        var response = Start();
        response.SaveDraft(Json("{}"), Saved);

        Assert.Null(response.Submit(Json(Answers), Submitted, _signatures));

        Assert.Equal(Answers, response.DataJson);
        Assert.Equal(FormResponseStatus.Submitted, response.Status);
        Assert.Equal(Submitted, response.SavedAtUtc);
        Assert.Equal(Submitted, response.SubmittedAtUtc);
        Assert.Equal(_signatures.ActiveKeyId, response.KeyId);
        Assert.True(response.Verify(_signatures));
    }

    /// <summary>The bytes an outside verifier must rebuild. They may never change.</summary>
    [Fact]
    public void Submit_SignsTheAnswersWithTheMetadata()
    {
        var response = Start();
        response.Submit(Json(Answers), Submitted, _signatures);

        var signed = """
            {"assignmentId":5,"data":{"sections":[{"value":1.0}],"status":"submitted"},"formId":7,
            "formVersion":2,"organizationId":1,"projectId":3,"submittedAtUtc":"2026-12-23T13:00:00.0000007Z",
            "userEmail":"ada@example.test","userId":10,"workItemId":40}
            """.ReplaceLineEndings("");

        Assert.True(_signatures.Verify(
            System.Text.Encoding.UTF8.GetBytes(signed), response.Signature!, response.KeyId!));
    }

    [Theory]
    [InlineData(nameof(FormResponse.DataJson), """{"sections":[]}""")]
    [InlineData(nameof(FormResponse.UserEmail), "eve@example.test")]
    [InlineData(nameof(FormResponse.UserId), 11)]
    [InlineData(nameof(FormResponse.FormVersionNumber), 3)]
    public void Verify_AfterAStoredValueWasChanged_IsFalse(string property, object value)
    {
        var response = Start();
        response.Submit(Json(Answers), Submitted, _signatures);

        // As someone editing the database would.
        typeof(FormResponse).GetProperty(property)!.SetValue(response, value);

        Assert.False(response.Verify(_signatures));
    }

    [Fact]
    public void ASubmittedResponse_CannotBeSavedOrSubmittedAgain()
    {
        var response = Start();
        response.Submit(Json(Answers), Submitted, _signatures);
        var signature = response.Signature;

        Assert.Equal("This form was already submitted.", response.SaveDraft(Json("{}"), Submitted.AddDays(1)));
        Assert.Equal(
            "This form was already submitted.",
            response.Submit(Json("{}"), Submitted.AddDays(1), _signatures));

        Assert.Equal(Answers, response.DataJson);
        Assert.Equal(Submitted, response.SavedAtUtc);
        Assert.Equal(signature, response.Signature);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("\"text\"")]
    public void AnswersThatAreNotAnObject_AreRefused(string json)
    {
        var response = Start();

        Assert.Equal("The answers must be a JSON object.", response.SaveDraft(Json(json), Saved));
        Assert.Equal("The answers must be a JSON object.", response.Submit(Json(json), Submitted, _signatures));
        Assert.Equal("The answers must be a JSON object.", response.SaveDraft(default, Saved));
        Assert.Equal("", response.DataJson);
    }

    [Theory]
    [InlineData("""{"a":1,"a":2}""")]
    [InlineData("""{"a":"\ud800"}""")]
    public void Submit_AnswersThatCannotBeSigned_LeavesTheDraftAsItWas(string json)
    {
        var response = Start();
        response.SaveDraft(Json(Answers), Saved);

        Assert.StartsWith("The answers cannot be signed", response.Submit(Json(json), Submitted, _signatures));

        Assert.Equal(FormResponseStatus.Draft, response.Status);
        Assert.Equal(Answers, response.DataJson);
        Assert.Null(response.Signature);
    }

    [Fact]
    public void Submit_WhileASuggestedAnswerIsNotConfirmed_LeavesTheDraftAsItWas()
    {
        const string flagged = """{"sections":[{"fields":[{"value":"CSV","requiresHumanReview":true}]}]}""";
        var response = Start();
        Assert.Null(response.SaveDraft(Json(flagged), Saved));

        Assert.Equal(
            "Some suggested answers still need to be confirmed.",
            response.Submit(Json(flagged), Submitted, _signatures));
        Assert.Equal(FormResponseStatus.Draft, response.Status);

        Assert.Null(response.Submit(Json(flagged.Replace("true", "false")), Submitted, _signatures));
    }

    [Fact]
    public void Correct_KeepsEachCorrectionBesideTheAnswers_WhichStayAsTheyWereSigned()
    {
        var response = Start();
        response.Submit(Json(Answers), Submitted, _signatures);
        var signature = response.Signature;
        Assert.Equal(Answers, response.LatestDataJson);

        Assert.Null(response.Correct(
            Json("""{"a":1}"""), "They called", 9, "pm@example.test", Submitted.AddDays(1), _signatures));
        Assert.Null(response.Correct(
            Json("""{"a":2}"""), "They called again", 9, "pm@example.test", Submitted.AddDays(2), _signatures));

        Assert.Equal(
            [(1, """{"a":1}""", "They called"), (2, """{"a":2}""", "They called again")],
            response.Corrections.Select(c => (c.Number, c.DataJson, c.Reason)));
        Assert.Equal("""{"a":2}""", response.LatestDataJson);
        Assert.Equal((Answers, signature, Submitted), (response.DataJson, response.Signature, response.SubmittedAtUtc));
        Assert.True(response.Verify(_signatures));
    }

    [Fact]
    public void Correct_IsRefused_ForADraft()
    {
        var response = Start();
        response.SaveDraft(Json(Answers), Saved);

        Assert.Equal(
            "Only a submitted form can be corrected.",
            response.Correct(Json("{}"), "They called", 9, "pm@example.test", Submitted, _signatures));

        Assert.Empty(response.Corrections);
        Assert.Equal(Answers, response.LatestDataJson);
    }

    [Fact]
    public void AResponse_HasNoPublicSetter()
    {
        Assert.Empty(typeof(FormResponse).GetConstructors());
        Assert.All(typeof(FormResponse).GetProperties(), property => Assert.Null(property.GetSetMethod()));
    }

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static FormResponse Start()
    {
        var form = new FormDefinition { Id = 7, OrganizationId = 1, ProjectId = 3, Name = "Feedback" };
        var version = FormVersion.Publish(
            form, 2, FormPurpose.Verify, Json("""{"formTitle":"Feedback","sections":[{"name":"a"}]}"""), 9, Saved, out _)!;
        var assignment = new FormAssignment { Id = 5, OrganizationId = 1, UserId = 10, WorkItemId = 40 };
        return FormResponse.Start(assignment, version, form, "ada@example.test");
    }
}
