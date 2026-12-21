using System.Collections.Generic;
using GeminiTaskbar.Services;
using Xunit;

namespace GeminiTaskbar.Tests;

public sealed class MarkdownFlowDocumentBuilderTests
{
    [Fact]
    public void ParseBlocks_ParsesHeadingsListsCodeBlocksAndParagraphs()
    {
        const string markdown = """
            # Başlık 1
            ## Alt Başlık

            İlk paragraf satırı 1
            satırı 2

            - Madde A
            * Madde B

            1. Birinci
            2. İkinci

            ```csharp
            var x = 42;
            ```

            Son paragraf
            """;

        IReadOnlyList<MarkdownBlock> blocks = MarkdownFlowDocumentBuilder.ParseBlocks(markdown);

        Assert.Equal(9, blocks.Count);

        Assert.Equal(new MarkdownBlock(MarkdownBlockKind.Heading, "Başlık 1", HeadingLevel: 1), blocks[0]);
        Assert.Equal(new MarkdownBlock(MarkdownBlockKind.Heading, "Alt Başlık", HeadingLevel: 2), blocks[1]);
        Assert.Equal(new MarkdownBlock(MarkdownBlockKind.Paragraph, "İlk paragraf satırı 1\nsatırı 2"), blocks[2]);
        Assert.Equal(new MarkdownBlock(MarkdownBlockKind.BulletListItem, "Madde A"), blocks[3]);
        Assert.Equal(new MarkdownBlock(MarkdownBlockKind.BulletListItem, "Madde B"), blocks[4]);
        Assert.Equal(new MarkdownBlock(MarkdownBlockKind.NumberedListItem, "Birinci", Language: "1"), blocks[5]);
        Assert.Equal(new MarkdownBlock(MarkdownBlockKind.NumberedListItem, "İkinci", Language: "2"), blocks[6]);
        Assert.Equal(new MarkdownBlock(MarkdownBlockKind.CodeBlock, "var x = 42;", Language: "csharp"), blocks[7]);
        Assert.Equal(new MarkdownBlock(MarkdownBlockKind.Paragraph, "Son paragraf"), blocks[8]);
    }

    [Fact]
    public void ParseBlocks_UnclosedStreamingCodeFence_EmitsCodeBlockWithAccumulatedContent()
    {
        const string streamingMarkdown = "```python\nprint('merhaba')\nprint('dünya')";

        IReadOnlyList<MarkdownBlock> blocks = MarkdownFlowDocumentBuilder.ParseBlocks(streamingMarkdown);

        Assert.Single(blocks);
        Assert.Equal(MarkdownBlockKind.CodeBlock, blocks[0].Kind);
        Assert.Equal("python", blocks[0].Language);
        Assert.Equal("print('merhaba')\nprint('dünya')", blocks[0].Content);
    }

    [Fact]
    public void ParseBlocks_ParsesBlockquotesAndHorizontalRules()
    {
        const string markdown = """
            > Alıntı satırı 1
            > Alıntı satırı 2

            ---

            Normal ~~üstçizili~~ metin
            """;

        IReadOnlyList<MarkdownBlock> blocks = MarkdownFlowDocumentBuilder.ParseBlocks(markdown);

        Assert.Equal(3, blocks.Count);
        Assert.Equal(new MarkdownBlock(MarkdownBlockKind.Blockquote, "Alıntı satırı 1\nAlıntı satırı 2"), blocks[0]);
        Assert.Equal(new MarkdownBlock(MarkdownBlockKind.HorizontalRule, string.Empty), blocks[1]);
        Assert.Equal(new MarkdownBlock(MarkdownBlockKind.Paragraph, "Normal ~~üstçizili~~ metin"), blocks[2]);
    }

    [Theory]
    [InlineData("gpt-5.1-codex-mini", "GPT-5.1 Mini")]
    [InlineData("gemini-4-hydrogen-low", "Hydrogen Low")]
    [InlineData("haiku", "Haiku")]
    public void QuickAnswerWindow_FormatShortModelName_FormatsKnownModelNames(string model, string expected)
    {
        string actual = QuickAnswerWindow.FormatShortModelName(model);

        Assert.Equal(expected, actual);
    }
}
