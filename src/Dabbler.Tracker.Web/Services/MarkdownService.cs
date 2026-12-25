using Markdig;
using Markdig.Renderers;

namespace Dabbler.Tracker.Web.Services;

/// <summary>Converts Markdown that people wrote to HTML that is safe to show.</summary>
public class MarkdownService
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UseAutoLinks()
        .UsePipeTables()
        .UseTaskLists()
        .UseEmphasisExtras()
        .Build();

    /// <summary>
    /// The text as HTML. Raw HTML in it is escaped, and a link or image that
    /// could run a script, such as a javascript: one, loses its address.
    /// </summary>
    public string ToHtml(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return "";
        }

        using var html = new StringWriter();
        var renderer = new HtmlRenderer(html) { LinkRewriter = url => IsSafe(url) ? url : "" };
        Pipeline.Setup(renderer);
        renderer.Render(Markdown.Parse(markdown, Pipeline));
        return html.ToString();
    }

    /// <summary>Whether the address is relative, or has one of the schemes a text may link to.</summary>
    private static bool IsSafe(string url)
    {
        var end = url.IndexOfAny([':', '/', '?', '#']);
        return end < 0 || url[end] != ':' || url[..end].ToLowerInvariant() is "http" or "https" or "mailto";
    }
}
