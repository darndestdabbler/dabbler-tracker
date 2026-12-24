using Dabbler.Tracker.Web.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class MarkdownServiceTests
{
    private readonly MarkdownService _markdown = new();

    [Fact]
    public void ToHtml_ConvertsHeadings()
    {
        var result = _markdown.ToHtml("# Hello");
        Assert.Contains("<h1>Hello</h1>", result);
    }

    [Fact]
    public void ToHtml_ConvertsBoldAndItalic()
    {
        var result = _markdown.ToHtml("**bold** and *italic*");
        Assert.Contains("<strong>bold</strong>", result);
        Assert.Contains("<em>italic</em>", result);
    }

    [Fact]
    public void ToHtml_ConvertsPipeTables()
    {
        var markdown = "| Col1 | Col2 |\n|------|------|\n| A | B |";
        var result = _markdown.ToHtml(markdown);
        Assert.Contains("<table>", result);
        Assert.Contains("<td>A</td>", result);
    }

    [Fact]
    public void ToHtml_ConvertsCodeBlocks()
    {
        var markdown = "```\nvar x = 1;\n```";
        var result = _markdown.ToHtml(markdown);
        Assert.Contains("<code>", result);
    }

    [Fact]
    public void ToHtml_EscapesRawHtml()
    {
        var inline = _markdown.ToHtml("Hello <script>alert('xss')</script> world");
        var block = _markdown.ToHtml("<div onclick=\"alert(1)\">\nHello\n</div>");

        Assert.Contains("Hello &lt;script&gt;alert('xss')&lt;/script&gt; world", inline);
        Assert.DoesNotContain("<script", inline);
        Assert.Contains("&lt;div onclick=", block);
        Assert.DoesNotContain("<div", block);
    }

    [Theory]
    [InlineData("[link](javascript:alert(1))")]
    [InlineData("[link](JavaScript:alert(1))")]
    [InlineData("[link](java&#10;script:alert(1))")]
    [InlineData("[link](&#1;javascript:alert(1))")]
    [InlineData("[link][ref]\n\n[ref]: javascript:alert(1)")]
    [InlineData("[link](data:text/html,hello)")]
    [InlineData("![image](javascript:alert(1))")]
    [InlineData("<javascript:alert(1)>")]
    public void ToHtml_DropsAnAddress_ThatCouldRunAScript(string markdown) =>
        Assert.Matches("(href|src)=\"\"", _markdown.ToHtml(markdown));

    [Theory]
    [InlineData("[link](https://example.com/a?b=c:d)", "https://example.com/a?b=c:d")]
    [InlineData("[link](mailto:ann@example.test)", "mailto:ann@example.test")]
    [InlineData("[link](/projects/7)", "/projects/7")]
    [InlineData("[link](#how)", "#how")]
    public void ToHtml_KeepsAnOrdinaryAddress(string markdown, string address) =>
        Assert.Contains($"href=\"{address}\"", _markdown.ToHtml(markdown));

    [Fact]
    public void ToHtml_ConvertsAutoLinks()
    {
        var result = _markdown.ToHtml("Visit http://example.com for info");
        Assert.Contains("<a href=\"http://example.com\"", result);
    }

    [Fact]
    public void ToHtml_ConvertsTaskLists()
    {
        var markdown = "- [ ] Unchecked\n- [x] Checked";
        var result = _markdown.ToHtml(markdown);
        Assert.Contains("type=\"checkbox\"", result);
    }

    [Fact]
    public void ToHtml_ReturnsEmptyForNullOrWhitespace()
    {
        Assert.Equal(string.Empty, _markdown.ToHtml(null));
        Assert.Equal(string.Empty, _markdown.ToHtml(""));
        Assert.Equal(string.Empty, _markdown.ToHtml("   "));
    }

    [Fact]
    public void ToHtml_HandlesLargeContent()
    {
        var markdown = string.Join("\n\n", Enumerable.Range(1, 50)
            .Select(i => $"## Section {i}\n\nThis is paragraph {i} with **bold** and `code`."));

        var result = _markdown.ToHtml(markdown);
        Assert.Contains("<h2>Section 1</h2>", result);
        Assert.Contains("<h2>Section 50</h2>", result);
    }
}
