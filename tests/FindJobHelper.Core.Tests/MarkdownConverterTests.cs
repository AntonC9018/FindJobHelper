using FindJobHelper.Core.Helper;

namespace FindJobHelper.Core.Tests;

public sealed class MarkdownConverterTests
{
    [Fact]
    public void EscapesStructuralCharactersInPlainText()
    {
        var text = new PlainText
        {
            Text = @"\`*_{}[]()<>#+-.!|",
        };

        Assert.Equal(
            expected: @"\\\`\*\_\{\}\[\]\(\)\<\>\#\+\-\.\!\|",
            actual: text.ToMarkdownString());
    }

    [Fact]
    public void RendersBoldAndItalic()
    {
        var boldMarkdown = RichTextFactory.Styled("bold", StyleFlags.Bold)
            .ToMarkdownString();
        var italicMarkdown = RichTextFactory.Styled("italic", StyleFlags.Italic)
            .ToMarkdownString();
        Assert.Equal(expected: "**bold**", actual: boldMarkdown);
        Assert.Equal(expected: "*italic*", actual: italicMarkdown);
    }

    [Fact]
    public void DoesNotEscapeMarkdownPunctuationInsideCode()
    {
        Assert.Equal(
            expected: "`code *_[]()`",
            actual: RichTextFactory.Code("code *_[]()").ToMarkdownString());
    }

    [Fact]
    public void UsesFenceLongerThanBacktickRunsInsideCode()
    {
        Assert.Equal(
            expected: "```a``b```",
            actual: RichTextFactory.Code("a``b").ToMarkdownString());
        Assert.Equal(
            expected: "`` `edge` ``",
            actual: RichTextFactory.Code("`edge`").ToMarkdownString());
    }

    [Fact]
    public void PreservesCombinedCodeAndEmphasis()
    {
        var text = RichTextFactory.Styled(
            "a*b",
            StyleFlags.Bold | StyleFlags.Italic | StyleFlags.Code);

        Assert.Equal(expected: "***`a*b`***", actual: text.ToMarkdownString());
    }

    [Fact]
    public void WrapsAbsoluteLinkDestinationInAngleBrackets()
    {
        var link = RichTextFactory.Href(
            url: "https://example.test/path_(one)?first=1&second=two",
            rt: "label");

        Assert.Equal(
            expected: "[label](<https://example.test/path_(one)?first=1&second=two>)",
            actual: link.ToMarkdownString());
    }

    [Fact]
    public void PreservesStylesInLinkLabels()
    {
        var link = RichTextFactory.Href(
            "https://example.test",
            RichTextFactory.Bold("styled label"));

        Assert.Equal(
            expected: "[**styled label**](<https://example.test/>)",
            actual: link.ToMarkdownString());
    }

    [Fact]
    public void CompositeNodesAreEscapedExactlyOnce()
    {
        var text = new RichText
        {
            Items =
            [
                new PlainText
                {
                Text = "a*b "
                },
                RichTextFactory.Bold("c_d"),
            ],
        };

        Assert.Equal(expected: @"a\*b **c\_d**", actual: text.ToMarkdownString());
    }
}
