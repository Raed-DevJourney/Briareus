namespace Briareus.Tools.NetworkMonitor;

/// <summary>Identifies one operator-registered device or service.</summary>
/// <param name="Id">The durable device identifier.</param>
/// <param name="Name">The device label.</param>
/// <param name="Host">The exact host name or address to monitor.</param>
/// <param name="TcpPort">The optional single TCP service port.</param>
/// <param name="Group">The device group used for pause and maintenance rules.</param>
/// <param name="Role">The operator-assigned device role.</param>
/// <param name="ParentId">The optional upstream device.</param>
/// <param name="Enabled">Whether this device participates in polling.</param>
internal sealed record NetworkTarget(Guid Id, string Name, string Host, int? TcpPort, string Group, string Role,
    Guid? ParentId, bool Enabled);

/// <summary>Contains the measured results of one configured device check.</summary>
/// <param name="TargetId">The device that was checked.</param>
/// <param name="Timestamp">When the check completed.</param>
/// <param name="PingSucceeded">Whether the host answered the ICMP echo request.</param>
/// <param name="LatencyMilliseconds">The ICMP round-trip time when available.</param>
/// <param name="ServiceSucceeded">Whether the configured TCP service accepted a connection.</param>
/// <param name="Detail">An optional explanation of unavailable telemetry.</param>
internal sealed record NetworkProbeSample(Guid TargetId, DateTimeOffset Timestamp, bool PingSucceeded,
    long? LatencyMilliseconds, bool? ServiceSucceeded, string? Detail = null);

/// <summary>Defines the poll interval and sustained latency alert thresholds.</summary>
/// <param name="IntervalSeconds">The desired interval between polling cycles.</param>
/// <param name="WarningLatencyMs">The lowest latency that starts a warning.</param>
/// <param name="CriticalLatencyMs">The lowest latency that starts a critical alert.</param>
/// <param name="AlertAfterSamples">The number of consecutive matching observations required.</param>
internal sealed record MonitorSettings(int IntervalSeconds = 60, int WarningLatencyMs = 100,
    int CriticalLatencyMs = 250, int AlertAfterSamples = 2);

/// <summary>Describes when planned work pauses polling or alerting.</summary>
/// <param name="Id">The durable maintenance window identifier.</param>
/// <param name="Name">The label for the planned work.</param>
/// <param name="Group">The applicable group, or an empty string for all devices.</param>
/// <param name="StartsAt">The start of the window, including its UTC offset.</param>
/// <param name="EndsAt">The end of the window, including its UTC offset.</param>
/// <param name="RepeatDaily">Whether the time range repeats daily.</param>
/// <param name="PausePolling">Whether the window pauses polling in addition to alerting.</param>
internal sealed record MaintenanceWindow(Guid Id, string Name, string Group, DateTimeOffset StartsAt,
    DateTimeOffset EndsAt, bool RepeatDaily, bool PausePolling);

/// <summary>Contains host resource usage and direction-specific adapter samples.</summary>
/// <param name="Timestamp">The time the local metrics were read.</param>
/// <param name="Interfaces">The locally available interfaces.</param>
/// <param name="CpuPercent">Observed host CPU usage.</param>
/// <param name="MemoryPercent">Observed host memory usage.</param>
/// <param name="DiskPercent">Used capacity of the host system drive.</param>
internal sealed record LocalNetworkSnapshot(DateTimeOffset Timestamp, IReadOnlyList<NetworkInterfaceSample> Interfaces,
    double? CpuPercent, double? MemoryPercent, double? DiskPercent);

/// <summary>Contains one local adapter's throughput and cumulative interface counters.</summary>
/// <param name="Id">The Windows adapter identifier.</param>
/// <param name="Name">The readable adapter name.</param>
/// <param name="ReceivedBitsPerSecond">Inbound throughput over the observed interval.</param>
/// <param name="SentBitsPerSecond">Outbound throughput over the observed interval.</param>
/// <param name="LinkBitsPerSecond">The adapter-reported link capacity.</param>
/// <param name="UtilizationPercent">The busier direction divided by the link capacity.</param>
/// <param name="Errors">The cumulative receive and transmit interface errors.</param>
/// <param name="Discards">The cumulative receive and transmit packet discards.</param>
internal sealed record NetworkInterfaceSample(string Id, string Name, double ReceivedBitsPerSecond,
    double SentBitsPerSecond, long LinkBitsPerSecond, double? UtilizationPercent, long Errors, long Discards);

/// <summary>Represents an existing Windows neighbor-cache entry.</summary>
/// <param name="Address">The observed IP address.</param>
/// <param name="MacAddress">The cached hardware address.</param>
internal sealed record NetworkNeighbor(string Address, string MacAddress);

/// <summary>Contains the arrival details of a local or device-reported event.</summary>
/// <param name="Timestamp">When the monitor received the event.</param>
/// <param name="Source">The event origin as observed by the monitor.</param>
/// <param name="Message">The bounded plain-text event message.</param>
internal sealed record NetworkMonitorEvent(DateTimeOffset Timestamp, string Source, string Message);
