using System.Globalization;
using System.Text.Json;
using Dabbler.Tracker.Domain.Signing;

namespace Dabbler.Tracker.Domain.Forms;

public enum FormResponseStatus
{
    Draft,
    Submitted
}

/// <summary>
/// One person's answer to one assignment: a draft until it is submitted, and
/// signed and unchangeable from then on.
/// </summary>
public class FormResponse
{
    private FormResponse()
    {
    }

    public int Id { get; private init; }

    /// <summary>The assignment's organization.</summary>
    public int OrganizationId { get; private init; }

    public int FormAssignmentId { get; private init; }

    public int FormDefinitionId { get; private init; }

    public int FormVersionNumber { get; private init; }

    public int ProjectId { get; private init; }

    /// <summary>The work item the form is about, if any.</summary>
    public int? WorkItemId { get; private init; }

    /// <summary>The Dabbler.Security user who answers.</summary>
    public int UserId { get; private init; }

    /// <summary>Their address when they first saved or submitted.</summary>
    public string UserEmail { get; private init; } = "";

    public FormResponseStatus Status { get; private set; }

    /// <summary>The filled-in <c>.form.json</c>, as the renderer handed it over.</summary>
    public string DataJson { get; private set; } = "";

    /// <summary>When the answers last changed, by a saved draft or by submitting.</summary>
    public DateTime SavedAtUtc { get; private set; }

    public DateTime? SubmittedAtUtc { get; private set; }

    /// <summary>Over the answers and the metadata above; null for a draft.</summary>
    public string? Signature { get; private set; }

    /// <summary>The key the signature was made with; null for a draft.</summary>
    public string? KeyId { get; private set; }

    /// <summary>An empty draft, to be saved or submitted next.</summary>
    public static FormResponse Start(
        FormAssignment assignment, FormVersion version, FormDefinition form, string userEmail) => new()
    {
        OrganizationId = assignment.OrganizationId,
        FormAssignmentId = assignment.Id,
        FormDefinitionId = form.Id,
        FormVersionNumber = version.VersionNumber,
        ProjectId = form.ProjectId,
        WorkItemId = assignment.WorkItemId,
        UserId = assignment.UserId,
        UserEmail = userEmail
    };

    /// <summary>Replaces the answers. Returns why not, or null when it did.</summary>
    public string? SaveDraft(JsonElement data, DateTime savedAtUtc)
    {
        if (ReasonToRefuse(data) is { } reason)
        {
            return reason;
        }

        DataJson = data.GetRawText();
        SavedAtUtc = savedAtUtc;
        return null;
    }

    /// <summary>
    /// Replaces the answers for the last time and signs them. Returns why
    /// not, or null when it did.
    /// </summary>
    public string? Submit(JsonElement data, DateTime submittedAtUtc, ISignatureService signatures)
    {
        if (ReasonToRefuse(data) is { } reason)
        {
            return reason;
        }

        byte[] signedBytes;
        try
        {
            if (HasUnconfirmedAnswer(data))
            {
                return "Some suggested answers still need to be confirmed.";
            }

            signedBytes = SignedBytes(data, submittedAtUtc);
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException)
        {
            // A repeated property name, or text that is not valid Unicode, which
            // the serializer reports as a JsonException.
            return $"The answers cannot be signed: {ex.Message}";
        }

        Signature = signatures.Sign(signedBytes);
        KeyId = signatures.ActiveKeyId;
        Status = FormResponseStatus.Submitted;
        DataJson = data.GetRawText();
        SavedAtUtc = submittedAtUtc;
        SubmittedAtUtc = submittedAtUtc;
        return null;
    }

    /// <summary>Whether this is a submitted response that still is what was signed.</summary>
    public bool Verify(ISignatureService signatures)
    {
        if (SubmittedAtUtc is not { } submittedAtUtc || Signature is null || KeyId is null)
        {
            return false;
        }

        using var data = JsonDocument.Parse(DataJson);
        return signatures.Verify(SignedBytes(data.RootElement, submittedAtUtc), Signature, KeyId);
    }

    private string? ReasonToRefuse(JsonElement data) =>
        Status == FormResponseStatus.Submitted ? "This form was already submitted."
        : data.ValueKind != JsonValueKind.Object ? "The answers must be a JSON object."
        : null;

    /// <summary>
    /// Whether a field still has the flag that the renderer takes away when the
    /// person confirms the answer suggested in it.
    /// </summary>
    private static bool HasUnconfirmedAnswer(JsonElement data) => data.ValueKind switch
    {
        JsonValueKind.Object => data.EnumerateObject().Any(property =>
            (property.NameEquals("requiresHumanReview") && property.Value.ValueKind == JsonValueKind.True)
                || HasUnconfirmedAnswer(property.Value)),
        JsonValueKind.Array => data.EnumerateArray().Any(HasUnconfirmedAnswer),
        _ => false
    };

    /// <summary>
    /// What the signature covers. Changing a name or a format here makes every
    /// earlier signature invalid.
    /// </summary>
    private byte[] SignedBytes(JsonElement data, DateTime submittedAtUtc) =>
        CanonicalJson.Canonicalize(JsonSerializer.SerializeToElement(new
        {
            assignmentId = FormAssignmentId,
            data,
            formId = FormDefinitionId,
            formVersion = FormVersionNumber,
            organizationId = OrganizationId,
            projectId = ProjectId,
            submittedAtUtc = submittedAtUtc.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture),
            userEmail = UserEmail,
            userId = UserId,
            workItemId = WorkItemId
        }));
}
