using System.Globalization;
using Dabbler.Security.Data;
using Dabbler.Security.Models;
using Dabbler.Tracker.Api.Attachments;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.Forms;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Users;

/// <summary>
/// Deletes what identifies a person, ported from form-portal. Their row in
/// Dabbler.Security stays, under a placeholder name and address, because the
/// items, comments and events they left behind name it. Submitted responses
/// stay as they were signed, address included: a change would make their
/// signatures invalid. So do the project memberships, because a project keeps
/// at least one PM.
/// </summary>
public sealed class PiiDeletionService(
    TrackerDbContext db,
    DabblerSecurityDbContext security,
    IAttachmentStore store,
    ILogger<PiiDeletionService> logger)
{
    public const string PlaceholderName = "Deleted user";

    /// <summary>Different for each person, because no two users have the same address.</summary>
    public static string PlaceholderEmailFor(int userId) => $"deleted-{userId}@deleted.invalid";

    /// <summary>
    /// False when there is no such user. Doing it again does no harm, and
    /// finishes what a failure left undone.
    /// </summary>
    public async Task<bool> DeleteAsync(int userId, int deletedByUserId, CancellationToken ct)
    {
        if (await security.AppUsers.SingleOrDefaultAsync(u => u.Id == userId, ct) is not { } user)
        {
            return false;
        }

        // Tracker's own data first: until the user row changes, below, the
        // person can still sign in to try again.
        await db.DeleteDraftsAsync(
            db.FormResponses.IgnoreQueryFilters()
                .Where(r => r.UserId == userId && r.Status == FormResponseStatus.Draft),
            store,
            ct);
        await db.FormLinks.IgnoreQueryFilters().Where(l => l.UserId == userId).ExecuteDeleteAsync(ct);

        await using var transaction = await security.Database.BeginTransactionAsync(ct);

        var email = user.Email;
        await security.MagicLinkTokens.Where(t => t.Email == email).ExecuteDeleteAsync(ct);
        await security.AppExternalLogins.Where(l => l.UserId == userId).ExecuteDeleteAsync(ct);
        await security.AppUserMfas.Where(m => m.UserId == userId).ExecuteDeleteAsync(ct);
        await security.AppUserRoles.Where(r => r.UserId == userId).ExecuteDeleteAsync(ct);

        // The audit of a user that an administrator created has their address.
        var entityId = userId.ToString(CultureInfo.InvariantCulture);
        var details = $"target_email={PlaceholderEmailFor(userId)}";
        await security.AppSensitiveAccessLogs
            .Where(l => l.EventKind == SensitiveAccessEventKind.UserCreated && l.EntityId == entityId)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.Details, details), ct);

        user.Email = PlaceholderEmailFor(userId);
        user.DisplayName = PlaceholderName;
        user.IsActive = false;
        user.LastLoginAt = null;
        user.DeletedAt ??= DateTime.UtcNow;
        user.DeletedBy ??= deletedByUserId;
        await security.SaveChangesAsync(ct);

        // SQLite, which the tests use, has no history tables.
        if (security.Database.IsSqlServer())
        {
            await DeleteHistoryAsync("AppUsers", "dbo.AppUsersHistory", "Id = {0}", userId, ct);
            await DeleteHistoryAsync("AppExternalLogins", "dbo.AppExternalLoginsHistory", "UserId = {0}", userId, ct);
            await DeleteHistoryAsync("AppUserMfa", "dbo.AppUserMfaHistory", "UserId = {0}", userId, ct);
            await DeleteHistoryAsync(
                "AppSensitiveAccessLog",
                "history.AppSensitiveAccessLogHistory",
                "EntityKey = 'AppUser' AND EntityId = {0}",
                entityId,
                ct);
        }

        await transaction.CommitAsync(ct);
        logger.LogInformation("The personal data of user {UserId} was deleted by user {DeletedBy}.", userId, deletedByUserId);
        return true;
    }

    /// <summary>
    /// Deletes the person's rows from a table's history, where the values that
    /// were overwritten above still are. SQL Server allows that only while the
    /// table keeps no history; the transaction holds off every other change
    /// to the table until it does again.
    /// </summary>
    private async Task DeleteHistoryAsync(
        string table, string history, string condition, object value, CancellationToken ct)
    {
        // The SQL is made of the constants above, and the value is a parameter.
#pragma warning disable EF1002
        await security.Database.ExecuteSqlRawAsync(
            $"ALTER TABLE dbo.{table} SET (SYSTEM_VERSIONING = OFF)", ct);
        await security.Database.ExecuteSqlRawAsync(
            $"DELETE FROM {history} WHERE {condition}", [value], ct);
        await security.Database.ExecuteSqlRawAsync(
            $"ALTER TABLE dbo.{table} SET (SYSTEM_VERSIONING = ON (HISTORY_TABLE = {history}))", ct);
#pragma warning restore EF1002
    }
}
