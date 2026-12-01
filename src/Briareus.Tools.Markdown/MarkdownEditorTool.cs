using System.Windows;
using Briareus.Contracts;

namespace Briareus.Tools.Markdown;

/// <summary>Registers the local Markdown authoring workspace.</summary>
public sealed class MarkdownEditorTool : IDeveloperTool
{
    /// <inheritdoc />
    public string Id => "markdown-editor";

    /// <inheritdoc />
    public string Name => "Markdown Editor";

    /// <inheritdoc />
    public string Description => "Write and format Markdown, edit its source, and preview Mermaid diagrams.";

    /// <inheritdoc />
    public FrameworkElement CreateView() => new MarkdownEditorView();
}
