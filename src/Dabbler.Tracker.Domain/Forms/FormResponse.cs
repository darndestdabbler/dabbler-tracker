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
/// signed and unchangeable from then on. What is corrected afterwards is kept
/// beside it.
/// </summary>
public class FormResponse
{
    private readonly List<FormCorrection> _corrections = [];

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

    /// <summary>What was corrected since, first to last, when the response was loaded with it.</summary>
    public IReadOnlyList<FormCorrection> Corrections => _corrections.OrderBy(c => c.Number).ToList();

    /// <summary>
    /// What everyone goes by: the answers as last corrected, or the person's
    /// own. Needs the corrections loaded.
    /// </summary>
    public string LatestDataJson => _corrections.MaxBy(c => c.Number)?.DataJson ?? DataJson;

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

        if (TrySign(data, () => SignedBytes(data, submittedAtUtc), signatures, out var signature) is { } unsigned)
        {
            return unsigned;
        }

        Signature = signature;
        KeyId = signatures.ActiveKeyId;
        Status = FormResponseStatus.Submitted;
        DataJson = data.GetRawText();
        SavedAtUtc = submittedAtUtc;
        SubmittedAtUtc = submittedAtUtc;
        return null;
    }

    /// <summary>
    /// Adds a signed correction of the submitted answers, which stay as they
    /// were. Needs the corrections loaded. Returns why not, or null when it did.
    /// </summary>
    public string? Correct(
        JsonElement data, string reason, int userId, string userEmail, DateTime atUtc, ISignatureService signatures)
    {
        if (Status != FormResponseStatus.Submitted)
        {
            return "Only a submitted form can be corrected.";
        }

        var correction = FormCorrection.Create(
            this, _corrections.Count + 1, data, reason, userId, userEmail, atUtc, signatures, out var error);
        if (correction is not null)
        {
            _corrections.Add(correction);
        }

        return error;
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
        : ReasonToRefuseData(data);

    internal static string? ReasonToRefuseData(JsonElement data) =>
        data.ValueKind != JsonValueKind.Object ? "The answers must be a JSON object." : null;

    /// <summary>Signs what the signature of these final answers covers. Returns why not, or null when it did.</summary>
    internal static string? TrySign(
        JsonElement data, Func<byte[]> signedBytes, ISignatureService signatures, out string signature)
    {
        signature = "";
        try
        {
            if (HasUnconfirmedAnswer(data))
            {
                return "Some suggested answers still need to be confirmed.";
            }

            signature = signatures.Sign(signedBytes());
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException)
        {
            // A repeated property name, or text that is not valid Unicode, which
            // the serializer reports as a JsonException.
            return $"The answers cannot be signed: {ex.Message}";
        }
    }

    /// <summary>A time as signatures cover it.</summary>
    internal static string SignedTime(DateTime utc) =>
        utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);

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
            submittedAtUtc = SignedTime(submittedAtUtc),
            userEmail = UserEmail,
            userId = UserId,
            workItemId = WorkItemId
        }));
}
