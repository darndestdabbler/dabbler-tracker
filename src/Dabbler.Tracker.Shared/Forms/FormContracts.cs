using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Dabbler.Tracker.Shared.Attachments;

namespace Dabbler.Tracker.Shared.Forms;

public record FormDto(int Id, string Name);

public record CreateFormRequest([Required, StringLength(200)] string Name);

/// <summary>A form's next version. Definition is the content of its .form.json file.</summary>
public record PublishFormVersionRequest([Required] FormPurpose? Purpose, JsonElement Definition);

public record FormVersionDto(int FormId, int VersionNumber, FormPurpose Purpose);

/// <summary>The member of the project who is asked to fill the form in.</summary>
public record AssignFormRequest(int UserId);

public record FormAssignmentDto(int Id, int FormId, int VersionNumber, int UserId);

/// <summary>The assignment a form link opens, and the person who must prove the address is theirs.</summary>
public record RedeemedFormLinkDto(int AssignmentId, int OrganizationId, int UserId, string Email);

public record RedeemFormLinkRequest([Required] string Token);

/// <summary>Email is the asker's own; Token is that of the link they hold.</summary>
public record RequestOwnFormLinkRequest([Required] string Token, [Required] string Email);

/// <summary>
/// An assignment as the person it asks sees it. DefinitionJson is the blank
/// form, whose assignment block says what this copy was issued for; AnswersJson
/// is that form as they last saved it, or as it was last corrected since.
/// AnswersJson and Response are null until they save or submit. Attachments are
/// the files they added to the answers. LastCorrection is null while nobody
/// corrected them, and Cancellation unless the form was cancelled, after which
/// it takes no answers.
/// </summary>
public record AssignedFormDto(
    int AssignmentId,
    string FormName,
    string ProjectName,
    string DefinitionJson,
    string? AnswersJson,
    FormResponseDto? Response,
    IReadOnlyList<AttachmentDto> Attachments,
    FormCorrectionDto? LastCorrection = null,
    FormCancellationDto? Cancellation = null);

/// <summary>When the answers were last saved, and, once they are final, submitted.</summary>
public record FormResponseDto(DateTime SavedAtUtc, DateTime? SubmittedAtUtc);

/// <summary>Who last corrected a submitted form, when and why. Number is 1 for its first correction.</summary>
public record FormCorrectionDto(int Number, string CorrectedByName, DateTime CorrectedAtUtc, string Reason);

/// <summary>Who cancelled a form that was not submitted, when and why.</summary>
public record FormCancellationDto(string CancelledByName, DateTime CancelledAtUtc, string Reason);

/// <summary>
/// Data is the filled-in form. LastSavedAtUtc is the SavedAtUtc of the answers
/// it was made from, or null for a form that was blank.
/// </summary>
public record SaveFormResponseRequest(JsonElement Data, DateTime? LastSavedAtUtc);
