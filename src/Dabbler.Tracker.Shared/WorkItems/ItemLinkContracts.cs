using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Dabbler.Tracker.Shared.WorkItems;

/// <summary>
/// A link as seen from one of its two items. The rest is about the other
/// item. IsFromHere says which way it reads: true when this item duplicates,
/// blocks, is against or changes the other, false when the other does so to
/// this one.
/// </summary>
public record ItemLinkDto(
    int Id,
    ItemLinkType Type,
    bool IsFromHere,
    int Number,
    string Key,
    string Title,
    WorkItemStage Stage);

/// <summary>A link from the item in the address to the project's item with this number.</summary>
public record AddItemLinkRequest([Required] ItemLinkType? Type, int TargetNumber);

/// <summary>How one item relates to another. Domain has the same types, by the same names.</summary>
[JsonConverter(typeof(ItemLinkTypeJsonConverter))]
public enum ItemLinkType
{
    Duplicates,
    RelatesTo,
    Blocks,

    /// <summary>From an issue to the requirement that the application departs from.</summary>
    Against,

    /// <summary>From a requirement to another one that it alters.</summary>
    Changes
}

/// <summary>Writes a type as its name, and refuses a number, which might name no type.</summary>
public sealed class ItemLinkTypeJsonConverter()
    : JsonStringEnumConverter<ItemLinkType>(namingPolicy: null, allowIntegerValues: false);
