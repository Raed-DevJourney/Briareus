using System.IO;
using System.Windows;
using System.Xml.Linq;
using Briareus.Contracts;
using Briareus.Desktop.Help;
using Xunit;

namespace Briareus.Tests;

/// <summary>Tests the guide parser, the topic library, and the completeness of the guides that ship with Briareus.</summary>
public sealed class HelpGuideTests
{
    private static readonly string[] RequiredToolSections = ["When to use it", "Limits", "Privacy and safety", "Troubleshooting"];

    /// <summary>Reads every supported construct into the matching block, in reading order.</summary>
    [Fact]
    public void Parse_ReadsEachSupportedBlock()
    {
        const string markdown = """
            # Sample tool

            Converts **one** thing with `Ctrl+Enter`
            on two lines.

            ## Quick start

            1. Open the file.
            2. Select **Convert**
               and wait.

            - First bullet
            - Second bullet

            > Keep the key.
            > It is not stored.

            ### Keys

            | Key | Action |
            | --- | --- |
            | `Ctrl+S` | Saves |
            | A \| B | Either |
            """;

        var guide = HelpMarkdown.Parse(markdown);

        Assert.Equal("Sample tool", guide.Title);
        Assert.Equal("Converts one thing with Ctrl+Enter on two lines.", guide.Summary);
        Assert.Equal(["Quick start"], guide.SectionTitles);
        Assert.Collection(guide.Blocks,
            block => Assert.Equal(
                [HelpInlineStyle.Plain, HelpInlineStyle.Strong, HelpInlineStyle.Plain, HelpInlineStyle.Code, HelpInlineStyle.Plain],
                Assert.IsType<HelpParagraph>(block).Text.Runs.Select(run => run.Style)),
            block => Assert.Equal(2, Assert.IsType<HelpHeading>(block).Level),
            block =>
            {
                var steps = Assert.IsType<HelpList>(block);
                Assert.True(steps.IsOrdered);
                Assert.Equal(["Open the file.", "Select Convert and wait."], steps.Items.Select(item => item.Plain));
            },
            block =>
            {
                var bullets = Assert.IsType<HelpList>(block);
                Assert.False(bullets.IsOrdered);
                Assert.Equal(2, bullets.Items.Count);
            },
            block => Assert.Equal("Keep the key. It is not stored.", Assert.IsType<HelpNote>(block).Text.Plain),
            block => Assert.Equal(3, Assert.IsType<HelpHeading>(block).Level),
            block =>
            {
                var table = Assert.IsType<HelpTable>(block);
                Assert.Equal(["Key", "Action"], table.Header.Select(cell => cell.Plain));
                Assert.Equal(2, table.Rows.Count);
                Assert.Equal(HelpInlineStyle.Code, table.Rows[0][0].Runs[0].Style);
                Assert.Equal(["A | B", "Either"], table.Rows[1].Select(cell => cell.Plain));
            });
    }

    /// <summary>Keeps unclosed or empty emphasis markers as ordinary text instead of losing characters.</summary>
    [Theory]
    [InlineData("2 ** 3 and a ` tick", "2 ** 3 and a ` tick", 1)]
    [InlineData("**** and ``", "**** and ``", 1)]
    [InlineData("`a**b`", "a**b", 1)]
    [InlineData("**Save** then `x`", "Save then x", 3)]
    public void ParseInline_KeepsUnmatchedMarkersAsText(string source, string plain, int runs)
    {
        var text = HelpMarkdown.ParseInline(source);

        Assert.Equal(plain, text.Plain);
        Assert.Equal(runs, text.Runs.Count);
    }

    /// <summary>Joins a long continued list item with linear allocations instead of repeatedly copying its prefix.</summary>
    [Fact]
    public void Parse_LongListContinuationUsesBoundedAllocations()
    {
        var source = "- first\n" + string.Concat(Enumerable.Repeat("  a\n", 20_000));
        var before = GC.GetAllocatedBytesForCurrentThread();

        var guide = HelpMarkdown.Parse(source);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        var item = Assert.Single(Assert.IsType<HelpList>(Assert.Single(guide.Blocks)).Items);
        Assert.Equal("first" + string.Concat(Enumerable.Repeat(" a", 20_000)), item.Plain);
        Assert.True(allocated < 8 * 1024 * 1024, $"The parser allocated {allocated:N0} bytes for an 80 KB list.");
    }

    /// <summary>Rejects byte-small inputs that would create excessive native text objects.</summary>
    [Theory]
    [InlineData("headings")]
    [InlineData("blocks")]
    [InlineData("columns")]
    [InlineData("rows")]
    [InlineData("items")]
    [InlineData("runs")]
    [InlineData("aggregate")]
    public void Parse_RejectsExcessiveStructure(string kind)
    {
        var source = kind switch
        {
            "headings" => string.Concat(Enumerable.Repeat("## Heading\n", 201)),
            "blocks" => string.Concat(Enumerable.Repeat("paragraph\n\n", 2_001)),
            "columns" => "|" + string.Concat(Enumerable.Repeat("a|", 17)),
            "rows" => "| Header |\n| --- |\n" + string.Concat(Enumerable.Repeat("| Cell |\n", 501)),
            "items" => string.Concat(Enumerable.Repeat("- Item\n", 501)),
            "runs" => string.Concat(Enumerable.Repeat("**a** ", 130)),
            _ => string.Concat(Enumerable.Repeat("| Header |\n| --- |\n" +
                string.Concat(Enumerable.Repeat("| Cell |\n", 400)) + "\n", 13))
        };

        Assert.Throws<InvalidDataException>(() => HelpMarkdown.Parse(source));
    }

    /// <summary>Preserves explicit step numbers when a table interrupts a numbered procedure.</summary>
    [Fact]
    public void Renderer_ContinuesNumberedStepsAfterATable() => RunOnSta(() =>
    {
        var guide = HelpMarkdown.Parse("1. First\n2. Second\n\n| Choice |\n| --- |\n| A |\n\n4. Fourth\n5. Fifth");

        var lists = HelpDocumentRenderer.Render(guide).Document.Blocks.OfType<System.Windows.Documents.List>().ToArray();

        Assert.Equal([1, 4], lists.Select(list => list.StartIndex));
    });

    /// <summary>Keeps code pipes, pads missing cells, and retains extra cells as text within the final column.</summary>
    [Fact]
    public void Parse_TablePreservesCodePipesAndNormalizesRaggedRows()
    {
        var guide = HelpMarkdown.Parse("| Expression | Meaning |\n| --- | --- |\n| `a | b` | Either |");
        var table = Assert.IsType<HelpTable>(Assert.Single(guide.Blocks));

        Assert.Equal("a | b", table.Rows[0][0].Plain);
        var ragged = Assert.IsType<HelpTable>(Assert.Single(
            HelpMarkdown.Parse("| A | B |\n| --- | --- |\n| Only one |\n| One | Two | Three |").Blocks));
        Assert.Equal(["Only one", string.Empty], ragged.Rows[0].Select(cell => cell.Plain));
        Assert.Equal(["One", "Two | Three"], ragged.Rows[1].Select(cell => cell.Plain));
    }

    /// <summary>Displays control characters explicitly while retaining normal multilingual text.</summary>
    [Fact]
    public void ParseInline_EscapesInvisibleOverrides()
    {
        var parsed = HelpMarkdown.ParseInline("Français \u202Ename\0 \u2066text\u2069");

        Assert.Equal("Français \\u202Ename\\u0000 \\u2066text\\u2069", parsed.Plain);
    }

    /// <summary>An invalid third-party guide is explained without preventing the application or tool from loading.</summary>
    [Fact]
    public void Library_ReportsRejectedGuideAndKeepsItsTool()
    {
        IDeveloperTool[] tools = [new FakeTool("getting-started", "Custom tool", "Custom summary.")];
        var guides = new Dictionary<string, string>
        {
            ["getting-started"] = string.Concat(Enumerable.Repeat("## Heading\n", 201))
        };

        var library = HelpLibrary.Create(tools, guides);
        var topic = library.FindTool("getting-started")!;

        Assert.Equal("Custom tool", topic.Name);
        Assert.True(topic.Guide.Contains("could not be displayed"));
        Assert.True(topic.Guide.Contains("200 headings"));
        Assert.Equal("Getting started", library.Find(HelpLibrary.OverviewTopicId)!.Name);
    }

    /// <summary>A tool description is literal metadata, so many emphasis-like symbols cannot break guide fallback.</summary>
    [Fact]
    public void Library_TreatsDescriptionsAsLiteralBoundedMetadata()
    {
        var description = string.Concat(Enumerable.Repeat("**literal** ", 300));
        IDeveloperTool[] tools =
        [
            new FakeTool("literal", "Literal tool", description),
            new FakeTool("large", "Large description", new string('x', 600 * 1024))
        ];
        var library = HelpLibrary.Create(tools, new Dictionary<string, string>());

        Assert.Equal(description, library.FindTool("literal")!.Description);
        Assert.Contains("exceeds the guide display limit", library.FindTool("large")!.Description);
    }

    /// <summary>Lists the application's topics first, then one topic per tool, named after the tool.</summary>
    [Fact]
    public void Library_ListsGeneralTopicsThenEachToolUnderItsOwnName()
    {
        IDeveloperTool[] tools = [new FakeTool("alpha", "Alpha Tool", "Does alpha things."), new FakeTool("beta", "Beta Tool", "Does beta things.")];
        var guides = new Dictionary<string, string> { ["alpha"] = "# Ignored title\n\nAlpha summary.\n\n## Quick start\n\n1. Press the zebra button.\n" };

        var library = HelpLibrary.Create(tools, guides);

        var general = library.Topics.TakeWhile(topic => topic.Group == HelpLibrary.GeneralGroup).ToArray();
        Assert.Equal(HelpLibrary.OverviewTopicId, general[0].Id);
        Assert.Equal(5, general.Length);
        Assert.All(general, topic => Assert.NotEmpty(topic.Guide.SectionTitles));
        Assert.Equal(["alpha", "beta"], library.Topics.Skip(general.Length).Select(topic => topic.Id));

        var alpha = library.Find("alpha")!;
        Assert.Equal("Alpha Tool", alpha.Name);
        Assert.Equal("Alpha summary.", alpha.Description);
        Assert.Equal(HelpLibrary.ToolGroup, alpha.Group);

        var withoutGuide = library.Find("beta")!;
        Assert.Equal("Does beta things.", withoutGuide.Description);
        Assert.True(withoutGuide.Guide.Contains("Workflow help"));
        Assert.Null(library.Find("missing"));
    }

    /// <summary>Finds topics by words in their title or text, ignoring case, and lists everything for a blank search.</summary>
    [Fact]
    public void Library_SearchesTitlesAndText()
    {
        IDeveloperTool[] tools = [new FakeTool("alpha", "Alpha Tool", "Does alpha things.")];
        var guides = new Dictionary<string, string> { ["alpha"] = "# Alpha\n\nSummary.\n\n| Key | Action |\n| --- | --- |\n| F9 | Feeds the ZEBRA |\n" };
        var library = HelpLibrary.Create(tools, guides);

        Assert.Equal("alpha", Assert.Single(library.Search("  zebra ")).Id);
        Assert.Contains(library.Search("alpha tool"), topic => topic.Id == "alpha");
        Assert.Equal("alpha", Assert.Single(library.Search("zebra feeds")).Id);
        Assert.Empty(library.Search("no-such-word-anywhere"));
        Assert.Equal(library.Topics.Count, library.Search("   ").Count);
    }

    /// <summary>Requires every tool bundled with the application to ship a complete, cleanly formatted guide.</summary>
    [Fact]
    public void EveryBundledToolShipsACompleteGuide()
    {
        var source = Path.Combine(FindRepositoryRoot(), "src");
        var projects = XDocument.Load(Path.Combine(source, "Briareus.Desktop", "Briareus.Desktop.csproj"))
            .Descendants("BundledToolProject")
            .Select(element => Path.GetFileNameWithoutExtension((string)element.Attribute("Include")!))
            .ToArray();
        Assert.NotEmpty(projects);

        foreach (var project in projects)
        {
            var path = Path.Combine(source, project, "help.md");
            Assert.True(File.Exists(path), $"{project} has no help.md.");

            var guide = HelpMarkdown.Parse(File.ReadAllText(path));
            var sections = guide.SectionTitles;

            Assert.True(guide.Summary.Length > 40, $"{project}: the guide must open with a summary paragraph.");
            Assert.Contains(sections, title => title.StartsWith("Quick start", StringComparison.Ordinal));
            Assert.All(RequiredToolSections, required => Assert.True(sections.Contains(required), $"{project}: missing the section '{required}'."));
            Assert.All(guide.Blocks.OfType<HelpTable>(), table =>
                Assert.All(table.Rows, row => Assert.True(row.Count == table.Header.Count, $"{project}: a table row has the wrong number of cells.")));
            AssertNoLeftoverMarkup(project, guide);
        }
    }

    /// <summary>Lays out every bundled guide without error and lists its sections for the jump list.</summary>
    [Fact]
    public void Renderer_LaysOutEveryBundledGuide() => RunOnSta(() =>
    {
        var source = Path.Combine(FindRepositoryRoot(), "src");
        var guides = Directory.EnumerateFiles(source, "help.md", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(source, "Briareus.Desktop", "Help", "Guides"), "*.md"))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToArray();
        Assert.True(guides.Length >= 22, $"Found {guides.Length} guides.");

        foreach (var path in guides)
        {
            var guide = HelpMarkdown.Parse(File.ReadAllText(path));

            var rendered = HelpDocumentRenderer.Render(guide);

            Assert.Equal(guide.Blocks.Count + 1, rendered.Document.Blocks.Count);
            Assert.Equal(guide.SectionTitles, rendered.Sections.Select(section => section.Title));
        }
    });

    /// <summary>Fails when emphasis or table syntax was left unbalanced and would be shown to the reader as symbols.</summary>
    private static void AssertNoLeftoverMarkup(string project, HelpGuide guide)
    {
        foreach (var text in guide.Blocks.SelectMany(block => block.Texts))
        {
            var prose = string.Concat(text.Runs.Where(run => run.Style != HelpInlineStyle.Code).Select(run => run.Text));

            Assert.False(prose.Contains("**", StringComparison.Ordinal) || prose.Contains('`'),
                $"{project}: unbalanced emphasis in \"{text.Plain}\".");
        }

        Assert.All(guide.Blocks.OfType<HelpParagraph>(), paragraph =>
            Assert.False(paragraph.Text.Plain.StartsWith('|') || paragraph.Text.Plain.StartsWith('#'),
                $"{project}: a table or heading was read as a paragraph: \"{paragraph.Text.Plain}\"."));
    }

    /// <summary>Finds the repository folder that holds the solution file.</summary>
    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Briareus.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("The tests must run from inside the Briareus repository.");
    }

    /// <summary>Runs document layout on a single-threaded apartment, as WPF text elements require.</summary>
    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception error)
            {
                failure = error;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The guide layout test completed.");
        Assert.Null(failure);
    }

    /// <summary>Stands in for an installed tool.</summary>
    private sealed record FakeTool(string Id, string Name, string Description) : IDeveloperTool
    {
        /// <inheritdoc />
        public FrameworkElement CreateView() => throw new NotSupportedException("The guide tests never open a workspace.");
    }
}
