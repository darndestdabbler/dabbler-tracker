using System.ComponentModel.DataAnnotations;

namespace Dabbler.Tracker.Api.Forms;

/// <summary>The "Drafts" section of the configuration.</summary>
public sealed class DraftOptions
{
    /// <summary>How many days a draft is kept after it was last saved.</summary>
    [Range(1, 3650)]
    public int RetentionDays { get; set; } = 180;
}
