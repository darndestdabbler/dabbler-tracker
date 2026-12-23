using System.ComponentModel.DataAnnotations;
using System.Text.Json;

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

/// <summary>An assignment as the person it asks sees it.</summary>
public record AssignedFormDto(int AssignmentId, string FormName, string ProjectName);
