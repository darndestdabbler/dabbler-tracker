using System.ComponentModel.DataAnnotations;
using Dabbler.Tracker.Domain.Attachments;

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

    /// <summary>The size of the largest image, or form's JSON file, that is accepted: 10 MB.</summary>
    [Range(1, int.MaxValue)]
    public int MaxImageBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>The size of the largest screen recording that is accepted: 200 MB.</summary>
    [Range(1, int.MaxValue)]
    public int MaxRecordingBytes { get; set; } = 200 * 1024 * 1024;

    /// <summary>Why a file with this content is not accepted; null when it is not too large.</summary>
    public string? ReasonTooLarge(Stream content)
    {
        var (kind, limit) = Attachment.IsRecording(content) ? ("recording", MaxRecordingBytes) : ("file", MaxImageBytes);
        return content.Length <= limit ? null : $"A {kind} can have at most {limit / (1024 * 1024)} MB.";
    }
}
