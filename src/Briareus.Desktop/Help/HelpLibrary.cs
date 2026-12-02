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

    /// <summary>Finds a tool guide without allowing a shell topic with the same identifier to shadow it.</summary>
    internal HelpTopic? FindTool(string? id) => Topics.FirstOrDefault(topic => topic.Group == ToolGroup && topic.Id == id);

    /// <summary>Lists the topics whose title or text contains the words. Blank words match every topic.</summary>
    /// <param name="words">The text typed in the search box.</param>
    internal IReadOnlyList<HelpTopic> Search(string words)
    {
        var wanted = words.Trim();
        var terms = wanted.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return terms.Length == 0 ? Topics : Topics.Where(topic => terms.All(topic.Guide.Contains)).ToArray();
    }

    /// <summary>Parses a tool's guide. A tool that ships none receives a short guide built from its own description.</summary>
    private static HelpGuide ReadToolGuide(IDeveloperTool tool, IReadOnlyDictionary<string, string> toolGuides)
    {
        if (toolGuides.TryGetValue(tool.Id, out var markdown))
        {
            try
            {
                return HelpMarkdown.Parse(markdown) with { Title = tool.Name };
            }
            catch (InvalidDataException error)
            {
                return new HelpGuide(tool.Name,
                [
                    new HelpParagraph(ReadDescription(tool)),
                    new HelpNote(HelpMarkdown.ParseInline(
                        $"This tool's guide could not be displayed: {error.Message} Ask the plug-in author to correct help.md. The tool remains available."))
                ]);
            }
        }

        return new HelpGuide(tool.Name,
        [
            new HelpParagraph(ReadDescription(tool)),
            new HelpNote(HelpMarkdown.ParseInline(
                "This tool did not come with a guide. Open the tool and expand **Workflow help** at the top of its workspace."))
        ]);
    }

    /// <summary>Preserves literal tool metadata and explains excessive descriptions without preventing startup.</summary>
    private static HelpText ReadDescription(IDeveloperTool tool) => HelpMarkdown.PlainText(
        tool.Description.Length <= HelpContentLimits.MaximumCharacters
            ? tool.Description
            : "This tool's description exceeds the guide display limit. Ask the plug-in author to shorten it.");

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
