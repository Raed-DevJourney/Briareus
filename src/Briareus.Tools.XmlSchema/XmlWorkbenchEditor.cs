using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;
using ICSharpCode.AvalonEdit.Search;

namespace Briareus.Tools.XmlSchema;

/// <summary>Provides editable or read-only XML with language colors and accessible navigation.</summary>
public sealed class XmlWorkbenchEditor : TextEditor
{
    private readonly SearchPanel search;

    /// <summary>Creates an XML editor that uses the workspace and operating system palettes.</summary>
    public XmlWorkbenchEditor()
    {
        SyntaxHighlighting = HighlightingManager.Instance.GetDefinition("XML");
        Options.ConvertTabsToSpaces = true;
        Options.IndentationSize = 2;
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
        TextArea.SetResourceReference(TextArea.SelectionBrushProperty, SystemColors.HighlightBrushKey);
        TextArea.SetResourceReference(TextArea.SelectionForegroundProperty, SystemColors.HighlightTextBrushKey);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
        search = SearchPanel.Install(TextArea);
        search.SetResourceReference(SearchPanel.MarkerBrushProperty, "SelectedBackgroundBrush");
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>Moves the source caret to a one-based parser location.</summary>
    internal void GoToLocation(int line, int column)
    {
        var sourceLine = Document.GetLineByNumber(Math.Clamp(line, 1, Document.LineCount));
        TextArea.Focus();
        TextArea.ClearSelection();
        CaretOffset = sourceLine.Offset + Math.Clamp(column - 1, 0, sourceLine.Length);
        TextArea.Caret.BringCaretToView();
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new EditorPeer(this);

    /// <inheritdoc />
    protected override IVisualLineTransformer CreateColorizer(IHighlightingDefinition highlightingDefinition) =>
        new XmlColorizer(highlightingDefinition);

    /// <inheritdoc />
    protected override void OnPreviewKeyDown(KeyEventArgs args)
    {
        if (args.Key == Key.Tab && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            args.Handled = TextArea.MoveFocus(new TraversalRequest(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)
                ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
        }

        base.OnPreviewKeyDown(args);
    }

    /// <summary>Observes high-contrast settings when the editor enters the visual tree.</summary>
    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        SystemParameters.StaticPropertyChanged += OnSystemPreferenceChanged;
        TextArea.TextView.Redraw();
    }

    /// <summary>Detaches operating system events when the editor leaves the visual tree.</summary>
    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        SystemParameters.StaticPropertyChanged -= OnSystemPreferenceChanged;
        search.Close();
    }

    /// <summary>Refreshes the current source when the high-contrast preference changes.</summary>
    private void OnSystemPreferenceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SystemParameters.HighContrast))
        {
            TextArea.TextView.Redraw();
        }
    }

    /// <summary>Retains AvalonEdit accessibility patterns and protects read-only values.</summary>
    private sealed class EditorPeer(XmlWorkbenchEditor editor) : TextEditorAutomationPeer(editor), IValueProvider
    {
        /// <inheritdoc />
        bool IValueProvider.IsReadOnly => editor.IsReadOnly;

        /// <inheritdoc />
        string IValueProvider.Value => editor.Text;

        /// <inheritdoc />
        void IValueProvider.SetValue(string value)
        {
            if (editor.IsReadOnly)
            {
                throw new InvalidOperationException("This editor is read-only.");
            }

            editor.Text = value;
        }
    }

    /// <summary>Maps AvalonEdit XML token classes to accessible dark-workspace colors.</summary>
    private sealed class XmlColorizer(IHighlightingDefinition definition) : HighlightingColorizer(definition)
    {
        private readonly Dictionary<HighlightingColor, HighlightingColor> colors = [];

        /// <inheritdoc />
        protected override void ApplyColorToElement(VisualLineElement element, HighlightingColor color)
        {
            if (SystemParameters.HighContrast)
            {
                return;
            }

            if (!colors.TryGetValue(color, out var themed))
            {
                themed = color.Clone();
                themed.Background = null;
                if (color.Foreground is not null)
                {
                    themed.Foreground = new SimpleHighlightingBrush(GetColor(color.Name));
                }

                themed.Freeze();
                colors.Add(color, themed);
            }

            base.ApplyColorToElement(element, themed);
        }

        /// <summary>Gets the foreground color for a built-in XML token name.</summary>
        private static Color GetColor(string? token) => token switch
        {
            "Comment" => Color.FromRgb(149, 175, 153),
            "AttributeValue" or "CData" => Color.FromRgb(237, 182, 141),
            "Entity" or "EntityReference" => Color.FromRgb(246, 209, 135),
            "AttributeName" => Color.FromRgb(142, 213, 244),
            "Tag" or "TagName" => Color.FromRgb(131, 216, 200),
            _ => Color.FromRgb(204, 187, 245)
        };
    }
}
