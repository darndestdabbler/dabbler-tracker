using Dabbler.Security.Entities;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Dabbler.Tracker.Web.Data;

/// <summary>
/// Deletes a role that the library's page took away from someone. The page
/// marks its row as deleted and leaves it there, and then shows the role as if
/// they still had it, and cannot give it to them again. The marked row stays
/// in the table's history, where the audit reads who took the role away.
/// </summary>
public sealed class RemovedRoleInterceptor : SaveChangesInterceptor
{
    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        var db = eventData.Context!;
        var removed = db.ChangeTracker.Entries<AppUserRole>()
            .Select(entry => entry.Entity)
            .Where(role => role.DeletedAt is not null)
            .ToList();
        if (removed.Count > 0)
        {
            db.RemoveRange(removed);
            await db.SaveChangesAsync(cancellationToken);
        }

        return result;
    }
}
