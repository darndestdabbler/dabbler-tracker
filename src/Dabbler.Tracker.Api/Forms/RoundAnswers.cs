using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Domain.WorkItems;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Forms;

/// <summary>One person's answer to one question of a round's form, once submitted, as it was last corrected.</summary>
public sealed record SubmittedAnswer(
    AnswerReference Reference, int UserId, DateTime SubmittedAtUtc, AnsweredQuestion Answered);

public static class RoundAnswers
{
    /// <summary>What was submitted for the round, person by person, with the corrections made since.</summary>
    public static async Task<List<SubmittedAnswer>> ReadAnswersAsync(
        this TrackerDbContext db, RefinementRound round, CancellationToken ct)
    {
        var submitted = await (
            from assignment in db.FormAssignments
            join version in db.FormVersions on assignment.FormVersionId equals version.Id
            join response in db.FormResponses.Include(r => r.Corrections) on assignment.Id equals response.FormAssignmentId
            where assignment.RefinementRoundId == round.Id && response.SubmittedAtUtc != null
            orderby assignment.Id
            select new
            {
                assignment.Id,
                assignment.UserId,
                SubmittedAtUtc = response.SubmittedAtUtc!.Value,
                version.DefinitionJson,
                Response = response
            })
            .AsNoTracking()
            .ToListAsync(ct);
        return submitted
            .SelectMany(s => AnswerReader.Read(s.DefinitionJson, s.Response.LatestDataJson).Select(answered => new SubmittedAnswer(
                new AnswerReference(s.Id, answered.FieldId), s.UserId, s.SubmittedAtUtc, answered)))
            .ToList();
    }
}
