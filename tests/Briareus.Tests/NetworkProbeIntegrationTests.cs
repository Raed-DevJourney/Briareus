using System.Net;
using System.Net.Sockets;
using Briareus.Tools.NetworkMonitor;
using Xunit;

namespace Briareus.Tests;

/// <summary>Exercises the service probe against a local test listener.</summary>
public sealed class NetworkProbeIntegrationTests
{
    /// <summary>Confirms the configured TCP service can be checked on loopback.</summary>
    [Fact]
    public async Task ProbeAsync_RecordsAnAvailableLoopbackService()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var target = new NetworkTarget(Guid.NewGuid(), "Local listener", "127.0.0.1", port,
            "Test network", "Service", null, Enabled: true);

        var sample = await new NetworkTelemetry().ProbeAsync(target, deadline.Token);

        Assert.Equal(target.Id, sample.TargetId);
        Assert.True(sample.ServiceSucceeded);
    }
}
