using System.IO;

namespace Briareus.Desktop.Help;

/// <summary>Bounds the object graph of an untrusted guide before WPF creates text elements.</summary>
internal static class HelpContentLimits
{
    /// <summary>The maximum unparsed guide size in UTF-16 characters.</summary>
    internal const int MaximumCharacters = 512 * 1024;
    /// <summary>The maximum top-level block count.</summary>
    internal const int MaximumBlocks = 2_000;
    /// <summary>The maximum heading count, including subsections.</summary>
    internal const int MaximumSections = 200;
    /// <summary>The maximum columns in one table.</summary>
    internal const int MaximumColumns = 16;
    /// <summary>The maximum body rows in one table.</summary>
    internal const int MaximumRows = 500;
    /// <summary>The maximum items in one list.</summary>
    internal const int MaximumItems = 500;
    /// <summary>The maximum emphasis runs in one text.</summary>
    internal const int MaximumRunsPerText = 256;
    private const int MaximumTextElements = 10_000;

    /// <summary>Rejects an excessive collection before another element is added.</summary>
    internal static void Check(int count, int maximum, string kind)
    {
        if (count > maximum)
        {
            throw new InvalidDataException($"The guide exceeds the limit of {maximum:N0} {kind}.");
        }
    }

    /// <summary>Checks parsed and programmatically assembled guides before rendering.</summary>
    internal static void Validate(HelpGuide guide)
    {
        Check(guide.Blocks.Count, MaximumBlocks, "blocks");
        Check(guide.Blocks.OfType<HelpHeading>().Count(), MaximumSections, "headings");
        var elements = 1;

        foreach (var block in guide.Blocks)
        {
            if (block is HelpList list)
            {
                Check(list.Items.Count, MaximumItems, "items per list");
                if (list.StartIndex < 1)
                {
                    throw new InvalidDataException("An ordered list must start at a positive number.");
                }
            }
            else if (block is HelpTable table)
            {
                Check(table.Header.Count, MaximumColumns, "columns per table");
                Check(table.Rows.Count, MaximumRows, "rows per table");
                if (table.Header.Count == 0 || table.Rows.Any(row => row.Count != table.Header.Count))
                {
                    throw new InvalidDataException("Every table row must have the same number of cells as its header.");
                }
            }

            foreach (var text in block.Texts)
            {
                Check(text.Runs.Count, MaximumRunsPerText, "runs per text");
                elements += 1 + text.Runs.Count;
                Check(elements, MaximumTextElements, "text elements");
            }
        }
    }
}
