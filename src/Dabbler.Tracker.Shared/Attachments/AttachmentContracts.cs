namespace Dabbler.Tracker.Shared.Attachments;

/// <summary>A file of a work item or of a form response. Its bytes are at /{Id} below the list it is in.</summary>
public record AttachmentDto(int Id, string FileName, string ContentType, int ByteSize, string Sha256)
{
    /// <summary>The size of the largest image or form's JSON file that Web sends: 10 MB.</summary>
    public const int MaxByteSize = 10 * 1024 * 1024;
}
