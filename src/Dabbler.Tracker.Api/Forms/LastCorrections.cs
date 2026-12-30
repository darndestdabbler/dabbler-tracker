using Dabbler.Security.Data;
using Dabbler.Tracker.Api.Data;
using Dabbler.Tracker.Shared.Forms;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Forms;

public static class LastCorrections
{
    /// <summary>
    /// The answers of the assignment as they were last corrected, and who did
    /// it, when and why. Null when they never were.
    /// </summary>
    public static async Task<(string AnswersJson, FormCorrectionDto Correction)?> FindLastCorrectionAsync(
        this TrackerDbContext db, DabblerSecurityDbContext security, int assignmentId, CancellationToken ct)
    {
        var last = await (
            from response in db.FormResponses
            join correction in db.FormCorrections on response.Id equals correction.FormResponseId
            where response.FormAssignmentId == assignmentId
            orderby correction.Number descending
            select correction).AsNoTracking().FirstOrDefaultAsync(ct);
        if (last is null)
        {
            return null;
        }

        var name = await security.AppUsers.Where(user => user.Id == last.UserId)
            .Select(user => user.DisplayName).SingleAsync(ct);
        return (last.DataJson, new FormCorrectionDto(last.Number, name, last.CorrectedAtUtc, last.Reason));
    }
}
