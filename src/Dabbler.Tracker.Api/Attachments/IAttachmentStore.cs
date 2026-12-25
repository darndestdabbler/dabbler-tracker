namespace Dabbler.Tracker.Api.Attachments;

/// <summary>
/// Keeps the bytes of attachments, each at its Attachment.StoragePath.
/// Where production keeps them is not decided yet.
/// </summary>
public interface IAttachmentStore
{
    /// <summary>
    /// Writes the rest of the stream without holding it in memory, and returns
    /// its SHA-256 in lower-case hex.
    /// </summary>
    Task<string> SaveAsync(string path, Stream content, CancellationToken ct);

    /// <summary>The bytes, for the caller to dispose of.</summary>
    Stream OpenRead(string path);

    /// <summary>Does nothing when there is nothing at the path.</summary>
    void Delete(string path);
}
