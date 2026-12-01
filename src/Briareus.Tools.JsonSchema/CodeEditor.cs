using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;

namespace Briareus.Tools.JsonSchema;

/// <summary>Applies the workspace palette and keyboard navigation to an AvalonEdit editor.</summary>
public class CodeEditor : TextEditor
{
    /// <summary>Initializes the shared preferences for source and preview editors.</summary>
    public CodeEditor()
    {
        Options.ConvertTabsToSpaces = true;
        Options.IndentationSize = 4;
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
        TextArea.SetResourceReference(TextArea.SelectionBrushProperty, SystemColors.HighlightBrushKey);
        TextArea.SetResourceReference(TextArea.SelectionForegroundProperty, SystemColors.HighlightTextBrushKey);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
        Loaded += SubscribeToHighContrastChanges;
        Unloaded += UnsubscribeFromHighContrastChanges;
    }

    /// <summary>Gets whether plain Tab keystrokes are available to the editor for indentation.</summary>
    protected virtual bool AcceptsIndentationKeys => false;

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new CodeEditorAutomationPeer(this);

    /// <inheritdoc />
    protected override IVisualLineTransformer CreateColorizer(IHighlightingDefinition highlightingDefinition) =>
        new WorkspaceColorizer(highlightingDefinition);

    /// <summary>Provides a keyboard route out of the editor and a shortcut for inserting indentation.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs args)
    {
        switch (args.Key, Keyboard.Modifiers)
        {
            case (Key.Tab, ModifierKeys.None or ModifierKeys.Shift) when !AcceptsIndentationKeys || IsReadOnly:
            case (Key.Tab, ModifierKeys.Control or (ModifierKeys.Control | ModifierKeys.Shift)) when AcceptsIndentationKeys:
                var direction = (Keyboard.Modifiers & ModifierKeys.Shift) != 0
                    ? FocusNavigationDirection.Previous
                    : FocusNavigationDirection.Next;
                args.Handled = TextArea.MoveFocus(new TraversalRequest(direction));
                break;
            case (Key.I, ModifierKeys.Control) when !IsReadOnly:
                TextArea.Selection.ReplaceSelectionWithText(new string(' ', Options.IndentationSize));
                args.Handled = true;
                break;
        }

        base.OnPreviewKeyDown(args);
    }

    /// <summary>Focuses the editor and reveals a character or insertion point.</summary>
    protected void GoToOffset(int offset)
    {
        TextArea.Focus();
        TextArea.ClearSelection();
        CaretOffset = Math.Clamp(offset, 0, Document.TextLength);
        TextArea.Caret.BringCaretToView();
    }

    /// <summary>Retains AvalonEdit's automation patterns and applies the editor's read-only setting to Value writes.</summary>
    private sealed class CodeEditorAutomationPeer(CodeEditor editor) : TextEditorAutomationPeer(editor), IValueProvider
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

    /// <summary>Connects a visible editor to operating system accessibility changes.</summary>
    private void SubscribeToHighContrastChanges(object sender, RoutedEventArgs args)
    {
        SystemParameters.StaticPropertyChanged += RedrawWhenHighContrastChanges;
        TextArea.TextView.Redraw();
    }

    /// <summary>Releases the system event when the editor leaves the visual tree.</summary>
    private void UnsubscribeFromHighContrastChanges(object sender, RoutedEventArgs args) =>
        SystemParameters.StaticPropertyChanged -= RedrawWhenHighContrastChanges;

    /// <summary>Applies the current operating system high-contrast preference.</summary>
    private void RedrawWhenHighContrastChanges(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SystemParameters.HighContrast))
        {
            TextArea.TextView.Redraw();
        }
    }

    /// <summary>Recolors AvalonEdit's language tokens without modifying its highlighting rules.</summary>
    private sealed class WorkspaceColorizer(IHighlightingDefinition definition) : HighlightingColorizer(definition)
    {
        private readonly Dictionary<HighlightingColor, HighlightingColor> colors = new();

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
                    themed.Foreground = new SimpleHighlightingBrush(GetTokenColor(color.Name));
                }

                themed.Freeze();
                colors.Add(color, themed);
            }

            base.ApplyColorToElement(element, themed);
        }

        /// <summary>Returns readable dark-theme colors for JSON and C# token categories.</summary>
        private static Color GetTokenColor(string? token) => token switch
        {
            "Comment" or "DocComment" => Color.FromRgb(149, 175, 153),
            "String" or "Char" => Color.FromRgb(237, 182, 141),
            "Number" or "NumberLiteral" or "Bool" or "TrueFalse" or "Null" or "NullOrValueKeywords"
                => Color.FromRgb(246, 209, 135),
            "FieldName" or "MethodCall" => Color.FromRgb(142, 213, 244),
            "Punctuation" or "StringInterpolation" => Color.FromRgb(188, 204, 222),
            "ReferenceTypeKeywords" or "ValueTypeKeywords" or "TypeKeywords" or "SemanticKeywords"
                => Color.FromRgb(131, 216, 200),
            _ => Color.FromRgb(204, 187, 245)
        };
    }
}
