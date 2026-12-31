using Dabbler.Security.Data;
using Dabbler.Tracker.Domain.Forms;
using Dabbler.Tracker.Shared.Forms;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Api.Forms;

public static class Cancellations
{
    /// <summary>Who cancelled which of these assignments, when and why, by the assignment's id.</summary>
    public static async Task<Dictionary<int, FormCancellationDto>> FindCancellationsAsync(
        this DabblerSecurityDbContext security, IEnumerable<FormAssignment> assignments, CancellationToken ct)
    {
        var cancelled = assignments.Where(a => a.CancelledAtUtc is not null).ToList();
        if (cancelled.Count == 0)
        {
            return [];
        }

        var userIds = cancelled.Select(a => a.CancelledByUserId!.Value).Distinct().ToList();
        var names = await security.AppUsers.AsNoTracking()
            .Where(user => userIds.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.DisplayName, ct);
        return cancelled.ToDictionary(
            a => a.Id,
            a => new FormCancellationDto(
                names[a.CancelledByUserId!.Value], a.CancelledAtUtc!.Value, a.CancellationReason!));
    }
}
