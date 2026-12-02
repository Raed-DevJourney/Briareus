using System.IO;
using Briareus.Tools.NetworkMonitor;
using Xunit;

namespace Briareus.Tests;

/// <summary>Exercises monitoring rules using scripted observations without contacting a network.</summary>
public sealed class NetworkMonitorStateTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    /// <summary>Confirms that a configured TCP service controls availability while ICMP loss remains visible.</summary>
    [Fact]
    public void Polling_SeparatesServiceAvailabilityFromPingQuality()
    {
        var state = new NetworkMonitorState();
        var device = CreateTarget("Service", port: 443);
        state.UpsertTarget(device);
        state.SetRunning(true, Start);

        Apply(state, device, 0, ping: false, port: true);
        Apply(state, device, 1, ping: false, port: true);
        var online = Assert.Single(state.GetStatuses(Start.AddMinutes(1)));
        Assert.Equal(NetworkMonitorHealth.Up, online.Health);
        Assert.Equal(100.0, online.PacketLossPercent);
        Assert.Equal(100.0, online.AvailabilityPercent);

        Apply(state, device, 2, ping: true, port: false, latency: 18);
        Apply(state, device, 3, ping: true, port: false, latency: 26);
        var down = Assert.Single(state.GetStatuses(Start.AddMinutes(3)));
        Assert.Equal(NetworkMonitorHealth.Down, down.Health);
        Assert.Equal(50.0, down.PacketLossPercent);
        Assert.Equal(8.0, down.JitterMilliseconds);
        Assert.Equal(TimeSpan.FromMinutes(1), down.Downtime);
        Assert.Equal(200.0 / 3, down.AvailabilityPercent!.Value, 6);
    }

    /// <summary>Checks sustained warning and critical transitions, acknowledgement, and recorded recovery.</summary>
    [Fact]
    public void Alerts_RecordSustainedSeverityChangesAndRecovery()
    {
        var state = new NetworkMonitorState();
        var device = CreateTarget("Router");
        state.UpsertTarget(device);
        state.UpdateSettings(new MonitorSettings(60, 50, 100, 2));
        state.SetRunning(true, Start);

        Apply(state, device, 0, latency: 55);
        Apply(state, device, 1, latency: 15);
        Assert.Empty(state.Alerts);
        Apply(state, device, 2, latency: 55);
        Apply(state, device, 3, latency: 65);
        var warning = Assert.Single(state.Alerts);
        Assert.Equal(NetworkMonitorHealth.Warning, warning.Health);
        Assert.Equal(Start.AddMinutes(2), warning.StartedAt);

        Apply(state, device, 4, latency: 100);
        Apply(state, device, 5, latency: 110);
        var critical = Assert.Single(state.Alerts, alert => alert.ResolvedAt is null);
        Assert.Equal(NetworkMonitorHealth.Critical, critical.Health);
        Assert.Equal(Start.AddMinutes(4), state.Alerts.Single(alert => alert.Id == warning.Id).ResolvedAt);
        state.AcknowledgeAlert(critical.Id);

        Apply(state, device, 6, latency: 5);
        Assert.Contains(state.Alerts, alert => alert.Id == critical.Id && alert.ResolvedAt is null && alert.Acknowledged);
        Apply(state, device, 7, latency: 5);
        Assert.Contains(state.Alerts, alert => alert.Id == critical.Id && alert.ResolvedAt == Start.AddMinutes(6) && alert.Acknowledged);
    }

    /// <summary>Checks that an observed parent outage suppresses downstream alarms without hiding child status.</summary>
    [Fact]
    public void Alerts_SuppressDownstreamNotificationsWhileAParentIsDown()
    {
        var state = new NetworkMonitorState();
        var parent = CreateTarget("Router");
        var child = CreateTarget("Switch", parent: parent.Id);
        state.UpsertTarget(parent);
        state.UpsertTarget(child);
        state.SetRunning(true, Start);

        for (var minute = 0; minute < 4; minute++)
        {
            var timestamp = Start.AddMinutes(minute);
            state.ApplySamples([new(child.Id, timestamp, false, null, null), new(parent.Id, timestamp, false, null, null)], timestamp);
        }

        var alarm = Assert.Single(state.Alerts);
        Assert.Equal(parent.Id, alarm.TargetId);
        var status = Assert.Single(state.GetStatuses(Start.AddMinutes(3)), item => item.Target.Id == child.Id);
        Assert.Equal(NetworkMonitorHealth.Down, status.Health);
        Assert.Contains("Upstream device", status.Detail, StringComparison.Ordinal);

        for (var minute = 4; minute < 6; minute++)
        {
            var timestamp = Start.AddMinutes(minute);
            state.ApplySamples([new(child.Id, timestamp, false, null, null), new(parent.Id, timestamp, true, 4, null)], timestamp);
        }

        Assert.Contains(state.Alerts, alert => alert.TargetId == child.Id && alert.ResolvedAt is null);
    }

    /// <summary>Verifies intentional pause transitions preserve samples while leaving their gap outside the SLA.</summary>
    [Fact]
    public void Availability_OmitsGlobalGroupAndDevicePauseIntervals()
    {
        var state = new NetworkMonitorState();
        var device = CreateTarget("Office", group: "Office devices");
        state.UpsertTarget(device);
        state.SetRunning(true, Start);
        Apply(state, device, 0, ping: false);
        Apply(state, device, 1, ping: false);

        state.SetGroupPaused("OFFICE DEVICES", true, Start.AddMinutes(2));
        Assert.Empty(state.GetPollingTargets(Start.AddMinutes(2)));
        Apply(state, device, 3, ping: false);
        state.SetGroupPaused("Office devices", false, Start.AddMinutes(10));
        Assert.Equal(NetworkMonitorHealth.Unknown, Assert.Single(state.GetStatuses(Start.AddMinutes(10))).Health);
        Apply(state, device, 10);
        Apply(state, device, 11);

        state.SetRunning(false, Start.AddMinutes(12));
        Apply(state, device, 13, ping: false);
        state.SetRunning(true, Start.AddMinutes(14));
        var disabled = device with { Enabled = false };
        state.UpsertTarget(disabled);
        Apply(state, disabled, 15, ping: false);
        var status = Assert.Single(state.GetStatuses(Start.AddMinutes(15)));
        Assert.Equal(NetworkMonitorHealth.Paused, status.Health);
        Assert.Equal(50.0, status.AvailabilityPercent);
        Assert.Equal(TimeSpan.FromMinutes(1), status.Downtime);
        Assert.Equal(4, state.GetRecentSamples(device.Id).Count);
    }

    /// <summary>Checks daily recurrence and exclusion of a maintenance window between two otherwise active polls.</summary>
    [Fact]
    public void Maintenance_ExcludesRecurringIntervalsAndSuppressesAlertOnlyWindows()
    {
        var state = new NetworkMonitorState();
        var target = CreateTarget("Build server", group: "Operations");
        state.UpsertTarget(target);
        state.UpdateSettings(new MonitorSettings(AlertAfterSamples: 1));
        state.UpsertMaintenance(new MaintenanceWindow(Guid.NewGuid(), "Patching", "Operations", Start.AddSeconds(10),
            Start.AddSeconds(50), RepeatDaily: true, PausePolling: true));
        state.SetRunning(true, Start);

        Apply(state, target, 0);
        Assert.Empty(state.GetPollingTargets(Start.AddDays(1).AddSeconds(30)));
        Apply(state, target, 1);
        Assert.Null(Assert.Single(state.GetStatuses(Start.AddMinutes(1))).AvailabilityPercent);

        state.UpsertMaintenance(new MaintenanceWindow(Guid.NewGuid(), "No notifications", "", Start.AddMinutes(2),
            Start.AddMinutes(4), RepeatDaily: false, PausePolling: false));
        Assert.Single(state.GetPollingTargets(Start.AddMinutes(3)));
        Apply(state, target, 2, ping: false);
        Apply(state, target, 3, ping: false);
        Assert.Empty(state.Alerts);
        Assert.Null(Assert.Single(state.GetStatuses(Start.AddMinutes(3))).AvailabilityPercent);
    }

    /// <summary>Checks that dropped polling intervals remain unknown and elapsed time splits across UTC bucket boundaries.</summary>
    [Fact]
    public void History_SplitsObservedTimeAcrossHoursAndSkipsAnUnobservedGap()
    {
        var state = new NetworkMonitorState();
        var device = CreateTarget("Endpoint");
        state.UpsertTarget(device);
        state.SetRunning(true, Start);

        var first = Start.AddMinutes(59).AddSeconds(30);
        var second = first.AddMinutes(1);
        var later = second.AddMinutes(10);
        state.ApplySamples([new(device.Id, first, false, null, null)], first);
        state.ApplySamples([new(device.Id, second, true, 4, null)], second);
        state.ApplySamples([new(device.Id, later, true, 5, null)], later);

        var hourly = state.GetHistory(device.Id, daily: false);
        Assert.Equal(2, hourly.Count);
        Assert.All(hourly, bucket =>
        {
            Assert.Equal(30_000L, bucket.ObservedMilliseconds);
            Assert.Equal(30_000L, bucket.DownMilliseconds);
        });
        Assert.Equal(TimeSpan.FromMinutes(1), Assert.Single(state.GetStatuses(later)).Downtime);
    }

    /// <summary>Checks that the device topology cannot contain a cycle.</summary>
    [Fact]
    public void Inventory_RejectsCyclesAndDetachesChildrenOnRemoval()
    {
        var state = new NetworkMonitorState();
        var parent = CreateTarget("Core");
        var child = CreateTarget("Access", parent: parent.Id);
        state.UpsertTarget(parent);
        state.UpsertTarget(child);

        Assert.Throws<ArgumentException>(() => state.UpsertTarget(parent with { ParentId = child.Id }));
        state.RemoveTarget(parent.Id);
        Assert.Null(Assert.Single(state.Targets).ParentId);
    }

    /// <summary>Checks that the CSV includes retained rollups and treats spreadsheet formulas as text.</summary>
    [Fact]
    public void Export_ContainsHourlyAndDailyRowsAndEscapesUntrustedLabels()
    {
        var state = new NetworkMonitorState();
        var target = CreateTarget("=SUM(1,2)", group: "A \"quoted\" group");
        state.UpsertTarget(target);
        state.SetRunning(true, Start);
        Apply(state, target, 0);
        Apply(state, target, 1);

        var csv = NetworkMonitorReporting.BuildCsv(state, Start.AddMinutes(1));
        Assert.Contains("\"'=SUM(1,2)\"", csv, StringComparison.Ordinal);
        Assert.Contains("\"A \"\"quoted\"\" group\"", csv, StringComparison.Ordinal);
        Assert.Contains("\r\n\"Hourly\"", csv, StringComparison.Ordinal);
        Assert.Contains("\r\n\"Daily\"", csv, StringComparison.Ordinal);
    }

    /// <summary>Checks durable settings, observations, events, and cancelled atomic replacement.</summary>
    [Fact]
    public async Task Store_RoundTripsWorkspaceAndPreservesItWhenAReplacementIsCancelled()
    {
        var folder = Directory.CreateTempSubdirectory("briareus-network-monitor-");
        try
        {
            var store = new NetworkMonitorStore(folder.FullName);
            Assert.Null(await store.LoadAsync());
            var state = new NetworkMonitorState();
            var target = CreateTarget("Saved device", group: "Devices");
            state.UpsertTarget(target);
            state.SetRunning(true, Start);
            Apply(state, target, 0, ping: false);
            Apply(state, target, 1, ping: false);
            state.SetGroupPaused("Devices", true, Start.AddMinutes(2));
            state.SetInterfacePaused("adapter-1", true);
            state.AddEvents(Enumerable.Range(0, 205).Select(second =>
                new NetworkMonitorEvent(Start.AddSeconds(second), "Fixture", $"Event {second}")));

            await store.SaveAsync(state.CaptureData());
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                store.SaveAsync(new NetworkMonitorState().CaptureData(), cancellation.Token));

            var restored = new NetworkMonitorState(await store.LoadAsync());
            Assert.False(restored.IsRunning);
            Assert.Equal(target, Assert.Single(restored.Targets));
            Assert.Equal("Devices", Assert.Single(restored.PausedGroups));
            Assert.Contains("adapter-1", restored.PausedInterfaces);
            Assert.Equal(200, restored.Events.Count);
            Assert.Equal("Event 204", restored.Events[0].Message);
            Assert.Equal(2, restored.GetRecentSamples(target.Id).Count);
            Assert.Single(restored.Alerts);
            Assert.Equal(TimeSpan.FromMinutes(1), Assert.Single(restored.GetStatuses(Start.AddMinutes(2))).Downtime);
            Assert.Single(folder.EnumerateFiles());
        }
        finally
        {
            foreach (var file in folder.EnumerateFiles())
            {
                file.Delete();
            }

            folder.Delete();
        }
    }

    /// <summary>Creates a validated synthetic inventory target.</summary>
    private static NetworkTarget CreateTarget(string name, int? port = null, string group = "", Guid? parent = null) =>
        new(Guid.NewGuid(), name, "127.0.0.1", port, group, "Test device", parent, true);

    /// <summary>Records an observation at the specified minute in the fixture.</summary>
    private static void Apply(NetworkMonitorState state, NetworkTarget target, int minute, bool ping = true, bool? port = null,
        long latency = 12)
    {
        var timestamp = Start.AddMinutes(minute);
        state.ApplySamples([new NetworkProbeSample(target.Id, timestamp, ping, ping ? latency : null, port)], timestamp);
    }
}
