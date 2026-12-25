using System.ComponentModel.DataAnnotations;

namespace Dabbler.Tracker.Api.Attachments;

/// <summary>The "Attachments" section of the configuration.</summary>
public sealed class AttachmentOptions
{
    /// <summary>
    /// The folder that <see cref="FileSystemAttachmentStore"/> keeps the files
    /// in. It is created on first use, and a relative path starts at the
    /// process's current directory.
    /// </summary>
    [Required]
    public string Directory { get; set; } = "attachment-files";
}
