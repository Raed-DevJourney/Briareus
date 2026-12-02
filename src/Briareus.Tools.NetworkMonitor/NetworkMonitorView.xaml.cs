using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;

namespace Briareus.Tools.NetworkMonitor;

/// <summary>Presents the network monitor state and translates operator actions into session operations.</summary>
public partial class NetworkMonitorView : UserControl
{
    private const string ScheduleTimeFormat = "yyyy-MM-dd HH:mm";

    private readonly NetworkMonitorSession session = new();
    private IReadOnlyList<NetworkTargetStatus> statuses = [];
    private NetworkMonitorPresentation.TopologyMember[] topologyMembers = [];
    private Window? owner;
    private Guid? deviceBeingEdited;
    private Guid? maintenanceBeingEdited;
    private bool initialized;
    private bool refreshing;
    private bool busy;
    private bool closed;

    /// <summary>Creates the workspace and leaves monitoring stopped until the operator starts it.</summary>
    public NetworkMonitorView()
    {
        InitializeComponent();
        session.Changed += OnSessionChanged;
    }

    /// <summary>Gets the selected inventory device as it exists in the current workspace.</summary>
    private NetworkTarget? SelectedTarget => DeviceList.SelectedValue is Guid id
        ? session.State.Targets.FirstOrDefault(target => target.Id == id)
        : null;

    /// <summary>Gets the selected alert as it exists in the current workspace.</summary>
    private NetworkMonitorAlert? SelectedAlert => AlertList.SelectedValue is Guid id
        ? session.State.Alerts.FirstOrDefault(alert => alert.Id == id)
        : null;

    /// <summary>Gets the maintenance window selected for editing.</summary>
    private MaintenanceWindow? SelectedMaintenance => MaintenanceList.SelectedValue is Guid id
        ? session.State.MaintenanceWindows.FirstOrDefault(window => window.Id == id)
        : null;

    /// <summary>Loads saved monitoring data and keeps the cached workspace active while other tools are open.</summary>
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (owner is null && Window.GetWindow(this) is { } window)
        {
            owner = window;
            owner.Closed += OnHostClosed;
        }

        if (initialized)
        {
            RefreshWorkspace();
            return;
        }

        await ExecuteAsync(async () =>
        {
            await session.InitializeAsync();
            if (closed)
            {
                return;
            }

            initialized = true;
            LoadSettings();
            ResetMaintenanceForm();
            SetStatus("Monitoring is stopped. Add devices or select Start monitoring when ready.");
        });
    }

    /// <summary>Releases collection and view subscriptions when the Windows shell closes.</summary>
    private void OnHostClosed(object? sender, EventArgs e)
    {
        closed = true;
        if (owner is not null)
        {
            owner.Closed -= OnHostClosed;
        }

        session.Changed -= OnSessionChanged;
        session.Dispose();
    }

    /// <summary>Starts or pauses the session after an explicit operator action.</summary>
    private async void OnStartClicked(object sender, RoutedEventArgs e)
    {
        await ExecuteAsync(async () =>
        {
            var enabling = !session.State.IsRunning;
            await session.SetEnabledAsync(enabling);
            SetStatus(enabling ? "Monitoring is running." : "Monitoring is paused. Saved history is available.");
        });
    }

    /// <summary>Requests an immediate collection cycle while monitoring is enabled.</summary>
    private async void OnPollClicked(object sender, RoutedEventArgs e)
    {
        await ExecuteAsync(async () =>
        {
            SetStatus("Checking registered devices…");
            await session.PollNowAsync();
            SetStatus("Monitoring readings updated.");
        });
    }

    /// <summary>Writes a local CSV export to the location the operator selects.</summary>
    private async void OnExportClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            FileName = "network-monitor.csv",
            Filter = "CSV files (*.csv)|*.csv",
            DefaultExt = ".csv"
        };
        if ((owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) != true)
        {
            return;
        }

        await ExecuteAsync(async () =>
        {
            await WriteReportAsync(dialog.FileName, session.ExportCsv());
            SetStatus($"Exported {Path.GetFileName(dialog.FileName)}.");
        });
    }

    /// <summary>Replaces the destination only after the entire report has been written to a sibling file.</summary>
    private static async Task WriteReportAsync(string destination, string report)
    {
        var directory = Path.GetDirectoryName(destination) ?? throw new IOException("Choose a folder for the report.");
        var temporaryPath = Path.Combine(directory, $".briareus-export-{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temporaryPath, report, new UTF8Encoding(true));
            File.Move(temporaryPath, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    /// <summary>Opens the inline form for an explicitly registered device.</summary>
    private void OnAddDevice(object sender, RoutedEventArgs e) => ShowDeviceForm();

    /// <summary>Opens the inline form with the selected device's settings.</summary>
    private void OnEditDevice(object sender, RoutedEventArgs e)
    {
        if (SelectedTarget is { } target)
        {
            ShowDeviceForm(target);
        }
    }

    /// <summary>Populates the form and offers registered devices as possible upstream dependencies.</summary>
    private void ShowDeviceForm(NetworkTarget? target = null, string? address = null)
    {
        deviceBeingEdited = target?.Id;
        DeviceFormHeading.Text = target is null ? "Add device" : "Edit device";
        DeviceName.Text = target?.Name ?? address ?? string.Empty;
        DeviceHost.Text = target?.Host ?? address ?? string.Empty;
        DevicePort.Text = target?.TcpPort?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        DeviceGroup.Text = target?.Group ?? string.Empty;
        DeviceRole.Text = target?.Role ?? string.Empty;
        var choices = session.State.Targets.Where(candidate => candidate.Id != target?.Id)
            .OrderBy(candidate => candidate.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(candidate => new ParentChoice(candidate.Id, candidate.Name));
        DeviceParent.ItemsSource = choices.Prepend(new ParentChoice(null, "None")).ToArray();
        DeviceParent.SelectedValue = target?.ParentId;
        if (DeviceParent.SelectedIndex < 0)
        {
            DeviceParent.SelectedIndex = 0;
        }

        DeviceForm.Visibility = Visibility.Visible;
        DeviceName.Focus();
        DeviceName.SelectAll();
    }

    /// <summary>Validates, saves, and selects the device being added or edited.</summary>
    private async void OnSaveDevice(object sender, RoutedEventArgs e)
    {
        var saved = await ExecuteAsync(async () =>
        {
            var target = ReadDeviceForm();
            session.State.UpsertTarget(target);
            await session.SaveAsync();
            CloseDeviceForm();
            RefreshWorkspace();
            DeviceList.SelectedValue = target.Id;
            SetStatus($"Saved device {target.Name}.");
        });
        if (saved)
        {
            DeviceList.Focus();
        }
    }

    /// <summary>Reads a single hostname or IP address and validates its optional service port.</summary>
    private NetworkTarget ReadDeviceForm()
    {
        var name = DeviceName.Text.Trim();
        if (name.Length == 0)
        {
            throw new ArgumentException("Enter a device name.");
        }

        var host = DeviceHost.Text.Trim();
        if (host.Length > 2 && host[0] == '[' && host[^1] == ']')
        {
            host = host[1..^1];
        }

        if (IPAddress.TryParse(host, out var address))
        {
            host = address.ToString();
        }
        else if (Uri.CheckHostName(host) != UriHostNameType.Dns)
        {
            throw new ArgumentException("Enter one valid hostname or IP address.");
        }

        var portText = DevicePort.Text.Trim();
        var port = portText.Length == 0 ? (int?)null : ReadPort(portText);
        var original = session.State.Targets.FirstOrDefault(target => target.Id == deviceBeingEdited);
        var id = original?.Id ?? Guid.NewGuid();
        var parentId = DeviceParent.SelectedValue as Guid?;
        if (parentId.HasValue && WouldCreateCycle(id, parentId.Value))
        {
            throw new ArgumentException("Choose an upstream device that does not depend on this device.");
        }

        return new NetworkTarget(id, name, host, port, DeviceGroup.Text.Trim(), DeviceRole.Text.Trim(), parentId,
            original?.Enabled ?? true);
    }

    /// <summary>Detects a circular upstream relationship before saving a device.</summary>
    private bool WouldCreateCycle(Guid deviceId, Guid parentId)
    {
        var parents = session.State.Targets.ToDictionary(target => target.Id, target => target.ParentId);
        var observed = new HashSet<Guid> { deviceId };
        Guid? cursor = parentId;
        while (cursor is { } id && observed.Add(id))
        {
            cursor = parents.GetValueOrDefault(id);
        }

        return cursor.HasValue;
    }

    /// <summary>Closes the device form without committing its fields.</summary>
    private void OnCancelDevice(object sender, RoutedEventArgs e) => CloseDeviceForm();

    /// <summary>Clears the current edit identity and closes the device form.</summary>
    private void CloseDeviceForm()
    {
        deviceBeingEdited = null;
        DeviceForm.Visibility = Visibility.Collapsed;
    }

    /// <summary>Toggles polling eligibility for the selected device.</summary>
    private async void OnToggleDevice(object sender, RoutedEventArgs e)
    {
        if (SelectedTarget is { } target)
        {
            await ExecuteAsync(async () =>
            {
                session.State.UpsertTarget(target with { Enabled = !target.Enabled });
                await session.SaveAsync();
                SetStatus(target.Enabled ? $"Paused {target.Name}." : $"Resumed {target.Name}.");
            });
        }
    }

    /// <summary>Toggles monitoring for the selected device's registered group.</summary>
    private async void OnToggleGroup(object sender, RoutedEventArgs e)
    {
        if (SelectedTarget is { } target && !string.IsNullOrEmpty(target.Group))
        {
            await ExecuteAsync(async () =>
            {
                var pausing = !IsGroupPaused(target.Group);
                session.State.SetGroupPaused(target.Group, pausing, DateTimeOffset.UtcNow);
                await session.SaveAsync();
                SetStatus(pausing ? $"Paused group {target.Group}." : $"Resumed group {target.Group}.");
            });
        }
    }

    /// <summary>Removes a registered device only after an explicit confirmation.</summary>
    private async void OnRemoveDevice(object sender, RoutedEventArgs e)
    {
        if (SelectedTarget is not { } target || !Confirm($"Remove {target.Name} from monitoring?"))
        {
            return;
        }

        await ExecuteAsync(async () =>
        {
            session.State.RemoveTarget(target.Id);
            if (deviceBeingEdited == target.Id)
            {
                CloseDeviceForm();
            }

            await session.SaveAsync();
            SetStatus($"Removed {target.Name} from monitoring.");
        });
    }

    /// <summary>Updates selection-sensitive actions and follows the device into the History tab.</summary>
    private void OnDeviceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initialized && !refreshing)
        {
            if (SelectedTarget is { } target)
            {
                HistoryDevice.SelectedValue = target.Id;
            }

            UpdateSelectionActions();
        }
    }

    /// <summary>Updates the timeline when the selected history device changes.</summary>
    private void OnHistoryDeviceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initialized && !refreshing)
        {
            RefreshHistory();
        }
    }

    /// <summary>Displays current readings and recent history for the selected device.</summary>
    private void RefreshHistory()
    {
        if (HistoryDevice.SelectedValue is not Guid id || statuses.FirstOrDefault(item => item.Target.Id == id) is not { } status)
        {
            HistorySummary.Text = "Select a registered device to view its history.";
            LatencyChart.SetSamples([]);
            ReplaceRows(HistoryList, Array.Empty<NetworkMonitorPresentation.HistoryRow>());
            return;
        }

        var parent = session.State.Targets.FirstOrDefault(target => target.Id == status.Target.ParentId)?.Name;
        HistorySummary.Text = NetworkMonitorPresentation.HistorySummary(status, parent);
        var samples = session.State.GetRecentSamples(id).OrderBy(sample => sample.Timestamp).ToArray();
        LatencyChart.SetSamples(samples);
        ReplaceRows(HistoryList, NetworkMonitorPresentation.History(samples.Reverse()));
    }

    /// <summary>Updates the drill-down action after the operator selects a topology node.</summary>
    private void OnTopologySelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (initialized && !refreshing)
        {
            UpdateSelectionActions();
        }
    }

    /// <summary>Opens history for the device selected in the topology tree.</summary>
    private void OnViewTopologyHistory(object sender, RoutedEventArgs e)
    {
        if (TopologyTree.SelectedItem is NetworkMonitorPresentation.TopologyNode node)
        {
            MonitorTabs.SelectedItem = HistoryTab;
            HistoryDevice.SelectedValue = node.Member.Id;
            HistoryDevice.Focus();
        }
    }

    /// <summary>Refreshes the topology when relationships or displayed health change.</summary>
    private void RefreshTopology()
    {
        var members = NetworkMonitorPresentation.TopologyMembers(statuses);
        if (topologyMembers.SequenceEqual(members))
        {
            return;
        }

        topologyMembers = members;
        TopologyTree.ItemsSource = NetworkMonitorPresentation.Topology(members);
        EmptyTopology.Visibility = members.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Updates the interface action when its selection changes.</summary>
    private void OnInterfaceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initialized && !refreshing)
        {
            UpdateSelectionActions();
        }
    }

    /// <summary>Toggles throughput tracking for a local network interface.</summary>
    private async void OnToggleInterface(object sender, RoutedEventArgs e)
    {
        if (InterfaceList.SelectedItem is NetworkMonitorPresentation.InterfaceRow row)
        {
            await ExecuteAsync(async () =>
            {
                var pausing = !session.IsInterfacePaused(row.Id);
                session.SetInterfacePaused(row.Id, pausing);
                await session.SaveAsync();
                SetStatus(pausing ? $"Paused interface {row.Name}." : $"Resumed interface {row.Name}.");
            });
        }
    }

    /// <summary>Updates the acknowledgement action when the selected alert changes.</summary>
    private void OnAlertSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initialized && !refreshing)
        {
            UpdateSelectionActions();
        }
    }

    /// <summary>Marks the selected alert as acknowledged and saves its history.</summary>
    private async void OnAcknowledge(object sender, RoutedEventArgs e)
    {
        if (SelectedAlert is { } alert)
        {
            await ExecuteAsync(async () =>
            {
                session.State.AcknowledgeAlert(alert.Id);
                await session.SaveAsync();
                SetStatus($"Acknowledged alert for {alert.TargetName}.");
            });
        }
    }

    /// <summary>Reads saved threshold and frequency values into the settings form.</summary>
    private void LoadSettings()
    {
        var settings = session.State.Settings;
        SettingsInterval.Text = settings.IntervalSeconds.ToString(CultureInfo.InvariantCulture);
        SettingsWarning.Text = settings.WarningLatencyMs.ToString(CultureInfo.InvariantCulture);
        SettingsCritical.Text = settings.CriticalLatencyMs.ToString(CultureInfo.InvariantCulture);
        SettingsSustain.Text = settings.AlertAfterSamples.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Validates and saves the polling interval and latency alert thresholds.</summary>
    private async void OnSaveSettings(object sender, RoutedEventArgs e)
    {
        await ExecuteAsync(async () =>
        {
            var settings = new MonitorSettings(ReadPositive(SettingsInterval.Text, "polling interval"),
                ReadPositive(SettingsWarning.Text, "warning latency"), ReadPositive(SettingsCritical.Text, "critical latency"),
                ReadPositive(SettingsSustain.Text, "checks to alert"));
            if (settings.CriticalLatencyMs <= settings.WarningLatencyMs)
            {
                throw new ArgumentException("Critical latency must be higher than warning latency.");
            }

            session.State.UpdateSettings(settings);
            await session.SaveAsync();
            LoadSettings();
            SetStatus("Monitoring settings saved.");
        });
    }

    /// <summary>Starts editing a new maintenance schedule.</summary>
    private void OnNewMaintenance(object sender, RoutedEventArgs e) => ResetMaintenanceForm();

    /// <summary>Displays the selected maintenance window for editing.</summary>
    private void OnMaintenanceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!initialized || refreshing)
        {
            return;
        }

        if (SelectedMaintenance is { } window)
        {
            maintenanceBeingEdited = window.Id;
            MaintenanceName.Text = window.Name;
            MaintenanceGroup.Text = window.Group;
            MaintenanceStart.Text = FormatLocalScheduleTime(window.StartsAt);
            MaintenanceEnd.Text = FormatLocalScheduleTime(window.EndsAt);
            MaintenanceDaily.IsChecked = window.RepeatDaily;
            MaintenancePause.IsChecked = window.PausePolling;
            SaveMaintenanceButton.Content = "Update window";
        }

        UpdateSelectionActions();
    }

    /// <summary>Clears the maintenance editor and suggests an upcoming local start time.</summary>
    private void ResetMaintenanceForm()
    {
        MaintenanceList.SelectedIndex = -1;
        maintenanceBeingEdited = null;
        MaintenanceName.Text = string.Empty;
        MaintenanceGroup.Text = string.Empty;
        var start = DateTimeOffset.Now.AddMinutes(15);
        MaintenanceStart.Text = FormatLocalScheduleTime(start);
        MaintenanceEnd.Text = FormatLocalScheduleTime(start.AddHours(1));
        MaintenanceDaily.IsChecked = false;
        MaintenancePause.IsChecked = true;
        SaveMaintenanceButton.Content = "Add window";
    }

    /// <summary>Validates and stores a one-time or daily maintenance schedule.</summary>
    private async void OnSaveMaintenance(object sender, RoutedEventArgs e)
    {
        await ExecuteAsync(async () =>
        {
            var name = MaintenanceName.Text.Trim();
            if (name.Length == 0)
            {
                throw new ArgumentException("Enter a maintenance window name.");
            }

            var group = MaintenanceGroup.Text.Trim();
            if (group.Length != 0 && !session.State.Targets.Any(target => string.Equals(target.Group, group, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ArgumentException("Choose an existing device group or leave Group blank for all devices.");
            }

            var start = ReadLocalScheduleTime(MaintenanceStart.Text, "start");
            var end = ReadLocalScheduleTime(MaintenanceEnd.Text, "end");
            var repeats = MaintenanceDaily.IsChecked == true;
            if (end <= start || repeats && end - start >= TimeSpan.FromDays(1))
            {
                throw new ArgumentException("The end must follow the start. Daily windows must be shorter than 24 hours.");
            }

            var id = maintenanceBeingEdited ?? Guid.NewGuid();
            session.State.UpsertMaintenance(new MaintenanceWindow(id, name, group, start, end, repeats, MaintenancePause.IsChecked == true));
            await session.SaveAsync();
            RefreshWorkspace();
            MaintenanceList.SelectedValue = id;
            SetStatus($"Saved maintenance window {name}.");
        });
    }

    /// <summary>Removes the selected maintenance schedule after confirmation.</summary>
    private async void OnRemoveMaintenance(object sender, RoutedEventArgs e)
    {
        if (SelectedMaintenance is not { } window || !Confirm($"Remove the maintenance window {window.Name}?"))
        {
            return;
        }

        await ExecuteAsync(async () =>
        {
            session.State.RemoveMaintenance(window.Id);
            await session.SaveAsync();
            ResetMaintenanceForm();
            SetStatus($"Removed maintenance window {window.Name}.");
        });
    }

    /// <summary>Reads the Windows neighbor cache on demand.</summary>
    private async void OnRefreshNeighbors(object sender, RoutedEventArgs e)
    {
        await ExecuteAsync(async () =>
        {
            await session.RefreshNeighborsAsync();
            SetStatus($"Read {session.Neighbors.Count:N0} addresses from the Windows neighbor cache.");
        });
    }

    /// <summary>Updates the registration action when an observed address is selected.</summary>
    private void OnNeighborSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (initialized && !refreshing)
        {
            UpdateSelectionActions();
        }
    }

    /// <summary>Prefills the explicit device registration form with a locally observed address.</summary>
    private void OnUseNeighbor(object sender, RoutedEventArgs e)
    {
        if (NeighborList.SelectedItem is NetworkMonitorPresentation.NeighborRow row)
        {
            MonitorTabs.SelectedItem = DevicesTab;
            ShowDeviceForm(address: row.Address);
        }
    }

    /// <summary>Starts or stops the optional local Syslog listener.</summary>
    private async void OnToggleSyslog(object sender, RoutedEventArgs e)
    {
        await ExecuteAsync(async () =>
        {
            if (session.SyslogEnabled)
            {
                session.StopSyslog();
                SetStatus("Syslog listener stopped.");
            }
            else
            {
                var address = SyslogAddress.Text.Trim();
                var port = ReadPort(SyslogPort.Text);
                session.StartSyslog(address, port);
                SetStatus($"Syslog listener started on {address}, UDP port {port}.");
            }

            await session.SaveAsync();
        });
    }

    /// <summary>Refreshes the visible workspace when collection or state changes.</summary>
    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.InvokeAsync(() => OnSessionChanged(sender, e));
            return;
        }

        if (initialized && IsLoaded && !closed)
        {
            RefreshWorkspace();
        }
    }

    /// <summary>Combines persistent state and the latest telemetry into dashboard rows.</summary>
    private void RefreshWorkspace()
    {
        if (!initialized || closed)
        {
            return;
        }

        refreshing = true;
        try
        {
            var state = session.State;
            statuses = state.GetStatuses(DateTimeOffset.UtcNow);
            RefreshSummary(statuses, state.Alerts);
            ReplaceRows(DeviceList, NetworkMonitorPresentation.Devices(statuses));
            EmptyDevices.Visibility = statuses.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ReplaceRows(HistoryDevice, state.Targets.ToArray());
            if (HistoryDevice.SelectedIndex == -1 && state.Targets.Count > 0)
            {
                HistoryDevice.SelectedIndex = 0;
            }

            RefreshHistory();
            RefreshTopology();
            RefreshLocal();
            ReplaceRows(AlertList, state.Alerts.OrderByDescending(alert => alert.StartedAt).Select(NetworkMonitorPresentation.Alert).ToArray());
            ReplaceRows(MaintenanceList, state.MaintenanceWindows.OrderBy(window => window.StartsAt).Select(NetworkMonitorPresentation.Maintenance).ToArray());
            var hosts = state.Targets.Select(target => target.Host).ToHashSet(StringComparer.OrdinalIgnoreCase);
            ReplaceRows(NeighborList, session.Neighbors.Select(neighbor => NetworkMonitorPresentation.Neighbor(neighbor, hosts.Contains(neighbor.Address))).ToArray());
            ReplaceRows(EventList, session.Events.OrderByDescending(item => item.Timestamp).Take(250).Select(NetworkMonitorPresentation.Event).ToArray());
            StartLabel.Text = state.IsRunning ? "_Pause monitoring" : "_Start monitoring";
            StartIcon.Data = (Geometry)FindResource(state.IsRunning ? "MonitorPauseIcon" : "MonitorStartIcon");
            AutomationProperties.SetName(StartButton, state.IsRunning ? "Pause monitoring" : "Start monitoring");
            PollButton.IsEnabled = state.IsRunning;
            SyslogToggle.IsEnabled = state.IsRunning;
            SyslogToggle.Content = session.SyslogEnabled ? "Stop Syslog" : "Start Syslog";
            SyslogAddress.IsReadOnly = session.SyslogEnabled;
            SyslogPort.IsReadOnly = session.SyslogEnabled;
            UpdateSelectionActions();
        }
        finally
        {
            refreshing = false;
        }
    }

    /// <summary>Updates the status cards from the current device and alert counts.</summary>
    private void RefreshSummary(IReadOnlyList<NetworkTargetStatus> current, IReadOnlyList<NetworkMonitorAlert> alerts)
    {
        DeviceCount.Text = current.Count.ToString("N0");
        UpCount.Text = current.Count(status => status.Health == NetworkMonitorHealth.Up).ToString("N0");
        WarningCount.Text = current.Count(status => status.Health is NetworkMonitorHealth.Warning or NetworkMonitorHealth.Critical).ToString("N0");
        DownCount.Text = current.Count(status => status.Health == NetworkMonitorHealth.Down).ToString("N0");
        PausedCount.Text = current.Count(status => status.Health == NetworkMonitorHealth.Paused).ToString("N0");
        AlertCount.Text = alerts.Count(alert => !alert.Acknowledged && !alert.ResolvedAt.HasValue).ToString("N0");
    }

    /// <summary>Shows the most recent observer system and interface readings.</summary>
    private void RefreshLocal()
    {
        if (session.Local is not { } local)
        {
            return;
        }

        LocalHealth.Text = NetworkMonitorPresentation.SystemHealth(local);
        var rows = local.Interfaces.OrderByDescending(sample => sample.UtilizationPercent).Select(sample =>
            NetworkMonitorPresentation.Interface(sample, session.IsInterfacePaused(sample.Id))).ToArray();
        ReplaceRows(InterfaceList, rows);
    }

    /// <summary>Enables actions based on the currently selected rows.</summary>
    private void UpdateSelectionActions()
    {
        var device = SelectedTarget;
        EditDeviceButton.IsEnabled = device is not null;
        DeviceToggle.IsEnabled = device is not null;
        DeviceToggle.Content = device?.Enabled == false ? "Resume device" : "Pause device";
        GroupToggle.IsEnabled = !string.IsNullOrWhiteSpace(device?.Group);
        GroupToggle.Content = device is not null && IsGroupPaused(device.Group) ? "Resume group" : "Pause group";
        RemoveDeviceButton.IsEnabled = device is not null;
        InterfaceToggle.IsEnabled = InterfaceList.SelectedValue is string;
        InterfaceToggle.Content = InterfaceList.SelectedValue is string id && session.IsInterfacePaused(id)
            ? "Resume interface"
            : "Pause interface";
        AcknowledgeButton.IsEnabled = SelectedAlert is { Acknowledged: false, ResolvedAt: null };
        RemoveMaintenanceButton.IsEnabled = SelectedMaintenance is not null;
        UseNeighborButton.IsEnabled = NeighborList.SelectedItem is NetworkMonitorPresentation.NeighborRow;
        TopologyHistoryButton.IsEnabled = TopologyTree.SelectedItem is NetworkMonitorPresentation.TopologyNode;
    }

    /// <summary>Updates a table only when its visible rows change and retains the active selection.</summary>
    private static void ReplaceRows<T>(Selector control, T[] rows)
    {
        if (control.ItemsSource is T[] previous && previous.SequenceEqual(rows))
        {
            return;
        }

        var selected = control.SelectedValue;
        control.ItemsSource = rows;
        if (selected is not null)
        {
            control.SelectedValue = selected;
        }
    }

    /// <summary>Runs an operator action and shows multiline errors without losing the workspace.</summary>
    private async Task<bool> ExecuteAsync(Func<Task> action)
    {
        if (busy || closed)
        {
            return false;
        }

        busy = true;
        Toolbar.IsEnabled = false;
        MonitorTabs.IsEnabled = false;
        try
        {
            await action();
            return true;
        }
        catch (OperationCanceledException) when (closed)
        {
            return false;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or
                                          InvalidOperationException or ArgumentException or Win32Exception)
        {
            SetStatus(exception.Message, isError: true);
            return false;
        }
        finally
        {
            busy = false;
            if (!closed)
            {
                Toolbar.IsEnabled = initialized;
                MonitorTabs.IsEnabled = initialized;
                RefreshWorkspace();
            }
        }
    }

    /// <summary>Sets the visible status and announces the update through UI Automation.</summary>
    private void SetStatus(string message, bool isError = false)
    {
        if (closed)
        {
            return;
        }

        StatusText.SetResourceReference(TextBlock.ForegroundProperty, isError ? "ErrorBrush" : "SecondaryTextBrush");
        StatusText.Text = message;
        UIElementAutomationPeer.FromElement(StatusText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Checks the persisted pause setting for a registered group.</summary>
    private bool IsGroupPaused(string group) => session.State.PausedGroups.Contains(group, StringComparer.OrdinalIgnoreCase);

    /// <summary>Shows an owner-bound confirmation for a removal.</summary>
    private bool Confirm(string question) => (owner is null
        ? MessageBox.Show(question, "Network Monitor", MessageBoxButton.OKCancel, MessageBoxImage.Warning)
        : MessageBox.Show(owner, question, "Network Monitor", MessageBoxButton.OKCancel, MessageBoxImage.Warning)) == MessageBoxResult.OK;

    /// <summary>Reads a positive integer without accepting fractions or separators.</summary>
    private static int ReadPositive(string input, string field) =>
        int.TryParse(input.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : throw new ArgumentException($"Enter a positive whole number for {field}.");

    /// <summary>Validates a TCP or UDP port number.</summary>
    private static int ReadPort(string text) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is >= 1 and <= 65_535
            ? port
            : throw new ArgumentException("Enter a port from 1 to 65535.");

    /// <summary>Reads a calendar time using the configured local Windows time zone.</summary>
    private static DateTimeOffset ReadLocalScheduleTime(string text, string field)
    {
        if (!DateTime.TryParseExact(text.Trim(), ScheduleTimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            throw new ArgumentException($"Enter the {field} time as yyyy-MM-dd HH:mm.");
        }

        if (TimeZoneInfo.Local.IsInvalidTime(local))
        {
            throw new ArgumentException($"The {field} time falls in a daylight-saving clock change. Choose another time.");
        }

        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }

    /// <summary>Formats a value for the local date and time input fields.</summary>
    private static string FormatLocalScheduleTime(DateTimeOffset time) =>
        time.ToLocalTime().ToString(ScheduleTimeFormat, CultureInfo.InvariantCulture);

    /// <summary>Identifies an optional upstream device in the editor.</summary>
    private sealed record ParentChoice(Guid? Id, string Name);
}
