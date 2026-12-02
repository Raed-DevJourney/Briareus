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

namespace Briareus.Tools.HtmlEditor;

/// <summary>Provides the source tabs with syntax colors, in-file search, and keyboard navigation.</summary>
public sealed class HtmlSourceEditor : TextEditor
{
    private const string CssSyntax = """
        <SyntaxDefinition name="CSS" extensions=".css" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" foreground="#95AF99" />
          <Color name="String" foreground="#EDB68D" />
          <Color name="AtRule" foreground="#CCBBF5" />
          <Color name="Attributes" foreground="#8ED5F4" />
          <Color name="Digits" foreground="#F6D187" />
          <Color name="Tags" foreground="#83D8C8" />
          <RuleSet>
            <Span color="Comment" multiline="true">
              <Begin>/\*</Begin>
              <End>\*/</End>
            </Span>
            <Span color="String">
              <Begin>"</Begin>
              <End>(?&lt;!\\)(?:\\\\)*"</End>
            </Span>
            <Span color="String">
              <Begin>'</Begin>
              <End>(?&lt;!\\)(?:\\\\)*'</End>
            </Span>
            <Rule color="AtRule">@[-\w]+</Rule>
            <Rule color="Attributes">(?:^|[;{])\s*[-a-zA-Z][\w-]*(?=\s*:(?!:))</Rule>
            <Rule color="Digits">\#[0-9a-fA-F]{3,8}\b</Rule>
            <Rule color="Digits">\b[0-9]+(?:\.[0-9]+)?(?:%|[A-Za-z]+)?</Rule>
            <Rule color="Tags">[.#][-a-zA-Z_][\w-]*</Rule>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private const string TypeScriptSyntax = """
        <SyntaxDefinition name="TypeScript" extensions=".ts" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="TypeKeyword" foreground="#83D8C8" />
          <RuleSet>
            <Keywords color="TypeKeyword">
              <Word>any</Word>
              <Word>abstract</Word>
              <Word>asserts</Word>
              <Word>boolean</Word>
              <Word>declare</Word>
              <Word>enum</Word>
              <Word>implements</Word>
              <Word>infer</Word>
              <Word>interface</Word>
              <Word>keyof</Word>
              <Word>namespace</Word>
              <Word>never</Word>
              <Word>number</Word>
              <Word>readonly</Word>
              <Word>satisfies</Word>
              <Word>string</Word>
              <Word>type</Word>
              <Word>unknown</Word>
            </Keywords>
            <Import ruleSet="JavaScript/" />
          </RuleSet>
        </SyntaxDefinition>
        """;

    private readonly SearchPanel searchPanel;
    private readonly DiagnosticRenderer diagnosticRenderer;

    /// <summary>Creates a source editor using the workspace palette and native selection colors.</summary>
    public HtmlSourceEditor()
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
        Loaded += OnEditorLoaded;
        Unloaded += OnEditorUnloaded;
    }

    /// <summary>Loads the local highlighting rules for the stylesheet tab.</summary>
    internal static IHighlightingDefinition CreateCssHighlighting() => LoadHighlighting(CssSyntax);

    /// <summary>Loads TypeScript keywords over the built-in JavaScript highlighting rules.</summary>
    internal static IHighlightingDefinition CreateTypeScriptHighlighting() => LoadHighlighting(TypeScriptSyntax);

    /// <summary>Highlights the current diagnostics in their visible source locations.</summary>
    internal void SetDiagnostics(IReadOnlyList<HtmlDiagnostic> diagnostics)
    {
        diagnosticRenderer.Spans = diagnostics.Select(diagnostic =>
        {
            var line = GetDiagnosticLine(diagnostic);
            var offset = GetDiagnosticOffset(line, diagnostic);
            var remaining = line.EndOffset - offset;
            var length = Math.Clamp(diagnostic.Length, Math.Min(1, remaining), remaining);
            return new DiagnosticSpan(offset, length, diagnostic.IsWarning);
        }).Distinct().ToArray();
        TextArea.TextView.InvalidateLayer(diagnosticRenderer.Layer);
    }

    /// <summary>Focuses and reveals a diagnostic in the editable source.</summary>
    internal void GoToDiagnostic(HtmlDiagnostic diagnostic)
    {
        TextArea.Focus();
        TextArea.ClearSelection();
        CaretOffset = GetDiagnosticOffset(GetDiagnosticLine(diagnostic), diagnostic);
        TextArea.Caret.BringCaretToView();
    }

    /// <summary>Loads a trusted syntax definition with references to AvalonEdit's standard definitions.</summary>
    private static IHighlightingDefinition LoadHighlighting(string syntax)
    {
        using var text = new StringReader(syntax);
        using var reader = XmlReader.Create(text);
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }

    /// <summary>Finds the nearest document line when a compiler reports a location at end of input.</summary>
    private DocumentLine GetDiagnosticLine(HtmlDiagnostic diagnostic) =>
        Document.GetLineByNumber(Math.Clamp(diagnostic.Line, 1, Document.LineCount));

    /// <summary>Clamps a one-based diagnostic column to a valid source or insertion position.</summary>
    private static int GetDiagnosticOffset(DocumentLine line, HtmlDiagnostic diagnostic) =>
        line.Offset + Math.Clamp(diagnostic.Column - 1, 0, line.Length);

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new SourceAutomationPeer(this);

    /// <inheritdoc />
    protected override IVisualLineTransformer CreateColorizer(IHighlightingDefinition highlightingDefinition) =>
        new SourceColorizer(highlightingDefinition);

    /// <summary>Provides a keyboard route out of the editor while preserving Tab indentation.</summary>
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

    /// <summary>Refreshes token colors and observes high-contrast changes while the tab is visible.</summary>
    private void OnEditorLoaded(object sender, RoutedEventArgs args)
    {
        SystemParameters.StaticPropertyChanged += OnSystemPreferenceChanged;
        TextArea.TextView.Redraw();
    }

    /// <summary>Releases system subscriptions and hides the search panel when the editor is detached.</summary>
    private void OnEditorUnloaded(object sender, RoutedEventArgs args)
    {
        SystemParameters.StaticPropertyChanged -= OnSystemPreferenceChanged;
        searchPanel.Close();
    }

    /// <summary>Refreshes highlighting after an operating system contrast change.</summary>
    private void OnSystemPreferenceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SystemParameters.HighContrast))
        {
            TextArea.TextView.Redraw();
        }
    }

    /// <summary>Exposes the source through AvalonEdit's normal automation patterns.</summary>
    private sealed class SourceAutomationPeer(HtmlSourceEditor editor) : TextEditorAutomationPeer(editor), IValueProvider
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
                throw new InvalidOperationException("The source is currently read-only.");
            }

            editor.Text = value;
        }
    }

    /// <summary>Adapts AvalonEdit token colors to the workspace background.</summary>
    private sealed class SourceColorizer(IHighlightingDefinition definition) : HighlightingColorizer(definition)
    {
        private readonly Dictionary<HighlightingColor, HighlightingColor> palette = new();

        /// <inheritdoc />
        protected override void ApplyColorToElement(VisualLineElement element, HighlightingColor color)
        {
            if (SystemParameters.HighContrast)
            {
                return;
            }

            if (!palette.TryGetValue(color, out var themed))
            {
                themed = color.Clone();
                themed.Background = null;
                if (color.Foreground is not null)
                {
                    themed.Foreground = new SimpleHighlightingBrush(GetTokenColor(color.Name));
                }

                themed.Freeze();
                palette.Add(color, themed);
            }

            base.ApplyColorToElement(element, themed);
        }

        /// <summary>Maps source token categories to readable dark-theme colors.</summary>
        private static Color GetTokenColor(string? category) => category switch
        {
            "Comment" or "DocComment" => Color.FromRgb(149, 175, 153),
            "String" or "Char" => Color.FromRgb(237, 182, 141),
            "Digits" or "Number" or "NumberLiteral" or "EntityReference" or "Entities" =>
                Color.FromRgb(246, 209, 135),
            "Attributes" or "UnknownAttribute" or "Assignment" => Color.FromRgb(142, 213, 244),
            "HtmlTag" or "Tags" or "Slash" or "TypeKeyword" => Color.FromRgb(131, 216, 200),
            _ => Color.FromRgb(204, 187, 245)
        };
    }

    /// <summary>Identifies the physical editor span and severity of a diagnostic.</summary>
    private readonly record struct DiagnosticSpan(int Offset, int Length, bool IsWarning);

    /// <summary>Draws wavy source underlines without modifying the editor text or syntax colors.</summary>
    private sealed class DiagnosticRenderer(HtmlSourceEditor editor) : IBackgroundRenderer
    {
        /// <summary>Gets or sets the diagnostic spans to draw.</summary>
        internal IReadOnlyList<DiagnosticSpan> Spans { get; set; } = [];

        /// <inheritdoc />
        public KnownLayer Layer => KnownLayer.Selection;

        /// <inheritdoc />
        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (Spans.Count == 0 || !textView.VisualLinesValid || textView.Document is not { } document)
            {
                return;
            }

            var errorPen = new Pen(editor.TryFindResource("ErrorBrush") as Brush ?? Brushes.PaleVioletRed, 1.45);
            var warningPen = new Pen(editor.TryFindResource("WarningBrush") as Brush ?? Brushes.DarkGoldenrod, 1.45);
            foreach (var span in Spans)
            {
                var offset = Math.Clamp(span.Offset, 0, document.TextLength);
                var length = Math.Clamp(span.Length, 0, document.TextLength - offset);
                var segment = new TextSegment { StartOffset = offset, Length = length };
                foreach (var bounds in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment, false))
                {
                    DrawUnderline(drawingContext, span.IsWarning ? warningPen : errorPen, bounds, textView.ActualWidth);
                }
            }
        }

        /// <summary>Draws the visible part of a diagnostic, including an insertion point.</summary>
        private static void DrawUnderline(DrawingContext drawing, Pen pen, Rect bounds, double viewportWidth)
        {
            const double step = 2;
            var left = Math.Max(0, bounds.Left);
            var right = Math.Min(viewportWidth, bounds.Left + Math.Max(8, bounds.Width));
            if (right <= left)
            {
                return;
            }

            var baseline = bounds.Bottom - 1;
            var wave = new StreamGeometry();
            using (var path = wave.Open())
            {
                path.BeginFigure(new Point(left, baseline), isFilled: false, isClosed: false);
                var raised = true;
                for (var x = left + step; x < right; x += step)
                {
                    path.LineTo(new Point(x, baseline - (raised ? step : 0)), isStroked: true, isSmoothJoin: false);
                    raised = !raised;
                }

                path.LineTo(new Point(right, baseline), isStroked: true, isSmoothJoin: false);
            }

            drawing.DrawGeometry(null, pen, wave);
        }
    }
}
