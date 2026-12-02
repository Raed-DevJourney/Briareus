using FlaUI.Core.AutomationElements;
using Xunit;
using static Briareus.UiTests.DesktopTestWindow;

namespace Briareus.UiTests;

/// <summary>Checks the packaged Agent Diagnostics workspace through the native shell.</summary>
[Collection("Briareus desktop")]
public sealed class AgentDiagnosticsWorkflowTests
{
    /// <summary>Starts the genuine DevUI companion with its offline configuration and stops it.</summary>
    [DesktopFact]
    public void AgentDiagnostics_StartsAndStopsTheLocalDemo()
    {
        WithApp((window, _) =>
        {
            var tools = Find(window, "InstalledTools").AsListBox();
            Assert.Single(tools.Items, item => item.Name == "Agent Diagnostics").Select();
            var start = Find(window, "AgentDiagnosticsStart").AsButton();
            var status = Find(window, "AgentDiagnosticsStatus");
            Assert.True(start.IsEnabled);
            start.Invoke();
            FlaUI.Core.Tools.Retry.WhileFalse(
                () => status.Name.Contains("demo is ready", StringComparison.OrdinalIgnoreCase),
                TimeSpan.FromSeconds(45), throwOnTimeout: true,
                timeoutMessage: "The offline DevUI browser opened.");
            var stop = Find(window, "AgentDiagnosticsStop").AsButton();
            Assert.True(stop.IsEnabled);
            stop.Invoke();
            WaitFor(() => start.IsEnabled && !stop.IsEnabled, "The DevUI workspace returned to the stopped state");
        });
    }
}
