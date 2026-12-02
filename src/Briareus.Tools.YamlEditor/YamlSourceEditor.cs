using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;
using ICSharpCode.AvalonEdit.Rendering;
using ICSharpCode.AvalonEdit.Search;

namespace Briareus.Tools.YamlEditor;

/// <summary>Provides YAML-aware editing, search, and source-location navigation.</summary>
public sealed class YamlSourceEditor : TextEditor
{
    private const string YamlHighlighting = """
        <SyntaxDefinition name="YAML" extensions=".yml;.yaml" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" foreground="#A4B7A6" />
          <Color name="MappingKey" foreground="#8ED5F4" />
          <Color name="String" foreground="#EDB68D" />
          <Color name="Value" foreground="#F6D187" />
          <Color name="Marker" foreground="#83D8C8" />
          <Color name="Reference" foreground="#CCBBF5" />
          <RuleSet>
            <Rule color="Comment">(?&lt;!\S)\#.*$</Rule>
            <Rule color="String">'(?:[^']|'')*'</Rule>
            <Rule color="String">(?&lt;!\\)"(?:[^"\\]|\\.)*"</Rule>
            <Rule color="MappingKey">(?&lt;![\w.-])[\w][\w.-]*(?=\s*:(?:[\s,\[\]{}]|$))</Rule>
            <Rule color="Marker">^(?:---|\.\.\.)(?=\s|$)|(?&lt;!\S)[?-](?=\s|$)</Rule>
            <Rule color="Reference">(?&lt;!\S)[&amp;*!][^\s,\[\]{}]+|^%[A-Z]+</Rule>
            <Rule color="Value">(?&lt;![\w.-])(?:true|false|null|True|False|Null|TRUE|FALSE|NULL|[-+]?[0-9]+(?:\.[0-9]+)?)(?![\w.-])</Rule>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private static readonly Lazy<IHighlightingDefinition> Highlighting = new(LoadHighlighting);
    private readonly SearchPanel searchPanel;
    private readonly DiagnosticRenderer diagnosticRenderer;

    /// <summary>Initializes YAML highlighting, space-based indentation, search, and diagnostic markers.</summary>
    public YamlSourceEditor()
    {
        Options.ConvertTabsToSpaces = true;
        Options.IndentationSize = 2;
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
        TextArea.SetResourceReference(TextArea.SelectionBrushProperty, SystemColors.HighlightBrushKey);
        TextArea.SetResourceReference(TextArea.SelectionForegroundProperty, SystemColors.HighlightTextBrushKey);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);

        searchPanel = SearchPanel.Install(TextArea);
        searchPanel.SetResourceReference(SearchPanel.MarkerBrushProperty, "SelectedBackgroundBrush");
        diagnosticRenderer = new DiagnosticRenderer(this);
        TextArea.TextView.BackgroundRenderers.Add(diagnosticRenderer);
        SyntaxHighlighting = Highlighting.Value;
        Loaded += OnEditorLoaded;
        Unloaded += OnEditorUnloaded;
    }

    /// <summary>Updates source markers without changing editable text.</summary>
    internal void SetDiagnostics(IReadOnlyList<YamlDiagnostic> diagnostics)
    {
        diagnosticRenderer.Markers = diagnostics.Select(diagnostic =>
        {
            var line = GetDiagnosticLine(diagnostic);
            var offset = GetDiagnosticOffset(line, diagnostic);
            return new TextSegment { StartOffset = offset, Length = offset < line.EndOffset ? 1 : 0 };
        }).ToArray();
        TextArea.TextView.InvalidateLayer(diagnosticRenderer.Layer);
    }

    /// <summary>Focuses the editor and reveals the insertion position reported by the validator.</summary>
    internal void GoToDiagnostic(YamlDiagnostic diagnostic)
    {
        TextArea.Focus();
        TextArea.ClearSelection();
        CaretOffset = GetDiagnosticOffset(GetDiagnosticLine(diagnostic), diagnostic);
        TextArea.Caret.BringCaretToView();
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new YamlSourceAutomationPeer(this);

    /// <inheritdoc />
    protected override IVisualLineTransformer CreateColorizer(IHighlightingDefinition highlightingDefinition) =>
        new ContrastAwareColorizer(highlightingDefinition);

    /// <summary>Lets keyboard users leave the editor while plain Tab inserts spaces.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs args)
    {
        if (args.Key == Key.Tab &&
            Keyboard.Modifiers is ModifierKeys.Control or (ModifierKeys.Control | ModifierKeys.Shift))
        {
            var direction = (Keyboard.Modifiers & ModifierKeys.Shift) == 0
                ? FocusNavigationDirection.Next
                : FocusNavigationDirection.Previous;
            args.Handled = TextArea.MoveFocus(new TraversalRequest(direction));
        }

        base.OnPreviewKeyDown(args);
    }

    /// <summary>Loads the built-in YAML editor colors without reading user-authored highlighting definitions.</summary>
    private static IHighlightingDefinition LoadHighlighting()
    {
        using var syntax = new StringReader(YamlHighlighting);
        using var reader = XmlReader.Create(syntax);
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }

    /// <summary>Finds the nearest valid editor line when a report points past end of input.</summary>
    private DocumentLine GetDiagnosticLine(YamlDiagnostic diagnostic) =>
        Document.GetLineByNumber(Math.Clamp(diagnostic.Line, 1, Document.LineCount));

    /// <summary>Converts a one-based diagnostic column to a valid insertion position.</summary>
    private static int GetDiagnosticOffset(DocumentLine line, YamlDiagnostic diagnostic) =>
        line.Offset + Math.Clamp(diagnostic.Column - 1, 0, line.Length);

    /// <summary>Observes changes to Windows contrast settings while the editor is visible.</summary>
    private void OnEditorLoaded(object sender, RoutedEventArgs args)
    {
        SystemParameters.StaticPropertyChanged += OnSystemSettingsChanged;
        TextArea.TextView.Redraw();
    }

    /// <summary>Releases the Windows event subscription and closes editor search on navigation.</summary>
    private void OnEditorUnloaded(object sender, RoutedEventArgs args)
    {
        SystemParameters.StaticPropertyChanged -= OnSystemSettingsChanged;
        searchPanel.Close();
    }

    /// <summary>Refreshes the editor after an operating-system contrast change.</summary>
    private void OnSystemSettingsChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SystemParameters.HighContrast))
        {
            TextArea.TextView.Redraw();
        }
    }

    /// <summary>Exposes the editor value for accessibility clients while preserving undo tracking.</summary>
    private sealed class YamlSourceAutomationPeer(YamlSourceEditor editor) : TextEditorAutomationPeer(editor), IValueProvider
    {
        /// <inheritdoc />
        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Value ? this : base.GetPattern(patternInterface);

        /// <inheritdoc />
        bool IValueProvider.IsReadOnly => editor.IsReadOnly;

        /// <inheritdoc />
        string IValueProvider.Value => editor.Text;

        /// <inheritdoc />
        void IValueProvider.SetValue(string value)
        {
            if (editor.IsReadOnly)
            {
                throw new InvalidOperationException("The YAML source is currently read-only.");
            }

            editor.Document.Replace(0, editor.Document.TextLength, value);
        }
    }

    /// <summary>Lets Windows contrast text colors take precedence over syntax highlighting.</summary>
    private sealed class ContrastAwareColorizer(IHighlightingDefinition definition) : HighlightingColorizer(definition)
    {
        /// <inheritdoc />
        protected override void ApplyColorToElement(VisualLineElement element, HighlightingColor color)
        {
            if (!SystemParameters.HighContrast)
            {
                base.ApplyColorToElement(element, color);
            }
        }
    }

    /// <summary>Draws validation marks on the editor without changing selection or source colors.</summary>
    private sealed class DiagnosticRenderer(YamlSourceEditor editor) : IBackgroundRenderer
    {
        /// <summary>Gets or sets the location and extent of each source marker.</summary>
        internal TextSegment[] Markers { get; set; } = [];

        /// <inheritdoc />
        public KnownLayer Layer => KnownLayer.Selection;

        /// <inheritdoc />
        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (Markers.Length == 0 || !textView.VisualLinesValid)
            {
                return;
            }

            var stroke = SystemParameters.HighContrast
                ? SystemColors.WindowTextBrush
                : editor.TryFindResource("ErrorBrush") as Brush ?? Brushes.PaleVioletRed;
            var pen = new Pen(stroke, 1.6);
            foreach (var marker in Markers)
            {
                foreach (var bounds in BackgroundGeometryBuilder.GetRectsForSegment(textView, marker, false))
                {
                    var left = Math.Max(0, bounds.Left);
                    var right = Math.Min(textView.ActualWidth, bounds.Left + Math.Max(7, bounds.Width));
                    if (right > left)
                    {
                        drawingContext.DrawLine(pen, new Point(left, bounds.Bottom - 1), new Point(right, bounds.Bottom - 1));
                    }
                }
            }
        }
    }
}
