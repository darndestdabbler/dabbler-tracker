using System.ComponentModel.DataAnnotations;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>Asks this PM or BA of the project whether the evidence of the item's latest passed run looks right.</summary>
public record RequestAnalystCheckRequest([Required] int? AnalystUserId);

/// <summary>
/// One analyst's check, of the evidence of the run RunId. RevisionNumber is the
/// item's revision that was developed. Findings is what did not look right, and
/// is empty until the check is answered. Outcome, DecidedByName and DecidedAtUtc
/// are null until it is closed. It is no test of the application.
/// </summary>
public record AnalystCheckDto(
    int RoundNumber,
    int RevisionNumber,
    string RunId,
    string RequestedByName,
    DateTime RequestedAtUtc,
    RoundRecipientDto Analyst,
    IReadOnlyList<CheckFindingDto> Findings,
    RefinementOutcome? Outcome,
    string? DecidedByName,
    DateTime? DecidedAtUtc);

/// <summary>A criterion for which the analyst asks for a change, or else says that it is wrong.</summary>
public record CheckFindingDto(string Criterion, bool IsChangeRequest, string Notes);

/// <summary>Closes an answered check. RowVersion is that of the item as the person saw it.</summary>
public record CloseAnalystCheckRequest(int RowVersion);

/// <summary>
/// What closing a check did: whether everything looked right or the item was
/// sent back, where the item is now, and the Clarify round that a change request opened.
/// </summary>
public record ClosedAnalystCheckDto(RefinementOutcome Outcome, WorkItemStage Stage, int? ClarifyRoundNumber);
