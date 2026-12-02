using System.Globalization;
using System.IO;

namespace Briareus.Tools.NetworkMonitor;

/// <summary>Tracks explicitly monitored devices, observations, and the local alert lifecycle.</summary>
internal sealed class NetworkMonitorState
{
    private const int MaximumTargets = 64;
    private const int MaximumWindows = 256;
    private const int MaximumAlerts = 4096;
    private const int MaximumEvents = 200;
    private const int MaximumPauseEntries = 256;
    private const int MetricSamples = 60;
    private readonly Dictionary<Guid, NetworkTarget> targets = [];
    private readonly Dictionary<Guid, NetworkTargetHistory> history = [];
    private readonly Dictionary<Guid, NetworkProbeSample> anchors = [];
    private readonly Dictionary<Guid, AlertCandidate> candidates = [];
    private readonly Dictionary<Guid, MaintenanceWindow> maintenance = [];
    private readonly HashSet<string> pausedGroups = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> pausedInterfaces = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<NetworkMonitorAlert> alerts = [];
    private readonly List<NetworkMonitorEvent> events = [];

    /// <summary>Restores an independent workspace with polling initially paused.</summary>
    internal NetworkMonitorState(NetworkMonitorData? data = null)
    {
        if (data is null)
        {
            return;
        }

        try
        {
            Restore(data);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException("The saved monitoring workspace contains invalid settings or device relationships.", exception);
        }
    }

    /// <summary>Gets the current polling interval and alert thresholds.</summary>
    internal MonitorSettings Settings { get; private set; } = new();

    /// <summary>Gets whether the current session is actively polling.</summary>
    internal bool IsRunning { get; private set; }

    /// <summary>Gets the configured devices in workspace order.</summary>
    internal IReadOnlyList<NetworkTarget> Targets => targets.Values.ToArray();

    /// <summary>Gets configured one-time and daily maintenance windows.</summary>
    internal IReadOnlyList<MaintenanceWindow> MaintenanceWindows => maintenance.Values.OrderBy(window => window.StartsAt).ToArray();

    /// <summary>Gets the names of deliberately paused groups.</summary>
    internal IReadOnlyList<string> PausedGroups => pausedGroups.Order(StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>Gets adapter identifiers deliberately paused by the operator.</summary>
    internal IReadOnlySet<string> PausedInterfaces => pausedInterfaces;

    /// <summary>Gets recent passive events and inventory changes in reverse time order.</summary>
    internal IReadOnlyList<NetworkMonitorEvent> Events => events.ToArray();

    /// <summary>Gets active and resolved alert records with the latest first.</summary>
    internal IReadOnlyList<NetworkMonitorAlert> Alerts => alerts.OrderByDescending(alert => alert.StartedAt).ToArray();

    /// <summary>Updates the cadence and alert thresholds without connecting observations across cadence changes.</summary>
    internal void UpdateSettings(MonitorSettings settings)
    {
        ValidateSettings(settings);
        if (Settings == settings)
        {
            return;
        }

        if (Settings.IntervalSeconds != settings.IntervalSeconds)
        {
            anchors.Clear();
        }

        candidates.Clear();
        Settings = settings;
    }

    /// <summary>Creates or updates a target and validates its topology path.</summary>
    internal void UpsertTarget(NetworkTarget target)
    {
        target = NormalizeTarget(target);
        ValidateParent(target);
        if (targets.TryGetValue(target.Id, out var previous))
        {
            if (target.Host != previous.Host || target.TcpPort != previous.TcpPort || target.Enabled != previous.Enabled ||
                !string.Equals(target.Group, previous.Group, StringComparison.OrdinalIgnoreCase))
            {
                ForgetContinuity(target.Id);
            }
        }
        else if (targets.Count >= MaximumTargets)
        {
            throw new InvalidOperationException($"This workspace supports up to {MaximumTargets} monitored devices.");
        }

        targets[target.Id] = target;
    }

    /// <summary>Removes a device and its history and detaches any children from the removed parent.</summary>
    internal void RemoveTarget(Guid id)
    {
        if (!targets.Remove(id))
        {
            return;
        }

        ForgetContinuity(id);
        history.Remove(id);
        alerts.RemoveAll(alert => alert.TargetId == id);
        foreach (var child in targets.Values.Where(target => target.ParentId == id).ToArray())
        {
            targets[child.Id] = child with { ParentId = null };
        }
    }

    /// <summary>Pauses or resumes polling while preserving configurations, history, and alerts.</summary>
    internal void SetRunning(bool running, DateTimeOffset now)
    {
        if (IsRunning == running)
        {
            return;
        }

        IsRunning = running;
        anchors.Clear();
        candidates.Clear();
        TrimHistory(now);
    }

    /// <summary>Pauses or resumes one group and breaks its accounting intervals at the transition.</summary>
    internal void SetGroupPaused(string group, bool paused, DateTimeOffset now)
    {
        group = group.Trim();
        if (group.Length > 64 || paused && pausedGroups.Count >= MaximumPauseEntries && !pausedGroups.Contains(group))
        {
            throw new ArgumentException("Choose a valid device group within the workspace's pause limit.", nameof(group));
        }

        if (paused ? !pausedGroups.Add(group) : !pausedGroups.Remove(group))
        {
            return;
        }

        foreach (var target in targets.Values.Where(target => string.Equals(target.Group, group, StringComparison.OrdinalIgnoreCase)))
        {
            ForgetContinuity(target.Id);
        }

        TrimHistory(now);
    }

    /// <summary>Sets the durable pause state of one local adapter.</summary>
    internal void SetInterfacePaused(string interfaceId, bool paused)
    {
        if (interfaceId.Length is < 1 or > 256 ||
            paused && pausedInterfaces.Count >= MaximumPauseEntries && !pausedInterfaces.Contains(interfaceId))
        {
            throw new ArgumentException("Choose a valid local network adapter.", nameof(interfaceId));
        }

        if (paused)
        {
            pausedInterfaces.Add(interfaceId);
        }
        else
        {
            pausedInterfaces.Remove(interfaceId);
        }
    }

    /// <summary>Keeps a bounded newest-first collection of event text.</summary>
    internal void AddEvents(IEnumerable<NetworkMonitorEvent> observations)
    {
        events.AddRange(observations.Select(item => item with
        {
            Source = item.Source.Length > 128 ? item.Source[..128] : item.Source,
            Message = item.Message.Length > 2048 ? item.Message[..2048] : item.Message
        }));
        events.Sort((first, second) => second.Timestamp.CompareTo(first.Timestamp));
        if (events.Count > MaximumEvents)
        {
            events.RemoveRange(MaximumEvents, events.Count - MaximumEvents);
        }
    }

    /// <summary>Creates or updates a maintenance window after checking its duration and recurrence.</summary>
    internal void UpsertMaintenance(MaintenanceWindow window)
    {
        var normalized = NormalizeMaintenance(window);
        if (maintenance.Count >= MaximumWindows && !maintenance.ContainsKey(normalized.Id))
        {
            throw new InvalidOperationException($"This workspace supports up to {MaximumWindows} maintenance windows.");
        }

        if (maintenance.TryGetValue(normalized.Id, out var previous))
        {
            if (previous == normalized)
            {
                return;
            }

            ResetMaintenanceContinuity(previous);
        }

        maintenance[normalized.Id] = normalized;
        ResetMaintenanceContinuity(normalized);
    }

    /// <summary>Removes a maintenance window without recomputing existing historical coverage.</summary>
    internal void RemoveMaintenance(Guid id)
    {
        if (maintenance.Remove(id, out var window))
        {
            ResetMaintenanceContinuity(window);
        }
    }

    /// <summary>Returns enabled devices outside intentional polling pauses.</summary>
    internal IReadOnlyList<NetworkTarget> GetPollingTargets(DateTimeOffset now) =>
        IsRunning ? targets.Values.Where(target => CanPoll(target, now)).ToArray() : [];

    /// <summary>Applies a completed cycle before evaluating parent-dependent alerts.</summary>
    internal void ApplySamples(IEnumerable<NetworkProbeSample> samples, DateTimeOffset now)
    {
        if (!IsRunning)
        {
            return;
        }

        foreach (var target in targets.Values)
        {
            if (!CanPoll(target, now))
            {
                ForgetContinuity(target.Id);
            }
        }

        var observed = new HashSet<Guid>();
        foreach (var sample in samples)
        {
            if (!targets.TryGetValue(sample.TargetId, out var target) || sample.Timestamp > now ||
                !CanPoll(target, now) || !CanPoll(target, sample.Timestamp))
            {
                continue;
            }

            var targetHistory = EnsureHistory(target.Id);
            if (targetHistory.Latest is { } latest && sample.Timestamp <= latest.Timestamp)
            {
                continue;
            }

            var previous = anchors.GetValueOrDefault(target.Id);
            var cadenceLimit = TimeSpan.FromSeconds(Settings.IntervalSeconds * 2L);
            if (previous is not null && sample.Timestamp - previous.Timestamp > cadenceLimit)
            {
                ForgetContinuity(target.Id);
                previous = null;
            }

            var excludeInterval = previous is null || MaintenanceOverlaps(target, previous.Timestamp, sample.Timestamp);
            var normalized = sample with
            {
                LatencyMilliseconds = sample.PingSucceeded && sample.LatencyMilliseconds is >= 0 and <= 600_000
                    ? sample.LatencyMilliseconds : null,
                Detail = sample.Detail is { Length: > 512 } detail ? detail[..512] : sample.Detail
            };
            targetHistory.Record(normalized, excludeInterval ? null : previous);
            anchors[target.Id] = normalized;
            observed.Add(target.Id);
        }

        foreach (var id in observed)
        {
            EvaluateAlert(targets[id], anchors[id], now);
        }

        TrimHistory(now);
    }

    /// <summary>Reads the current state and recent quality metrics for each configured device.</summary>
    internal IReadOnlyList<NetworkTargetStatus> GetStatuses(DateTimeOffset now) =>
        targets.Values.Select(target => GetStatus(target, now)).ToArray();

    /// <summary>Reads recent raw observations in oldest-to-newest order.</summary>
    internal IReadOnlyList<NetworkProbeSample> GetRecentSamples(Guid id, int maximum = MetricSamples) =>
        history.TryGetValue(id, out var targetHistory) ? targetHistory.GetRecentSamples(maximum) : [];

    /// <summary>Reads a target's retained hourly or daily observations and coverage.</summary>
    internal IReadOnlyList<NetworkHistoryBucket> GetHistory(Guid id, bool daily) =>
        history.TryGetValue(id, out var targetHistory) ? targetHistory.GetBuckets(daily) : [];

    /// <summary>Records an operator acknowledgement without resolving the underlying alert.</summary>
    internal void AcknowledgeAlert(Guid id)
    {
        var index = alerts.FindIndex(alert => alert.Id == id);
        if (index >= 0)
        {
            alerts[index] = alerts[index] with { Acknowledged = true };
        }
    }

    /// <summary>Takes an immutable snapshot for asynchronous file I/O.</summary>
    internal NetworkMonitorData CaptureData() => new(NetworkMonitorData.CurrentVersion, Settings, Targets, MaintenanceWindows,
        PausedGroups, history.Values.SelectMany(item => item.GetRecentSamples(NetworkTargetHistory.RawSampleLimit)).ToArray(),
        history.Values.SelectMany(item => item.GetBuckets(daily: false)).ToArray(),
        history.Values.SelectMany(item => item.GetBuckets(daily: true)).ToArray(), alerts.ToArray(),
        pausedInterfaces.Order(StringComparer.OrdinalIgnoreCase).ToArray(), Events);

    /// <summary>Restores persisted collections after checking the storage contract and topology.</summary>
    private void Restore(NetworkMonitorData data)
    {
        data.EnsureSupported();
        UpdateSettings(data.Settings);
        if (data.Targets.Count > MaximumTargets || data.MaintenanceWindows.Count > MaximumWindows || data.Alerts.Count > MaximumAlerts)
        {
            throw new InvalidOperationException("The saved monitoring workspace exceeds its supported capacity.");
        }

        foreach (var target in data.Targets.Select(NormalizeTarget))
        {
            if (!targets.TryAdd(target.Id, target))
            {
                throw new InvalidOperationException("The saved monitoring workspace contains duplicate device identifiers.");
            }
        }

        foreach (var target in targets.Values)
        {
            ValidateParent(target);
        }

        foreach (var window in data.MaintenanceWindows.Select(NormalizeMaintenance))
        {
            maintenance.Add(window.Id, window);
        }

        pausedGroups.UnionWith(data.PausedGroups.Where(group => group is { Length: <= 64 }).Take(MaximumPauseEntries));
        pausedInterfaces.UnionWith((data.PausedInterfaces ?? []).Where(item => item is { Length: > 0 and <= 256 }).Take(MaximumPauseEntries));
        AddEvents((data.Events ?? []).Where(item => item?.Source is not null && item.Message is not null));
        foreach (var sample in data.Samples.Where(sample => targets.ContainsKey(sample.TargetId)).OrderBy(sample => sample.Timestamp))
        {
            EnsureHistory(sample.TargetId).RestoreSample(sample);
        }

        RestoreBuckets(data.Hourly, daily: false);
        RestoreBuckets(data.Daily, daily: true);
        alerts.AddRange(data.Alerts.Where(alert => targets.ContainsKey(alert.TargetId)).OrderBy(alert => alert.StartedAt));
    }

    /// <summary>Restores rollups for devices that remain configured.</summary>
    private void RestoreBuckets(IEnumerable<NetworkHistoryBucket> buckets, bool daily)
    {
        foreach (var bucket in buckets.Where(bucket => targets.ContainsKey(bucket.TargetId)))
        {
            EnsureHistory(bucket.TargetId).RestoreBucket(bucket, daily);
        }
    }

    /// <summary>Builds a device row while keeping historical coverage available through pauses.</summary>
    private NetworkTargetStatus GetStatus(NetworkTarget target, DateTimeOffset now)
    {
        var targetHistory = history.GetValueOrDefault(target.Id);
        var latest = targetHistory?.Latest;
        var summary = targetHistory?.GetSummary(now, MetricSamples);
        var live = GetFreshSample(target.Id, now);
        var canPoll = CanPoll(target, now);
        var health = !canPoll ? NetworkMonitorHealth.Paused : live is null ? NetworkMonitorHealth.Unknown : Classify(live);
        var detail = !canPoll ? "Monitoring paused." : live?.Detail ??
            (live is null ? "Waiting for a current observation." : DescribeObservation(target, live));
        if (canPoll && HasMaintenance(target, now, pollingOnly: false))
        {
            detail += " Maintenance is active. Alerts are suppressed.";
        }
        else if (canPoll && HasSuppressingParent(target, now))
        {
            detail += " Upstream device is down or in maintenance. Alerts are suppressed.";
        }

        return new NetworkTargetStatus(target, health, latest?.Timestamp, latest?.LatencyMilliseconds,
            summary?.JitterMilliseconds, summary?.PacketLossPercent, summary?.AvailabilityPercent,
            summary?.Downtime ?? TimeSpan.Zero, detail);
    }

    /// <summary>Removes stale data from health evaluation while retaining the last check time.</summary>
    private NetworkProbeSample? GetFreshSample(Guid id, DateTimeOffset now) =>
        anchors.TryGetValue(id, out var sample) && sample.Timestamp <= now &&
        now - sample.Timestamp <= TimeSpan.FromSeconds(Settings.IntervalSeconds * 2L)
            ? sample
            : null;

    /// <summary>Evaluates sustained changes once all observations from the cycle are available.</summary>
    private void EvaluateAlert(NetworkTarget target, NetworkProbeSample sample, DateTimeOffset now)
    {
        if (HasSuppressingParent(target, now) || HasMaintenance(target, now, pollingOnly: false))
        {
            candidates.Remove(target.Id);
            return;
        }

        var health = Classify(sample);
        var activeIndex = alerts.FindLastIndex(alert => alert.TargetId == target.Id && alert.ResolvedAt is null);
        var active = activeIndex >= 0 ? alerts[activeIndex] : null;
        if (active?.Health == health || (active is null && health == NetworkMonitorHealth.Up))
        {
            candidates.Remove(target.Id);
            return;
        }

        var previous = candidates.GetValueOrDefault(target.Id);
        var next = previous?.Health == health
            ? previous with { Count = previous.Count + 1 }
            : new AlertCandidate(health, 1, sample.Timestamp);
        if (next.Count < Settings.AlertAfterSamples)
        {
            candidates[target.Id] = next;
            return;
        }

        candidates.Remove(target.Id);
        if (active is not null)
        {
            alerts[activeIndex] = active with { ResolvedAt = next.FirstObserved };
        }

        if (health != NetworkMonitorHealth.Up)
        {
            alerts.Add(new NetworkMonitorAlert(Guid.NewGuid(), target.Id, target.Name, health,
                next.FirstObserved, null, false, DescribeObservation(target, sample)));
        }

        while (alerts.Count > MaximumAlerts)
        {
            var resolvedIndex = alerts.FindIndex(alert => alert.ResolvedAt is not null);
            if (resolvedIndex < 0)
            {
                break;
            }

            alerts.RemoveAt(resolvedIndex);
        }
    }

    /// <summary>Gets a sample's severity using the configured service and latency thresholds.</summary>
    private NetworkMonitorHealth Classify(NetworkProbeSample sample)
    {
        if (!NetworkTargetHistory.IsAvailable(sample))
        {
            return NetworkMonitorHealth.Down;
        }

        return sample.LatencyMilliseconds switch
        {
            { } latency when latency >= Settings.CriticalLatencyMs => NetworkMonitorHealth.Critical,
            { } latency when latency >= Settings.WarningLatencyMs => NetworkMonitorHealth.Warning,
            _ => NetworkMonitorHealth.Up
        };
    }

    /// <summary>Describes the reachability or timing evidence behind an observation.</summary>
    private string DescribeObservation(NetworkTarget target, NetworkProbeSample sample) => Classify(sample) switch
    {
        NetworkMonitorHealth.Down when target.TcpPort is { } port && sample.ServiceSucceeded == false =>
            $"Configured TCP service on port {port} did not respond.",
        NetworkMonitorHealth.Down => "No ICMP reply was observed.",
        NetworkMonitorHealth.Warning or NetworkMonitorHealth.Critical =>
            string.Create(CultureInfo.InvariantCulture, $"Round-trip latency was {sample.LatencyMilliseconds} ms."),
        _ when sample.ServiceSucceeded == true && !sample.PingSucceeded => "Configured TCP service responded. ICMP did not reply.",
        _ => "Configured availability checks responded."
    };

    /// <summary>Checks for an observed outage or maintenance anywhere in the target's upstream path.</summary>
    private bool HasSuppressingParent(NetworkTarget target, DateTimeOffset now)
    {
        var parentId = target.ParentId;
        while (parentId is { } id && targets.TryGetValue(id, out var parent))
        {
            if (HasMaintenance(parent, now, pollingOnly: false) ||
                CanPoll(parent, now) && GetFreshSample(id, now) is { } sample && !NetworkTargetHistory.IsAvailable(sample))
            {
                return true;
            }

            parentId = parent.ParentId;
        }

        return false;
    }

    /// <summary>Determines whether the target is enabled at the supplied instant.</summary>
    private bool CanPoll(NetworkTarget target, DateTimeOffset now) => IsRunning && target.Enabled &&
        !pausedGroups.Contains(target.Group) && !HasMaintenance(target, now, pollingOnly: true);

    /// <summary>Checks maintenance for the target at one timestamp.</summary>
    private bool HasMaintenance(NetworkTarget target, DateTimeOffset now, bool pollingOnly) =>
        maintenance.Values.Any(window => (!pollingOnly || window.PausePolling) && MatchesGroup(window, target) &&
            NetworkMaintenanceSchedule.IsActive(window, now));

    /// <summary>Checks for an intentional maintenance break anywhere inside the coverage interval.</summary>
    private bool MaintenanceOverlaps(NetworkTarget target, DateTimeOffset from, DateTimeOffset until) =>
        maintenance.Values.Any(window => MatchesGroup(window, target) && NetworkMaintenanceSchedule.Overlaps(window, from, until));

    /// <summary>Checks whether a window applies globally or to this device's group.</summary>
    private static bool MatchesGroup(MaintenanceWindow window, NetworkTarget target) =>
        window.Group.Length == 0 || string.Equals(target.Group, window.Group, StringComparison.OrdinalIgnoreCase);

    /// <summary>Breaks timing and alert continuity for devices affected by a maintenance change.</summary>
    private void ResetMaintenanceContinuity(MaintenanceWindow window)
    {
        foreach (var target in targets.Values.Where(target => MatchesGroup(window, target)))
        {
            ForgetContinuity(target.Id);
        }
    }

    /// <summary>Discards only transient sample and alert anchors.</summary>
    private void ForgetContinuity(Guid id)
    {
        anchors.Remove(id);
        candidates.Remove(id);
    }

    /// <summary>Gets or creates the device's bounded history.</summary>
    private NetworkTargetHistory EnsureHistory(Guid id)
    {
        if (!history.TryGetValue(id, out var targetHistory))
        {
            targetHistory = new NetworkTargetHistory();
            history.Add(id, targetHistory);
        }

        return targetHistory;
    }

    /// <summary>Applies per-tier retention to the currently configured devices.</summary>
    private void TrimHistory(DateTimeOffset now)
    {
        foreach (var targetHistory in history.Values)
        {
            targetHistory.Trim(now);
        }
    }

    /// <summary>Validates polling settings and the ordering of warning and critical thresholds.</summary>
    private static void ValidateSettings(MonitorSettings settings)
    {
        if (settings.IntervalSeconds is < 5 or > 3600 || settings.WarningLatencyMs < 1 ||
            settings.CriticalLatencyMs <= settings.WarningLatencyMs || settings.CriticalLatencyMs > 60_000 ||
            settings.AlertAfterSamples is < 1 or > 100)
        {
            throw new ArgumentException("Use a 5–3,600 second interval, increasing latency thresholds up to 60,000 ms, and a 1–100 check alert duration.");
        }
    }

    /// <summary>Normalizes inventory text and validates the explicitly configured address and service.</summary>
    private static NetworkTarget NormalizeTarget(NetworkTarget target)
    {
        if (target.Name is null || target.Host is null || target.Group is null || target.Role is null)
        {
            throw new ArgumentException("Choose a valid device name and address.");
        }

        var normalized = target with
        {
            Name = target.Name.Trim(), Host = target.Host.Trim(), Group = target.Group.Trim(), Role = target.Role.Trim()
        };
        if (normalized.Id == Guid.Empty || normalized.Name.Length is < 1 or > 100 || normalized.Host.Length is < 1 or > 253 ||
            Uri.CheckHostName(normalized.Host) == UriHostNameType.Unknown || normalized.TcpPort is < 1 or > 65_535 ||
            normalized.Group.Length > 64 || normalized.Role.Length > 64)
        {
            throw new ArgumentException("Enter a device name, an IP address or hostname, and a valid TCP port when needed.");
        }

        return normalized;
    }

    /// <summary>Rejects missing parents and cycles before storing a topology relationship.</summary>
    private void ValidateParent(NetworkTarget target)
    {
        var id = target.ParentId;
        var visited = new HashSet<Guid> { target.Id };
        while (id is { } parentId)
        {
            if (!visited.Add(parentId) || !targets.TryGetValue(parentId, out var parent))
            {
                throw new ArgumentException("Choose an existing upstream device that does not create a topology cycle.");
            }

            id = parent.ParentId;
        }
    }

    /// <summary>Checks half-open maintenance intervals and the maximum duration of a daily recurrence.</summary>
    private static MaintenanceWindow NormalizeMaintenance(MaintenanceWindow window)
    {
        if (window.Name is null || window.Group is null)
        {
            throw new ArgumentException("Choose a valid maintenance name and scope.");
        }

        var normalized = window with { Name = window.Name.Trim(), Group = window.Group.Trim() };
        if (normalized.Id == Guid.Empty || normalized.Name.Length is < 1 or > 100 || normalized.Group.Length > 64 ||
            normalized.EndsAt <= normalized.StartsAt || (normalized.RepeatDaily && normalized.EndsAt - normalized.StartsAt > TimeSpan.FromDays(1)))
        {
            throw new ArgumentException("Enter a maintenance name and an end time after its start. Daily windows can last up to 24 hours.");
        }

        return normalized;
    }

    /// <summary>An observed health change waiting for the configured number of checks.</summary>
    private sealed record AlertCandidate(NetworkMonitorHealth Health, int Count, DateTimeOffset FirstObserved);
}
