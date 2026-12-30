using Dabbler.Tracker.Shared.WorkItems;

namespace Dabbler.Tracker.Web.Data;

public static class ResolutionLabels
{
    /// <summary>Why an item was closed, as people read it.</summary>
    public static string Label(this WorkItemResolution resolution) => resolution switch
    {
        WorkItemResolution.WontDo => "Won't do",
        WorkItemResolution.CannotReproduce => "Cannot reproduce",
        WorkItemResolution.NotIntended => "Not intended",
        _ => resolution.ToString()
    };
}
