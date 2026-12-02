using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Briareus.Desktop.Help;

/// <summary>Shows the Briareus guide: a searchable list of topics beside the guide being read.</summary>
/// <remarks>
/// The window is not modal, so a guide can stay open beside the tool it describes. Finding topics and
/// laying out a guide are done by <see cref="HelpLibrary"/> and <see cref="HelpDocumentRenderer"/>; this
/// class only connects them to the controls.
/// </remarks>
public partial class HelpWindow : Window
{
    private readonly HelpLibrary library;
    private readonly ListCollectionView topics;

    /// <summary>Lists the topics of a library, grouped under their headings.</summary>
    /// <param name="library">The guides to show.</param>
    internal HelpWindow(HelpLibrary library)
    {
        this.library = library;
        topics = new ListCollectionView(library.Topics.ToList());
        topics.GroupDescriptions.Add(new PropertyGroupDescription(nameof(HelpTopic.Group)));

        InitializeComponent();
        TopicList.ItemsSource = topics;
    }

    /// <summary>Opens a topic, clearing any search that would hide it.</summary>
    /// <param name="topicId">A tool identifier or the name of a general topic. An unknown value opens the overview.</param>
    internal void ShowTopic(string? topicId)
    {
        var topic = library.Find(topicId) ?? library.Find(HelpLibrary.OverviewTopicId) ?? library.Topics[0];
        if (!topics.Contains(topic))
        {
            SearchBox.Clear();
        }

        TopicList.SelectedItem = topic;
        TopicList.ScrollIntoView(topic);
    }

    /// <summary>Lists the topics that mention the words in the search box and keeps a topic open.</summary>
    private void OnSearchChanged(object sender, TextChangedEventArgs args)
    {
        var words = SearchBox.Text.Trim();
        var matches = library.Search(words);

        // A topic that is still listed stays open, so typing does not lose the reader's place.
        topics.Filter = topic => matches.Contains((HelpTopic)topic);
        TopicList.SelectedItem ??= matches.FirstOrDefault();

        SearchStatus.Text = (words.Length, matches.Count) switch
        {
            (0, _) => string.Empty,
            (_, 0) => $"No topic mentions “{words}”. Try a shorter or different word.",
            (_, 1) => $"1 topic mentions “{words}”.",
            _ => $"{matches.Count} topics mention “{words}”."
        };
        UIElementAutomationPeer.CreatePeerForElement(SearchStatus)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Lays out the chosen topic and lists its sections.</summary>
    private void OnTopicSelected(object sender, SelectionChangedEventArgs args)
    {
        if (TopicList.SelectedItem is not HelpTopic topic)
        {
            Reader.Document = null;
            SectionList.ItemsSource = null;
            return;
        }

        var rendered = HelpDocumentRenderer.Render(topic.Guide);
        Reader.Document = rendered.Document;
        SectionList.ItemsSource = rendered.Sections;
        SectionList.IsEnabled = rendered.Sections.Count > 0;
    }

    /// <summary>Scrolls the guide to the chosen section, then clears the choice so the same section can be chosen again.</summary>
    private void OnSectionSelected(object sender, SelectionChangedEventArgs args)
    {
        if (SectionList.SelectedItem is HelpSection section)
        {
            section.Anchor.BringIntoView();
            SectionList.SelectedItem = null;
        }
    }

    /// <summary>Moves the keyboard focus to the search box and selects its text.</summary>
    private void OnFindRequested(object sender, ExecutedRoutedEventArgs args)
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    /// <summary>Closes the guide and leaves the tools open.</summary>
    private void OnCloseRequested(object sender, ExecutedRoutedEventArgs args) => Close();
}
