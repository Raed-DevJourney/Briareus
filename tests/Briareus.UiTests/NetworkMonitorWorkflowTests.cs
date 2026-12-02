using FlaUI.Core.AutomationElements;
using Xunit;
using static Briareus.UiTests.DesktopTestWindow;

namespace Briareus.UiTests;

/// <summary>Checks the native, packaged monitor with an isolated data directory.</summary>
[Collection("Briareus desktop")]
public sealed class NetworkMonitorWorkflowTests
{
    /// <summary>Registers a loopback device and verifies explicit start, pause, and durable configuration.</summary>
    [DesktopFact]
    public void NetworkMonitor_RegistersDeviceAndPausesMonitoring()
    {
        const string variable = "BRIAREUS_NETWORK_MONITOR_DATA";
        const string deviceName = "Loopback test device";
        var previousDirectory = Environment.GetEnvironmentVariable(variable);
        var directory = Directory.CreateTempSubdirectory("BriareusNetworkUi-");
        try
        {
            Environment.SetEnvironmentVariable(variable, directory.FullName);
            WithApp((window, _) =>
            {
                var tools = Find(window, "InstalledTools").AsListBox();
                Assert.Single(tools.Items, item => item.Name == "Network Monitor").Select();
                var start = Find(window, "NetworkMonitorStart").AsButton();
                var poll = Find(window, "NetworkMonitorPollNow").AsButton();
                WaitFor(() => start.IsEnabled, "The monitor finished restoring its local configuration");
                Assert.False(poll.IsEnabled);

                Find(window, "NetworkMonitorAddDevice").AsButton().Invoke();
                Find(window, "NetworkMonitorDeviceName").Patterns.Value.Pattern.SetValue(deviceName);
                Find(window, "NetworkMonitorDeviceHost").Patterns.Value.Pattern.SetValue("127.0.0.1");
                Find(window, "NetworkMonitorSaveDevice").AsButton().Invoke();
                WaitFor(() => directory.EnumerateFiles("*.json").Any(file =>
                        File.ReadAllText(file.FullName).Contains(deviceName, StringComparison.Ordinal)),
                    "The configured device was saved before monitoring started");

                start.Invoke();
                WaitFor(() => poll.IsEnabled, "Explicit start allowed checks for the registered loopback device");
                WaitFor(() => start.IsEnabled, "The pause control became available");
                start.Invoke();
                WaitFor(() => !poll.IsEnabled, "Pausing made manual polling unavailable");
                WaitFor(() => start.IsEnabled, "The pause operation finished");
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, previousDirectory);
            foreach (var file in directory.EnumerateFiles())
            {
                file.Delete();
            }

            directory.Delete();
        }
    }
}
