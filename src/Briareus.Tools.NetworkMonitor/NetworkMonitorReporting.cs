using System.Globalization;
using System.Text;

namespace Briareus.Tools.NetworkMonitor;

/// <summary>Exports device status and historical rollups as a spreadsheet-safe CSV.</summary>
internal static class NetworkMonitorReporting
{
    /// <summary>Builds a single CSV table with current, hourly, and daily rows.</summary>
    internal static string BuildCsv(NetworkMonitorState state, DateTimeOffset now)
    {
        var output = new StringBuilder();
        AppendRow(output, "Period", "UTC time", "Device", "Host", "TCP port", "Group", "Role", "Status", "Checks",
            "ICMP packet loss (%)", "Latency (ms)", "Jitter (ms)", "Availability (%)", "Observed time (s)", "Downtime (s)");
        foreach (var status in state.GetStatuses(now))
        {
            var target = status.Target;
            AppendRow(output, "Current (30-day availability)", Timestamp(status.LastChecked ?? now), target.Name, target.Host,
                Integer(target.TcpPort), target.Group, target.Role, status.Health.ToString(), string.Empty,
                Decimal(status.PacketLossPercent), Integer(status.LatencyMilliseconds), Decimal(status.JitterMilliseconds),
                Decimal(status.AvailabilityPercent), string.Empty, Decimal(status.Downtime.TotalSeconds));

            AppendBuckets(output, target, state.GetHistory(target.Id, daily: false), "Hourly");
            AppendBuckets(output, target, state.GetHistory(target.Id, daily: true), "Daily");
        }

        return output.ToString();
    }

    /// <summary>Converts one retention tier into chronological rows with explicitly observed coverage.</summary>
    private static void AppendBuckets(StringBuilder output, NetworkTarget target, IEnumerable<NetworkHistoryBucket> buckets, string period)
    {
        foreach (var bucket in buckets)
        {
            var loss = bucket.SampleCount == 0 ? (double?)null : 100.0 * bucket.FailedPings / bucket.SampleCount;
            var latency = bucket.LatencyCount == 0 ? (double?)null : (double)bucket.LatencyTotalMilliseconds / bucket.LatencyCount;
            var availability = bucket.ObservedMilliseconds == 0 ? (double?)null :
                100.0 * (bucket.ObservedMilliseconds - bucket.DownMilliseconds) / bucket.ObservedMilliseconds;

            AppendRow(output, period, Timestamp(bucket.Start), target.Name, target.Host, Integer(target.TcpPort), target.Group,
                target.Role, string.Empty, Integer(bucket.SampleCount), Decimal(loss), Decimal(latency), string.Empty,
                Decimal(availability), Decimal(bucket.ObservedMilliseconds / 1000.0), Decimal(bucket.DownMilliseconds / 1000.0));
        }
    }

    /// <summary>Formats an instant as an ISO 8601 UTC value.</summary>
    private static string Timestamp(DateTimeOffset timestamp) => timestamp.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>Formats a nullable integer without locale-specific separators.</summary>
    private static string Integer(long? value) => value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>Formats nullable decimal metrics with a period as the decimal separator.</summary>
    private static string Decimal(double? value) => value?.ToString("0.###", CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>Writes one correctly quoted CSV record.</summary>
    private static void AppendRow(StringBuilder output, params string[] cells)
    {
        output.AppendJoin(',', cells.Select(QuoteCell));
        output.Append("\r\n");
    }

    /// <summary>Escapes a CSV cell and neutralizes leading spreadsheet formula markers.</summary>
    private static string QuoteCell(string value)
    {
        var first = value.AsSpan().TrimStart();
        var needsPrefix = (value.Length > 0 && value[0] is '\t' or '\r' or '\n') ||
            (!first.IsEmpty && first[0] is '=' or '+' or '-' or '@' or '\uFEFF');
        var escaped = value.Replace("\"", "\"\"", StringComparison.Ordinal);
        return $"\"{(needsPrefix ? "'" : string.Empty)}{escaped}\"";
    }
}
