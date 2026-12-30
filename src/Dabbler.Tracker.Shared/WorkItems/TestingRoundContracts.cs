using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>
/// Asks these members of the project to test the item, in the latest test
/// deployment that carries it.
/// </summary>
public record RequestTestingRequest(
    [Required, MinLength(1, ErrorMessage = "Choose at least one person to ask.")] IReadOnlyList<int> RecipientUserIds);

/// <summary>
/// One round of testing. The answers are about the deployment with DeploymentId
/// and no other, and RevisionNumber is the item's revision that was tested.
/// Url is null when the build has no address.
/// Findings is what did not pass in the answers so far. Outcome, DecidedByName
/// and DecidedAtUtc are null until the round is signed off.
/// </summary>
public record TestingRoundDto(
    int RoundNumber,
    int RevisionNumber,
    int DeploymentId,
    string BuildVersion,
    string? Url,
    string RequestedByName,
    DateTime RequestedAtUtc,
    IReadOnlyList<RoundRecipientDto> Recipients,
    IReadOnlyList<TestFindingDto> Findings,
    RefinementOutcome? Outcome,
    string? DecidedByName,
    DateTime? DecidedAtUtc);

/// <summary>
/// A criterion that did not pass for one person: they ask for a change, or else
/// it failed. ScreenshotUrl opens their image without signing in, for 7 days.
/// </summary>
public record TestFindingDto(
    string Criterion, bool IsChangeRequest, string TestedByName, string Notes, string ScreenshotUrl);

/// <summary>
/// Signs a testing round off. RowVersion is that of the item as the person saw
/// it. FailuresGoTo is needed when a criterion failed.
/// </summary>
public record SignOffRequest(int RowVersion, FailureDestination? FailuresGoTo = null);

/// <summary>
/// What signing off did: whether the build was accepted or sent back, where the
/// item is now, the issues that failed criteria became, and the Clarify round
/// that a change request opened.
/// </summary>
public record SignedOffDto(
    RefinementOutcome Outcome, WorkItemStage Stage, IReadOnlyList<int> IssueNumbers, int? ClarifyRoundNumber);

/// <summary>Where failed criteria go.</summary>
[JsonConverter(typeof(FailureDestinationJsonConverter))]
public enum FailureDestination
{
    /// <summary>The item goes back, by way of Clarify when someone asked for a change too.</summary>
    Develop,

    /// <summary>Each becomes an issue of its own, linked to the item, which does not wait for it.</summary>
    LinkedIssues
}

/// <summary>Writes a destination as its name, and refuses a number, which might name none.</summary>
public sealed class FailureDestinationJsonConverter()
    : JsonStringEnumConverter<FailureDestination>(namingPolicy: null, allowIntegerValues: false);
