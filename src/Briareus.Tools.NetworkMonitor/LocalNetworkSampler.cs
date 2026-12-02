using System.Net.NetworkInformation;

namespace Briareus.Tools.NetworkMonitor;

/// <summary>Samples local network and host counters while maintaining their measurement baselines.</summary>
internal sealed class LocalNetworkSampler
{
    private readonly object sync = new();
    private Dictionary<string, InterfaceByteCounters> priorInterfaces = new(StringComparer.Ordinal);
    private WindowsCpuTicks? priorCpu;

    /// <summary>Reads current local telemetry and calculates rates from the previous samples.</summary>
    internal LocalNetworkSnapshot Read(DateTimeOffset timestamp, IReadOnlySet<string>? pausedInterfaceIds)
    {
        lock (sync)
        {
            var interfaces = ReadInterfaces(timestamp, pausedInterfaceIds);
            var currentCpu = WindowsSystemCounters.ReadCpu();
            var cpuPercent = currentCpu is { } counters
                ? WindowsSystemCounters.CalculateCpuPercent(priorCpu, counters)
                : null;
            priorCpu = currentCpu;

            return new LocalNetworkSnapshot(timestamp, interfaces, cpuPercent,
                WindowsSystemCounters.ReadMemoryPercent(), WindowsSystemCounters.ReadSystemDiskPercent());
        }
    }

    /// <summary>Calculates per-direction rates and link utilization when the counters have a valid baseline.</summary>
    internal static (double ReceivedBitsPerSecond, double SentBitsPerSecond, double? UtilizationPercent) CalculateRates(
        InterfaceByteCounters? prior, InterfaceByteCounters current, long linkBitsPerSecond)
    {
        if (prior is not { } previous)
        {
            return (0, 0, null);
        }

        var elapsed = (current.Timestamp - previous.Timestamp).TotalSeconds;
        if (elapsed <= 0 || current.ReceivedBytes < previous.ReceivedBytes || current.SentBytes < previous.SentBytes)
        {
            return (0, 0, null);
        }

        var received = (current.ReceivedBytes - previous.ReceivedBytes) * 8.0 / elapsed;
        var sent = (current.SentBytes - previous.SentBytes) * 8.0 / elapsed;
        double? utilization = linkBitsPerSecond > 0
            ? Math.Clamp(Math.Max(received, sent) / linkBitsPerSecond * 100, 0, 100)
            : null;
        return (received, sent, utilization);
    }

    /// <summary>Replaces the sampling baseline, excluding inactive or paused interfaces.</summary>
    private IReadOnlyList<NetworkInterfaceSample> ReadInterfaces(DateTimeOffset timestamp,
        IReadOnlySet<string>? pausedInterfaceIds)
    {
        var baselines = new Dictionary<string, InterfaceByteCounters>(StringComparer.Ordinal);
        var samples = new List<NetworkInterfaceSample>();
        foreach (var adapter in GetInterfaces())
        {
            try
            {
                if (adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                if (pausedInterfaceIds?.Contains(adapter.Id) == true)
                {
                    samples.Add(new NetworkInterfaceSample(adapter.Id, adapter.Name, 0, 0, 0, null, 0, 0));
                }
                else if (adapter.OperationalStatus == OperationalStatus.Up)
                {
                    samples.Add(ReadInterface(adapter, timestamp, baselines));
                }
            }
            catch (Exception exception) when (exception is NetworkInformationException or NotSupportedException)
            {
                // An adapter can disappear or deny access to its statistics between polls.
            }
        }

        priorInterfaces = baselines;
        return samples.OrderByDescending(sample => Math.Max(sample.ReceivedBitsPerSecond, sample.SentBitsPerSecond))
            .ThenBy(sample => sample.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    /// <summary>Enumerates local adapters even if Windows cannot provide a complete inventory.</summary>
    private static NetworkInterface[] GetInterfaces()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces();
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    /// <summary>Reads byte totals, errors, and discards from one active adapter.</summary>
    private NetworkInterfaceSample ReadInterface(NetworkInterface adapter, DateTimeOffset timestamp,
        Dictionary<string, InterfaceByteCounters> baselines)
    {
        var statistics = adapter.GetIPStatistics();
        var counters = new InterfaceByteCounters(Math.Max(0, statistics.BytesReceived), Math.Max(0, statistics.BytesSent),
            timestamp);
        var linkSpeed = Math.Max(0, adapter.Speed);
        var rates = CalculateRates(priorInterfaces.TryGetValue(adapter.Id, out var previous) ? previous : null,
            counters, linkSpeed);
        var errors = AddCounters(statistics.IncomingPacketsWithErrors, statistics.OutgoingPacketsWithErrors);
        var discards = AddCounters(statistics.IncomingPacketsDiscarded, statistics.OutgoingPacketsDiscarded);
        baselines[adapter.Id] = counters;

        return new NetworkInterfaceSample(adapter.Id, adapter.Name, rates.ReceivedBitsPerSecond,
            rates.SentBitsPerSecond, linkSpeed, rates.UtilizationPercent, errors, discards);
    }

    /// <summary>Combines nonnegative counters without overflowing their shared representation.</summary>
    private static long AddCounters(long received, long sent)
    {
        received = Math.Max(0, received);
        sent = Math.Max(0, sent);
        return received > long.MaxValue - sent ? long.MaxValue : received + sent;
    }
}

/// <summary>Records cumulative adapter byte counters together with the time they were captured.</summary>
/// <param name="ReceivedBytes">Cumulative incoming bytes.</param>
/// <param name="SentBytes">Cumulative outgoing bytes.</param>
/// <param name="Timestamp">Time the counters were measured.</param>
internal readonly record struct InterfaceByteCounters(long ReceivedBytes, long SentBytes, DateTimeOffset Timestamp);
