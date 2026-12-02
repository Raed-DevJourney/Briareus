namespace Briareus.Desktop.Help;

/// <summary>Identifies how a run of guide text is emphasized.</summary>
internal enum HelpInlineStyle
{
    /// <summary>Ordinary text.</summary>
    Plain,

    /// <summary>Text that names a control or carries emphasis.</summary>
    Strong,

    /// <summary>Text to type or read exactly, such as a key, a value, or a file name.</summary>
    Code
}

/// <summary>Holds one run of guide text with a single emphasis.</summary>
/// <param name="Text">The characters to show.</param>
/// <param name="Style">The emphasis applied to the whole run.</param>
internal readonly record struct HelpInline(string Text, HelpInlineStyle Style);

/// <summary>Holds a line of guide text as consecutive runs.</summary>
/// <param name="Runs">The runs in reading order.</param>
internal sealed record HelpText(IReadOnlyList<HelpInline> Runs)
{
    /// <summary>Gets the characters of every run without emphasis, for searching and for accessible names.</summary>
    internal string Plain { get; } = string.Concat(Runs.Select(run => run.Text));
}

/// <summary>Represents one block of a guide, such as a heading, a paragraph, or a table.</summary>
internal abstract record HelpBlock
{
    /// <summary>Gets every piece of text in the block, for searching.</summary>
    internal abstract IEnumerable<HelpText> Texts { get; }
}

/// <summary>Represents a section heading inside a guide.</summary>
/// <param name="Level">The heading depth: 2 for a section and 3 for a subsection.</param>
/// <param name="Text">The heading text.</param>
internal sealed record HelpHeading(int Level, HelpText Text) : HelpBlock
{
    /// <inheritdoc />
    internal override IEnumerable<HelpText> Texts => [Text];
}

/// <summary>Represents a paragraph of running text.</summary>
/// <param name="Text">The paragraph text.</param>
internal sealed record HelpParagraph(HelpText Text) : HelpBlock
{
    /// <inheritdoc />
    internal override IEnumerable<HelpText> Texts => [Text];
}

/// <summary>Represents a highlighted note that the reader should not miss.</summary>
/// <param name="Text">The note text.</param>
internal sealed record HelpNote(HelpText Text) : HelpBlock
{
    /// <inheritdoc />
    internal override IEnumerable<HelpText> Texts => [Text];
}

/// <summary>Represents a bulleted list or a numbered sequence of steps.</summary>
/// <param name="IsOrdered">Whether the items are numbered steps.</param>
/// <param name="Items">The items in reading order.</param>
/// <param name="StartIndex">The first number of an ordered list, including a sequence continued after a table.</param>
internal sealed record HelpList(bool IsOrdered, IReadOnlyList<HelpText> Items, int StartIndex = 1) : HelpBlock
{
    /// <inheritdoc />
    internal override IEnumerable<HelpText> Texts => Items;
}

/// <summary>Represents a table with one header row.</summary>
/// <param name="Header">The header cells.</param>
/// <param name="Rows">The body rows, each with its cells in column order.</param>
internal sealed record HelpTable(IReadOnlyList<HelpText> Header, IReadOnlyList<IReadOnlyList<HelpText>> Rows) : HelpBlock
{
    /// <inheritdoc />
    internal override IEnumerable<HelpText> Texts => Header.Concat(Rows.SelectMany(row => row));
}

/// <summary>Holds a parsed guide: its title and its blocks in reading order.</summary>
/// <param name="Title">The guide's title.</param>
/// <param name="Blocks">The blocks that follow the title.</param>
internal sealed record HelpGuide(string Title, IReadOnlyList<HelpBlock> Blocks)
{
    /// <summary>Gets the first paragraph, which says in one or two sentences what the guide covers.</summary>
    internal string Summary => Blocks.OfType<HelpParagraph>().FirstOrDefault()?.Text.Plain ?? string.Empty;

    /// <summary>Gets the titles of the guide's top-level sections in reading order.</summary>
    internal IReadOnlyList<string> SectionTitles =>
        Blocks.OfType<HelpHeading>().Where(heading => heading.Level == 2).Select(heading => heading.Text.Plain).ToArray();

    /// <summary>Checks whether the title or any text in the guide contains the words, ignoring case.</summary>
    /// <param name="words">The text to look for.</param>
    internal bool Contains(string words) =>
        Title.Contains(words, StringComparison.CurrentCultureIgnoreCase) ||
        Blocks.SelectMany(block => block.Texts).Any(text => text.Plain.Contains(words, StringComparison.CurrentCultureIgnoreCase));
}
