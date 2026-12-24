namespace Dabbler.Tracker.Domain.WorkItems;

/// <summary>
/// Says how one item relates to another of the same project: the source
/// duplicates, relates to or blocks the target. It changes neither.
/// </summary>
public class ItemLink
{
    private ItemLink()
    {
    }

    public int Id { get; private init; }

    /// <summary>The items' organization.</summary>
    public int OrganizationId { get; private init; }

    public int SourceItemId { get; private init; }

    public int TargetItemId { get; private init; }

    public ItemLinkType Type { get; private init; }

    /// <summary>The Dabbler.Security user who added the link.</summary>
    public int CreatedByUserId { get; private init; }

    public DateTime CreatedAtUtc { get; private init; }

    /// <summary>The new link, or null and the reason.</summary>
    public static ItemLink? Create(
        WorkItem source, WorkItem target, ItemLinkType type, int userId, DateTime createdAtUtc, out string? error)
    {
        error =
            source.ProjectId != target.ProjectId ? "Only items of the same project can be linked."
            : source.Number == target.Number ? "An item cannot be linked to itself."
            : null;
        return error is not null
            ? null
            : new ItemLink
            {
                OrganizationId = source.OrganizationId,
                SourceItemId = source.Id,
                TargetItemId = target.Id,
                Type = type,
                CreatedByUserId = userId,
                CreatedAtUtc = createdAtUtc
            };
    }
}

public enum ItemLinkType
{
    Duplicates,
    RelatesTo,
    Blocks
}
