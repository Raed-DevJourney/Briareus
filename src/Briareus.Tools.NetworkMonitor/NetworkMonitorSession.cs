using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows.Threading;

namespace Briareus.Tools.NetworkMonitor;

/// <summary>Coordinates defensive device checks, local telemetry, persistence, and the desktop dashboard.</summary>
internal sealed class NetworkMonitorSession : IDisposable
{
    private readonly NetworkMonitorStore store;
    private readonly SemaphoreSlim transitions = new(1);
    private readonly SemaphoreSlim writes = new(1);
    private readonly CancellationTokenSource shutdown = new();
    private readonly DispatcherTimer eventTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private NetworkTelemetry telemetry = new();
    private CancellationTokenSource? polling;
    private NetworkSyslogReceiver? syslog;
    private Task pollingLoop = Task.CompletedTask;
    private Task activePoll = Task.CompletedTask;
    private Task? initialization;
    private Task? neighborRefresh;
    private DateTimeOffset nextNeighborRead = DateTimeOffset.MinValue;
    private bool hasNeighborBaseline;
    private bool storageAvailable = true;
    private bool flushingEvents;
    private bool disposed;

    /// <summary>Creates a paused session and allows isolated data directories for desktop automation.</summary>
    internal NetworkMonitorSession()
    {
        var directory = Environment.GetEnvironmentVariable("BRIAREUS_NETWORK_MONITOR_DATA");
        store = new NetworkMonitorStore(string.IsNullOrWhiteSpace(directory) ? null : directory);
        eventTimer.Tick += OnEventTimer;
    }

    /// <summary>Notifies the workspace when data or monitoring controls change.</summary>
    internal event EventHandler? Changed;

    /// <summary>Gets the current saved configuration, history, and alert state.</summary>
    internal NetworkMonitorState State { get; private set; } = new();

    /// <summary>Gets the most recent local host and interface measurements.</summary>
    internal LocalNetworkSnapshot? Local { get; private set; }

    /// <summary>Gets observations from the Windows neighbor cache.</summary>
    internal IReadOnlyList<NetworkNeighbor> Neighbors { get; private set; } = [];

    /// <summary>Gets the latest durable monitor and device events.</summary>
    internal IReadOnlyList<NetworkMonitorEvent> Events => State.Events;

    /// <summary>Gets whether optional UDP Syslog intake is currently bound.</summary>
    internal bool SyslogEnabled => syslog is not null;

    /// <summary>Loads saved state once without starting checks or listeners.</summary>
    internal Task InitializeAsync() => initialization ??= LoadAsync();

    /// <summary>Starts operator-approved monitoring or stops and persists all current activity.</summary>
    internal async Task SetEnabledAsync(bool enabled)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        await InitializeAsync();
        await transitions.WaitAsync(shutdown.Token);
        try
        {
            if (enabled == State.IsRunning)
            {
                return;
            }

            State.SetRunning(enabled, DateTimeOffset.UtcNow);
            if (enabled)
            {
                telemetry = new NetworkTelemetry();
                nextNeighborRead = DateTimeOffset.MinValue;
                polling = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
                pollingLoop = RunPollingLoopAsync(polling.Token);
                NotifyChanged();
                return;
            }

            var previous = polling;
            polling = null;
            previous?.Cancel();
            StopSyslog();
            NotifyChanged();
            await pollingLoop;
            previous?.Dispose();
            await SaveAsync();
        }
        finally
        {
            transitions.Release();
        }
    }

    /// <summary>Checks the currently managed targets once if monitoring is running.</summary>
    internal Task PollNowAsync() => polling is { IsCancellationRequested: false } current && State.IsRunning
        ? RequestPollAsync(current.Token)
        : Task.CompletedTask;

    /// <summary>Refreshes the existing Windows cache without sending discovery traffic.</summary>
    internal Task RefreshNeighborsAsync()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (neighborRefresh is { IsCompleted: false })
        {
            return neighborRefresh;
        }

        return neighborRefresh = ReadNeighborsAsync();
    }

    /// <summary>Saves all state changes in order and refreshes the listener's approved devices.</summary>
    internal async Task SaveAsync()
    {
        if (disposed)
        {
            return;
        }

        syslog?.UpdateSources(State.Targets);
        if (!storageAvailable)
        {
            throw new IOException("The saved workspace is unreadable. Changes are available for the current session.");
        }

        await writes.WaitAsync(shutdown.Token);
        try
        {
            await store.SaveAsync(State.CaptureData(), shutdown.Token);
        }
        finally
        {
            writes.Release();
        }

        NotifyChanged();
    }

    /// <summary>Exports current availability and retained history as CSV.</summary>
    internal string ExportCsv() => NetworkMonitorReporting.BuildCsv(State, DateTimeOffset.UtcNow);

    /// <summary>Gets whether a Windows adapter's counter sampling is paused.</summary>
    internal bool IsInterfacePaused(string id) => State.PausedInterfaces.Contains(id);

    /// <summary>Changes the saved state of one adapter while keeping its row available.</summary>
    internal void SetInterfacePaused(string id, bool paused)
    {
        State.SetInterfacePaused(id, paused);
        NotifyChanged();
    }

    /// <summary>Starts an optional listener on one concrete local IP address.</summary>
    internal void StartSyslog(string bindAddress, int port)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!State.IsRunning)
        {
            throw new InvalidOperationException("Start monitoring before enabling Syslog intake.");
        }

        if (!IPAddress.TryParse(bindAddress, out var address) || address.Equals(IPAddress.Any) ||
            address.Equals(IPAddress.IPv6Any) || port is < 1 or > 65535)
        {
            throw new ArgumentException("Enter a concrete local IP address and a port from 1 to 65535.");
        }

        if (syslog is not null)
        {
            throw new InvalidOperationException("Stop the current Syslog listener before changing its address.");
        }

        syslog = new NetworkSyslogReceiver(address, port, State.Targets);
        eventTimer.Start();
        AddEvent("Syslog", $"Listening at {syslog.LocalEndpoint}.");
        NotifyChanged();
    }

    /// <summary>Closes the optional listener and retains events already received.</summary>
    internal void StopSyslog()
    {
        if (syslog is not { } receiver)
        {
            return;
        }

        eventTimer.Stop();
        receiver.Dispose();
        State.AddEvents(receiver.Drain());
        syslog = null;
        AddEvent("Syslog", "Listener stopped.");
        NotifyChanged();
    }

    /// <summary>Cancels the session lifetime and releases the listener without blocking window close.</summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        State.SetRunning(false, DateTimeOffset.UtcNow);
        eventTimer.Stop();
        eventTimer.Tick -= OnEventTimer;
        syslog?.Dispose();
        syslog = null;
        shutdown.Cancel();
    }

    /// <summary>Restores saved data while protecting an unreadable store from replacement.</summary>
    private async Task LoadAsync()
    {
        try
        {
            var data = await store.LoadAsync(shutdown.Token);
            if (!disposed && data is not null)
            {
                State = new NetworkMonitorState(data);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or
                                          ArgumentException or InvalidOperationException)
        {
            storageAvailable = false;
            AddEvent("Local storage", $"Saved monitoring data could not be read. {exception.Message}");
        }

        NotifyChanged();
    }

    /// <summary>Runs one check at a time and applies the current interval to the next cycle.</summary>
    private async Task RunPollingLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await RequestPollAsync(cancellationToken);
                await Task.Delay(TimeSpan.FromSeconds(State.Settings.IntervalSeconds), cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>Shares a pending check with any explicit Poll now request.</summary>
    private Task RequestPollAsync(CancellationToken cancellationToken) => !activePoll.IsCompleted ? activePoll
        : activePoll = PollOnceAsync(cancellationToken);

    /// <summary>Collects bounded check results and applies them together if the session is still active.</summary>
    private async Task PollOnceAsync(CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        try
        {
            var targets = State.GetPollingTargets(started);
            var pausedInterfaces = State.PausedInterfaces.ToHashSet(StringComparer.Ordinal);
            var collector = telemetry;
            var samples = new ConcurrentBag<(NetworkTarget Target, NetworkProbeSample Sample)>();
            await Parallel.ForEachAsync(targets, new ParallelOptions
            {
                MaxDegreeOfParallelism = 6,
                CancellationToken = cancellationToken
            }, async (target, token) => samples.Add((target, await collector.ProbeAsync(target, token).ConfigureAwait(false))));

            var local = await Task.Run(() => collector.ReadLocal(DateTimeOffset.UtcNow, pausedInterfaces), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            Local = local;
            var currentEndpoints = State.Targets.ToDictionary(target => target.Id);
            var currentSamples = samples.Where(result => currentEndpoints.TryGetValue(result.Target.Id, out var current) &&
                    string.Equals(current.Host, result.Target.Host, StringComparison.OrdinalIgnoreCase) &&
                    current.TcpPort == result.Target.TcpPort)
                .Select(result => result.Sample)
                .OrderBy(sample => sample.Timestamp);
            State.ApplySamples(currentSamples, DateTimeOffset.UtcNow);
            if (started >= nextNeighborRead)
            {
                nextNeighborRead = started.AddMinutes(5);
                await RefreshNeighborsAsync();
            }

            cancellationToken.ThrowIfCancellationRequested();
            await SaveAsync();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or
                                          SocketException or NetworkInformationException)
        {
            AddEvent("Polling", exception.Message);
            NotifyChanged();
        }
    }

    /// <summary>Refreshes passive inventory and records new addresses and changed hardware mappings.</summary>
    private async Task ReadNeighborsAsync()
    {
        try
        {
            var observed = await telemetry.ReadNeighborsAsync(shutdown.Token);
            if (disposed)
            {
                return;
            }

            if (hasNeighborBaseline)
            {
                var previous = Neighbors.Select(neighbor => (neighbor.Address, neighbor.MacAddress)).ToHashSet();
                var oldAddresses = Neighbors.Select(neighbor => neighbor.Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var timestamp = DateTimeOffset.UtcNow;
                var changes = observed.Where(neighbor => !previous.Contains((neighbor.Address, neighbor.MacAddress)))
                    .Select(neighbor => new NetworkMonitorEvent(timestamp, "Windows neighbor cache",
                        $"{(oldAddresses.Contains(neighbor.Address) ? "MAC changed" : "New neighbor")} · {neighbor.Address} · {neighbor.MacAddress}"));
                State.AddEvents(changes);
            }

            Neighbors = observed;
            hasNeighborBaseline = true;
        }
        catch (OperationCanceledException) when (disposed)
        {
        }
        catch (Exception exception) when (exception is IOException or System.ComponentModel.Win32Exception or
                                          NetworkInformationException or InvalidOperationException)
        {
            AddEvent("Windows neighbor cache", exception.Message);
        }

        NotifyChanged();
    }

    /// <summary>Transfers bounded passive event batches to the dashboard and durable state.</summary>
    private async void OnEventTimer(object? sender, EventArgs args)
    {
        if (flushingEvents || syslog?.Drain() is not { Count: > 0 } events)
        {
            return;
        }

        flushingEvents = true;
        State.AddEvents(events);
        NotifyChanged();
        try
        {
            await SaveAsync();
        }
        catch (OperationCanceledException) when (disposed)
        {
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            AddEvent("Local storage", exception.Message);
            NotifyChanged();
        }
        finally
        {
            flushingEvents = false;
        }
    }

    /// <summary>Records a bounded application event using the current UTC time.</summary>
    private void AddEvent(string source, string text) =>
        State.AddEvents([new NetworkMonitorEvent(DateTimeOffset.UtcNow, source, text)]);

    /// <summary>Refreshes the cached workspace while it still belongs to the session.</summary>
    private void NotifyChanged()
    {
        if (!disposed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
