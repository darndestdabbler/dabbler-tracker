using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.WorkItems;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Forms;

public static class SendingBack
{
    /// <summary>
    /// Moves the item back because of the findings: to Clarify when someone
    /// asks for a change, with a new round for whoever did, and to Develop
    /// otherwise. Returns why not, or the round. The caller saves.
    /// </summary>
    public static async Task<(string? Refusal, RefinementRound? Clarify)> SendBackAsync(
        this TrackerDbContext db,
        WorkItem item,
        IReadOnlyList<TestFinding> findings,
        string why,
        int userId,
        DateTime now,
        CancellationToken ct)
    {
        var asksForChange = findings.Any(f => f.IsChangeRequest);
        if (item.Transition(asksForChange ? WorkItemStage.Clarify : WorkItemStage.Develop, null, why, userId, now)
            is { } refusal)
        {
            return (refusal, null);
        }

        if (!asksForChange)
        {
            return (null, null);
        }

        // When none of them is on the project any more, the person who decides is asked.
        var askedBy = findings.Where(f => f.IsChangeRequest).Select(f => f.UserId).ToList();
        var recipients = await db.ProjectMembers
            .Where(m => m.ProjectId == item.ProjectId && askedBy.Contains(m.UserId))
            .OrderBy(m => m.UserId)
            .Select(m => m.UserId)
            .ToListAsync(ct);
        var earlier = await db.RefinementRounds
            .CountAsync(r => r.WorkItemId == item.Id && r.Kind == RefinementKind.Clarify, ct);
        var clarify = RefinementRound.RequestClarification(
            item, earlier + 1, recipients.Count > 0 ? recipients : [userId], why, userId, now, out _)!;
        db.Add(clarify);
        return (null, clarify);
    }
}
