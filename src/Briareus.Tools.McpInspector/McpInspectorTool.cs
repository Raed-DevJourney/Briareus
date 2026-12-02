using System.Windows;
using Briareus.Contracts;

namespace Briareus.Tools.McpInspector;

/// <summary>Registers the developer workspace for inspecting MCP servers.</summary>
public sealed class McpInspectorTool : IDeveloperTool
{
    /// <inheritdoc />
    public string Id => "mcp-inspector";

    /// <inheritdoc />
    public string Name => "MCP Inspector";

    /// <inheritdoc />
    public string Description => "Connect to MCP servers, exercise their methods, and review protocol traffic.";

    /// <inheritdoc />
    public FrameworkElement CreateView() => new McpInspectorView();
}
