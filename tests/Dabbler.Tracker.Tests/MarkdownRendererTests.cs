using Bunit;
using Dabbler.Tracker.Web.Components.Shared;
using Dabbler.Tracker.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace Dabbler.Tracker.Tests;

public sealed class MarkdownRendererTests : BunitContext, IAsyncLifetime
{
    public MarkdownRendererTests()
    {
        Services.AddMudServices();
        Services.AddSingleton<MarkdownService>();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    // MudBlazor's dialog services can only be disposed of asynchronously, and
    // xUnit would otherwise call Dispose alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void ShortText_IsShownWhole_AsHtml()
    {
        var text = RenderText("# Export\n\n**All** rows");

        Assert.Equal("Export", text.Find(".markdown-body h1").TextContent);
        Assert.Equal("All", text.Find(".markdown-body strong").TextContent);
        Assert.Empty(text.FindAll("button"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void NoText_ShowsNothing(string? content) => Assert.Empty(RenderText(content).Markup.Trim());

    [Fact]
    public void RawHtml_IsShownAsText()
    {
        var text = RenderText("<script>alert(1)</script>");

        Assert.Empty(text.FindAll("script"));
        Assert.Contains("<script>alert(1)</script>", text.Find(".markdown-body").TextContent);
    }

    [Fact]
    public void LongText_IsCutAfterTheLastLineThatFits()
    {
        var text = RenderText("- first line\n- second line\n- third line", maxLength: 30);

        Assert.Equal(["first line", "second line…"], text.FindAll("li").Select(li => li.TextContent));
        Assert.Equal("View full", text.Find("button").TextContent.Trim());
    }

    [Theory]
    [InlineData("one two three four five", "one two three…")]
    [InlineData("One\n\ntwo three four five", "two three…")]
    [InlineData("onetwothreefourfive", "onetwothreefour…")]
    public void LongText_WithoutALineThatNearlyFits_IsCutAfterAWord(string content, string expected)
    {
        var text = RenderText(content, maxLength: 15);

        Assert.Equal(expected, text.FindAll("p")[^1].TextContent);
    }

    [Fact]
    public async Task ViewFull_ShowsAllOfTheText_InADialog_UntilItIsClosed()
    {
        var dialogs = Render<MudDialogProvider>();
        var content = string.Join("\n\n", Enumerable.Range(1, 200).Select(i => $"Paragraph {i}"));
        var text = Render<MarkdownRenderer>(parameters => parameters
            .Add(p => p.Content, content)
            .Add(p => p.Title, "Specification"));
        Assert.DoesNotContain("Paragraph 200", text.Markup);

        await text.Find("button").ClickAsync(new());

        dialogs.WaitForElement(".markdown-body");
        Assert.Contains("Specification", dialogs.Find(".mud-dialog-title").TextContent);
        Assert.Equal(200, dialogs.FindAll(".markdown-body p").Count);
        Assert.DoesNotContain("View full", dialogs.Markup);

        await dialogs.FindAll("button").Single(b => b.TextContent.Trim() == "Close").ClickAsync(new());

        dialogs.WaitForAssertion(() => Assert.Empty(dialogs.FindAll(".mud-dialog")));
    }

    private IRenderedComponent<MarkdownRenderer> RenderText(string? content, int maxLength = 1000) =>
        Render<MarkdownRenderer>(parameters => parameters
            .Add(p => p.Content, content)
            .Add(p => p.MaxLength, maxLength));
}
