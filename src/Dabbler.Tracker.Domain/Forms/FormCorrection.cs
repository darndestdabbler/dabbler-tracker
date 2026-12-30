using System.Text.Json;
using Dabbler.Tracker.Domain.Signing;

namespace Dabbler.Tracker.Domain.Forms;

/// <summary>
/// The answers of a submitted form as someone else corrected them, and why. It
/// is signed as the answers are, and never changes.
/// </summary>
public class FormCorrection
{
    public const int MaxReasonLength = 1000;

    private FormCorrection()
    {
    }

    public int Id { get; private init; }

    /// <summary>The response's organization.</summary>
    public int OrganizationId { get; private init; }

    public int FormResponseId { get; private init; }

    /// <summary>1 for the response's first correction, and one more for each after it.</summary>
    public int Number { get; private init; }

    /// <summary>The whole filled-in <c>.form.json</c>, as it is after the correction.</summary>
    public string DataJson { get; private init; } = "";

    public string Reason { get; private init; } = "";

    /// <summary>The Dabbler.Security user who made the correction.</summary>
    public int UserId { get; private init; }

    /// <summary>Their address when they did.</summary>
    public string UserEmail { get; private init; } = "";

    public DateTime CorrectedAtUtc { get; private init; }

    /// <summary>Over the answers, the metadata above and the signature of the answers that it corrects.</summary>
    public string Signature { get; private set; } = "";

    /// <summary>The key the signature was made with.</summary>
    public string KeyId { get; private init; } = "";

    /// <summary>For <see cref="FormResponse.Correct"/>. Null and the reason when it cannot.</summary>
    internal static FormCorrection? Create(
        FormResponse response,
        int number,
        JsonElement data,
        string reason,
        int userId,
        string userEmail,
        DateTime atUtc,
        ISignatureService signatures,
        out string? error)
    {
        error = string.IsNullOrWhiteSpace(reason) ? "Say why the answers are corrected."
            : reason.Trim().Length > MaxReasonLength ? $"The reason can have {MaxReasonLength} characters at most."
            : FormResponse.ReasonToRefuseData(data);
        if (error is not null)
        {
            return null;
        }

        var correction = new FormCorrection
        {
            OrganizationId = response.OrganizationId,
            Number = number,
            DataJson = data.GetRawText(),
            Reason = reason.Trim(),
            UserId = userId,
            UserEmail = userEmail,
            CorrectedAtUtc = atUtc,
            KeyId = signatures.ActiveKeyId
        };
        error = FormResponse.TrySign(data, () => correction.SignedBytes(data, response), signatures, out var signature);
        correction.Signature = signature;
        return error is null ? correction : null;
    }

    /// <summary>Whether this still is what was signed, about these answers.</summary>
    public bool Verify(FormResponse response, ISignatureService signatures)
    {
        using var data = JsonDocument.Parse(DataJson);
        return signatures.Verify(SignedBytes(data.RootElement, response), Signature, KeyId);
    }

    /// <summary>
    /// What the signature covers. Changing a name or a format here makes every
    /// earlier signature invalid.
    /// </summary>
    private byte[] SignedBytes(JsonElement data, FormResponse response) =>
        CanonicalJson.Canonicalize(JsonSerializer.SerializeToElement(new
        {
            answersSignature = response.Signature,
            assignmentId = response.FormAssignmentId,
            correctedAtUtc = FormResponse.SignedTime(CorrectedAtUtc),
            correctionNumber = Number,
            data,
            formId = response.FormDefinitionId,
            formVersion = response.FormVersionNumber,
            organizationId = OrganizationId,
            projectId = response.ProjectId,
            reason = Reason,
            userEmail = UserEmail,
            userId = UserId,
            workItemId = response.WorkItemId
        }));
}
