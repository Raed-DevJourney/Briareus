using System.Diagnostics;
using System.Text.Json;
using FlaUI.Core.AutomationElements;
using Xunit;
using static Briareus.UiTests.DesktopTestWindow;

namespace Briareus.UiTests;

/// <summary>Exercises the packaged Inspector with a real local stdio process.</summary>
[Collection("Briareus desktop")]
public sealed class McpInspectorWorkflowTests
{
    /// <summary>Connects explicitly, discovers and calls an echo tool, and finds the response in traffic.</summary>
    [DesktopFact]
    public void McpInspector_ConnectsAndInspectsLocalTool()
    {
        var fixture = Path.Combine(AppContext.BaseDirectory, "McpFixture", "Briareus.McpFixture.exe");
        Assert.True(File.Exists(fixture), "The build provided the MCP server fixture.");

        WithApp((window, _) =>
        {
            var sidebar = Find(window, "InstalledTools").AsListBox();
            Assert.Single(sidebar.Items, item => item.Name == "MCP Inspector").Select();
            var disconnect = Find(window, "McpInspectorDisconnect").AsButton();
            Assert.False(disconnect.IsEnabled);

            Find(window, "McpInspectorAddress").Patterns.Value.Pattern.SetValue(fixture);
            Find(window, "McpInspectorConnect").AsButton().Invoke();
            WaitFor(() => disconnect.IsEnabled, "Connection to the stdio fixture opened");

            Find(window, "McpInspectorExploreTab").AsTabItem().Select();
            Find(window, "McpInspectorList").AsButton().Invoke();
            var entries = Find(window, "McpInspectorItems").AsListBox();
            WaitFor(() => entries.Items.Length == 2, "Both tool discovery pages appeared");

            Find(window, "McpInspectorArgumentsJson").Patterns.Value.Pattern.SetValue("""{"message":"Hello from the Inspector"}""");
            Find(window, "McpInspectorExecute").AsButton().Invoke();
            var result = Find(window, "McpInspectorResult").Patterns.Value.Pattern;
            WaitFor(() => result.Value.Value.Contains("Hello from the Inspector", StringComparison.Ordinal),
                "Echo result appeared in the Inspector");

            Find(window, "McpInspectorTrafficTab").AsTabItem().Select();
            Find(window, "McpInspectorTraceFilter").Patterns.Value.Pattern.SetValue("tools/call");
            var traffic = Find(window, "McpInspectorTraffic").AsListBox();
            WaitFor(() => traffic.Items.Length >= 2, "The trace showed the matched request and response");
            disconnect.Invoke();
            WaitFor(() => !disconnect.IsEnabled, "The Inspector closed the active connection");

            Find(window, "McpInspectorExtensionsTab").AsTabItem().Select();
            Assert.False(Find(window, "McpExtensionTaskStart").IsEnabled);
        });
    }

    /// <summary>Closes the shell with a connection active and verifies the server received time to stop.</summary>
    [DesktopFact]
    public void McpInspector_ShellCloseWaitsForStdioShutdown()
    {
        var fixture = Path.Combine(AppContext.BaseDirectory, "McpFixture", "Briareus.McpFixture.exe");
        Assert.True(File.Exists(fixture), "The build provided the MCP server fixture.");

        WithApp((window, scratch) =>
        {
            var sidebar = Find(window, "InstalledTools").AsListBox();
            Assert.Single(sidebar.Items, item => item.Name == "MCP Inspector").Select();
            var marker = Path.Combine(scratch, "mcp-shutdown.txt");
            var arguments = JsonSerializer.Serialize(new[] { "--shutdown-marker", marker });
            Find(window, "McpInspectorAddress").Patterns.Value.Pattern.SetValue(fixture);
            Find(window, "McpInspectorArguments").Patterns.Value.Pattern.SetValue(arguments);
            Find(window, "McpInspectorConnect").AsButton().Invoke();
            var disconnect = Find(window, "McpInspectorDisconnect").AsButton();
            WaitFor(() => disconnect.IsEnabled, "Connection to the stdio fixture opened");

            using var shell = Process.GetProcessById(window.Properties.ProcessId.Value);
            window.Close();
            Assert.True(shell.WaitForExit(15_000), "The shell exited after its workspace shutdown completed.");
            Assert.Equal("stdin closed", File.ReadAllText(marker));
        });
    }
}
