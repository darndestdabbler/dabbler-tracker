using System.Text.Json;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Domain.Signing;
using Xunit;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class FormAssignmentTests
{
    private static readonly DateTime Now = new(2026, 12, 30, 9, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cancel_KeepsWhoWhenAndWhy_AndRefusesAnswersFromThenOn(bool hasDraft)
    {
        var assignment = new FormAssignment { Id = 5, UserId = 11 };
        Assert.Null(assignment.ReasonToRefuseAnswers);

        Assert.Null(assignment.Cancel(hasDraft ? Response(assignment, submit: false) : null, " Not needed ", 10, Now));

        Assert.Equal(
            (Now, 10, "Not needed", 1),
            (assignment.CancelledAtUtc, assignment.CancelledByUserId, assignment.CancellationReason, assignment.RowVersion));
        Assert.Equal("This form was cancelled.", assignment.ReasonToRefuseAnswers);
        Assert.Equal("This form was cancelled.", assignment.NoteSubmission());
        Assert.Equal(1, assignment.RowVersion);
    }

    [Fact]
    public void Cancel_ASubmittedForm_IsRefused()
    {
        var assignment = new FormAssignment { Id = 5, UserId = 11 };

        Assert.Equal(
            "This form was already submitted. Correct its answers instead.",
            assignment.Cancel(Response(assignment, submit: true), "Not needed", 10, Now));

        Assert.Null(assignment.CancelledAtUtc);
        Assert.Equal(0, assignment.RowVersion);
    }

    [Fact]
    public void Cancel_WithoutAReason_IsRefused()
    {
        var assignment = new FormAssignment();

        Assert.Equal("Say why the form is cancelled.", assignment.Cancel(null, "  ", 10, Now));

        Assert.Null(assignment.CancelledAtUtc);
    }

    [Fact]
    public void Cancel_Twice_KeepsTheFirst()
    {
        var assignment = new FormAssignment { Id = 5, UserId = 11 };
        assignment.Cancel(null, "Not needed", 10, Now);

        Assert.Equal("This form was already cancelled.", assignment.Cancel(null, "Again", 12, Now.AddDays(1)));

        Assert.Equal((Now, "Not needed"), (assignment.CancelledAtUtc, assignment.CancellationReason));
    }

    [Fact]
    public void NoteSubmission_CountsAsAChange()
    {
        var assignment = new FormAssignment();

        Assert.Null(assignment.NoteSubmission());

        Assert.Equal(1, assignment.RowVersion);
    }

    private static FormResponse Response(FormAssignment assignment, bool submit)
    {
        var form = new FormDefinition { Id = 1, OrganizationId = 1, ProjectId = 7, Name = "Feedback" };
        var definition = JsonElement.Parse("""{"formTitle":"Feedback","sections":[{"name":"a"}]}""");
        var version = FormVersion.Publish(form, 1, FormPurpose.Clarify, definition, 10, Now, out _)!;
        var response = FormResponse.Start(assignment, version, form, "ann@example.test");
        var answers = JsonElement.Parse("{}");
        Assert.Null(submit ? response.Submit(answers, Now, new FixedSignature()) : response.SaveDraft(answers, Now));
        return response;
    }

    /// <summary>What it signs with does not matter here.</summary>
    private sealed class FixedSignature : ISignatureService
    {
        public string ActiveKeyId => "key";

        public string Sign(ReadOnlySpan<byte> canonicalPayload) => "signature";

        public bool Verify(ReadOnlySpan<byte> canonicalPayload, string signatureBase64, string keyId) => true;

        public SigningJwk GetActivePublicKeyJwk() => throw new NotSupportedException();

        public IReadOnlyList<SigningJwk> GetPublishedPublicKeyJwks() => [];
    }
}
