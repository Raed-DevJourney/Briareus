using System.Net;
using Briareus.Tools.NetworkMonitor;
using Xunit;

namespace Briareus.Tests;

/// <summary>Verifies telemetry math and guards without sending traffic or reading machine-specific data.</summary>
public sealed class NetworkTelemetryTests
{
    private static readonly DateTimeOffset Baseline = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Recognizes the address and hardware columns regardless of ARP entry label.</summary>
    [Theory]
    [InlineData("  192.168.1.42   02-13-a4-9e-00-04   dynamic", "192.168.1.42", "02:13:A4:9E:00:04")]
    [InlineData("\t10.10.0.2\t0a-bb-cc-dd-ee-01   statique", "10.10.0.2", "0A:BB:CC:DD:EE:01")]
    public void ParseLine_ExtractsUnicastCacheEntry(string line, string address, string macAddress) =>
        Assert.Equal(new NetworkNeighbor(address, macAddress), WindowsNeighborCache.ParseLine(line));

    /// <summary>Ignores headings, malformed rows, and entries that cannot identify a device.</summary>
    [Theory]
    [InlineData("Interface: 192.168.1.1 --- 0x12")]
    [InlineData("Internet Address   Physical Address   Type")]
    [InlineData("192.168.1.2  ff-ff-ff-ff-ff-ff  static")]
    [InlineData("192.168.1.3  00-00-00-00-00-00  invalid")]
    [InlineData("192.168.1.4  01-00-5e-01-02-03  static")]
    [InlineData("192.168.1.5  02-00-00-00-00  dynamic")]
    [InlineData("224.0.0.1    02-00-00-00-00-01  static")]
    [InlineData("127.0.0.1    02-00-00-00-00-01  static")]
    [InlineData("fe80::1      02-00-00-00-00-01  dynamic")]
    public void ParseLine_RejectsNonDeviceRows(string line) =>
        Assert.Null(WindowsNeighborCache.ParseLine(line));

    /// <summary>Checks that availability targets identify individual destinations.</summary>
    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("192.168.1.5", true)]
    [InlineData("::1", true)]
    [InlineData("::ffff:192.168.2.1", true)]
    [InlineData("0.0.0.0", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("239.1.4.1", false)]
    [InlineData("::ffff:239.1.4.1", false)]
    [InlineData("ff02::1", false)]
    [InlineData("::", false)]
    public void IsUnicast_RejectsWildcardBroadcastAndMulticastDestinations(string address, bool allowed) =>
        Assert.Equal(allowed, NetworkTelemetry.IsUnicast(IPAddress.Parse(address)));

    /// <summary>Rejects a subnet-shaped target without performing resolution or making a connection.</summary>
    [Fact]
    public async Task ProbeAsync_RejectsSubnetInput()
    {
        var target = new NetworkTarget(Guid.NewGuid(), "Fixture", "192.168.10.0/24", 443, "", "", null, true);
        var sample = await new NetworkTelemetry().ProbeAsync(target, CancellationToken.None);

        Assert.Equal(target.Id, sample.TargetId);
        Assert.False(sample.PingSucceeded);
        Assert.False(sample.ServiceSucceeded);
        Assert.Null(sample.LatencyMilliseconds);
        Assert.Contains("unicast IP address", sample.Detail, StringComparison.Ordinal);
    }

    /// <summary>Keeps a paused target from starting a new check.</summary>
    [Fact]
    public async Task ProbeAsync_SkipsDisabledTarget()
    {
        var target = new NetworkTarget(Guid.NewGuid(), "Fixture", "127.0.0.1", null, "", "", null, false);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new NetworkTelemetry().ProbeAsync(target, CancellationToken.None));
    }

    /// <summary>Converts byte deltas to rates and uses the busier direction for full-duplex utilization.</summary>
    [Fact]
    public void CalculateRates_ReportsRatesAndLinkUtilization()
    {
        var previous = new InterfaceByteCounters(100, 300, Baseline);
        var current = new InterfaceByteCounters(350, 800, Baseline.AddSeconds(2));

        var rates = LocalNetworkSampler.CalculateRates(previous, current, 4000);

        Assert.Equal(1000, rates.ReceivedBitsPerSecond);
        Assert.Equal(2000, rates.SentBitsPerSecond);
        Assert.Equal(50, rates.UtilizationPercent);
    }

    /// <summary>Tracks data rates even when the adapter has no known maximum speed.</summary>
    [Fact]
    public void CalculateRates_UnknownSpeedHasNoUtilization()
    {
        var previous = new InterfaceByteCounters(100, 300, Baseline);
        var current = new InterfaceByteCounters(200, 300, Baseline.AddSeconds(1));

        var rates = LocalNetworkSampler.CalculateRates(previous, current, 0);

        Assert.Equal(800, rates.ReceivedBitsPerSecond);
        Assert.Equal(0, rates.SentBitsPerSecond);
        Assert.Null(rates.UtilizationPercent);
    }

    /// <summary>Avoids a false bandwidth spike on reset, reactivation, or duplicate timestamps.</summary>
    [Fact]
    public void CalculateRates_RequiresAMonotonicBaseline()
    {
        var previous = new InterfaceByteCounters(100, 300, Baseline);
        var reset = new InterfaceByteCounters(50, 300, Baseline.AddSeconds(1));
        var duplicate = new InterfaceByteCounters(150, 350, Baseline);
        var unavailable = (0.0, 0.0, (double?)null);

        Assert.Equal(unavailable, LocalNetworkSampler.CalculateRates(null, previous, 4000));
        Assert.Equal(unavailable, LocalNetworkSampler.CalculateRates(previous, reset, 4000));
        Assert.Equal(unavailable, LocalNetworkSampler.CalculateRates(previous, duplicate, 4000));
    }

    /// <summary>Accounts for the idle time already included in the Windows kernel counter.</summary>
    [Fact]
    public void CalculateCpuPercent_SubtractsIdleTicksOnce()
    {
        var previous = new WindowsCpuTicks(30, 80, 40);
        var current = new WindowsCpuTicks(55, 120, 50);

        Assert.Equal(50, WindowsSystemCounters.CalculateCpuPercent(previous, current));
        Assert.Null(WindowsSystemCounters.CalculateCpuPercent(null, current));
        Assert.Null(WindowsSystemCounters.CalculateCpuPercent(current, previous));
        Assert.Null(WindowsSystemCounters.CalculateCpuPercent(previous, new WindowsCpuTicks(55, 90, 60)));
    }
}
