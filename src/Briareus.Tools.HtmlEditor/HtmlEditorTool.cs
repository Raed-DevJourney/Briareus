using System.Windows;
using Briareus.Contracts;

namespace Briareus.Tools.HtmlEditor;

/// <summary>Registers the local HTML and CSS editor with the Briareus host.</summary>
public sealed class HtmlEditorTool : IDeveloperTool
{
    /// <inheritdoc />
    public string Id => "html-editor";

    /// <inheritdoc />
    public string Name => "HTML/CSS Editor";

    /// <inheritdoc />
    public string Description => "Edit HTML and CSS, preview layouts, and export a standalone page.";

    /// <inheritdoc />
    public FrameworkElement CreateView() => new HtmlEditorView();
}
