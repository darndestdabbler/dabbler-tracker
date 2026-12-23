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
