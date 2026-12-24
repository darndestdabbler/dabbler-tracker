using System.Text.Json;
using Dabbler.Tracker.Domain.Forms;

namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>
/// One round of asking people about an item, and what was decided from their
/// answers. The round itself never changes the item.
/// </summary>
public class RefinementRound
{
    /// <summary>
    /// After this many Clarify rounds an item needs a live conversation, so
    /// another round needs a reason.
    /// </summary>
    public const int ClarifyRoundsWithoutReason = 2;

    public const int MaxReasonLength = 1000;

    private readonly List<FormAssignment> _assignments = [];

    private RefinementRound()
    {
    }

    public int Id { get; private init; }

    /// <summary>The item's organization.</summary>
    public int OrganizationId { get; private init; }

    public int WorkItemId { get; private init; }

    public RefinementKind Kind { get; private init; }

    /// <summary>1 for the item's first round of this kind, and one more for each after it.</summary>
    public int RoundNumber { get; private init; }

    /// <summary>The item's revision that the questions are about.</summary>
    public int BaseRevisionId { get; private init; }

    /// <summary>The Dabbler.Security users to ask.</summary>
    public List<int> RecipientUserIds { get; private init; } = [];

    /// <summary>Why the round was opened; null when nobody said.</summary>
    public string? Reason { get; private init; }

    /// <summary>The Dabbler.Security user who opened the round.</summary>
    public int RequestedByUserId { get; private init; }

    public DateTime RequestedAtUtc { get; private init; }

    /// <summary>
    /// The <c>.form.json</c> definition drafted for this round, for a PM or BA
    /// to review; null until there is one, and again once the form is sent.
    /// </summary>
    public string? DraftDefinitionJson { get; private set; }

    /// <summary>
    /// The forms sent for this round, each with its response, when the round
    /// was loaded with them. There are none until the form is sent.
    /// </summary>
    public IReadOnlyList<FormAssignment> Assignments => _assignments.AsReadOnly();

    /// <summary>The revision proposed from the answers; null until there is one.</summary>
    public int? ProposedRevisionId { get; private set; }

    /// <summary>What was decided; null while the round is open.</summary>
    public RefinementOutcome? Outcome { get; private set; }

    /// <summary>The Dabbler.Security user who decided; null while the round is open.</summary>
    public int? DecidedByUserId { get; private set; }

    public DateTime? DecidedAtUtc { get; private set; }

    /// <summary>Whether a Clarify round with this number is opened only with a reason.</summary>
    public static bool NeedsReason(int roundNumber) => roundNumber > ClarifyRoundsWithoutReason;

    /// <summary>
    /// Opens a Clarify round on the item's current revision, which needs the
    /// item's revisions loaded. Null and the reason when it cannot.
    /// </summary>
    public static RefinementRound? RequestClarification(
        WorkItem item,
        int roundNumber,
        IEnumerable<int> recipientUserIds,
        string? reason,
        int userId,
        DateTime atUtc,
        out string? error)
    {
        var recipients = recipientUserIds.Distinct().ToList();
        error =
            item.Stage != WorkItemStage.Clarify ? "Clarification is requested only for an item that is in Clarify."
            : recipients.Count == 0 ? "Choose at least one person to ask."
            : NeedsReason(roundNumber) && string.IsNullOrWhiteSpace(reason)
                ? $"This item had {ClarifyRoundsWithoutReason} rounds or more. Another one needs a reason."
            : null;
        return error is not null
            ? null
            : new RefinementRound
            {
                OrganizationId = item.OrganizationId,
                WorkItemId = item.Id,
                Kind = RefinementKind.Clarify,
                RoundNumber = roundNumber,
                BaseRevisionId = item.CurrentRevision.Id,
                RecipientUserIds = recipients,
                Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
                RequestedByUserId = userId,
                RequestedAtUtc = atUtc
            };
    }

    /// <summary>
    /// Why the round takes no draft; null when it does. Needs the round's
    /// assignments loaded.
    /// </summary>
    public string? ReasonToRefuseDraft() =>
        Outcome is not null ? AlreadyDecided
        : _assignments.Count > 0 ? "The form of this round was already sent."
        : null;

    /// <summary>
    /// Keeps the definition as the round's draft form, in place of an earlier
    /// one. Returns what is wrong with it, or nothing when it did. A round for
    /// which <see cref="ReasonToRefuseDraft"/> has a reason keeps what it has.
    /// </summary>
    public IReadOnlyList<string> SaveDraft(JsonElement definition)
    {
        if (ReasonToRefuseDraft() is { } reason)
        {
            return [reason];
        }

        var errors = FormDefinitionValidator.ValidateClarifyDraft(definition);
        if (errors.Count == 0)
        {
            DraftDefinitionJson = definition.GetRawText();
        }

        return errors;
    }

    /// <summary>
    /// Why the round's form cannot be sent now; null when it can. Needs the
    /// round's assignments loaded.
    /// </summary>
    public string? ReasonToRefuseSending(WorkItem item) =>
        ReasonToRefuseDraft()
        ?? (item.Stage != WorkItemStage.Clarify ? "The form is sent only while the item is in Clarify."
            : DraftDefinitionJson is null ? "This round has no draft form yet."
            : null);

    /// <summary>
    /// Asks each recipient to fill in the version that the reviewed draft was
    /// published as, about the round's base revision. The draft goes, because
    /// the version now holds the form; that change is also what refuses a
    /// second sending from a stale copy of the round. Returns why not, or null
    /// when it did.
    /// </summary>
    public string? Send(WorkItem item, FormVersion version, int userId, DateTime atUtc)
    {
        if (ReasonToRefuseSending(item) is { } reason)
        {
            return reason;
        }

        _assignments.AddRange(RecipientUserIds.Select(recipient => new FormAssignment
        {
            OrganizationId = OrganizationId,
            FormVersionId = version.Id,
            UserId = recipient,
            WorkItemId = WorkItemId,
            BaseRevisionId = BaseRevisionId,
            RefinementRoundId = Id,
            AssignedByUserId = userId,
            AssignedAtUtc = atUtc
        }));
        DraftDefinitionJson = null;
        return null;
    }

    /// <summary>
    /// Records the item's revision that the answers led to, in place of an
    /// earlier proposal. Returns why not, or null when it did.
    /// </summary>
    public string? Propose(int revisionId)
    {
        if (Outcome is not null)
        {
            return AlreadyDecided;
        }

        ProposedRevisionId = revisionId;
        return null;
    }

    /// <summary>Closes the round. Returns why not, or null when it did.</summary>
    public string? Decide(RefinementOutcome outcome, int userId, DateTime atUtc)
    {
        if (Outcome is not null)
        {
            return AlreadyDecided;
        }

        if (outcome is RefinementOutcome.Accepted or RefinementOutcome.AcceptedWithEdits && ProposedRevisionId is null)
        {
            return "There is no proposed revision to accept.";
        }

        Outcome = outcome;
        DecidedByUserId = userId;
        DecidedAtUtc = atUtc;
        return null;
    }

    private const string AlreadyDecided = "This round was already decided.";
}

public enum RefinementKind
{
    /// <summary>Asks what an item should be, before it is developed.</summary>
    Clarify,

    /// <summary>Asks whether what was built works.</summary>
    Verify
}

public enum RefinementOutcome
{
    Accepted,
    AcceptedWithEdits,
    NoChangeNeeded,
    Abandoned
}
