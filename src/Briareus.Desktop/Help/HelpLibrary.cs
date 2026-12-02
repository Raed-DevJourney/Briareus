using System.IO;
using System.Reflection;
using Briareus.Contracts;

namespace Briareus.Desktop.Help;

/// <summary>Represents one entry of the help window: a guide and where it belongs in the topic list.</summary>
/// <param name="Id">The stable identifier: a tool identifier, or the name of a general topic.</param>
/// <param name="Group">The heading under which the topic is listed.</param>
/// <param name="Guide">The parsed guide.</param>
internal sealed record HelpTopic(string Id, string Group, HelpGuide Guide)
{
    /// <summary>Gets the name shown in the topic list.</summary>
    public string Name => Guide.Title;

    /// <summary>Gets the one-paragraph summary read out with the topic name by assistive technology.</summary>
    public string Description => Guide.Summary;
}

/// <summary>Assembles the guides of the help window: the application's own topics, then one topic per installed tool.</summary>
/// <remarks>
/// The application writes the general topics. Each tool package supplies its own guide, so the help covers
/// whatever is installed, including tools the application was not built with.
/// </remarks>
internal sealed class HelpLibrary
{
    /// <summary>The identifier of the topic shown when help is opened without a tool in mind.</summary>
    internal const string OverviewTopicId = "getting-started";

    /// <summary>The heading above the application's own topics.</summary>
    internal const string GeneralGroup = "Using Briareus";

    /// <summary>The heading above the tool guides.</summary>
    internal const string ToolGroup = "Tools";

    private const string ResourcePrefix = "HelpGuides/";

    /// <summary>The application's own topics, in the order they are listed.</summary>
    private static readonly string[] GeneralTopicIds =
        [OverviewTopicId, "keyboard-and-accessibility", "files-and-privacy", "plugins", "troubleshooting"];

    /// <summary>Stores the assembled topics.</summary>
    private HelpLibrary(IReadOnlyList<HelpTopic> topics) => Topics = topics;

    /// <summary>Gets every topic in list order.</summary>
    internal IReadOnlyList<HelpTopic> Topics { get; }

    /// <summary>Builds the library for the installed tools.</summary>
    /// <param name="tools">The installed tools, in the order of the tool list.</param>
    /// <param name="toolGuides">The Markdown guide each tool package supplied, keyed by tool identifier.</param>
    internal static HelpLibrary Create(IReadOnlyList<IDeveloperTool> tools, IReadOnlyDictionary<string, string> toolGuides)
    {
        var general = GeneralTopicIds.Select(id => new HelpTopic(id, GeneralGroup, HelpMarkdown.Parse(ReadGeneralGuide(id))));
        var installed = tools.Select(tool => new HelpTopic(tool.Id, ToolGroup, ReadToolGuide(tool, toolGuides)));

        return new HelpLibrary(general.Concat(installed).ToArray());
    }

    /// <summary>Finds a topic by identifier.</summary>
    /// <param name="id">A tool identifier or the name of a general topic.</param>
    /// <returns>The topic, or null when no topic has that identifier.</returns>
    internal HelpTopic? Find(string? id) => Topics.FirstOrDefault(topic => topic.Id == id);

    /// <summary>Lists the topics whose title or text contains the words. Blank words match every topic.</summary>
    /// <param name="words">The text typed in the search box.</param>
    internal IReadOnlyList<HelpTopic> Search(string words)
    {
        var wanted = words.Trim();
        return wanted.Length == 0 ? Topics : Topics.Where(topic => topic.Guide.Contains(wanted)).ToArray();
    }

    /// <summary>Parses a tool's guide. A tool that ships none receives a short guide built from its own description.</summary>
    private static HelpGuide ReadToolGuide(IDeveloperTool tool, IReadOnlyDictionary<string, string> toolGuides)
    {
        if (toolGuides.TryGetValue(tool.Id, out var markdown))
        {
            return HelpMarkdown.Parse(markdown) with { Title = tool.Name };
        }

        return new HelpGuide(tool.Name,
        [
            new HelpParagraph(new HelpText([new HelpInline(tool.Description, HelpInlineStyle.Plain)])),
            new HelpNote(HelpMarkdown.ParseInline(
                "This tool did not come with a guide. Open the tool and expand **Workflow help** at the top of its workspace."))
        ]);
    }

    /// <summary>Reads one of the application's own guides from the resources compiled into the application.</summary>
    private static string ReadGeneralGuide(string id)
    {
        var name = $"{ResourcePrefix}{id}.md";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The application guide '{name}' is missing from the build.");
        using var reader = new StreamReader(stream);

        return reader.ReadToEnd();
    }
}
