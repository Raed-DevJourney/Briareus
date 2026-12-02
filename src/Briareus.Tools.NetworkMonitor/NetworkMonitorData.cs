using System.IO;

namespace Briareus.Tools.NetworkMonitor;

/// <summary>Describes the observed or intentionally paused state of a device.</summary>
internal enum NetworkMonitorHealth
{
    /// <summary>No recent observation is available.</summary>
    Unknown,

    /// <summary>The configured availability check responded within its normal timing range.</summary>
    Up,

    /// <summary>The configured availability check responded and crossed its warning latency threshold.</summary>
    Warning,

    /// <summary>The configured availability check responded and crossed its critical latency threshold.</summary>
    Critical,

    /// <summary>The configured availability check did not respond.</summary>
    Down,

    /// <summary>The device is deliberately unmonitored in the current session.</summary>
    Paused
}

/// <summary>Provides the current status and retained quality metrics of a device.</summary>
/// <param name="Target">The configured device.</param>
/// <param name="Health">Its current observed health or pause state.</param>
/// <param name="LastChecked">The time of its most recent observation, when available.</param>
/// <param name="LatencyMilliseconds">The latest ICMP round-trip duration, when available.</param>
/// <param name="JitterMilliseconds">The average absolute change between recent successful round-trip measurements.</param>
/// <param name="PacketLossPercent">The percentage of recent ICMP checks without a reply.</param>
/// <param name="AvailabilityPercent">The percentage of observed time the configured availability check succeeded.</param>
/// <param name="Downtime">The observed downtime retained in the 30-day SLA window.</param>
/// <param name="Detail">The evidence or pause reason shown with the current state.</param>
internal sealed record NetworkTargetStatus(NetworkTarget Target, NetworkMonitorHealth Health, DateTimeOffset? LastChecked,
    long? LatencyMilliseconds, double? JitterMilliseconds, double? PacketLossPercent, double? AvailabilityPercent,
    TimeSpan Downtime, string Detail);

/// <summary>Retains a sustained alert and its acknowledgement and recovery lifecycle.</summary>
/// <param name="Id">A stable identifier for the alert.</param>
/// <param name="TargetId">The affected target identifier.</param>
/// <param name="TargetName">The device name recorded at detection time.</param>
/// <param name="Health">The severity that triggered the alert.</param>
/// <param name="StartedAt">The first observation of this sustained condition.</param>
/// <param name="ResolvedAt">The observed recovery time, when present.</param>
/// <param name="Acknowledged">Whether an operator has acknowledged the condition.</param>
/// <param name="Message">The evidence for the alert.</param>
internal sealed record NetworkMonitorAlert(Guid Id, Guid TargetId, string TargetName, NetworkMonitorHealth Health,
    DateTimeOffset StartedAt, DateTimeOffset? ResolvedAt, bool Acknowledged, string Message);

/// <summary>Stores a UTC-aligned aggregate for one device and retention tier.</summary>
/// <param name="TargetId">The tracked device.</param>
/// <param name="Start">The UTC start of the interval.</param>
/// <param name="ObservedMilliseconds">Time covered by adjacent valid checks.</param>
/// <param name="DownMilliseconds">Observed time attributed to a failed availability check.</param>
/// <param name="SampleCount">Checks recorded in the interval.</param>
/// <param name="FailedPings">Checks without an ICMP reply in the interval.</param>
/// <param name="LatencyTotalMilliseconds">The sum of recorded round-trip durations.</param>
/// <param name="LatencyCount">The number of recorded round-trip durations.</param>
internal sealed record NetworkHistoryBucket(Guid TargetId, DateTimeOffset Start, long ObservedMilliseconds = 0,
    long DownMilliseconds = 0, int SampleCount = 0, int FailedPings = 0, long LatencyTotalMilliseconds = 0,
    int LatencyCount = 0);

/// <summary>Represents a portable, versioned snapshot of the local monitoring workspace.</summary>
/// <param name="Version">The storage schema version.</param>
/// <param name="Settings">Polling and alert settings.</param>
/// <param name="Targets">Configured devices.</param>
/// <param name="MaintenanceWindows">One-time and daily maintenance windows.</param>
/// <param name="PausedGroups">Group-level pause settings.</param>
/// <param name="Samples">Recent individual device observations.</param>
/// <param name="Hourly">Retained hourly aggregates.</param>
/// <param name="Daily">Retained daily aggregates.</param>
/// <param name="Alerts">Retained alerts and recovery records.</param>
/// <param name="PausedInterfaces">Adapter-level pause settings from releases that support them.</param>
/// <param name="Events">Recent device discovery changes and passive events.</param>
internal sealed record NetworkMonitorData(int Version, MonitorSettings Settings, IReadOnlyList<NetworkTarget> Targets,
    IReadOnlyList<MaintenanceWindow> MaintenanceWindows, IReadOnlyList<string> PausedGroups,
    IReadOnlyList<NetworkProbeSample> Samples, IReadOnlyList<NetworkHistoryBucket> Hourly,
    IReadOnlyList<NetworkHistoryBucket> Daily, IReadOnlyList<NetworkMonitorAlert> Alerts,
    IReadOnlyList<string>? PausedInterfaces = null, IReadOnlyList<NetworkMonitorEvent>? Events = null)
{
    /// <summary>Gets the current storage schema version.</summary>
    internal const int CurrentVersion = 1;

    /// <summary>Checks the required storage sections before constructing runtime state.</summary>
    internal void EnsureSupported()
    {
        if (Version != CurrentVersion)
        {
            throw new InvalidDataException("The monitoring workspace was created with an unsupported storage version.");
        }

        if (Settings is null || Targets is null || MaintenanceWindows is null || PausedGroups is null || Samples is null ||
            Hourly is null || Daily is null || Alerts is null || Samples.Count > 32_768 || Hourly.Count > 46_144 || Daily.Count > 23_424 ||
            Events?.Count > 200 || Targets.Any(item => item is null) || MaintenanceWindows.Any(item => item is null) ||
            Samples.Any(item => item is null) || Hourly.Any(item => item is null) || Daily.Any(item => item is null) ||
            Alerts.Any(item => item is null))
        {
            throw new InvalidDataException("The monitoring workspace is missing required data or exceeds its storage limits.");
        }
    }
}
