using System.Text;

namespace Briareus.Desktop.Help;

/// <summary>Reads the small Markdown subset in which Briareus guides are written.</summary>
/// <remarks>
/// <para>
/// Supported: one <c>#</c> title, <c>##</c> and <c>###</c> headings, paragraphs, <c>-</c> bullets, <c>1.</c> steps,
/// <c>&gt;</c> notes, pipe tables with a header row, and <c>**strong**</c> and <c>`code`</c> inside any text.
/// </para>
/// <para>
/// Anything else is shown as written. The guide is treated as untrusted text: it is never executed, and it
/// cannot name a file, an address, or an image for the application to load.
/// </para>
/// </remarks>
internal static class HelpMarkdown
{
    private const string UntitledGuide = "Guide";

    /// <summary>Parses a guide.</summary>
    /// <param name="markdown">The guide's Markdown text.</param>
    /// <returns>The title and the blocks of the guide.</returns>
    internal static HelpGuide Parse(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        HelpContentLimits.Check(markdown.Length, HelpContentLimits.MaximumCharacters, "characters");

        var lines = markdown.ReplaceLineEndings("\n").Split('\n');
        var blocks = new List<HelpBlock>();
        string? title = null;
        var index = 0;
        var headings = 0;

        while (index < lines.Length)
        {
            var line = lines[index].TrimEnd();
            if (line.Length == 0)
            {
                index++;
            }
            else if (HeadingLevel(line) is var level and > 0)
            {
                var text = line[(level + 1)..].Trim();
                if (level == 1 && title is null)
                {
                    title = ParseInline(text).Plain;
                }
                else
                {
                    HelpContentLimits.Check(++headings, HelpContentLimits.MaximumSections, "headings");
                    blocks.Add(new HelpHeading(Math.Max(level, 2), ParseInline(text)));
                }

                index++;
            }
            else if (IsTableRow(line))
            {
                blocks.Add(ReadTable(lines, ref index));
            }
            else if (IsNoteLine(line))
            {
                blocks.Add(new HelpNote(ParseInline(ReadJoined(lines, ref index, IsNoteLine, text => text.TrimStart('>').Trim()))));
            }
            else if (ItemStart(line) is { } first)
            {
                blocks.Add(ReadList(lines, ref index, first.IsOrdered));
            }
            else
            {
                blocks.Add(new HelpParagraph(ParseInline(ReadJoined(lines, ref index, IsParagraphLine, text => text.Trim()))));
            }

            HelpContentLimits.Check(blocks.Count, HelpContentLimits.MaximumBlocks, "blocks");
        }

        var guide = new HelpGuide(title ?? UntitledGuide, blocks);
        HelpContentLimits.Validate(guide);
        return guide;
    }

    /// <summary>Splits text into plain, strong, and code runs. An unclosed marker is kept as ordinary text.</summary>
    /// <param name="text">One line of guide text.</param>
    internal static HelpText ParseInline(string text)
    {
        HelpContentLimits.Check(text.Length, HelpContentLimits.MaximumCharacters, "characters in a text");
        text = EscapeControls(text);
        var runs = new List<HelpInline>();
        var plain = new StringBuilder();
        var index = 0;

        while (index < text.Length)
        {
            var (marker, style) = text[index] == '`'
                ? ("`", HelpInlineStyle.Code)
                : text.AsSpan(index).StartsWith("**") ? ("**", HelpInlineStyle.Strong) : (string.Empty, HelpInlineStyle.Plain);
            var end = marker.Length == 0 ? -1 : text.IndexOf(marker, index + marker.Length, StringComparison.Ordinal);

            if (end <= index + marker.Length)
            {
                plain.Append(text[index]);
                index++;
                continue;
            }

            AddPlain(runs, plain);
            runs.Add(new HelpInline(text[(index + marker.Length)..end], style));
            HelpContentLimits.Check(runs.Count, HelpContentLimits.MaximumRunsPerText, "runs per text");
            index = end + marker.Length;
        }

        AddPlain(runs, plain);
        return new HelpText(runs);
    }

    /// <summary>Formats metadata as literal text, not as Markdown with emphasis runs.</summary>
    internal static HelpText PlainText(string text)
    {
        HelpContentLimits.Check(text.Length, HelpContentLimits.MaximumCharacters, "characters in a text");
        return new HelpText([new HelpInline(EscapeControls(text), HelpInlineStyle.Plain)]);
    }

    /// <summary>Moves any collected ordinary text into the run list.</summary>
    private static void AddPlain(List<HelpInline> runs, StringBuilder plain)
    {
        if (plain.Length > 0)
        {
            runs.Add(new HelpInline(plain.ToString(), HelpInlineStyle.Plain));
            HelpContentLimits.Check(runs.Count, HelpContentLimits.MaximumRunsPerText, "runs per text");
            plain.Clear();
        }
    }

    /// <summary>Makes invisible control and directional overrides visible without changing ordinary Unicode prose.</summary>
    private static string EscapeControls(string text)
    {
        StringBuilder? escaped = null;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if ((char.IsControl(character) && character is not '\t' and not '\r' and not '\n') ||
                character is '\u200E' or '\u200F' or >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069' or '\uFEFF')
            {
                escaped ??= new StringBuilder(text.Length).Append(text.AsSpan(0, index));
                escaped.Append("\\u").Append(((int)character).ToString("X4"));
            }
            else
            {
                escaped?.Append(character);
            }
        }

        return escaped?.ToString() ?? text;
    }

    /// <summary>Returns the number of leading <c>#</c> characters of a heading line, or zero for any other line.</summary>
    private static int HeadingLevel(string line)
    {
        var level = line.Length - line.TrimStart('#').Length;
        return level is >= 1 and <= 3 && line.Length > level && line[level] == ' ' ? level : 0;
    }

    /// <summary>Recognizes a table row, which starts and ends with a pipe.</summary>
    private static bool IsTableRow(string line) => line.Length > 1 && line[0] == '|' && line[^1] == '|';

    /// <summary>Recognizes a line of a note.</summary>
    private static bool IsNoteLine(string line) => line.StartsWith('>');

    /// <summary>Recognizes a line that continues a paragraph rather than starting another kind of block.</summary>
    private static bool IsParagraphLine(string line) =>
        HeadingLevel(line) == 0 && !IsTableRow(line) && !IsNoteLine(line) && ItemStart(line) is null;

    /// <summary>Recognizes the start of a list item and returns where its text begins.</summary>
    private static (bool IsOrdered, int TextStart)? ItemStart(string line)
    {
        if (line.StartsWith("- ", StringComparison.Ordinal))
        {
            return (false, 2);
        }

        var digits = 0;
        while (digits < line.Length && char.IsAsciiDigit(line[digits]))
        {
            digits++;
        }

        return digits is > 0 and <= 3 && line.AsSpan(digits).StartsWith(". ") ? (true, digits + 2) : null;
    }

    /// <summary>Reads consecutive lines of one kind and joins them with single spaces.</summary>
    private static string ReadJoined(string[] lines, ref int index, Func<string, bool> continues, Func<string, string> clean)
    {
        var parts = new List<string>();
        while (index < lines.Length && lines[index].TrimEnd() is { Length: > 0 } line && continues(line))
        {
            parts.Add(clean(line));
            index++;
        }

        return string.Join(' ', parts);
    }

    /// <summary>Reads a run of items of one list kind. An indented line continues the item above it.</summary>
    private static HelpList ReadList(string[] lines, ref int index, bool isOrdered)
    {
        var items = new List<HelpText>();
        var item = new StringBuilder();
        var first = ItemStart(lines[index].TrimEnd())!.Value;
        var startIndex = isOrdered ? int.Parse(lines[index].AsSpan(0, first.TextStart - 2)) : 1;
        // Markdown commonly starts a list at zero; WPF requires a positive StartIndex.
        startIndex = Math.Max(1, startIndex);
        var hasItem = false;
        while (index < lines.Length && lines[index].TrimEnd() is { Length: > 0 } line)
        {
            if (ItemStart(line) is { } start && start.IsOrdered == isOrdered)
            {
                if (hasItem)
                {
                    items.Add(ParseInline(item.ToString()));
                    item.Clear();
                }

                HelpContentLimits.Check(items.Count + 1, HelpContentLimits.MaximumItems, "items per list");
                item.Append(line.AsSpan(start.TextStart).Trim());
                hasItem = true;
            }
            else if (line.StartsWith("  ", StringComparison.Ordinal))
            {
                item.Append(' ').Append(line.AsSpan().Trim());
            }
            else
            {
                break;
            }

            index++;
        }

        items.Add(ParseInline(item.ToString()));
        return new HelpList(isOrdered, items.ToArray(), startIndex);
    }

    /// <summary>Reads a header row, skips the separator row beneath it, and reads the body rows.</summary>
    private static HelpTable ReadTable(string[] lines, ref int index)
    {
        var header = SplitCells(lines[index++].TrimEnd()).Select(ParseInline).ToArray();
        var rows = new List<IReadOnlyList<HelpText>>();
        var isFirstBodyLine = true;

        while (index < lines.Length && lines[index].TrimEnd() is { Length: > 0 } line && IsTableRow(line))
        {
            var cells = SplitCells(line);
            if (!isFirstBodyLine || !cells.All(IsSeparatorCell))
            {
                HelpContentLimits.Check(rows.Count + 1, HelpContentLimits.MaximumRows, "rows per table");
                if (cells.Count > header.Length)
                {
                    cells[header.Length - 1] = string.Join(" | ", cells.Skip(header.Length - 1));
                    cells.RemoveRange(header.Length, cells.Count - header.Length);
                }

                while (cells.Count < header.Length)
                {
                    cells.Add(string.Empty);
                }

                rows.Add(cells.Select(ParseInline).ToArray());
            }

            isFirstBodyLine = false;
            index++;
        }

        return new HelpTable(header, rows);
    }

    /// <summary>Splits a table row into cells. A backslash before a pipe keeps the pipe as text.</summary>
    private static List<string> SplitCells(string line)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        var inner = line.AsSpan(1, line.Length - 2);
        var inCode = false;

        for (var index = 0; index < inner.Length; index++)
        {
            if (inner[index] == '\\' && index + 1 < inner.Length && inner[index + 1] == '|')
            {
                cell.Append('|');
                index++;
            }
            else if (inner[index] == '`')
            {
                if (inCode || inner[(index + 1)..].Contains('`'))
                {
                    inCode = !inCode;
                }

                cell.Append('`');
            }
            else if (inner[index] == '|' && !inCode)
            {
                HelpContentLimits.Check(cells.Count + 2, HelpContentLimits.MaximumColumns, "columns per table");
                cells.Add(cell.ToString().Trim());
                cell.Clear();
            }
            else
            {
                cell.Append(inner[index]);
            }
        }

        cells.Add(cell.ToString().Trim());
        return cells;
    }

    /// <summary>Recognizes a cell of the row that separates a table header from its body.</summary>
    private static bool IsSeparatorCell(string cell) => cell.Length > 0 && cell.All(character => character is '-' or ':');
}
