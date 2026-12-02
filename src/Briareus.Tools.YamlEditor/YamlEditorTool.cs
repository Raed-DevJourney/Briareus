using System.Windows;
using Briareus.Contracts;

namespace Briareus.Tools.YamlEditor;

/// <summary>Registers the local YAML editing and validation workspace.</summary>
public sealed class YamlEditorTool : IDeveloperTool
{
    /// <inheritdoc />
    public string Id => "yaml-editor";

    /// <inheritdoc />
    public string Name => "YAML Editor";

    /// <inheritdoc />
    public string Description => "Edit YAML with space-based indentation and validate documents locally.";

    /// <inheritdoc />
    public FrameworkElement CreateView() => new YamlEditorView();
}
