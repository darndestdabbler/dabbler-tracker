using System.Text.Json.Serialization;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>Why an item was closed without being done. Domain has the same resolutions, by the same names.</summary>
[JsonConverter(typeof(WorkItemResolutionJsonConverter))]
public enum WorkItemResolution
{
    Rejected,
    WontDo,
    Duplicate,
    CannotReproduce,
    NotIntended
}

/// <summary>Writes a resolution as its name, and refuses a number, which might name none.</summary>
public sealed class WorkItemResolutionJsonConverter()
    : JsonStringEnumConverter<WorkItemResolution>(namingPolicy: null, allowIntegerValues: false);
