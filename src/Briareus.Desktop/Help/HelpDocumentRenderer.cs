using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Briareus.Desktop.Help;

/// <summary>Names a section of a rendered guide and the place in the document where it starts.</summary>
/// <param name="Title">The section title.</param>
/// <param name="Anchor">The heading paragraph to scroll to.</param>
internal sealed record HelpSection(string Title, Paragraph Anchor)
{
    /// <summary>Returns the title, which is what a section list displays.</summary>
    public override string ToString() => Title;
}

/// <summary>Holds a guide laid out for reading and the sections a reader can jump to.</summary>
/// <param name="Document">The formatted document.</param>
/// <param name="Sections">The top-level sections in reading order.</param>
internal sealed record RenderedGuide(FlowDocument Document, IReadOnlyList<HelpSection> Sections);

/// <summary>Lays a parsed guide out as a formatted document that follows the application's theme.</summary>
/// <remarks>
/// Every color is a reference to a theme resource, not a fixed value, so the document follows the Windows
/// high-contrast setting in the same way as the rest of the application.
/// </remarks>
internal static class HelpDocumentRenderer
{
    private const double BodySize = 14;
    private const double BodyLineHeight = 22;
    private static readonly FontFamily BodyFont = new("Segoe UI");
    private static readonly FontFamily CodeFont = new("Cascadia Mono, Consolas");
    private static readonly Thickness CellPadding = new(9, 6, 9, 6);

    /// <summary>Builds the document for a guide.</summary>
    /// <param name="guide">The parsed guide.</param>
    internal static RenderedGuide Render(HelpGuide guide)
    {
        HelpContentLimits.Validate(guide);
        var document = new FlowDocument
        {
            FontFamily = BodyFont,
            FontSize = BodySize,
            PagePadding = new Thickness(2, 0, 16, 16),
            TextAlignment = TextAlignment.Left
        };
        document.SetResourceReference(TextElement.ForegroundProperty, "PrimaryTextBrush");

        var sections = new List<HelpSection>();
        document.Blocks.Add(CreateHeading(new HelpText([new HelpInline(guide.Title, HelpInlineStyle.Plain)]), level: 1));

        foreach (var block in guide.Blocks)
        {
            var rendered = RenderBlock(block);
            document.Blocks.Add(rendered);

            if (block is HelpHeading { Level: 2 } heading)
            {
                sections.Add(new HelpSection(heading.Text.Plain, (Paragraph)rendered));
            }
        }

        return new RenderedGuide(document, sections);
    }

    /// <summary>Lays out one block of the guide.</summary>
    private static Block RenderBlock(HelpBlock block) => block switch
    {
        HelpHeading heading => CreateHeading(heading.Text, heading.Level),
        HelpParagraph paragraph => CreateParagraph(paragraph.Text, new Thickness(0, 0, 0, 10)),
        HelpNote note => CreateNote(note.Text),
        HelpList list => CreateList(list),
        HelpTable table => CreateTable(table),
        _ => throw new ArgumentOutOfRangeException(nameof(block), block.GetType().Name, "The guide contains an unknown kind of block.")
    };

    /// <summary>Creates a title, section, or subsection heading.</summary>
    private static Paragraph CreateHeading(HelpText text, int level)
    {
        var (size, margin) = level switch
        {
            1 => (27d, new Thickness(0, 0, 0, 12)),
            2 => (20d, new Thickness(0, 20, 0, 8)),
            _ => (16d, new Thickness(0, 12, 0, 6))
        };
        var heading = new Paragraph { FontSize = size, FontWeight = FontWeights.SemiBold, Margin = margin, KeepWithNext = true };
        System.Windows.Automation.AutomationProperties.SetHeadingLevel(heading,
            level == 1 ? System.Windows.Automation.AutomationHeadingLevel.Level1 :
            level == 2 ? System.Windows.Automation.AutomationHeadingLevel.Level2 : System.Windows.Automation.AutomationHeadingLevel.Level3);
        AddRuns(heading.Inlines, text);

        if (level == 2)
        {
            heading.SetResourceReference(TextElement.ForegroundProperty, "AccentBrush");
        }

        return heading;
    }

    /// <summary>Creates a paragraph of body text.</summary>
    private static Paragraph CreateParagraph(HelpText text, Thickness margin)
    {
        var paragraph = new Paragraph { Margin = margin, LineHeight = BodyLineHeight };
        AddRuns(paragraph.Inlines, text);
        return paragraph;
    }

    /// <summary>Creates a note set apart by a colored edge and the word "Note", so it does not rely on color alone.</summary>
    private static Paragraph CreateNote(HelpText text)
    {
        var note = new Paragraph { Margin = new Thickness(0, 4, 0, 14), LineHeight = BodyLineHeight };
        note.Inlines.Add(new Run("Note: ") { FontWeight = FontWeights.SemiBold });
        AddRuns(note.Inlines, text);
        note.Padding = new Thickness(12, 8, 12, 8);
        note.BorderThickness = new Thickness(3, 0, 0, 0);
        note.SetResourceReference(Block.BorderBrushProperty, "AccentBrush");
        note.SetResourceReference(TextElement.BackgroundProperty, "SubtleBackgroundBrush");
        return note;
    }

    /// <summary>Creates a bulleted list or numbered steps.</summary>
    private static List CreateList(HelpList source)
    {
        var list = new List
        {
            MarkerStyle = source.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            StartIndex = source.StartIndex,
            Margin = new Thickness(0, 0, 0, 10),
            Padding = new Thickness(26, 0, 0, 0)
        };

        foreach (var item in source.Items)
        {
            list.ListItems.Add(new ListItem(CreateParagraph(item, new Thickness(0, 0, 0, 5))));
        }

        return list;
    }

    /// <summary>Creates a table with a shaded header row and a rule under every row.</summary>
    private static Table CreateTable(HelpTable source)
    {
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 2, 0, 14) };
        for (var column = 0; column < source.Header.Count; column++)
        {
            table.Columns.Add(new TableColumn { Width = new GridLength(column == 0 ? 1 : 2, GridUnitType.Star) });
        }

        var rows = new TableRowGroup();
        rows.Rows.Add(CreateRow(source.Header, isHeader: true));
        foreach (var row in source.Rows)
        {
            rows.Rows.Add(CreateRow(row, isHeader: false));
        }

        table.RowGroups.Add(rows);
        return table;
    }

    /// <summary>Creates one table row.</summary>
    private static TableRow CreateRow(IReadOnlyList<HelpText> cells, bool isHeader)
    {
        var row = new TableRow();
        foreach (var text in cells)
        {
            var content = CreateParagraph(text, new Thickness(0));
            content.FontWeight = isHeader ? FontWeights.SemiBold : FontWeights.Normal;

            var cell = new TableCell(content) { Padding = CellPadding, BorderThickness = new Thickness(0, 0, 0, 1) };
            cell.SetResourceReference(TableCell.BorderBrushProperty, "BorderBrush");
            if (isHeader)
            {
                cell.SetResourceReference(TextElement.BackgroundProperty, "SubtleBackgroundBrush");
            }

            row.Cells.Add(cell);
        }

        return row;
    }

    /// <summary>Adds the runs of a line with their emphasis.</summary>
    private static void AddRuns(InlineCollection inlines, HelpText text)
    {
        foreach (var source in text.Runs)
        {
            var run = new Run(source.Text);
            if (source.Style == HelpInlineStyle.Strong)
            {
                run.FontWeight = FontWeights.SemiBold;
            }
            else if (source.Style == HelpInlineStyle.Code)
            {
                run.FontFamily = CodeFont;
                run.SetResourceReference(TextElement.BackgroundProperty, "EditorBackgroundBrush");
            }

            inlines.Add(run);
        }
    }
}
