using Dabbler.Tracker.Api.Attachments;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Forms;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Forms;

public static class DraftDeletion
{
    /// <summary>
    /// Deletes these drafts, of whichever organization, with their files, and
    /// returns how many there were.
    /// </summary>
    public static async Task<int> DeleteDraftsAsync(
        this TrackerDbContext db, IQueryable<FormResponse> drafts, IAttachmentStore store, CancellationToken ct)
    {
        // The bytes first, and the rows that name them last, so that the next
        // run finds whatever one that fails halfway leaves behind.
        var attachments = await db.Attachments.IgnoreQueryFilters()
            .Where(a => drafts.Any(draft => draft.Id == a.FormResponseId))
            .ToListAsync(ct);
        attachments.ForEach(attachment => store.Delete(attachment.StoragePath));
        db.RemoveRange(attachments);
        await db.SaveChangesAsync(ct);

        return await drafts.ExecuteDeleteAsync(ct);
    }
}
