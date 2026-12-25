using System.Text.Json;

namespace Dabbler.Tracker.Domain.Forms;

/// <summary>
/// One published version of a form. It exists only once published, and
/// nothing changes it afterwards: a change to the form is a new version.
/// </summary>
public class FormVersion
{
    private FormVersion()
    {
    }

    public int Id { get; private init; }

    /// <summary>The form's organization.</summary>
    public int OrganizationId { get; private init; }

    public int FormDefinitionId { get; private init; }

    /// <summary>1 for a form's first version, and one more for each after it.</summary>
    public int VersionNumber { get; private init; }

    public FormPurpose Purpose { get; private init; }

    /// <summary>The <c>.form.json</c> definition, exactly as it was published.</summary>
    public string DefinitionJson { get; private init; } = "";

    /// <summary>The Dabbler.Security user who published it.</summary>
    public int PublishedByUserId { get; private init; }

    public DateTime PublishedAtUtc { get; private init; }

    /// <summary>
    /// The new version, or null and the reasons when the renderer could not
    /// load the definition.
    /// </summary>
    public static FormVersion? Publish(
        FormDefinition form,
        int versionNumber,
        FormPurpose purpose,
        JsonElement definition,
        int publishedByUserId,
        DateTime publishedAtUtc,
        out IReadOnlyList<string> errors)
    {
        var validation = FormDefinitionValidator.Validate(definition);
        errors = validation.Errors;
        if (!validation.IsValid)
        {
            return null;
        }

        return new FormVersion
        {
            OrganizationId = form.OrganizationId,
            FormDefinitionId = form.Id,
            VersionNumber = versionNumber,
            Purpose = purpose,
            DefinitionJson = definition.GetRawText(),
            PublishedByUserId = publishedByUserId,
            PublishedAtUtc = publishedAtUtc
        };
    }
}
