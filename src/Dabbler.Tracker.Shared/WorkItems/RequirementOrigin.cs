using System.Text.Json.Serialization;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>Where a requirement comes from. Domain has the same origins, by the same names.</summary>
[JsonConverter(typeof(RequirementOriginJsonConverter))]
public enum RequirementOrigin
{
    /// <summary>Someone asked for it.</summary>
    Stated,

    /// <summary>It was read from an application that already does it.</summary>
    Inferred
}

/// <summary>Writes an origin as its name, and refuses a number, which might name none.</summary>
public sealed class RequirementOriginJsonConverter()
    : JsonStringEnumConverter<RequirementOrigin>(namingPolicy: null, allowIntegerValues: false);
