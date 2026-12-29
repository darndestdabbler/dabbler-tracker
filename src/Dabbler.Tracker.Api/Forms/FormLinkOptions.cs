using System.ComponentModel.DataAnnotations;

namespace Dabbler.Tracker.Api.Forms;

/// <summary>The "FormLinks" section of the configuration.</summary>
public sealed class FormLinkOptions
{
    /// <summary>How many days a form link can be used for.</summary>
    [Range(7, 14)]
    public int ValidDays { get; set; } = 14;

    /// <summary>Where people reach Web, which the links point to.</summary>
    [Required, Url]
    public string WebBaseUrl { get; set; } = "";
}
