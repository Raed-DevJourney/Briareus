using System.Globalization;

namespace Briareus.Tools.NetworkMonitor;

/// <summary>Formats measured values and prepares rows for the monitor workspace.</summary>
internal static class NetworkMonitorPresentation
{
    /// <summary>The placeholder used when a reading or inventory field is unavailable.</summary>
    internal const string Missing = "—";

    /// <summary>Builds display rows with explicit endpoints and upstream device names.</summary>
    internal static DeviceRow[] Devices(IReadOnlyList<NetworkTargetStatus> statuses)
    {
        var targets = statuses.ToDictionary(status => status.Target.Id, status => status.Target.Name);
        return statuses.Select(status => new DeviceRow(status.Target.Id, status.Target.Name,
            Endpoint(status.Target), Health(status.Health), Milliseconds(status.LatencyMilliseconds),
            Percent(status.AvailabilityPercent, "N2"), Value(status.Target.Group),
            status.Target.ParentId is { } parent && targets.TryGetValue(parent, out var name) ? name : Missing)).ToArray();
    }

    /// <summary>Prepares the information displayed for each node in the topology tree.</summary>
    internal static TopologyMember[] TopologyMembers(IReadOnlyList<NetworkTargetStatus> statuses) => statuses.Select(status =>
        new TopologyMember(status.Target.Id, status.Target.ParentId, status.Target.Name, Endpoint(status.Target),
            Health(status.Health))).ToArray();

    /// <summary>Builds the registered dependency tree and still displays nodes whose history has an invalid parent.</summary>
    internal static TopologyNode[] Topology(TopologyMember[] members)
    {
        var byId = members.ToDictionary(member => member.Id);
        var children = members.Where(member => member.ParentId.HasValue).ToLookup(member => member.ParentId!.Value);
        var visited = new HashSet<Guid>();
        var roots = new List<TopologyNode>();

        foreach (var root in members.Where(member => member.ParentId is null || !byId.ContainsKey(member.ParentId.Value)))
        {
            roots.Add(BuildNode(root));
        }

        foreach (var member in members.Where(member => !visited.Contains(member.Id)))
        {
            roots.Add(BuildNode(member));
        }

        return roots.ToArray();

        TopologyNode BuildNode(TopologyMember member)
        {
            visited.Add(member.Id);
            return new TopologyNode(member, children[member.Id].Where(child => !visited.Contains(child.Id)).Select(BuildNode).ToArray());
        }
    }

    /// <summary>Formats IPv4, IPv6, and DNS endpoints with their optional configured service port.</summary>
    private static string Endpoint(NetworkTarget target)
    {
        if (target.TcpPort is not { } port)
        {
            return target.Host;
        }

        var host = target.Host.Contains(':') ? $"[{target.Host}]" : target.Host;
        return $"{host}:{port}";
    }

    /// <summary>Converts a health classification into a screen-reader-friendly label.</summary>
    internal static string Health(NetworkMonitorHealth health) => health == NetworkMonitorHealth.Unknown
        ? "Awaiting check"
        : health.ToString();

    /// <summary>Displays the most recent observed path metrics and the selected device's topology fields.</summary>
    internal static string HistorySummary(NetworkTargetStatus status, string? upstream) =>
        $"Jitter {Milliseconds(status.JitterMilliseconds)}   ·   Packet loss {Percent(status.PacketLossPercent)}   ·   " +
        $"30-day downtime {Duration(status.Downtime)}{Environment.NewLine}" +
        $"Upstream {Value(upstream)}   ·   Role {Value(status.Target.Role)}   ·   Last check {Timestamp(status.LastChecked)}" +
        (string.IsNullOrWhiteSpace(status.Detail) ? string.Empty : Environment.NewLine + status.Detail);

    /// <summary>Converts probe samples into readable trace rows.</summary>
    internal static HistoryRow[] History(IEnumerable<NetworkProbeSample> samples) => samples.Select(sample =>
        new HistoryRow(Timestamp(sample.Timestamp), sample.PingSucceeded ? "Reply" : "No reply",
            Milliseconds(sample.LatencyMilliseconds), sample.ServiceSucceeded switch
            {
                true => "Connected",
                false => "Unavailable",
                null => Missing
            }, Value(sample.Detail))).ToArray();

    /// <summary>Converts measured interface counters into a dashboard row.</summary>
    internal static InterfaceRow Interface(NetworkInterfaceSample sample, bool paused) =>
        new(sample.Id, sample.Name, paused ? "Paused" : "Active", paused ? Missing : Throughput(sample.ReceivedBitsPerSecond),
            paused ? Missing : Throughput(sample.SentBitsPerSecond), Throughput(sample.LinkBitsPerSecond),
            paused ? Missing : Percent(sample.UtilizationPercent), paused ? Missing : sample.Errors.ToString("N0"),
            paused ? Missing : sample.Discards.ToString("N0"));

    /// <summary>Formats the local machine readings collected in the last cycle.</summary>
    internal static string SystemHealth(LocalNetworkSnapshot snapshot) =>
        $"CPU {Percent(snapshot.CpuPercent)}   ·   Memory {Percent(snapshot.MemoryPercent)}   ·   " +
        $"System disk {Percent(snapshot.DiskPercent)}   ·   Updated {Timestamp(snapshot.Timestamp)}";

    /// <summary>Formats an alert and its acknowledgement state.</summary>
    internal static AlertRow Alert(NetworkMonitorAlert alert) => new(alert.Id, alert.TargetName, Health(alert.Health),
        alert.ResolvedAt.HasValue ? "Resolved" : alert.Acknowledged ? "Acknowledged" : "Active",
        Timestamp(alert.StartedAt), Timestamp(alert.ResolvedAt), alert.Message);

    /// <summary>Formats the schedule and scope of one maintenance window.</summary>
    internal static MaintenanceRow Maintenance(MaintenanceWindow window) => new(window.Id, window.Name,
        string.IsNullOrEmpty(window.Group) ? "All devices" : window.Group, Timestamp(window.StartsAt), Timestamp(window.EndsAt),
        window.RepeatDaily ? "Daily" : "One time", window.PausePolling ? "Polling and alerts" : "Alerts");

    /// <summary>Formats a local address and its registration state.</summary>
    internal static NeighborRow Neighbor(NetworkNeighbor neighbor, bool registered) =>
        new(neighbor.Address, neighbor.MacAddress, registered ? "Registered" : "Unregistered");

    /// <summary>Formats the receipt time of a Syslog message.</summary>
    internal static EventRow Event(NetworkMonitorEvent item) => new(Timestamp(item.Timestamp), item.Source, item.Message);

    /// <summary>Formats a time in the user's current local date and time format.</summary>
    private static string Timestamp(DateTimeOffset? value) => value?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? Missing;

    /// <summary>Formats a duration without wrapping hours at midnight.</summary>
    private static string Duration(TimeSpan? value) => value is { } duration
        ? $"{(long)duration.TotalHours:N0}h {duration.Minutes:00}m {duration.Seconds:00}s"
        : Missing;

    /// <summary>Formats nullable round-trip measurements in milliseconds.</summary>
    private static string Milliseconds(double? value) => value.HasValue ? $"{value.Value:N1} ms" : Missing;

    /// <summary>Formats a percentage already measured on a 0 to 100 scale.</summary>
    private static string Percent(double? value, string format = "N1") => value.HasValue
        ? $"{value.Value.ToString(format, CultureInfo.CurrentCulture)}%"
        : Missing;

    /// <summary>Formats an interface rate or capacity in scaled bits per second.</summary>
    private static string Throughput(double value) => value switch
    {
        < 0 => Missing,
        >= 1_000_000_000 => $"{value / 1_000_000_000:N1} Gb/s",
        >= 1_000_000 => $"{value / 1_000_000:N1} Mb/s",
        >= 1_000 => $"{value / 1_000:N1} kb/s",
        _ => $"{value:N0} b/s"
    };

    /// <summary>Returns a visible placeholder for a blank inventory cell.</summary>
    private static string Value(string? value) => string.IsNullOrWhiteSpace(value) ? Missing : value;

    /// <summary>A device inventory and health row.</summary>
    internal sealed record DeviceRow(Guid Id, string Name, string Endpoint, string Health, string Latency, string Availability, string Group, string Parent);

    /// <summary>A registered device as displayed in the topology.</summary>
    internal sealed record TopologyMember(Guid Id, Guid? ParentId, string Name, string Endpoint, string Health);

    /// <summary>A topology entry and its downstream devices.</summary>
    internal sealed record TopologyNode(TopologyMember Member, IReadOnlyList<TopologyNode> Children)
    {
        /// <summary>Gets the device name, current health, and endpoint as a single accessible label.</summary>
        public string AccessibleName => $"{Member.Name}, {Member.Health}, {Member.Endpoint}";
    }

    /// <summary>One recent availability and latency check.</summary>
    internal sealed record HistoryRow(string Time, string Ping, string Latency, string Service, string Detail);

    /// <summary>Current throughput and error counters for one local interface.</summary>
    internal sealed record InterfaceRow(string Id, string Name, string State, string Received, string Sent, string Link, string Utilization, string Errors, string Discards);

    /// <summary>One active or resolved alert.</summary>
    internal sealed record AlertRow(Guid Id, string TargetName, string Health, string Status, string Started, string Resolved, string Message);

    /// <summary>One maintenance schedule.</summary>
    internal sealed record MaintenanceRow(Guid Id, string Name, string Group, string Start, string End, string Recurrence, string Policy);

    /// <summary>One cached address and MAC pairing.</summary>
    internal sealed record NeighborRow(string Address, string MacAddress, string State);

    /// <summary>One local event log entry.</summary>
    internal sealed record EventRow(string Time, string Source, string Message);
}
