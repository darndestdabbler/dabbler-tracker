using System.Text.Json.Serialization;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>What happened to an item. Domain has the same kinds, by the same names.</summary>
[JsonConverter(typeof(WorkItemEventKindJsonConverter))]
public enum WorkItemEventKind
{
    Created,
    Transitioned,
    Blocked,
    Unblocked,
    Deferred,
    Resumed
}

/// <summary>Writes a kind as its name, and refuses a number, which might name none.</summary>
public sealed class WorkItemEventKindJsonConverter()
    : JsonStringEnumConverter<WorkItemEventKind>(namingPolicy: null, allowIntegerValues: false);
