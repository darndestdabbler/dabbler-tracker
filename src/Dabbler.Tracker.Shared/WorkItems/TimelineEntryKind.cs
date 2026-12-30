using System.Text.Json.Serialization;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>
/// What an entry of an item's timeline is. The first three are comments, and
/// AnswersCorrected is a correction of a submitted form about the item; the
/// others are what happened to the item, which Domain's WorkItemEventKind
/// has by the same names.
/// </summary>
[JsonConverter(typeof(TimelineEntryKindJsonConverter))]
public enum TimelineEntryKind
{
    Comment,
    Question,
    Answer,
    AnswersCorrected,
    Created,
    Transitioned,
    Blocked,
    Unblocked,
    Deferred,
    Resumed,
    Approved,
    Imported,
    Deployed,
    Baselined,
    Confirmed,
    Corrected,
    NotIntended,
    VerificationStale,
    Assigned,
    Unassigned,
    DueDateChanged
}

/// <summary>Writes a kind as its name, and refuses a number, which might name none.</summary>
public sealed class TimelineEntryKindJsonConverter()
    : JsonStringEnumConverter<TimelineEntryKind>(namingPolicy: null, allowIntegerValues: false);
