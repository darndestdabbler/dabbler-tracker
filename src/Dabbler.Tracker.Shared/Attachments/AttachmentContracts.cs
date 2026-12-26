namespace Dabbler.Tracker.Shared.Attachments;

/// <summary>A file of a work item or of a form response. Its bytes are at /{Id} below the list it is in.</summary>
public record AttachmentDto(int Id, string FileName, string ContentType, int ByteSize, string Sha256);

/// <summary>The sizes of the largest image, or form's JSON file, and of the largest screen recording that the Api accepts.</summary>
public record AttachmentLimitsDto(int MaxImageBytes, int MaxRecordingBytes);
