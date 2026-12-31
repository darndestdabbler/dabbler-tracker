using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Dabbler.Tracker.Shared.Forms;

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

/// <summary>
/// A person to ask: when the form was sent to them, and when they submitted it
/// or it was cancelled instead, each null until then.
/// </summary>
public record RoundRecipientDto(
    string Name, DateTime? SentAtUtc, DateTime? AnsweredAtUtc, DateTime? CancelledAtUtc = null);

/// <summary>Opens a round to ask these members of the project. Reason is needed when NextNeedsReason says so.</summary>
public record RequestClarificationRequest(
    [Required, MinLength(1, ErrorMessage = "Choose at least one person to ask.")] IReadOnlyList<int> RecipientUserIds,
    [StringLength(1000)] string? Reason = null);

/// <summary>
/// A question about the requirement that came up while an item was developed.
/// CorrelationId is the one of the spec pack, and says which revision it is about.
/// </summary>
public record RaiseClarificationRequest(
    [Required] string CorrelationId, [Required, StringLength(1000)] string Question);

/// <summary>
/// The round that was opened for a question. IsDrafted says whether its form
/// was drafted; when it was not, a PM or BA has it drafted on its page.
/// </summary>
public record RaisedClarificationDto(int RoundNumber, bool IsDrafted);

/// <summary>
/// Sends a round's form. Definition is the form as the sender reviewed it,
/// which is what goes out, whatever draft was saved last.
/// </summary>
public record SendRoundRequest(JsonElement Definition);

/// <summary>
/// What became of the form for one recipient. When IsMailed is false they were
/// asked, but got no link: it can be mailed again for their assignment.
/// </summary>
public record SentFormDto(string RecipientName, FormAssignmentDto Assignment, bool IsMailed);
