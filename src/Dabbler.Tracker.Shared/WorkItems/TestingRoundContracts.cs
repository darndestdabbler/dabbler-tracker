using System.ComponentModel.DataAnnotations;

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
/// </summary>
public record TestingRoundDto(
    int RoundNumber,
    int RevisionNumber,
    int DeploymentId,
    string BuildVersion,
    string Url,
    string RequestedByName,
    DateTime RequestedAtUtc,
    IReadOnlyList<RoundRecipientDto> Recipients);
