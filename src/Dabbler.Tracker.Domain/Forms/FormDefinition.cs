namespace Dabbler.Tracker.Domain.Forms;

/// <summary>A form's identity, owned by a project. What it asks is in its versions.</summary>
public class FormDefinition
{
    public const int MaxNameLength = 200;

    public int Id { get; set; }

    /// <summary>The project's organization.</summary>
    public int OrganizationId { get; set; }

    public int ProjectId { get; set; }

    public required string Name { get; set; }
}
