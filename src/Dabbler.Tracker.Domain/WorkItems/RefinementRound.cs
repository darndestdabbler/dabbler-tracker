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

    /// <summary>
    /// Whether every form that was sent for the round was cancelled, so that it
    /// asks nobody any more. Needs the round's assignments loaded.
    /// </summary>
    public bool AsksNobody => _assignments.Count > 0 && _assignments.All(a => a.CancelledAtUtc is not null);

    /// <summary>What was last proposed from the answers; null until there is something.</summary>
    public RevisionProposal? Proposal { get; private set; }

    /// <summary>
    /// How often answers of the round were corrected. What is proposed or
    /// decided from a copy with an earlier count is refused.
    /// </summary>
    public int CorrectionCount { get; private set; }

    /// <summary>The item's revision that the approved proposal became; null until one is approved.</summary>
    public int? ProposedRevisionId { get; private set; }

    /// <summary>As <see cref="ProposedRevisionId"/>, when the round was loaded with it.</summary>
    public WorkItemRevision? ProposedRevision { get; private set; }

    /// <summary>What was decided; null while the round is open.</summary>
    public RefinementOutcome? Outcome { get; private set; }

    /// <summary>The Dabbler.Security user who decided; null while the round is open.</summary>
    public int? DecidedByUserId { get; private set; }

    public DateTime? DecidedAtUtc { get; private set; }

    /// <summary>
    /// The deployment that a Verify round is about; null for a Clarify round.
    /// Needs the round's assignments loaded, which are all pinned to it.
    /// </summary>
    public int? DeploymentId => _assignments.FirstOrDefault()?.DeploymentId;

    /// <summary>The run that an analyst's check is about; null for a round of another kind.</summary>
    public int? DevelopmentRunId { get; private init; }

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
            : OpenClarify(item, item.CurrentRevision, roundNumber, recipients, reason, userId, atUtc);
    }

    /// <summary>
    /// Opens a Clarify round on the revision being developed, because of a
    /// question that came up, and blocks the item with it. The item stays in
    /// Develop: a person decides whether it goes back to Clarify. Needs the
    /// item's revisions loaded. Null and the reason when it cannot.
    /// </summary>
    public static RefinementRound? RequestClarificationInDevelop(
        WorkItem item,
        int roundNumber,
        IEnumerable<int> recipientUserIds,
        string question,
        int userId,
        DateTime atUtc,
        out string? error)
    {
        error =
            item.Type == WorkItemType.Task
                ? "A task is not clarified. Ask about the requirement or issue that it is part of."
            : item.Stage != WorkItemStage.Develop ? "A question is raised only about an item that is in Develop."
            : item.Block(question, userId, atUtc);
        return error is not null
            ? null
            : OpenClarify(item, item.RevisionToDevelop, roundNumber, recipientUserIds, question, userId, atUtc);
    }

    private static RefinementRound OpenClarify(
        WorkItem item,
        WorkItemRevision baseRevision,
        int roundNumber,
        IEnumerable<int> recipientUserIds,
        string? reason,
        int userId,
        DateTime atUtc) => new()
    {
        OrganizationId = item.OrganizationId,
        WorkItemId = item.Id,
        Kind = RefinementKind.Clarify,
        RoundNumber = roundNumber,
        BaseRevisionId = baseRevision.Id,
        RecipientUserIds = recipientUserIds.Distinct().ToList(),
        Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
        RequestedByUserId = userId,
        RequestedAtUtc = atUtc
    };

    /// <summary>
    /// Opens a Verify round, which asks each recipient to fill in the testing
    /// form about this build. A later deployment needs a round of its own.
    /// </summary>
    public static RefinementRound RequestTesting(
        WorkItem item,
        BuildToTest build,
        int roundNumber,
        IEnumerable<int> recipientUserIds,
        FormVersion version,
        int userId,
        DateTime atUtc)
    {
        var round = new RefinementRound
        {
            OrganizationId = item.OrganizationId,
            WorkItemId = item.Id,
            Kind = RefinementKind.Verify,
            RoundNumber = roundNumber,
            BaseRevisionId = build.Revision.Id,
            RecipientUserIds = recipientUserIds.Distinct().ToList(),
            RequestedByUserId = userId,
            RequestedAtUtc = atUtc
        };
        round.Ask(version, build.Deployment.Id, userId, atUtc);
        return round;
    }

    /// <summary>
    /// Opens an analyst's check, which asks one person whether the evidence of
    /// this run looks right. It is about no deployment, so it is no test of one.
    /// </summary>
    public static RefinementRound RequestCheck(
        WorkItem item,
        DevelopmentRun run,
        int roundNumber,
        int recipientUserId,
        FormVersion version,
        int userId,
        DateTime atUtc)
    {
        var round = new RefinementRound
        {
            OrganizationId = item.OrganizationId,
            WorkItemId = item.Id,
            Kind = RefinementKind.Check,
            RoundNumber = roundNumber,
            BaseRevisionId = run.WorkItemRevisionId,
            DevelopmentRunId = run.Id,
            RecipientUserIds = [recipientUserId],
            RequestedByUserId = userId,
            RequestedAtUtc = atUtc
        };
        round.Ask(version, deploymentId: null, userId, atUtc);
        return round;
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

        Ask(version, deploymentId: null, userId, atUtc);
        DraftDefinitionJson = null;
        return null;
    }

    // The round's own id comes from the relationship: a new round has none yet.
    private void Ask(FormVersion version, int? deploymentId, int userId, DateTime atUtc) =>
        _assignments.AddRange(RecipientUserIds.Select(recipient => new FormAssignment
        {
            OrganizationId = OrganizationId,
            FormVersionId = version.Id,
            UserId = recipient,
            WorkItemId = WorkItemId,
            BaseRevisionId = BaseRevisionId,
            DeploymentId = deploymentId,
            AssignedByUserId = userId,
            AssignedAtUtc = atUtc
        }));

    /// <summary>Why nothing is proposed or decided in the round now; null when it can be.</summary>
    public string? ReasonToRefuseDecision(WorkItem item) =>
        Outcome is not null ? AlreadyDecided
        : item.Stage != WorkItemStage.Clarify ? "A round is decided only while the item is in Clarify."
        : null;

    /// <summary>
    /// Takes note that one of the round's answers was corrected, which drops
    /// what was proposed from the answers before. Returns why the answers cannot
    /// be corrected any more, or null when it did.
    /// </summary>
    public string? CorrectAnswers()
    {
        if (Outcome is not null)
        {
            return AlreadyDecided;
        }

        Proposal = null;
        CorrectionCount++;
        return null;
    }

    /// <summary>
    /// Keeps the proposal, in place of an earlier one. Returns why not, or null
    /// when it did.
    /// </summary>
    public string? Propose(WorkItem item, RevisionProposal proposal)
    {
        if (ReasonToRefuseDecision(item) is { } reason)
        {
            return reason;
        }

        Proposal = proposal;
        return null;
    }

    /// <summary>Why the round's proposal cannot be approved now; null when it can.</summary>
    public string? ReasonToRefuseApproval(WorkItem item) =>
        ReasonToRefuseDecision(item)
        ?? (Proposal is null ? NothingProposed
            : Proposal.RevisionNumber != item.CurrentRevisionNumber
                ? $"The item changed since this was proposed. Have it proposed again, on revision {item.CurrentRevisionNumber}."
            : null);

    /// <summary>
    /// Makes the content the item's next revision, approves it and closes the
    /// round. The content is the proposal's, or what a person made of it. Needs
    /// the item's revisions loaded. Returns why not, or null when it did.
    /// </summary>
    public string? Approve(WorkItem item, WorkItemContent content, int userId, DateTime atUtc)
    {
        if (ReasonToRefuseApproval(item) is { } reason)
        {
            return reason;
        }

        var proposed = Proposal!.ApplyTo(item);
        var isAsProposed = content.SpecificationMarkdown.ReplaceLineEndings("\n") == proposed.SpecificationMarkdown
            && content.AcceptanceCriteria.SequenceEqual(proposed.AcceptanceCriteria);
        if (item.Edit(content, userId, atUtc) is { } error)
        {
            return error;
        }

        ProposedRevision = item.CurrentRevision;
        item.ApproveCurrentRevision(userId, atUtc);
        return Decide(
            isAsProposed ? RefinementOutcome.Accepted : RefinementOutcome.AcceptedWithEdits, userId, atUtc);
    }

    /// <summary>
    /// Approves what the item asks for already, and closes the round. Returns
    /// why not, or null when it did.
    /// </summary>
    public string? ApproveWithoutChange(WorkItem item, int userId, DateTime atUtc)
    {
        if (ReasonToRefuseDecision(item) is { } reason)
        {
            return reason;
        }

        item.ApproveCurrentRevision(userId, atUtc);
        return Decide(RefinementOutcome.NoChangeNeeded, userId, atUtc);
    }

    /// <summary>Closes the round. Returns why not, or null when it did.</summary>
    public string? Decide(RefinementOutcome outcome, int userId, DateTime atUtc)
    {
        if (Outcome is not null)
        {
            return AlreadyDecided;
        }

        if (outcome is RefinementOutcome.Accepted or RefinementOutcome.AcceptedWithEdits && ProposedRevision is null)
        {
            return NothingProposed;
        }

        Close(outcome, userId, atUtc);
        return null;
    }

    /// <summary>
    /// Closes a Verify round with what testing decided about the build:
    /// accepted, or sent back to be changed. An earlier build has nothing to
    /// decide any more. Returns why not, or null when it did.
    /// </summary>
    public string? SignOff(BuildToTest build, bool isAccepted, int userId, DateTime atUtc)
    {
        if (Outcome is not null)
        {
            return AlreadyDecided;
        }

        if (DeploymentId != build.Deployment.Id)
        {
            return $"This round is about an earlier build. Have build {build.Deployment.BuildVersion} tested instead.";
        }

        Close(isAccepted ? RefinementOutcome.Accepted : RefinementOutcome.SentBack, userId, atUtc);
        return null;
    }

    /// <summary>
    /// Closes an analyst's check of the run: everything looks right, or the item
    /// is sent back. An earlier run has nothing to decide any more. Returns why
    /// not, or null when it did.
    /// </summary>
    public string? CloseCheck(DevelopmentRun run, bool looksRight, int userId, DateTime atUtc)
    {
        if (Outcome is not null)
        {
            return AlreadyDecided;
        }

        if (DevelopmentRunId != run.Id)
        {
            return $"This check is about an earlier run. Have run {run.RunId} checked instead.";
        }

        Close(looksRight ? RefinementOutcome.Accepted : RefinementOutcome.SentBack, userId, atUtc);
        return null;
    }

    private void Close(RefinementOutcome outcome, int userId, DateTime atUtc)
    {
        Outcome = outcome;
        DecidedByUserId = userId;
        DecidedAtUtc = atUtc;
    }

    private const string AlreadyDecided = "This round was already decided.";
    private const string NothingProposed = "There is no proposed revision to approve.";
}

public enum RefinementKind
{
    /// <summary>Asks what an item should be, before it is developed.</summary>
    Clarify,

    /// <summary>Asks whether what was built works.</summary>
    Verify,

    /// <summary>Asks a PM or BA whether what a run shows looks right, before anyone tests it. No gate looks at it.</summary>
    Check
}

public enum RefinementOutcome
{
    Accepted,
    AcceptedWithEdits,
    NoChangeNeeded,
    Abandoned,

    /// <summary>Testing or an analyst's check found something that the item is to be changed for.</summary>
    SentBack
}
