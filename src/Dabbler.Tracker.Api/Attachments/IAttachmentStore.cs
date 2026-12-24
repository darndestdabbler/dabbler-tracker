namespace Dabbler.Tracker.Api.Attachments;

/// <summary>
/// Keeps the bytes of attachments, each at its Attachment.StoragePath.
/// Where production keeps them is not decided yet.
/// </summary>
public interface IAttachmentStore
{
    Task SaveAsync(string path, byte[] content, CancellationToken ct);

    /// <summary>The bytes, for the caller to dispose of.</summary>
    Stream OpenRead(string path);

    /// <summary>Does nothing when there is nothing at the path.</summary>
    void Delete(string path);
}
