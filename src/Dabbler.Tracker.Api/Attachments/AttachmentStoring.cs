using Dabbler.Tracker.Domain.Attachments;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Attachments;

public static class AttachmentStoring
{
    /// <summary>
    /// Writes the attachment's bytes, and then saves <paramref name="db"/>,
    /// which the caller added its row to. When either fails, neither stays.
    /// </summary>
    public static async Task SaveWithRowAsync(
        this IAttachmentStore store, Attachment attachment, Stream content, DbContext db, CancellationToken ct)
    {
        try
        {
            attachment.MarkStored(await store.SaveAsync(attachment.StoragePath, content, ct));
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            // Bytes that no row names would never be deleted.
            store.Delete(attachment.StoragePath);
            throw;
        }
    }
}
