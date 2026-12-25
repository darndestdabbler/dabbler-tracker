using System.Text.Json.Serialization;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>Where an item is in the pipeline. Domain has the same stages, by the same names.</summary>
[JsonConverter(typeof(WorkItemStageJsonConverter))]
public enum WorkItemStage
{
    Backlog,
    Clarify,
    Develop,
    Verify,
    Deploy,
    Done,
    Closed
}

/// <summary>Writes a stage as its name, and refuses a number, which might name none.</summary>
public sealed class WorkItemStageJsonConverter()
    : JsonStringEnumConverter<WorkItemStage>(namingPolicy: null, allowIntegerValues: false);
