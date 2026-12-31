using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.EntityFrameworkCore;
using RequirementOrigin = Dabbler.Tracker.Domain.WorkItems.RequirementOrigin;
using WorkItemStage = Dabbler.Tracker.Domain.WorkItems.WorkItemStage;
using WorkItemType = Dabbler.Tracker.Domain.WorkItems.WorkItemType;

namespace Dabbler.Tracker.Api.Data;

/// <summary>An item, and its verification when it is an inferred requirement at Done.</summary>
public sealed class ItemWithVerification
{
    public required WorkItem Item { get; init; }

    public required RequirementVerification? Verification { get; init; }
}

/// <summary>What more than one controller needs to know of a project's items.</summary>
public static class WorkItemExtensions
{
    /// <summary>What the pipeline's gates look at beside the item itself.</summary>
    public static async Task<GateEvidence> FindGateEvidenceAsync(
        this TrackerDbContext db, int workItemId, CancellationToken ct) => new()
    {
        AwaitsAnswers = await (
            from round in db.RefinementRounds
            join assignment in db.FormAssignments on round.Id equals assignment.RefinementRoundId
            where round.WorkItemId == workItemId && assignment.CancelledAtUtc == null
                && round.Kind == RefinementKind.Clarify && round.Outcome == null
                && !db.FormResponses.Any(r => r.FormAssignmentId == assignment.Id && r.SubmittedAtUtc != null)
            select assignment).AnyAsync(ct),
        Runs = await db.DevelopmentRuns.Where(r => r.WorkItemId == workItemId).ToListAsync(ct),
        Deployments = await db.Deployments.Where(d => d.Items.Any(i => i.Id == workItemId)).ToListAsync(ct),
        TestingRounds = await db.RefinementRounds.Include(r => r.Assignments)
            .Where(r => r.WorkItemId == workItemId && r.Kind == RefinementKind.Verify)
            .ToListAsync(ct)
    };

    /// <summary>
    /// The items, each with its verification. One that lost its verification is
    /// told from one that never had it by its history.
    /// </summary>
    public static IQueryable<ItemWithVerification> WithVerification(this IQueryable<WorkItem> items) =>
        items.Select(i => new ItemWithVerification
        {
            Item = i,
            Verification =
                i.Origin != RequirementOrigin.Inferred || i.Stage != WorkItemStage.Done ? null
                : i.VerifiedRevisionNumber != null ? RequirementVerification.Verified
                : i.Events.Any(e => e.Kind == WorkItemEventKind.Confirmed || e.Kind == WorkItemEventKind.Corrected)
                    ? RequirementVerification.ToRevise
                    : RequirementVerification.NotYetVerified
        });

    /// <summary>
    /// The number and the priority rank of the project's next item of the type,
    /// which comes last. Two items created at the same moment get the same
    /// number, and the database refuses the second.
    /// </summary>
    public static async Task<(int Number, int PriorityRank)> FindNextPlaceAsync(
        this TrackerDbContext db, int projectId, WorkItemType type, CancellationToken ct)
    {
        var items = db.WorkItems.Where(i => i.ProjectId == projectId);
        var lastNumber = await items.MaxAsync(i => (int?)i.Number, ct) ?? 0;
        var lastRank = await items.Where(i => i.Type == type).MaxAsync(i => i.PriorityRank, ct) ?? 0;
        return (lastNumber + 1, lastRank + 1);
    }
}
