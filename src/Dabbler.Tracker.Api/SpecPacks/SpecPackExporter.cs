using Dabbler.Tracker.Api.Attachments;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Api.Forms;
using Dabbler.Tracker.Domain.WorkItems;
using Dabbler.Tracker.Shared.WorkItems;
using Microsoft.EntityFrameworkCore;
using RefinementOutcome = Dabbler.Tracker.Domain.WorkItems.RefinementOutcome;
using SharedWorkItemType = Dabbler.Tracker.Shared.WorkItems.WorkItemType;

namespace Dabbler.Tracker.Api.SpecPacks;

/// <summary>Writes down what dabbler is to develop for an item.</summary>
public sealed class SpecPackExporter(TrackerDbContext db, AttachmentLinks links)
{
    /// <summary>
    /// The pack of the item's approved revision, even when a later one is being
    /// written, or of a task's current one, because nobody approves a task.
    /// Needs the item's revisions loaded.
    /// </summary>
    public async Task<SpecPackDto> ExportAsync(WorkItem item, string repository, CancellationToken ct)
    {
        var revisionNumber = item.ApprovedRevisionNumber ?? item.CurrentRevisionNumber;
        var revision = item.Revisions.Single(r => r.RevisionNumber == revisionNumber);

        // An answer that came after the decision is not in the revision.
        var rounds = await db.RefinementRounds.AsNoTracking()
            .Where(r => r.WorkItemId == item.Id
                && (r.Outcome == RefinementOutcome.Accepted || r.Outcome == RefinementOutcome.AcceptedWithEdits)
                && r.ProposedRevision!.RevisionNumber <= revisionNumber)
            .OrderBy(r => r.RoundNumber)
            .ToListAsync(ct);
        var answers = new List<(int RoundNumber, SubmittedAnswer Submitted)>();
        foreach (var round in rounds)
        {
            answers.AddRange((await db.ReadAnswersAsync(round, ct))
                .Where(answer => answer.SubmittedAtUtc <= round.DecidedAtUtc)
                .Select(answer => (round.RoundNumber, answer)));
        }

        var assignmentIds = answers.Select(a => a.Submitted.Reference.AssignmentId).Distinct().ToList();
        var attachments = await db.Attachments.AsNoTracking()
            .Where(a => a.WorkItemId == item.Id
                || db.FormResponses.Any(r => r.Id == a.FormResponseId && assignmentIds.Contains(r.FormAssignmentId)))
            .OrderBy(a => a.Id)
            .ToListAsync(ct);
        var expiresAtUtc = DateTime.UtcNow + AttachmentLinks.ValidFor;

        return new SpecPackDto(
            item.CorrelationIdOf(revision),
            repository.Trim(),
            item.ProjectId,
            item.Number,
            item.Key,
            Enum.Parse<SharedWorkItemType>(item.Type.ToString()),
            item.Title,
            revisionNumber,
            revision.Summary,
            revision.SpecificationMarkdown,
            revision.AcceptanceCriteria.Select(c => new AcceptanceCriterionDto(c.Id, c.Text)).ToList(),
            answers.Select(a => new SpecPackAnswerDto(
                a.RoundNumber, a.Submitted.Answered.Question, a.Submitted.Answered.Answer)).ToList(),
            attachments.Select(a => new SpecPackAttachmentDto(
                a.FileName, a.ContentType, a.ByteSize, a.Sha256, links.Create(a.Id, expiresAtUtc))).ToList(),
            expiresAtUtc);
    }

    /// <summary>
    /// The same pack to read. What people wrote is quoted, so that a heading in
    /// it is not taken for one of the pack's own.
    /// </summary>
    public static string ToMarkdown(SpecPackDto pack)
    {
        List<string> lines =
        [
            $"# {pack.Key} {OneLine(pack.Title)}",
            "",
            $"- Target repository: {OneLine(pack.Repository)}",
            $"- Item: {pack.Key} ({pack.Type}), number {pack.Number} of project {pack.ProjectId}",
            $"- Revision: {pack.RevisionNumber}",
            $"- Correlation id, to give back with the results: `{pack.CorrelationId}`"
        ];
        AddSection("Summary", string.IsNullOrWhiteSpace(pack.Summary) ? [] : Quote(pack.Summary));
        AddSection(
            "Specification", string.IsNullOrWhiteSpace(pack.SpecificationMarkdown) ? [] : Quote(pack.SpecificationMarkdown));
        AddSection("Acceptance criteria", pack.AcceptanceCriteria.Select(c => $"- {OneLine(c.Text)} (`{c.Id}`)"));
        AddSection("Clarification answers", pack.Answers.SelectMany((answer, index) => (IEnumerable<string>)
        [
            .. index == 0 ? Array.Empty<string>() : [""],
            $"Round {answer.RoundNumber}: {OneLine(answer.Question)}",
            "",
            .. Quote(answer.Answer)
        ]));
        AddSection(
            $"Attachments, with links that work until {pack.LinksExpireAtUtc:yyyy-MM-dd HH:mm} UTC",
            pack.Attachments.Select(a => $"- {OneLine(a.FileName)} ({a.ContentType}): <{a.Url}>"));
        return string.Join('\n', lines) + '\n';

        // A section with nothing in it is left out.
        void AddSection(string heading, IEnumerable<string> content)
        {
            var body = content.ToList();
            if (body.Count > 0)
            {
                lines.AddRange(["", $"## {heading}", "", .. body]);
            }
        }
    }

    private static string OneLine(string text) => text.Trim().ReplaceLineEndings(" ");

    private static IEnumerable<string> Quote(string text) =>
        text.Trim().ReplaceLineEndings("\n").Split('\n').Select(line => $"> {line}".TrimEnd());
}
