using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Extensions.Tasks;

namespace Briareus.Tools.McpInspector;

/// <summary>Hosts the SDK-backed Tasks, Skills, and Apps inspection workflows.</summary>
public partial class McpExtensionsView : UserControl
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(2);
    private const int MaximumOutputCharacters = 300_000;

    private McpClient? client;
    private IReadOnlyList<string> knownSecrets = [];
    private CancellationTokenSource? pending;
    private McpExtensionAvailability availability;
    private McpAppResource? app;
    private McpStaticAppPreview? preview;

    /// <summary>Creates a disconnected workspace with no active extension requests.</summary>
    public McpExtensionsView()
    {
        InitializeComponent();
        UpdateControls();
    }

    /// <summary>Attaches to the selected client and retires pending work from a previous connection.</summary>
    internal void Bind(McpClient? connected, IReadOnlyList<string>? secrets = null)
    {
        knownSecrets = connected is null ? [] : secrets ?? [];
        if (ReferenceEquals(connected, client))
        {
            return;
        }

        pending?.Cancel();
        client = connected;
        availability = McpExtensionOperations.GetAvailability(client);
        TaskId.Clear();
        TaskOutput.Clear();
        SkillUri.Clear();
        SkillsList.ItemsSource = null;
        SkillFiles.ItemsSource = null;
        SkillOutput.Clear();
        AppUri.Clear();
        AppsList.ItemsSource = null;
        AppSource.Clear();
        ClearPreview();
        ShowStatus(client is null ? "Connect to an MCP server first." : "Choose an extension operation.");
        UpdateControls();
    }

    /// <summary>Invokes one tool with Tasks opt-in and displays a handle or immediate result.</summary>
    private async void StartTask(object sender, RoutedEventArgs args) => await RunAsync(async (current, token) =>
    {
        var request = McpExtensionOperations.CreateTaskToolRequest(TaskToolName.Text, TaskArguments.Text);
        var response = await current.CallToolAsTaskAsync(request, token);
        token.ThrowIfCancellationRequested();
        if (response.TaskCreated is { } created)
        {
            TaskId.Text = created.TaskId;
            TaskOutput.Text = Format(created, McpTasksJsonContext.Default.CreateTaskResult);
            return "Task started. Use Get status to inspect its progress.";
        }

        TaskOutput.Text = FormatCore(response.Result!);
        return "The server completed the call immediately.";
    });

    /// <summary>Uses the SDK poller and configured client handlers for one explicit call.</summary>
    private async void RunTask(object sender, RoutedEventArgs args) => await RunAsync(async (current, token) =>
    {
        var request = McpExtensionOperations.CreateTaskToolRequest(TaskToolName.Text, TaskArguments.Text);
        var result = await current.CallToolWithPollingAsync(request, cancellationToken: token);
        token.ThrowIfCancellationRequested();
        TaskOutput.Text = FormatCore(result);
        return "The tool returned a result.";
    });

    /// <summary>Gets the latest state of the exact supplied task ID.</summary>
    private async void GetTask(object sender, RoutedEventArgs args) => await RunAsync(async (current, token) =>
    {
        var result = await current.GetTaskAsync(McpExtensionOperations.ValidateTaskId(TaskId.Text), token);
        token.ThrowIfCancellationRequested();
        TaskOutput.Text = Format(result, McpTasksJsonContext.Default.GetTaskResult);
        return $"Task status: {result.Status}.";
    });

    /// <summary>Submits typed multi-round-trip responses to the selected task.</summary>
    private async void UpdateTask(object sender, RoutedEventArgs args) => await RunAsync(async (current, token) =>
    {
        var parameters = McpExtensionOperations.CreateTaskUpdate(TaskId.Text, TaskInput.Text);
        var response = await current.UpdateTaskAsync(parameters, token);
        token.ThrowIfCancellationRequested();
        TaskOutput.Text = Format(response, McpTasksJsonContext.Default.UpdateTaskResult);
        return "Task input submitted. Get its status to see the result.";
    });

    /// <summary>Requests cooperative cancellation of the server task.</summary>
    private async void CancelTask(object sender, RoutedEventArgs args) => await RunAsync(async (current, token) =>
    {
        var response = await current.CancelTaskAsync(McpExtensionOperations.ValidateTaskId(TaskId.Text), token);
        token.ThrowIfCancellationRequested();
        TaskOutput.Text = Format(response, McpTasksJsonContext.Default.CancelTaskResult);
        return "The server responded to the cancellation request.";
    });

    /// <summary>Lists the current server's validated skill entries.</summary>
    private async void ListSkills(object sender, RoutedEventArgs args) => await RunAsync(async (current, token) =>
    {
        var skills = await McpExtensionOperations.ListSkillsAsync(current, token);
        token.ThrowIfCancellationRequested();
        SkillsList.ItemsSource = skills;
        SkillsList.SelectedIndex = skills.Count == 0 ? -1 : 0;
        return $"Received {skills.Count:N0} skill manifests.";
    });

    /// <summary>Requests a single refreshed manifest by skill URI.</summary>
    private async void GetSkill(object sender, RoutedEventArgs args) => await RunAsync(async (current, token) =>
    {
        var skill = await McpExtensionOperations.GetSkillAsync(current, SkillUri.Text, token);
        token.ThrowIfCancellationRequested();
        SkillsList.ItemsSource = new[] { skill };
        SkillsList.SelectedIndex = 0;
        return "Manifest loaded for inspection.";
    });

    /// <summary>Shows the metadata and selectable files for the highlighted skill.</summary>
    private void SelectSkill(object sender, SelectionChangedEventArgs args)
    {
        if (SkillsList.SelectedItem is not McpSkillEntry selected)
        {
            SkillFiles.ItemsSource = null;
            SkillOutput.Clear();
            return;
        }

        SkillUri.Text = selected.Uri;
        SkillFiles.ItemsSource = selected.Files;
        SkillFiles.SelectedIndex = selected.Files is { Count: > 0 } ? 0 : -1;
        SkillOutput.Text = Limit(selected.Frontmatter + "\n\n" +
            (selected.Files is null ? "Dynamic manifest. No digest-verified file list was provided." :
                string.Join("\n", selected.Files.Select(file => $"{file.Uri}  ({file.Size:N0} bytes)\n{file.Digest}"))));
    }

    /// <summary>Fetches and shows a single verified file as data.</summary>
    private async void ReadSkillFile(object sender, RoutedEventArgs args) => await RunAsync(async (current, token) =>
    {
        if (SkillsList.SelectedItem is not McpSkillEntry skill || SkillFiles.SelectedItem is not McpSkillFile file)
        {
            throw new InvalidOperationException("Select a file from an enumerated skill manifest.");
        }

        var content = await McpExtensionOperations.ReadSkillFileAsync(current, skill, file, token);
        token.ThrowIfCancellationRequested();
        SkillOutput.Text = Limit(content);
        return $"Verified {file.Size:N0} bytes against the retained manifest.";
    });

    /// <summary>Displays tool-linked MCP Apps resources by reading SDK metadata.</summary>
    private async void ListApps(object sender, RoutedEventArgs args) => await RunAsync(async (current, token) =>
    {
        var apps = await McpExtensionOperations.ListAppsAsync(current, token);
        token.ThrowIfCancellationRequested();
        AppsList.ItemsSource = apps;
        AppsList.SelectedIndex = apps.Count == 0 ? -1 : 0;
        return $"Found {apps.Count:N0} tool-linked UI resources.";
    });

    /// <summary>Copies an app resource link into the explicit reader.</summary>
    private void SelectApp(object sender, SelectionChangedEventArgs args)
    {
        if (AppsList.SelectedItem is McpAppEntry selected)
        {
            AppUri.Text = selected.Uri;
            ShowStatus($"Tool visibility: {selected.Visibility}.");
        }
    }

    /// <summary>Reads the requested UI resource and shows the downloaded source as text.</summary>
    private async void ReadApp(object sender, RoutedEventArgs args) => await RunAsync(async (current, token) =>
    {
        ClearPreview();
        AppSource.Clear();
        var resource = await McpExtensionOperations.ReadAppAsync(current, AppUri.Text, token);
        token.ThrowIfCancellationRequested();
        app = resource;
        AppOutputTabs.SelectedItem = SourceTab;
        AppSource.Text = Limit(resource.Metadata + "\n\n" + resource.Html);
        return "UI source loaded. Choose Static preview to render it with scripts disabled.";
    });

    /// <summary>Displays only the previously fetched app resource in the isolated browser.</summary>
    private async void PreviewApp(object sender, RoutedEventArgs args) => await RunAsync(async (_, token) =>
    {
        if (app is not { } resource)
        {
            throw new InvalidOperationException("Read the UI source before opening its static preview.");
        }

        AppOutputTabs.SelectedItem = PreviewTab;
        if (preview is null)
        {
            var opened = new McpStaticAppPreview();
            PreviewHost.Content = opened.Surface;
            try
            {
                await opened.InitializeAsync(token);
                preview = opened;
            }
            catch
            {
                if (ReferenceEquals(PreviewHost.Content, opened.Surface))
                {
                    PreviewHost.Content = null;
                }

                opened.Dispose();
                throw;
            }
        }

        token.ThrowIfCancellationRequested();
        await preview.ShowAsync(resource.Html, this, token);
        return "Static preview is isolated from the MCP server and local files.";
    });

    /// <summary>Stops this local wait. The Tasks tab can separately cancel the server-side task.</summary>
    private void StopRequest(object sender, RoutedEventArgs args) => pending?.Cancel();

    /// <summary>Executes one bounded operation and keeps stale responses away from new connections.</summary>
    private async Task RunAsync(Func<McpClient, CancellationToken, Task<string>> action)
    {
        if (client is not { } current || pending is not null)
        {
            return;
        }

        using var operation = new CancellationTokenSource(RequestTimeout);
        pending = operation;
        UpdateControls();
        ShowStatus("Request in progress…");
        try
        {
            var outcome = await action(current, operation.Token);
            if (ReferenceEquals(client, current))
            {
                ShowStatus(outcome);
            }
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            if (ReferenceEquals(client, current))
            {
                ShowStatus("Request stopped locally or timed out.");
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (ReferenceEquals(client, current))
            {
                ShowStatus(McpInspectorPresentation.MaskText(exception.Message, knownSecrets), isError: true);
            }
        }
        finally
        {
            pending = null;
            UpdateControls();
        }
    }

    /// <summary>Updates capability indicators and prevents overlapping operations.</summary>
    private void UpdateControls()
    {
        var server = client is null ? "Disconnected" :
            $"Advertised  •  Tasks: {YesNo(availability.Tasks)}  •  Skills: {YesNo(availability.Skills)}  •  Apps: {YesNo(availability.Apps)}";
        AvailabilityText.Text = server;
        UIElementAutomationPeer.CreatePeerForElement(AvailabilityText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);

        var available = client is not null && pending is null;
        TaskControls.IsEnabled = available && availability.Tasks;
        SkillsControls.IsEnabled = available && availability.Skills;
        AppsControls.IsEnabled = available;
        PreviewButton.IsEnabled = available && app is not null;
        StopButton.IsEnabled = pending is not null;
    }

    /// <summary>Releases the current static preview whenever the inspected resource or client changes.</summary>
    private void ClearPreview()
    {
        app = null;
        PreviewHost.Content = null;
        preview?.Dispose();
        preview = null;
        AppOutputTabs.SelectedItem = SourceTab;
    }

    /// <summary>Publishes an accessible status message with the app's success or error color.</summary>
    private void ShowStatus(string message, bool isError = false)
    {
        StatusText.Text = message;
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, isError ? "ErrorBrush" : "SecondaryTextBrush");
        UIElementAutomationPeer.CreatePeerForElement(StatusText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Renders a typed result as bounded protocol JSON for inspection.</summary>
    private static string Format<T>(T payload, JsonTypeInfo<T> typeInfo) =>
        Limit(McpInspectorActions.FormatResult(JsonSerializer.SerializeToElement(payload, typeInfo)));

    /// <summary>Renders a core SDK result with the public protocol serialization options.</summary>
    private static string FormatCore<T>(T payload) =>
        Limit(McpInspectorActions.FormatResult(JsonSerializer.SerializeToElement(payload, McpJsonUtilities.DefaultOptions)));

    /// <summary>Bounds visible output from remote servers.</summary>
    private static string Limit(string value) =>
        value.Length > MaximumOutputCharacters ? value[..MaximumOutputCharacters] + "\n[Display limit reached]" : value;

    /// <summary>Formats an advertised capability as an accessible word.</summary>
    private static string YesNo(bool supported) => supported ? "yes" : "no";
}
