using Dabbler.Tracker.Api.Attachments;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Forms;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Dabbler.Tracker.Api.Forms;

/// <summary>
/// Deletes the drafts nobody has saved for a while, with their files, once a
/// day. Submitted responses are kept. Ported from form-portal.
/// </summary>
public sealed class DraftPurgeJob(
    IServiceScopeFactory scopes,
    IOptions<DraftOptions> options,
    IAttachmentStore store,
    ILogger<DraftPurgeJob> logger) : BackgroundService
{
    // Lets the Api finish starting first.
    private static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(StartupDelay, stoppingToken);
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await PurgeAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // An exception that left this method would stop the Api.
                logger.LogError(ex, "Old drafts could not be deleted. The next try is in a day.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>
    /// Deletes every organization's old drafts, whoever is signed in: hence
    /// no organization filter.
    /// </summary>
    public async Task PurgeAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TrackerDbContext>();
        var oldest = DateTime.UtcNow.AddDays(-options.Value.RetentionDays);
        var drafts = db.FormResponses.IgnoreQueryFilters()
            .Where(r => r.Status == FormResponseStatus.Draft && r.SavedAtUtc < oldest);

        // The bytes first, and the rows that name them last, so that the next
        // run finds whatever one that fails halfway leaves behind.
        var attachments = await db.Attachments.IgnoreQueryFilters()
            .Where(a => drafts.Any(draft => draft.Id == a.FormResponseId))
            .ToListAsync(ct);
        attachments.ForEach(attachment => store.Delete(attachment.StoragePath));
        db.RemoveRange(attachments);
        await db.SaveChangesAsync(ct);

        var deleted = await drafts.ExecuteDeleteAsync(ct);
        logger.LogInformation("Deleted {Count} drafts last saved before {Oldest:O}.", deleted, oldest);
    }
}
