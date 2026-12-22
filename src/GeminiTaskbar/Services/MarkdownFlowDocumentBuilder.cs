using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace GeminiTaskbar.Services;

public sealed record ConversationTurn(string UserPrompt, string AssistantMarkdown);

public sealed record MarkdownBlock(
    MarkdownBlockKind Kind,
    string Content,
    string? Language = null,
    int HeadingLevel = 0);

public enum MarkdownBlockKind
{
    Paragraph,
    Heading,
    BulletListItem,
    NumberedListItem,
    Blockquote,
    HorizontalRule,
    Table,
    CodeBlock
}

/// <summary>
/// Lightweight native WPF FlowDocument Markdown renderer supporting multi-turn chat history,
/// headings, bold/italic, inline code, links, lists, and fenced code blocks with 1-click copy.
/// </summary>
public static partial class MarkdownFlowDocumentBuilder
{
    private static readonly FontFamily BodyFont = new("Segoe UI Variable Display, Segoe UI Variable Text, Segoe UI");
    private static readonly FontFamily MonoFont = new("Cascadia Code, Consolas, Courier New");

    public static IReadOnlyList<MarkdownBlock> ParseBlocks(string? markdown)
    {
        var blocks = new List<MarkdownBlock>();
        if (string.IsNullOrEmpty(markdown))
        {
            return blocks;
        }

        string normalized = markdown.Replace("\r\n", "\n").Replace('\r', '\n');
        string[] lines = normalized.Split('\n');

        var paragraphBuffer = new StringBuilder();
        var quoteBuffer = new StringBuilder();
        var codeBuffer = new StringBuilder();
        bool inCodeFence = false;
        string? codeLang = null;

        void FlushParagraph()
        {
            if (paragraphBuffer.Length == 0)
            {
                return;
            }

            blocks.Add(new MarkdownBlock(MarkdownBlockKind.Paragraph, paragraphBuffer.ToString().TrimEnd()));
            paragraphBuffer.Clear();
        }

        void FlushQuote()
        {
            if (quoteBuffer.Length == 0)
            {
                return;
            }

            blocks.Add(new MarkdownBlock(MarkdownBlockKind.Blockquote, quoteBuffer.ToString().TrimEnd()));
            quoteBuffer.Clear();
        }

        void FlushTextBuffers()
        {
            FlushParagraph();
            FlushQuote();
        }

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            string trimmedStart = line.TrimStart();

            if (trimmedStart.StartsWith("```", StringComparison.Ordinal))
            {
                if (!inCodeFence)
                {
                    FlushTextBuffers();
                    inCodeFence = true;
                    codeLang = trimmedStart.Length > 3 ? trimmedStart[3..].Trim() : string.Empty;
                    codeBuffer.Clear();
                }
                else
                {
                    blocks.Add(new MarkdownBlock(
                        MarkdownBlockKind.CodeBlock,
                        codeBuffer.ToString().TrimEnd('\n'),
                        codeLang));
                    codeBuffer.Clear();
                    inCodeFence = false;
                    codeLang = null;
                }

                continue;
            }

            if (inCodeFence)
            {
                if (codeBuffer.Length > 0)
                {
                    codeBuffer.Append('\n');
                }

                codeBuffer.Append(line);
                continue;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                FlushTextBuffers();
                continue;
            }

            Match headingMatch = HeadingRegex().Match(trimmedStart);
            if (headingMatch.Success)
            {
                FlushTextBuffers();
                int level = headingMatch.Groups[1].Value.Length;
                blocks.Add(new MarkdownBlock(
                    MarkdownBlockKind.Heading,
                    headingMatch.Groups[2].Value.Trim(),
                    HeadingLevel: level));
                continue;
            }

            if (HorizontalRuleRegex().IsMatch(trimmedStart))
            {
                FlushTextBuffers();
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.HorizontalRule, string.Empty));
                continue;
            }

            Match quoteMatch = BlockquoteRegex().Match(trimmedStart);
            if (quoteMatch.Success)
            {
                FlushParagraph();
                if (quoteBuffer.Length > 0)
                {
                    quoteBuffer.Append('\n');
                }

                quoteBuffer.Append(quoteMatch.Groups[1].Value.Trim());
                continue;
            }

            Match bulletMatch = BulletRegex().Match(trimmedStart);
            if (bulletMatch.Success)
            {
                FlushTextBuffers();
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.BulletListItem, bulletMatch.Groups[1].Value.Trim()));
                continue;
            }

            Match numberedMatch = NumberedRegex().Match(trimmedStart);
            if (numberedMatch.Success)
            {
                FlushTextBuffers();
                blocks.Add(new MarkdownBlock(
                    MarkdownBlockKind.NumberedListItem,
                    numberedMatch.Groups[2].Value.Trim(),
                    Language: numberedMatch.Groups[1].Value));
                continue;
            }

            // Detect GFM Markdown tables: header row with '|' followed by separator row (e.g. | --- | --- |).
            if (trimmedStart.Contains('|') &&
                i + 1 < lines.Length &&
                IsTableSeparatorRow(lines[i + 1]))
            {
                FlushTextBuffers();
                var tableLines = new List<string> { trimmedStart, lines[i + 1].Trim() };
                i += 2;
                while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]) && lines[i].Contains('|'))
                {
                    tableLines.Add(lines[i].Trim());
                    i++;
                }

                i--;
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Table, string.Join('\n', tableLines)));
                continue;
            }

            FlushQuote();
            if (paragraphBuffer.Length > 0)
            {
                paragraphBuffer.Append('\n');
            }

            paragraphBuffer.Append(line);
        }

        if (inCodeFence)
        {
            blocks.Add(new MarkdownBlock(
                MarkdownBlockKind.CodeBlock,
                codeBuffer.ToString().TrimEnd('\n'),
                codeLang));
        }
        else
        {
            FlushTextBuffers();
        }

        return blocks;
    }

    public static FlowDocument CreateConversationDocument(BarThemePalette palette) => new()
    {
        FontFamily = BodyFont,
        FontSize = 13.5,
        Foreground = palette.TextForeground,
        PagePadding = new Thickness(0),
        TextAlignment = TextAlignment.Left
    };

    public static FlowDocument BuildConversationDocument(
        IReadOnlyList<ConversationTurn> turns,
        BarThemePalette palette,
        Action<string>? onCopyCode = null,
        Color? providerAccent = null)
    {
        FlowDocument doc = CreateConversationDocument(palette);
        for (int t = 0; t < turns.Count; t++)
        {
            AppendTurnToDocument(doc, turns[t], t, palette, onCopyCode, providerAccent);
        }

        return doc;
    }

    public static void AppendTurnToDocument(
        FlowDocument doc,
        ConversationTurn turn,
        int turnIndex,
        BarThemePalette palette,
        Action<string>? onCopyCode = null,
        Color? providerAccent = null)
    {
        Brush userBubbleBg = palette.PopupChipBackground;
        Brush userBubbleBorder = palette.PopupChipBorder;
        if (providerAccent is Color accent)
        {
            var bg = new SolidColorBrush(Color.FromArgb((byte)(palette.IsDark ? 0x26 : 0x16), accent.R, accent.G, accent.B));
            bg.Freeze();
            var border = new SolidColorBrush(Color.FromArgb((byte)(palette.IsDark ? 0x42 : 0x34), accent.R, accent.G, accent.B));
            border.Freeze();
            userBubbleBg = bg;
            userBubbleBorder = border;
        }

        if (!string.IsNullOrWhiteSpace(turn.UserPrompt))
        {
            var bubbleBorder = new Border
            {
                Background = userBubbleBg,
                BorderBrush = userBubbleBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14, 14, 4, 14),
                Padding = new Thickness(12, 7, 12, 7),
                HorizontalAlignment = HorizontalAlignment.Right,
                MaxWidth = 316,
                Margin = new Thickness(40, turnIndex == 0 ? 2 : 14, 0, 8),
                Child = new TextBlock
                {
                    Text = turn.UserPrompt,
                    Foreground = palette.TextForeground,
                    FontFamily = BodyFont,
                    FontSize = 13.0,
                    LineHeight = 19,
                    TextWrapping = TextWrapping.Wrap
                }
            };

            var rowContainer = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            rowContainer.Children.Add(bubbleBorder);
            doc.Blocks.Add(new BlockUIContainer(rowContainer) { Margin = new Thickness(0) });
        }

        AppendMarkdownBlocks(doc, turn.AssistantMarkdown, palette, onCopyCode);
    }

    private static void AppendMarkdownBlocks(
        FlowDocument doc,
        string? markdown,
        BarThemePalette palette,
        Action<string>? onCopyCode)
    {
        IReadOnlyList<MarkdownBlock> blocks = ParseBlocks(markdown);
        foreach (MarkdownBlock block in blocks)
        {
            switch (block.Kind)
            {
                case MarkdownBlockKind.Heading:
                {
                    double size = block.HeadingLevel switch
                    {
                        1 => 16.0,
                        2 => 14.8,
                        _ => 13.8
                    };
                    var para = new Paragraph
                    {
                        FontSize = size,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = palette.TextForeground,
                        Margin = new Thickness(0, 8, 0, 4),
                        LineHeight = size + 6
                    };
                    AppendInlines(para.Inlines, block.Content, palette);
                    doc.Blocks.Add(para);
                    break;
                }

                case MarkdownBlockKind.BulletListItem:
                {
                    var para = new Paragraph
                    {
                        Margin = new Thickness(12, 2, 0, 2),
                        TextIndent = -10,
                        LineHeight = 20
                    };
                    para.Inlines.Add(new Run("• ") { Foreground = palette.PopupAccentBrush, FontWeight = FontWeights.Bold });
                    AppendInlines(para.Inlines, block.Content, palette);
                    doc.Blocks.Add(para);
                    break;
                }

                case MarkdownBlockKind.NumberedListItem:
                {
                    var para = new Paragraph
                    {
                        Margin = new Thickness(16, 2, 0, 2),
                        TextIndent = -14,
                        LineHeight = 20
                    };
                    para.Inlines.Add(new Run($"{block.Language}. ") { Foreground = palette.PopupAccentBrush, FontWeight = FontWeights.SemiBold });
                    AppendInlines(para.Inlines, block.Content, palette);
                    doc.Blocks.Add(para);
                    break;
                }

                case MarkdownBlockKind.Blockquote:
                {
                    var quoteText = new TextBlock
                    {
                        FontFamily = BodyFont,
                        FontSize = 13.0,
                        FontStyle = FontStyles.Italic,
                        Foreground = palette.PopupSecondaryText,
                        TextWrapping = TextWrapping.Wrap
                    };
                    AppendInlines(quoteText.Inlines, block.Content, palette);

                    var quoteBorder = new Border
                    {
                        BorderBrush = palette.PopupAccentBrush,
                        BorderThickness = new Thickness(3, 0, 0, 0),
                        Background = palette.PopupChipBackground,
                        CornerRadius = new CornerRadius(0, 6, 6, 0),
                        Padding = new Thickness(9, 5, 8, 5),
                        Margin = new Thickness(0, 4, 0, 6),
                        Child = quoteText
                    };
                    doc.Blocks.Add(new BlockUIContainer(quoteBorder) { Margin = new Thickness(0) });
                    break;
                }

                case MarkdownBlockKind.HorizontalRule:
                {
                    var rule = new Border
                    {
                        Height = 1,
                        Background = palette.PopupDivider,
                        Margin = new Thickness(0, 6, 0, 6)
                    };
                    doc.Blocks.Add(new BlockUIContainer(rule) { Margin = new Thickness(0) });
                    break;
                }

                case MarkdownBlockKind.Table:
                {
                    doc.Blocks.Add(BuildTableContainer(block.Content, palette));
                    break;
                }

                case MarkdownBlockKind.CodeBlock:
                {
                    doc.Blocks.Add(BuildCodeBlockContainer(block.Content, block.Language, palette, onCopyCode));
                    break;
                }

                default:
                {
                    var para = new Paragraph
                    {
                        Margin = new Thickness(0, 2, 0, 6),
                        LineHeight = 20
                    };
                    AppendInlines(para.Inlines, block.Content, palette);
                    doc.Blocks.Add(para);
                    break;
                }
            }
        }
    }

    private static BlockUIContainer BuildTableContainer(string rawTable, BarThemePalette palette)
    {
        string[] lines = rawTable.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2)
        {
            return new BlockUIContainer(new TextBlock { Text = rawTable, Foreground = palette.TextForeground });
        }

        string[] headers = SplitTableCells(lines[0]);
        int colCount = Math.Max(1, headers.Length);
        var bodyRows = new List<string[]>();
        for (int r = 2; r < lines.Length; r++)
        {
            bodyRows.Add(SplitTableCells(lines[r]));
        }

        var grid = new Grid();
        for (int c = 0; c < colCount; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int r = 0; r < bodyRows.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (int c = 0; c < colCount; c++)
        {
            string cellText = c < headers.Length ? headers[c] : string.Empty;
            var tb = new TextBlock
            {
                FontFamily = BodyFont,
                FontSize = 12.2,
                FontWeight = FontWeights.SemiBold,
                Foreground = palette.TextForeground,
                TextWrapping = TextWrapping.Wrap
            };
            AppendInlines(tb.Inlines, cellText, palette);

            var cell = new Border
            {
                Background = palette.PopupChipBackground,
                BorderBrush = palette.PopupDivider,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(8, 5, 8, 5),
                Child = tb
            };
            Grid.SetRow(cell, 0);
            Grid.SetColumn(cell, c);
            grid.Children.Add(cell);
        }

        for (int r = 0; r < bodyRows.Count; r++)
        {
            string[] rowCells = bodyRows[r];
            bool isLast = r == bodyRows.Count - 1;
            for (int c = 0; c < colCount; c++)
            {
                string cellText = c < rowCells.Length ? rowCells[c] : string.Empty;
                var tb = new TextBlock
                {
                    FontFamily = BodyFont,
                    FontSize = 12.2,
                    Foreground = palette.TextForeground,
                    TextWrapping = TextWrapping.Wrap
                };
                AppendInlines(tb.Inlines, cellText, palette);

                var cell = new Border
                {
                    BorderBrush = palette.PopupDivider,
                    BorderThickness = isLast ? new Thickness(0) : new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(8, 5, 8, 5),
                    Child = tb
                };
                Grid.SetRow(cell, r + 1);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }

        var outer = new Border
        {
            Background = palette.PopupCodeBackground,
            BorderBrush = palette.PopupCodeBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 4, 0, 8),
            ClipToBounds = true,
            Child = grid
        };

        return new BlockUIContainer(outer) { Margin = new Thickness(0) };
    }

    private static bool IsTableSeparatorRow(string line)
    {
        string trimmed = line.Trim();
        if (!trimmed.Contains('|') || !trimmed.Contains('-'))
        {
            return false;
        }

        string[] cells = SplitTableCells(trimmed);
        if (cells.Length == 0)
        {
            return false;
        }

        foreach (string cell in cells)
        {
            string c = cell.Trim();
            if (c.Length == 0 || !TableSeparatorCellRegex().IsMatch(c))
            {
                return false;
            }
        }

        return true;
    }

    private static string[] SplitTableCells(string row)
    {
        string trimmed = row.Trim();
        if (trimmed.StartsWith('|')) trimmed = trimmed[1..];
        if (trimmed.EndsWith('|')) trimmed = trimmed[..^1];
        return trimmed.Split('|').Select(static s => s.Trim()).ToArray();
    }

    private static BlockUIContainer BuildCodeBlockContainer(
        string code,
        string? language,
        BarThemePalette palette,
        Action<string>? onCopyCode)
    {
        var headerGrid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var langLabel = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(language) ? "kod" : language,
            Foreground = palette.PopupMutedText,
            FontFamily = MonoFont,
            FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(langLabel, 0);

        var copyBtn = new Button
        {
            Content = "Kopyala",
            FontFamily = BodyFont,
            FontSize = 10.5,
            Padding = new Thickness(7, 2, 7, 2),
            Foreground = palette.PopupSecondaryText,
            Background = palette.PopupButtonBackground,
            BorderBrush = palette.PopupCodeBorder,
            BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand,
            Focusable = false,
            Template = BuildFlatButtonTemplate(palette.PopupButtonHoverBackground)
        };
        copyBtn.Click += (_, _) =>
        {
            try
            {
                if (onCopyCode is not null)
                {
                    onCopyCode(code);
                }
                else
                {
                    Clipboard.SetText(code);
                }

                copyBtn.Content = "Kopyalandı ✓";
                var resetTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
                resetTimer.Tick += (_, _) =>
                {
                    resetTimer.Stop();
                    if (copyBtn.IsLoaded)
                    {
                        copyBtn.Content = "Kopyala";
                    }
                };
                resetTimer.Start();
            }
            catch
            {
                // Ignore transient clipboard locks.
            }
        };
        Grid.SetColumn(copyBtn, 1);

        headerGrid.Children.Add(langLabel);
        headerGrid.Children.Add(copyBtn);

        var codeBox = new TextBox
        {
            Text = code,
            IsReadOnly = true,
            IsReadOnlyCaretVisible = false,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = palette.TextForeground,
            FontFamily = MonoFont,
            FontSize = 12.0,
            TextWrapping = TextWrapping.NoWrap,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0)
        };

        var stack = new StackPanel();
        stack.Children.Add(headerGrid);
        stack.Children.Add(codeBox);

        var border = new Border
        {
            Background = palette.PopupCodeBackground,
            BorderBrush = palette.PopupCodeBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 7, 10, 8),
            Margin = new Thickness(0, 4, 0, 8),
            Child = stack
        };

        return new BlockUIContainer(border) { Margin = new Thickness(0) };
    }

    private static ControlTemplate BuildFlatButtonTemplate(Brush hoverBackground)
    {
        var template = new ControlTemplate(typeof(Button));
        var borderFactory = new FrameworkElementFactory(typeof(Border), "BtnBorder");
        borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
        borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
        borderFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        borderFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));

        var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        contentFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        contentFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(contentFactory);

        template.VisualTree = borderFactory;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, hoverBackground, "BtnBorder"));
        template.Triggers.Add(hoverTrigger);

        return template;
    }

    private static void AppendInlines(InlineCollection inlines, string text, BarThemePalette palette)
    {
        int lastIndex = 0;
        foreach (Match match in InlineTokenRegex().Matches(text))
        {
            if (match.Index > lastIndex)
            {
                inlines.Add(new Run(text[lastIndex..match.Index]));
            }

            if (match.Groups["code"].Success)
            {
                inlines.Add(new Run($" {match.Groups["code"].Value} ")
                {
                    FontFamily = MonoFont,
                    FontSize = 12.3,
                    Background = palette.PopupCodeBackground,
                    Foreground = palette.PopupAccentBrush
                });
            }
            else if (match.Groups["strike"].Success)
            {
                inlines.Add(new Run(match.Groups["strike"].Value)
                {
                    TextDecorations = TextDecorations.Strikethrough,
                    Foreground = palette.PopupMutedText
                });
            }
            else if (match.Groups["bold"].Success || match.Groups["bold2"].Success)
            {
                string boldText = match.Groups["bold"].Success
                    ? match.Groups["bold"].Value
                    : match.Groups["bold2"].Value;
                inlines.Add(new Run(boldText) { FontWeight = FontWeights.SemiBold });
            }
            else if (match.Groups["italic"].Success || match.Groups["italic2"].Success)
            {
                string italicText = match.Groups["italic"].Success
                    ? match.Groups["italic"].Value
                    : match.Groups["italic2"].Value;
                inlines.Add(new Run(italicText) { FontStyle = FontStyles.Italic });
            }
            else if (match.Groups["linkText"].Success && match.Groups["linkUrl"].Success)
            {
                string url = match.Groups["linkUrl"].Value;
                if (Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) &&
                    (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                {
                    var link = new Hyperlink(new Run(match.Groups["linkText"].Value))
                    {
                        NavigateUri = uri,
                        Foreground = palette.PopupAccentBrush
                    };
                    link.RequestNavigate += (_, e) =>
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
                        }
                        catch
                        {
                            // Ignore browser launch errors.
                        }
                    };
                    inlines.Add(link);
                }
                else
                {
                    inlines.Add(new Run(match.Groups["linkText"].Value));
                }
            }

            lastIndex = match.Index + match.Length;
        }

        if (lastIndex < text.Length)
        {
            inlines.Add(new Run(text[lastIndex..]));
        }
    }

    [GeneratedRegex(@"^(#{1,6})\s+(.+)$")]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"^:?-+:?$")]
    private static partial Regex TableSeparatorCellRegex();

    [GeneratedRegex(@"^([-*_]){3,}\s*$")]
    private static partial Regex HorizontalRuleRegex();

    [GeneratedRegex(@"^>\s?(.*)$")]
    private static partial Regex BlockquoteRegex();

    [GeneratedRegex(@"^[-*•]\s+(.+)$")]
    private static partial Regex BulletRegex();

    [GeneratedRegex(@"^(\d{1,3})[.)]\s+(.+)$")]
    private static partial Regex NumberedRegex();

    [GeneratedRegex(@"`(?<code>[^`\n]+)`|~~(?<strike>[^~\n]+)~~|\*\*(?<bold>[^*\n]+)\*\*|__(?<bold2>[^_\n]+)__|\*(?<italic>[^*\n]+)\*|(?<!\w)_(?<italic2>[^_\n]+)_(?!\w)|\[(?<linkText>[^\]\n]+)\]\((?<linkUrl>https?://[^\s)\n]+)\)")]
    private static partial Regex InlineTokenRegex();
}
