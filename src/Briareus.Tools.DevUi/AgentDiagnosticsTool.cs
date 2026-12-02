using System.Windows;
using Briareus.Contracts;

namespace Briareus.Tools.DevUi;

/// <summary>Registers the local Microsoft DevUI and Foundry agent workspace.</summary>
public sealed class AgentDiagnosticsTool : IDeveloperTool
{
    /// <inheritdoc />
    public string Id => "agent-diagnostics";

    /// <inheritdoc />
    public string Name => "Agent Diagnostics";

    /// <inheritdoc />
    public string Description => "Chat with a sample assistant, connect a model, or test existing Microsoft Foundry agents.";

    /// <inheritdoc />
    public FrameworkElement CreateView() => new AgentDiagnosticsView();
}
