using System.Windows;
using Briareus.Contracts;

namespace Briareus.Tools.NetworkMonitor;

/// <summary>Registers the local network monitoring workspace with Briareus.</summary>
public sealed class NetworkMonitorTool : IDeveloperTool
{
    /// <inheritdoc />
    public string Id => "network-monitor";

    /// <inheritdoc />
    public string Name => "Network Monitor";

    /// <inheritdoc />
    public string Description => "Monitor managed devices, local adapters, alerts, and availability history.";

    /// <inheritdoc />
    public FrameworkElement CreateView() => new NetworkMonitorView();
}
