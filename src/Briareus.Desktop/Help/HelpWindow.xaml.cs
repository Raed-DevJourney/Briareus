using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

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
    private bool sectionChosen;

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
    /// <param name="isTool">Whether to look only among installed tools, avoiding collisions with shell topic identifiers.</param>
    internal void ShowTopic(string? topicId, bool isTool = false)
    {
        var topic = (isTool ? library.FindTool(topicId) : library.Find(topicId))
            ?? library.Find(HelpLibrary.OverviewTopicId) ?? library.Topics[0];
        if (!topics.Contains(topic))
        {
            SearchBox.Clear();
        }

        TopicList.SelectedItem = topic;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => TopicList.ScrollIntoView(topic)));
    }

    /// <summary>Lists the topics that mention the words in the search box and keeps a topic open.</summary>
    private void OnSearchChanged(object sender, TextChangedEventArgs args)
    {
        var words = SearchBox.Text.Trim();
        var matches = library.Search(words);
        var matchedTopics = matches.ToHashSet();

        // A topic that is still listed stays open, so typing does not lose the reader's place.
        topics.Filter = topic => matchedTopics.Contains((HelpTopic)topic);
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
            SectionList.IsEnabled = false;
            EmptyState.Visibility = Visibility.Visible;
            Reader.Visibility = Visibility.Collapsed;
            return;
        }

        EmptyState.Visibility = Visibility.Collapsed;
        Reader.Visibility = Visibility.Visible;
        var rendered = HelpDocumentRenderer.Render(topic.Guide);
        Reader.Document = rendered.Document;
        SectionList.ItemsSource = rendered.Sections;
        SectionList.IsEnabled = rendered.Sections.Count > 0;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => FindScrollViewer(Reader)?.ScrollToHome()));
    }

    /// <summary>Scrolls to a section while preserving the selection for closed-list keyboard navigation.</summary>
    private void OnSectionSelected(object sender, SelectionChangedEventArgs args)
        => ScrollToSelectedSection();

    /// <summary>Starts a fresh section choice without treating cancellation as a committed jump.</summary>
    private void OnSectionDropDownOpened(object sender, EventArgs args) => sectionChosen = false;

    /// <summary>Records an explicit click, including a click on the already-selected section.</summary>
    private void OnSectionItemChosen(object sender, MouseButtonEventArgs args) => sectionChosen = true;

    /// <summary>Revisits a committed section without jumping when the dropdown is dismissed.</summary>
    private void OnSectionDropDownClosed(object sender, EventArgs args)
    {
        if (sectionChosen)
        {
            ScrollToSelectedSection();
        }
    }

    /// <summary>Lets Enter revisit the selected section without resetting arrow-key navigation.</summary>
    private void OnSectionKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter)
        {
            if (SectionList.IsDropDownOpen)
            {
                sectionChosen = true;
            }
            else
            {
                ScrollToSelectedSection();
                args.Handled = true;
            }
        }
    }

    /// <summary>Aligns the selected heading near the top of the document viewport.</summary>
    private void ScrollToSelectedSection()
    {
        if (SectionList.SelectedItem is HelpSection section)
        {
            Reader.UpdateLayout();
            var heading = section.Anchor.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            var start = Reader.Document.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            if (FindScrollViewer(Reader) is { } viewport && !heading.IsEmpty && !start.IsEmpty)
            {
                viewport.ScrollToVerticalOffset(Math.Max(0, heading.Top - start.Top - 12));
            }
        }
    }

    /// <summary>Finds the document viewer's native scrolling surface after its template has been applied.</summary>
    private static ScrollViewer? FindScrollViewer(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is ScrollViewer viewport)
            {
                return viewport;
            }

            if (FindScrollViewer(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    /// <summary>Routes Ctrl+F to topic search even when the document viewer has keyboard focus.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            FocusSearch();
            args.Handled = true;
        }
    }

    /// <summary>Moves the keyboard focus to the search box and selects its text.</summary>
    private void OnFindRequested(object sender, ExecutedRoutedEventArgs args)
        => FocusSearch();

    /// <summary>Focuses and selects topic-search text without invoking the viewer's native Find command.</summary>
    private void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    /// <summary>Closes the guide and leaves the tools open.</summary>
    private void OnCloseRequested(object sender, ExecutedRoutedEventArgs args) => Close();
}
