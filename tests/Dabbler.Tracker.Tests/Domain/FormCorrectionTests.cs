using System.Text;
using System.Text.Json;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Signing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Dabbler.Tracker.Tests.Domain;

/// <summary>Corrections of one submitted form, by the user 9.</summary>
public sealed class FormCorrectionTests : IDisposable
{
    private static readonly DateTime Submitted = new(2026, 12, 23, 13, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Corrected = Submitted.AddDays(1).AddTicks(7);

    private readonly string _keyDirectory = Directory.CreateTempSubdirectory("tracker-signing-").FullName;
    private readonly SignatureService _signatures;
    private readonly FormResponse _response;

    public FormCorrectionTests()
    {
        _signatures = new SignatureService(
            Options.Create(new SigningOptions { KeyDirectory = _keyDirectory }),
            NullLogger<SignatureService>.Instance);
        _response = Submit();
    }

    public void Dispose()
    {
        _signatures.Dispose();
        Directory.Delete(_keyDirectory, recursive: true);
    }

    [Fact]
    public void ACorrection_NamesItsAuthor_ItsReasonAndItsTime()
    {
        Assert.Null(Correct("""{"a":2}""", " They called "));

        var correction = Assert.Single(_response.Corrections);
        Assert.Equal(
            (1, 1, "They called", 9, "pm@example.test", Corrected, _signatures.ActiveKeyId),
            (correction.OrganizationId, correction.Number, correction.Reason, correction.UserId,
                correction.UserEmail, correction.CorrectedAtUtc, correction.KeyId));
        Assert.True(correction.Verify(_response, _signatures));
    }

    /// <summary>The bytes an outside verifier must rebuild. They may never change.</summary>
    [Fact]
    public void ACorrection_SignsTheAnswersWithTheMetadata_AndTheSignatureOfWhatItCorrects()
    {
        Correct("""{"a":2}""");

        var correction = Assert.Single(_response.Corrections);
        var signed = JsonSerializer.Serialize(_response.Signature);
        signed = $$"""
            {"answersSignature":{{signed}},"assignmentId":5,"correctedAtUtc":"2026-12-24T13:00:00.0000007Z",
            "correctionNumber":1,"data":{"a":2},"formId":7,"formVersion":2,"organizationId":1,"projectId":3,
            "reason":"They called","userEmail":"pm@example.test","userId":9,"workItemId":40}
            """.ReplaceLineEndings("");
        // Base64 has a "+", which the serializer escapes and the signed bytes do not.
        signed = signed.Replace("\\u002B", "+");
        Assert.True(_signatures.Verify(Encoding.UTF8.GetBytes(signed), correction.Signature, correction.KeyId));
    }

    [Theory]
    [InlineData(nameof(FormCorrection.DataJson), """{"a":3}""")]
    [InlineData(nameof(FormCorrection.Reason), "They wrote")]
    [InlineData(nameof(FormCorrection.UserId), 11)]
    [InlineData(nameof(FormCorrection.Number), 2)]
    public void Verify_AfterAStoredValueWasChanged_IsFalse(string property, object value)
    {
        Correct("""{"a":2}""");
        var correction = Assert.Single(_response.Corrections);

        // As someone editing the database would.
        typeof(FormCorrection).GetProperty(property)!.SetValue(correction, value);

        Assert.False(correction.Verify(_response, _signatures));
    }

    [Fact]
    public void Verify_AboutOtherAnswers_IsFalse()
    {
        Correct("""{"a":2}""");

        Assert.False(Assert.Single(_response.Corrections).Verify(Submit("""{"a":9}"""), _signatures));
    }

    [Fact]
    public void WithoutAGoodReason_OrWithAnswersThatCannotBeSigned_NothingIsCorrected()
    {
        Assert.Equal("Say why the answers are corrected.", Correct("{}", " "));
        Assert.Equal(
            "The reason can have 1000 characters at most.",
            Correct("{}", new string('a', FormCorrection.MaxReasonLength + 1)));
        Assert.Equal("The answers must be a JSON object.", Correct("[]"));
        Assert.Equal(
            "Some suggested answers still need to be confirmed.", Correct("""{"requiresHumanReview":true}"""));
        Assert.StartsWith("The answers cannot be signed", Correct("""{"a":1,"a":2}"""));

        Assert.Empty(_response.Corrections);
    }

    [Fact]
    public void ACorrection_HasNoPublicSetter()
    {
        Assert.Empty(typeof(FormCorrection).GetConstructors());
        Assert.All(typeof(FormCorrection).GetProperties(), property => Assert.Null(property.GetSetMethod()));
    }

    private string? Correct(string json, string reason = "They called") =>
        _response.Correct(JsonElement.Parse(json), reason, 9, "pm@example.test", Corrected, _signatures);

    private FormResponse Submit(string json = """{"a":1}""")
    {
        var form = new FormDefinition { Id = 7, OrganizationId = 1, ProjectId = 3, Name = "Feedback" };
        var version = FormVersion.Publish(
            form, 2, FormPurpose.Verify, JsonElement.Parse("""{"formTitle":"Feedback","sections":[{"name":"a"}]}"""),
            9, Submitted, out _)!;
        var assignment = new FormAssignment { Id = 5, OrganizationId = 1, UserId = 10, WorkItemId = 40 };
        var response = FormResponse.Start(assignment, version, form, "ada@example.test");
        Assert.Null(response.Submit(JsonElement.Parse(json), Submitted, _signatures));
        return response;
    }
}
