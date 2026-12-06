using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

// A deliberately small Markdown reader for model output. It supports the block and
// inline forms the assistant actually produces (headings, lists, quotes, fenced code,
// bold, inline code, citations) instead of pretending to be a full CommonMark parser.
internal static class AgentMarkdown
{
    public static UIElement Render(string text, double size, Brush ink, Brush muted, Brush accent, Brush line, Brush codeSurface)
    {
        var panel = new StackPanel();
        if (String.IsNullOrWhiteSpace(text)) return panel;
        string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        int index = 0;
        while (index < lines.Length)
        {
            string source = lines[index];
            string trimmed = source.Trim();
            if (trimmed.Length == 0) { index++; continue; }

            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                var code = new List<string>();
                index++;
                while (index < lines.Length && !lines[index].TrimStart().StartsWith("```", StringComparison.Ordinal))
                    code.Add(lines[index++]);
                if (index < lines.Length) index++;
                panel.Children.Add(CodeBlock(String.Join("\n", code), size, ink, line, codeSurface));
                continue;
            }

            int level;
            string heading;
            if (TryHeading(trimmed, out level, out heading))
            {
                var block = Body(heading, size + (level == 1 ? 4 : level == 2 ? 2 : 0.5), ink, accent,
                    level == 1 ? size + 10 : size + 6);
                block.FontWeight = level <= 2 ? FontWeights.SemiBold : FontWeights.Bold;
                block.Margin = new Thickness(0, index == 0 ? 0 : 10, 0, 6);
                panel.Children.Add(block);
                index++;
                continue;
            }

            if (IsRule(trimmed))
            {
                panel.Children.Add(new Border { Height = 1, Background = line, Margin = new Thickness(0, 10, 0, 10) });
                index++;
                continue;
            }

            if (trimmed.StartsWith(">", StringComparison.Ordinal))
            {
                var quote = new List<string>();
                while (index < lines.Length && lines[index].TrimStart().StartsWith(">", StringComparison.Ordinal))
                    quote.Add(lines[index++].TrimStart().TrimStart('>').TrimStart());
                var body = Body(String.Join("\n", quote), size, muted, accent, size + 6);
                var border = new Border
                {
                    BorderBrush = accent, BorderThickness = new Thickness(2, 0, 0, 0),
                    Padding = new Thickness(10, 1, 0, 1), Margin = new Thickness(0, 7, 0, 7), Child = body
                };
                panel.Children.Add(border);
                continue;
            }

            if (IsListItem(trimmed))
            {
                var items = new StackPanel { Margin = new Thickness(2, 2, 0, 6) };
                while (index < lines.Length && IsListItem(lines[index].Trim()))
                {
                    items.Children.Add(ListRow(lines[index].Trim(), size, ink, muted, accent));
                    index++;
                }
                panel.Children.Add(items);
                continue;
            }

            var paragraph = new List<string>();
            while (index < lines.Length && !IsBlockStart(lines[index]))
                paragraph.Add(lines[index++].Trim());
            var textBlock = Body(String.Join("\n", paragraph), size, ink, accent, size + 8);
            textBlock.Margin = new Thickness(0, 0, 0, 7);
            panel.Children.Add(textBlock);
        }
        return panel;
    }

    private static bool IsBlockStart(string line)
    {
        string trimmed = line.Trim();
        if (trimmed.Length == 0) return true;
        if (trimmed.StartsWith("```", StringComparison.Ordinal)) return true;
        if (trimmed.StartsWith(">", StringComparison.Ordinal)) return true;
        if (IsListItem(trimmed)) return true;
        if (IsRule(trimmed)) return true;
        int level;
        string heading;
        return TryHeading(trimmed, out level, out heading);
    }

    private static bool TryHeading(string line, out int level, out string heading)
    {
        level = 0;
        heading = null;
        Match match = Regex.Match(line, @"^(#{1,4})\s+(.+)$");
        if (!match.Success) return false;
        level = match.Groups[1].Value.Length;
        heading = match.Groups[2].Value.Trim().TrimEnd('#').TrimEnd();
        return heading.Length > 0;
    }

    private static bool IsRule(string line)
    {
        return Regex.IsMatch(line, @"^(?:-{3,}|\*{3,}|_{3,})$");
    }

    private static bool IsListItem(string line)
    {
        return Regex.IsMatch(line, @"^(?:[-*+•]\s+|\d{1,2}[.)、]\s*)");
    }

    private static UIElement ListRow(string line, double size, Brush ink, Brush muted, Brush accent)
    {
        string marker = "•";
        string body = line;
        Match ordered = Regex.Match(line, @"^(\d{1,2})[.)、]\s*");
        if (ordered.Success) { marker = ordered.Groups[1].Value + "."; body = line.Substring(ordered.Length); }
        else body = Regex.Replace(line, @"^[-*+•]\s+", "");

        var row = new Grid { Margin = new Thickness(0, 1, 0, 1) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ordered.Success ? 22 : 15) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var bullet = new TextBlock
        {
            Text = marker, FontSize = size, Foreground = accent, Margin = new Thickness(0, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Top
        };
        var content = Body(body, size, ink, accent, size + 7);
        Grid.SetColumn(content, 1);
        row.Children.Add(bullet);
        row.Children.Add(content);
        return row;
    }

    private static UIElement CodeBlock(string code, double size, Brush ink, Brush line, Brush surface)
    {
        var body = new TextBlock
        {
            Text = code, FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI"),
            FontSize = size - 1.5, Foreground = ink, TextWrapping = TextWrapping.Wrap
        };
        return new Border
        {
            Background = surface, BorderBrush = line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Padding = new Thickness(11, 9, 11, 9), Margin = new Thickness(0, 6, 0, 9), Child = body
        };
    }

    public static TextBlock Body(string text, double size, Brush ink, Brush accent, double lineHeight)
    {
        var block = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, FontSize = size, Foreground = ink, LineHeight = lineHeight
        };
        int index = 0;
        while (index < text.Length)
        {
            int bold = text.IndexOf("**", index, StringComparison.Ordinal);
            int code = text.IndexOf('`', index);
            int cite = text.IndexOf('【', index);
            int next = MinIndex(bold, code, cite);
            if (next < 0)
            {
                block.Inlines.Add(new Run(text.Substring(index)));
                break;
            }
            if (next > index) block.Inlines.Add(new Run(text.Substring(index, next - index)));

            if (next == bold)
            {
                int close = text.IndexOf("**", next + 2, StringComparison.Ordinal);
                if (close > next + 2)
                {
                    block.Inlines.Add(new Bold(new Run(text.Substring(next + 2, close - next - 2))));
                    index = close + 2;
                }
                else { block.Inlines.Add(new Run("**")); index = next + 2; }
            }
            else if (next == code)
            {
                int close = text.IndexOf('`', next + 1);
                if (close > next + 1)
                {
                    block.Inlines.Add(new Run(text.Substring(next + 1, close - next - 1))
                    {
                        FontFamily = new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI"),
                        Foreground = accent, FontSize = size - 0.5
                    });
                    index = close + 1;
                }
                else { block.Inlines.Add(new Run("`")); index = next + 1; }
            }
            else
            {
                int close = text.IndexOf('】', next + 1);
                string inside = close > next + 1 ? text.Substring(next + 1, close - next - 1) : "";
                if (close > next + 1 && Regex.IsMatch(inside, @"^\d+$"))
                {
                    block.Inlines.Add(new Run(text.Substring(next, close - next + 1)) { Foreground = accent, FontWeight = FontWeights.SemiBold });
                    index = close + 1;
                }
                else { block.Inlines.Add(new Run("【")); index = next + 1; }
            }
        }
        return block;
    }

    private static int MinIndex(params int[] values)
    {
        int best = -1;
        foreach (int value in values)
            if (value >= 0 && (best < 0 || value < best)) best = value;
        return best;
    }
}
