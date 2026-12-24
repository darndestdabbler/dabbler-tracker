using System.ComponentModel.DataAnnotations;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>
/// An item's Clarify rounds, first to last. NextNeedsReason says that there
/// were so many that the item needs a live conversation, and that another
/// round is opened only with a reason.
/// </summary>
public record RefinementRoundsDto(IReadOnlyList<RefinementRoundDto> Rounds, bool NextNeedsReason);

/// <summary>
/// One round. BaseRevisionNumber is the item's revision that the questions
/// are about. Outcome, DecidedByName and DecidedAtUtc are null while the
/// round is open.
/// </summary>
public record RefinementRoundDto(
    int RoundNumber,
    int BaseRevisionNumber,
    string? Reason,
    string RequestedByName,
    DateTime RequestedAtUtc,
    IReadOnlyList<RoundRecipientDto> Recipients,
    RefinementOutcome? Outcome,
    string? DecidedByName,
    DateTime? DecidedAtUtc);

/// <summary>A person to ask: when the form was sent to them, and when they submitted it, each null until then.</summary>
public record RoundRecipientDto(string Name, DateTime? SentAtUtc, DateTime? AnsweredAtUtc);

/// <summary>Opens a round to ask these members of the project. Reason is needed when NextNeedsReason says so.</summary>
public record RequestClarificationRequest(
    [Required, MinLength(1, ErrorMessage = "Choose at least one person to ask.")] IReadOnlyList<int> RecipientUserIds,
    [StringLength(1000)] string? Reason = null);
