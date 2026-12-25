using System.Text.Json.Serialization;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>What kind of item it is. Domain has the same types, by the same names.</summary>
[JsonConverter(typeof(WorkItemTypeJsonConverter))]
public enum WorkItemType
{
    Requirement,
    Issue,
    Task
}

/// <summary>Writes a type as its name, and refuses a number, which might name no type.</summary>
public sealed class WorkItemTypeJsonConverter()
    : JsonStringEnumConverter<WorkItemType>(namingPolicy: null, allowIntegerValues: false);
