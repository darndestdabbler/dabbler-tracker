using System.ComponentModel.DataAnnotations;
using Dabbler.Tracker.Shared.Attachments;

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

    /// <summary>The size of the largest image, or form's JSON file, that is accepted.</summary>
    [Range(1, int.MaxValue)]
    public int MaxImageBytes { get; set; } = AttachmentDto.MaxByteSize;

    /// <summary>The size of the largest screen recording that is accepted: 200 MB.</summary>
    [Range(1, int.MaxValue)]
    public int MaxRecordingBytes { get; set; } = 200 * 1024 * 1024;
}
