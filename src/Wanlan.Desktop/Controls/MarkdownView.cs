using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Wanlan.Desktop.Controls;

/// <summary>
/// 流式 Markdown 渲染控件：Markdown 属性变化时把文本解析成 FlowDocument 并在只读 RichTextBox 中渲染，
/// 支持跨段落鼠标选择与复制（Ctrl+C / 右键复制）。通过节流合并流式增量，避免每个 token 都重建一次视觉树；
/// 未闭合的代码围栏按到结尾渲染，兼容半截输出。
/// </summary>
internal sealed class MarkdownView : ContentControl
{
    public static readonly DependencyProperty MarkdownProperty = DependencyProperty.Register(
        nameof(Markdown),
        typeof(string),
        typeof(MarkdownView),
        new PropertyMetadata(string.Empty, (d, _) => ((MarkdownView)d).ScheduleRebuild()));

    private static readonly Regex HeadingRegex = new(@"^(#{1,6})\s+(.*?)\s*#*\s*$", RegexOptions.Compiled);
    private static readonly Regex RuleRegex = new(@"^(?:[-*_]\s*){3,}$", RegexOptions.Compiled);
    private static readonly Regex ListRegex = new(@"^(\s*)([-*+]|\d+[.)])\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex TableSeparatorRegex = new(@"^\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)*\|?$", RegexOptions.Compiled);

    private readonly DispatcherTimer _throttle;
    private readonly RichTextBox _box;
    private bool _pending;

    public MarkdownView()
    {
        IsTabStop = false;
        Focusable = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        FontSize = 13.5;
        if (Application.Current?.TryFindResource("UiFont") is FontFamily font)
        {
            FontFamily = font;
        }

        SetResourceReference(ForegroundProperty, "TextPrimaryBrush");

        _box = new RichTextBox
        {
            IsReadOnly = true,
            IsReadOnlyCaretVisible = false,
            IsDocumentEnabled = true,
            IsUndoEnabled = false,
            IsTabStop = false,
            IsInactiveSelectionHighlightEnabled = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
            Margin = new Thickness(0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            FocusVisualStyle = null,
        };
        _box.SetResourceReference(TextBoxBase.SelectionBrushProperty, "SelectionBrush");
        _box.Document = CreateDocument();
        Content = _box;

        _throttle = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(40),
        };
        _throttle.Tick += (_, _) => Flush();
    }

    public string Markdown
    {
        get => (string)GetValue(MarkdownProperty);
        set => SetValue(MarkdownProperty, value);
    }

    private void ScheduleRebuild()
    {
        _pending = true;
        if (!_throttle.IsEnabled)
        {
            _throttle.Start();
        }
    }

    private void Flush()
    {
        _throttle.Stop();
        if (!_pending)
        {
            return;
        }

        _pending = false;
        Rebuild();
    }

    private FlowDocument CreateDocument() => new()
    {
        PagePadding = new Thickness(0),
        FontFamily = FontFamily,
        FontSize = FontSize,
        Foreground = Foreground,
        // RichTextBox 单列排版，给一个大于可视宽度的列宽避免自动分栏
        ColumnWidth = 10000,
    };

    private void Rebuild()
    {
        var doc = CreateDocument();
        foreach (var block in ParseBlocks(Markdown ?? string.Empty))
        {
            if (RenderBlock(block) is { } rendered)
            {
                doc.Blocks.Add(rendered);
            }
        }

        _box.Document = doc;
    }

    // ===== 块级解析 =====

    private static List<MdBlock> ParseBlocks(string markdown)
    {
        var blocks = new List<MdBlock>();
        var lines = markdown.ReplaceLineEndings("\n").Split('\n');
        var i = 0;

        while (i < lines.Length)
        {
            var line = lines[i];
            var trimmed = line.Trim();

            if (trimmed.Length == 0)
            {
                i++;
                continue;
            }

            // 代码块：未闭合时按到结尾渲染，流式输出里也能看到半截代码
            if (IsFence(trimmed))
            {
                var fence = trimmed[..3];
                var language = trimmed[3..].Trim();
                var code = new List<string>();
                i++;
                while (i < lines.Length && !lines[i].TrimStart().StartsWith(fence, StringComparison.Ordinal))
                {
                    code.Add(lines[i]);
                    i++;
                }

                if (i < lines.Length)
                {
                    i++;
                }

                blocks.Add(new MdCode(language, string.Join('\n', code)));
                continue;
            }

            var heading = HeadingRegex.Match(trimmed);
            if (heading.Success)
            {
                blocks.Add(new MdHeading(heading.Groups[1].Value.Length, heading.Groups[2].Value));
                i++;
                continue;
            }

            if (RuleRegex.IsMatch(trimmed))
            {
                blocks.Add(new MdRule());
                i++;
                continue;
            }

            if (trimmed.Contains('|') && i + 1 < lines.Length && TableSeparatorRegex.IsMatch(lines[i + 1].Trim()))
            {
                var header = SplitRow(trimmed);
                i += 2;
                var rows = new List<IReadOnlyList<string>>();
                while (i < lines.Length && lines[i].Trim().Contains('|'))
                {
                    rows.Add(SplitRow(lines[i].Trim()));
                    i++;
                }

                blocks.Add(new MdTable(header, rows));
                continue;
            }

            if (trimmed.StartsWith('>'))
            {
                var quoted = new List<string>();
                while (i < lines.Length && lines[i].TrimStart().StartsWith('>'))
                {
                    var quote = lines[i].TrimStart()[1..];
                    quoted.Add(quote.StartsWith(' ') ? quote[1..] : quote);
                    i++;
                }

                blocks.Add(new MdQuote(string.Join('\n', quoted).Trim()));
                continue;
            }

            var list = ListRegex.Match(line);
            if (list.Success)
            {
                var indent = list.Groups[1].Value.Replace("\t", "    ").Length;
                var level = Math.Min(3, indent / 2);
                var rawMarker = list.Groups[2].Value;
                var marker = char.IsDigit(rawMarker[0]) ? rawMarker : "•";
                var itemText = list.Groups[3].Value.Trim();

                // 任务列表：- [ ] / - [x]
                if (marker == "•" && itemText.Length >= 4 && itemText[0] == '[' && itemText[2] == ']' &&
                    itemText[3] == ' ')
                {
                    marker = itemText[1] is 'x' or 'X' ? "☑" : "☐";
                    itemText = itemText[4..].Trim();
                }

                var content = new StringBuilder(itemText);

                i++;
                while (i < lines.Length)
                {
                    var next = lines[i];
                    var nextTrimmed = next.Trim();
                    var nextIndent = next.Length - next.TrimStart().Length;
                    if (nextTrimmed.Length == 0 || nextIndent <= indent || ListRegex.IsMatch(next) ||
                        IsFence(nextTrimmed) || HeadingRegex.IsMatch(nextTrimmed))
                    {
                        break;
                    }

                    content.Append('\n').Append(nextTrimmed);
                    i++;
                }

                blocks.Add(new MdListItem(level, marker, content.ToString()));
                continue;
            }

            var paragraph = new List<string> { trimmed };
            i++;
            while (i < lines.Length)
            {
                var next = lines[i];
                var nextTrimmed = next.Trim();
                if (nextTrimmed.Length == 0 || IsFence(nextTrimmed) || HeadingRegex.IsMatch(nextTrimmed) ||
                    RuleRegex.IsMatch(nextTrimmed) || ListRegex.IsMatch(next) || nextTrimmed.StartsWith('>') ||
                    (nextTrimmed.Contains('|') && i + 1 < lines.Length &&
                     TableSeparatorRegex.IsMatch(lines[i + 1].Trim())))
                {
                    break;
                }

                paragraph.Add(nextTrimmed);
                i++;
            }

            blocks.Add(new MdParagraph(string.Join('\n', paragraph)));
        }

        return blocks;
    }

    private static bool IsFence(string trimmed) =>
        trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal);

    private static IReadOnlyList<string> SplitRow(string line)
    {
        var content = line.Trim();
        if (content.StartsWith('|'))
        {
            content = content[1..];
        }

        if (content.EndsWith('|'))
        {
            content = content[..^1];
        }

        return content.Split('|').Select(cell => cell.Trim()).ToList();
    }

    // ===== 块级渲染 =====

    private System.Windows.Documents.Block? RenderBlock(MdBlock block)
    {
        switch (block)
        {
            case MdHeading heading:
                {
                    var text = new Paragraph
                    {
                        FontSize = FontSize + heading.Level switch
                        {
                            1 => 5.5,
                            2 => 3,
                            3 => 1.5,
                            _ => 0,
                        },
                        FontWeight = FontWeights.SemiBold,
                        Margin = new Thickness(0, heading.Level == 1 ? 10 : 8, 0, 4),
                    };
                    text.LineHeight = Math.Round(text.FontSize * 1.5);
                    AddInlines(text.Inlines, heading.Text);
                    return text;
                }

            case MdParagraph paragraph:
                {
                    var text = new Paragraph
                    {
                        Margin = new Thickness(0, 2, 0, 7),
                        LineHeight = Math.Round(FontSize * 1.56),
                    };
                    AddInlines(text.Inlines, paragraph.Text);
                    return text;
                }

            case MdCode code:
                {
                    var text = new Paragraph
                    {
                        FontFamily = CodeFontFamily,
                        FontSize = 12.5,
                        Background = Res("CodeBgBrush"),
                        BorderBrush = Res("LineBrush"),
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(12, 10, 12, 10),
                        Margin = new Thickness(0, 4, 0, 8),
                        LineHeight = 19,
                    };

                    if (!string.IsNullOrWhiteSpace(code.Language))
                    {
                        text.Inlines.Add(new Run(code.Language)
                        {
                            FontFamily = FontFamily,
                            FontSize = 11,
                            Foreground = Res("TextMutedBrush"),
                        });
                        text.Inlines.Add(new LineBreak());
                    }

                    if (code.Code.Length > 0)
                    {
                        var codeLines = code.Code.Split('\n');
                        for (var index = 0; index < codeLines.Length; index++)
                        {
                            if (index > 0)
                            {
                                text.Inlines.Add(new LineBreak());
                            }

                            text.Inlines.Add(new Run(codeLines[index]) { Foreground = Res("TextPrimaryBrush") });
                        }
                    }

                    return text;
                }

            case MdListItem item:
                {
                    var left = 4 + item.Level * 16;
                    var text = new Paragraph
                    {
                        Margin = new Thickness(left + 18, 1, 0, 2),
                        TextIndent = -18,
                        LineHeight = Math.Round(FontSize * 1.56),
                    };
                    text.Inlines.Add(new Run(item.Marker + " ")
                    {
                        Foreground = Res("TextSecondaryBrush"),
                    });
                    AddInlines(text.Inlines, item.Text);
                    return text;
                }

            case MdQuote quote:
                {
                    var text = new Paragraph
                    {
                        Foreground = Res("TextSecondaryBrush"),
                        BorderBrush = Res("LineStrongBrush"),
                        BorderThickness = new Thickness(2, 0, 0, 0),
                        Padding = new Thickness(10, 1, 0, 1),
                        Margin = new Thickness(0, 3, 0, 7),
                    };
                    text.LineHeight = Math.Round(FontSize * 1.56);
                    AddInlines(text.Inlines, quote.Text);
                    return text;
                }

            case MdRule:
                return new BlockUIContainer(new Border
                {
                    Height = 1,
                    Background = Res("LineBrush"),
                    Margin = new Thickness(0, 8, 0, 8),
                    SnapsToDevicePixels = true,
                });

            case MdTable table:
                return RenderTable(table);

            default:
                return null;
        }
    }

    private Table RenderTable(MdTable table)
    {
        var columns = Math.Max(1, table.Header.Count);
        var flow = new Table
        {
            CellSpacing = 0,
            Margin = new Thickness(0, 4, 0, 8),
        };

        for (var c = 0; c < columns; c++)
        {
            flow.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        }

        var group = new TableRowGroup();
        flow.RowGroups.Add(group);

        void AddRow(IReadOnlyList<string> cells, bool isHeader)
        {
            var row = new TableRow();
            group.Rows.Add(row);
            for (var c = 0; c < columns; c++)
            {
                var text = new Paragraph
                {
                    FontSize = FontSize - 1,
                    Margin = new Thickness(0),
                    LineHeight = Math.Round((FontSize - 1) * 1.5),
                };
                if (isHeader)
                {
                    text.FontWeight = FontWeights.SemiBold;
                }

                AddInlines(text.Inlines, c < cells.Count ? cells[c] : string.Empty);

                var cell = new TableCell(text)
                {
                    Background = isHeader ? Res("CodeBgBrush") : Brushes.Transparent,
                    BorderBrush = Res("LineBrush"),
                    BorderThickness = new Thickness(c == 0 ? 1 : 0, isHeader ? 1 : 0, 1, 1),
                    Padding = new Thickness(9, 5, 9, 5),
                };
                row.Cells.Add(cell);
            }
        }

        AddRow(table.Header, isHeader: true);
        foreach (var cells in table.Rows)
        {
            AddRow(cells, isHeader: false);
        }

        return flow;
    }

    // ===== 行内解析 =====

    private void AddInlines(InlineCollection target, string text)
    {
        var buffer = new StringBuilder();
        var i = 0;

        void Flush()
        {
            if (buffer.Length == 0)
            {
                return;
            }

            target.Add(new Run(buffer.ToString()));
            buffer.Clear();
        }

        while (i < text.Length)
        {
            var c = text[i];

            if (c == '\\' && i + 1 < text.Length && "\\`*_{}[]()#+-.!~|>".Contains(text[i + 1]))
            {
                buffer.Append(text[i + 1]);
                i += 2;
                continue;
            }

            if (c == '`')
            {
                var ticks = 0;
                while (i + ticks < text.Length && text[i + ticks] == '`')
                {
                    ticks++;
                }

                var fence = new string('`', ticks);
                var end = text.IndexOf(fence, i + ticks, StringComparison.Ordinal);
                if (end > i + ticks)
                {
                    Flush();
                    var code = text[(i + ticks)..end];
                    target.Add(new Run(ticks > 1 ? code.Trim() : code)
                    {
                        FontFamily = CodeFontFamily,
                        FontSize = Math.Max(10.5, FontSize - 1.2),
                        Background = Res("CodeBgBrush"),
                    });
                    i = end + ticks;
                    continue;
                }

                buffer.Append(fence);
                i += ticks;
                continue;
            }

            if (c == '~' && i + 1 < text.Length && text[i + 1] == '~')
            {
                var end = FindDelimiter(text, i + 2, "~~");
                if (end > i + 2)
                {
                    Flush();
                    target.Add(new Run(text[(i + 2)..end])
                    {
                        TextDecorations = TextDecorations.Strikethrough,
                    });
                    i = end + 2;
                    continue;
                }
            }

            if (c == '*')
            {
                if (i + 1 < text.Length && text[i + 1] == '*')
                {
                    var end = FindDelimiter(text, i + 2, "**");
                    if (end > i + 2)
                    {
                        Flush();
                        var bold = new Bold();
                        AddInlines(bold.Inlines, text[(i + 2)..end]);
                        target.Add(bold);
                        i = end + 2;
                        continue;
                    }
                }

                var italicEnd = FindSingleDelimiter(text, i + 1, '*');
                if (italicEnd > i + 1)
                {
                    Flush();
                    var italic = new Italic();
                    AddInlines(italic.Inlines, text[(i + 1)..italicEnd]);
                    target.Add(italic);
                    i = italicEnd + 1;
                    continue;
                }
            }

            if (c == '_' && IsWordBoundary(text, i - 1))
            {
                if (i + 1 < text.Length && text[i + 1] == '_')
                {
                    var end = FindDelimiter(text, i + 2, "__");
                    if (end > i + 2 && IsWordBoundary(text, end + 2))
                    {
                        Flush();
                        var bold = new Bold();
                        AddInlines(bold.Inlines, text[(i + 2)..end]);
                        target.Add(bold);
                        i = end + 2;
                        continue;
                    }
                }

                var italicEnd = FindSingleDelimiter(text, i + 1, '_');
                if (italicEnd > i + 1 && IsWordBoundary(text, italicEnd + 1))
                {
                    Flush();
                    var italic = new Italic();
                    AddInlines(italic.Inlines, text[(i + 1)..italicEnd]);
                    target.Add(italic);
                    i = italicEnd + 1;
                    continue;
                }
            }

            if (c == '[' && TryAddLink(target, text, ref i, Flush))
            {
                continue;
            }

            buffer.Append(c);
            i++;
        }

        Flush();
    }

    private bool TryAddLink(InlineCollection target, string text, ref int i, Action flush)
    {
        var close = text.IndexOf(']', i + 1);
        if (close < 0 || close + 1 >= text.Length || text[close + 1] != '(')
        {
            return false;
        }

        var paren = text.IndexOf(')', close + 2);
        if (paren < 0)
        {
            return false;
        }

        var label = text[(i + 1)..close];
        var url = text[(close + 2)..paren].Trim();
        if (label.Length == 0 || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeMailto))
        {
            return false;
        }

        flush();
        var link = new Hyperlink(new Run(label))
        {
            NavigateUri = uri,
            Foreground = Res("AccentColorBrush"),
            TextDecorations = null,
            Cursor = Cursors.Hand,
        };
        link.RequestNavigate += (_, e) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch
            {
                // 打不开链接时忽略
            }

            e.Handled = true;
        };
        target.Add(link);
        i = paren + 1;
        return true;
    }

    /// <summary>查找闭合定界符：前面不能是空白，且不能与相邻字符拼成更长的定界符。</summary>
    private static int FindDelimiter(string text, int start, string delimiter)
    {
        var index = start;
        while (true)
        {
            var found = text.IndexOf(delimiter, index, StringComparison.Ordinal);
            if (found < 0)
            {
                return -1;
            }

            if (found > start && !char.IsWhiteSpace(text[found - 1]) &&
                (found + delimiter.Length >= text.Length || text[found + delimiter.Length] != delimiter[0]))
            {
                return found;
            }

            index = found + 1;
        }
    }

    private static int FindSingleDelimiter(string text, int start, char delimiter)
    {
        if (start >= text.Length || char.IsWhiteSpace(text[start]))
        {
            return -1;
        }

        for (var i = start; i < text.Length; i++)
        {
            if (text[i] != delimiter)
            {
                continue;
            }

            if (i > start && !char.IsWhiteSpace(text[i - 1]) &&
                (i + 1 >= text.Length || text[i + 1] != delimiter))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsWordBoundary(string text, int index) =>
        index < 0 || index >= text.Length || !char.IsLetterOrDigit(text[index]);

    // ===== 资源 =====

    private static Brush Res(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.Black;

    private static FontFamily CodeFontFamily =>
        Application.Current?.TryFindResource("CodeFont") as FontFamily ?? new FontFamily("Consolas");

    // ===== 块模型 =====

    private abstract record MdBlock;

    private sealed record MdHeading(int Level, string Text) : MdBlock;

    private sealed record MdParagraph(string Text) : MdBlock;

    private sealed record MdCode(string Language, string Code) : MdBlock;

    private sealed record MdListItem(int Level, string Marker, string Text) : MdBlock;

    private sealed record MdQuote(string Text) : MdBlock;

    private sealed record MdRule : MdBlock;

    private sealed record MdTable(IReadOnlyList<string> Header, IReadOnlyList<IReadOnlyList<string>> Rows) : MdBlock;
}
