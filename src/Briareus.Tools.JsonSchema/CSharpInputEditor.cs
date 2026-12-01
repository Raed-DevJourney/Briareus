using System.Windows;
using Briareus.JsonSchema.Core;
using ICSharpCode.AvalonEdit.Indentation.CSharp;
using ICSharpCode.AvalonEdit.Search;

namespace Briareus.Tools.JsonSchema;

/// <summary>Provides C# editing commands and inline diagnostic markers for a workspace buffer.</summary>
public sealed class CSharpInputEditor : CodeEditor
{
    private readonly EditorErrorAdornment errorAdornment;
    private readonly SearchPanel findPanel;

    /// <summary>Initializes smart indentation, in-file search, and diagnostic rendering.</summary>
    public CSharpInputEditor()
    {
        TextArea.IndentationStrategy = new CSharpIndentationStrategy(Options);
        errorAdornment = new EditorErrorAdornment(this);
        TextArea.TextView.BackgroundRenderers.Add(errorAdornment);

        findPanel = SearchPanel.Install(TextArea);
        findPanel.SetResourceReference(StyleProperty, "CSharpFindPanel");
        findPanel.SetResourceReference(SearchPanel.MarkerBrushProperty, "SelectedBackgroundBrush");
        Unloaded += CloseFindPanel;
    }

    /// <inheritdoc />
    protected override bool AcceptsIndentationKeys => true;

    /// <summary>Shows the diagnostics for the file currently in the editor.</summary>
    internal void SetDiagnostics(IReadOnlyList<CSharpSourceDiagnostic> diagnostics)
    {
        errorAdornment.Spans = diagnostics.Select(diagnostic => (diagnostic.Offset, diagnostic.Length)).Distinct().ToArray();
        TextArea.TextView.InvalidateLayer(errorAdornment.Layer);
    }

    /// <summary>Focuses the current file at the selected problem.</summary>
    internal void GoTo(CSharpSourceDiagnostic diagnostic) => GoToOffset(diagnostic.Offset);

    /// <summary>Closes the search overlay when leaving the C# editor.</summary>
    private void CloseFindPanel(object sender, RoutedEventArgs args) => findPanel.Close();
}
