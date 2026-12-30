using System.Text.Json;
using Dabbler.Tracker.Api.Attachments;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.Projects;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Drafting;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Forms;

/// <summary>Has the app's AI draft the form of a Clarify round.</summary>
public sealed class RoundDrafter(TrackerDbContext db, IFormDrafter drafter, IAttachmentStore store)
{
    /// <summary>
    /// The draft, or why there is none. It is not saved. Needs the item's
    /// revisions loaded.
    /// </summary>
    public async Task<FormDraft> DraftAsync(WorkItem item, RefinementRound round, CancellationToken ct) =>
        await drafter.DraftAsync(await DescribeAsync(item, round, ct), ct);

    /// <summary>
    /// Only what drafting needs: people are named by their roles, and an
    /// answer is without the block that says whom its form was issued to.
    /// </summary>
    private async Task<FormDraftRequest> DescribeAsync(WorkItem item, RefinementRound round, CancellationToken ct)
    {
        var members = await db.ProjectMembers.AsNoTracking()
            .Where(m => m.ProjectId == item.ProjectId && round.RecipientUserIds.Contains(m.UserId))
            .OrderBy(m => m.UserId)
            .ToListAsync(ct);

        var earlier = await db.RefinementRounds.AsNoTracking()
            .Where(r => r.WorkItemId == item.Id
                && r.Kind == RefinementKind.Clarify && r.RoundNumber < round.RoundNumber)
            .Include(r => r.Assignments)
            .OrderBy(r => r.RoundNumber)
            .ToListAsync(ct);
        var assignmentIds = earlier.SelectMany(r => r.Assignments).Select(a => a.Id).ToList();
        var responses = await db.FormResponses.AsNoTracking()
            .Include(r => r.Corrections)
            .Where(r => assignmentIds.Contains(r.FormAssignmentId) && r.SubmittedAtUtc != null)
            .OrderBy(r => r.Id)
            .ToListAsync(ct);

        var responseIds = responses.Select(r => r.Id).ToList();
        var attachments = await db.Attachments.AsNoTracking()
            .Where(a => a.WorkItemId == item.Id
                || (a.FormResponseId != null && responseIds.Contains(a.FormResponseId.Value)))
            // The model takes no recordings, and one is too large to read here.
            .Where(a => !a.ContentType.StartsWith("video/"))
            .OrderBy(a => a.Id)
            .ToListAsync(ct);
        var files = new List<DraftingFile>();
        foreach (var attachment in attachments)
        {
            var content = new byte[attachment.ByteSize];
            await using var stream = store.OpenRead(attachment.StoragePath);
            await stream.ReadExactlyAsync(content, ct);
            files.Add(new DraftingFile(attachment.FileName, attachment.ContentType, content));
        }

        return new FormDraftRequest(
            item,
            item.Revisions.Single(r => r.Id == round.BaseRevisionId),
            round.Reason,
            members.Select(m => (IReadOnlyList<ProjectRole>)m.Roles).ToList(),
            earlier.Select(r => new EarlierRound(
                r.RoundNumber,
                r.Reason,
                r.Outcome,
                responses.Where(response => r.Assignments.Any(a => a.Id == response.FormAssignmentId))
                    .Select(response => SectionsOf(response.LatestDataJson))
                    .ToList())).ToList(),
            files,
            await FindWalkthroughsAsync(round, earlier, ct));
    }

    /// <summary>
    /// The walkthroughs of the round's own draft; when it has none, those of the
    /// form of the latest earlier round that has one.
    /// </summary>
    private async Task<IReadOnlyList<JsonElement>> FindWalkthroughsAsync(
        RefinementRound round, IReadOnlyList<RefinementRound> earlier, CancellationToken ct)
    {
        if (round.DraftDefinitionJson is { } draft && WalkthroughsIn(draft) is { Count: > 0 } drafted)
        {
            return drafted;
        }

        // Everyone in a round is asked with the same version.
        var versionIds = earlier.Reverse().Select(r => r.Assignments.FirstOrDefault()?.FormVersionId).OfType<int>().ToList();
        var definitions = await db.FormVersions.AsNoTracking()
            .Where(v => versionIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => v.DefinitionJson, ct);
        return versionIds.Select(id => WalkthroughsIn(definitions[id])).FirstOrDefault(found => found.Count > 0) ?? [];
    }

    private static List<JsonElement> WalkthroughsIn(string definitionJson) =>
        AnswerReader.FieldsOf(JsonElement.Parse(definitionJson))
            .Where(field => field.TryGetProperty("fieldType", out var type) && type.ValueEquals("walkthrough"))
            .ToList();

    private static JsonElement SectionsOf(string answersJson)
    {
        using var answers = JsonDocument.Parse(answersJson);
        return answers.RootElement.TryGetProperty("sections", out var sections)
            ? sections.Clone()
            : JsonSerializer.SerializeToElement(Array.Empty<object>());
    }
}
