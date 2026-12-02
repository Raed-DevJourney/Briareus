using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using Briareus.Contracts;
using Briareus.Desktop.Help;
using Briareus.PluginHost;

namespace Briareus.Desktop;

/// <summary>Navigates between installed tool workspaces and shows shell help and package diagnostics.</summary>
public partial class MainWindow : Window
{
    private const string DefaultToolId = "json-schema";
    private static readonly TimeSpan WorkspaceShutdownTimeout = TimeSpan.FromSeconds(10);
    private readonly Dictionary<string, FrameworkElement> views = new(StringComparer.Ordinal);
    private readonly List<ToolDiagnostic> diagnostics = [];
    private readonly HelpLibrary helpLibrary;
    private HelpWindow? helpWindow;
    private PointerGlow? pointerGlow;
    private bool waitingForWorkspaceShutdown;
    private bool completingApprovedClose;

    /// <summary>Starts the shell and opens its default workspace when available.</summary>
    public MainWindow()
    {
        InitializeComponent();
        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var builtInPackages = Path.Combine(AppContext.BaseDirectory, "Plugins");
        var catalog = Path.IsPathFullyQualified(localData)
            ? ToolCatalog.Discover(builtInPackages, Path.Combine(localData, "Briareus", "Plugins"))
            : ToolCatalog.Discover(builtInPackages);
        diagnostics.AddRange(catalog.Diagnostics);
        helpLibrary = HelpLibrary.Create(catalog.Tools, catalog.Guides);
        ShowDiagnosticsIfAvailable();

        ToolList.ItemsSource = catalog.Tools;
        if (catalog.Tools.Count == 0)
        {
            var detail = diagnostics.Count == 0
                ? "Open App help and read Installing plug-ins to find the tool installation folders."
                : "Open Plugin diagnostics for loading errors. Installing plug-ins in App help lists the tool installation folders.";
            ShowWorkspaceIssue("No tools are available", detail);
        }
        else
        {
            ToolList.SelectedItem = catalog.Tools.FirstOrDefault(tool => tool.Id == DefaultToolId) ?? catalog.Tools[0];
        }
    }

    /// <summary>Attaches the pointer effect once the workspace has joined the visual tree.</summary>
    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (Content is FrameworkElement surface)
        {
            pointerGlow ??= PointerGlow.Attach(this, surface);
        }
    }

    /// <summary>Lets close handlers finish their checks before asynchronously shutting down active workspaces.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (completingApprovedClose)
        {
            return;
        }

        if (waitingForWorkspaceShutdown)
        {
            e.Cancel = true;
            return;
        }

        base.OnClosing(e);
        if (e.Cancel)
        {
            return;
        }

        var participants = views.Values.OfType<IWorkspaceShutdown>().Where(view => view.RequiresShutdown).ToArray();
        if (participants.Length == 0)
        {
            return;
        }

        e.Cancel = true;
        waitingForWorkspaceShutdown = true;
        IsEnabled = false;
        _ = Dispatcher.InvokeAsync(() => CompleteWorkspaceShutdownAsync(participants));
    }

    /// <summary>Resumes the approved close once all workspace cleanup has finished or reached its deadline.</summary>
    private async Task CompleteWorkspaceShutdownAsync(IReadOnlyList<IWorkspaceShutdown> participants)
    {
        try
        {
            await Task.WhenAll(participants.Select(ShutdownWorkspaceAsync)).WaitAsync(WorkspaceShutdownTimeout);
        }
        catch (TimeoutException)
        {
            System.Diagnostics.Debug.WriteLine("Workspace shutdown reached the application close deadline.");
        }

        completingApprovedClose = true;
        Close();
    }

    /// <summary>Observes cleanup failures so one workspace cannot prevent the accepted application close.</summary>
    private static async Task ShutdownWorkspaceAsync(IWorkspaceShutdown participant)
    {
        try
        {
            await participant.ShutdownAsync();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            System.Diagnostics.Debug.WriteLine("A workspace could not complete application shutdown.");
        }
    }

    /// <summary>Releases pointer input and accessibility subscriptions when the window closes.</summary>
    protected override void OnClosed(EventArgs e)
    {
        helpWindow?.Close();
        pointerGlow?.Dispose();
        base.OnClosed(e);
    }

    /// <summary>Attaches a cached workspace or asks the selected tool to create one.</summary>
    private void OnToolSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source != ToolList || ToolList.SelectedItem is not IDeveloperTool tool)
        {
            return;
        }

        Workspace.Content = null;
        try
        {
            if (!views.TryGetValue(tool.Id, out var view))
            {
                view = tool.CreateView() ?? throw new InvalidOperationException("The tool returned an empty workspace.");
                Workspace.Content = view;
                views.Add(tool.Id, view);
            }
            else
            {
                Workspace.Content = view;
            }

            WorkspaceIssuePanel.Visibility = Visibility.Collapsed;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Workspace.Content = null;
            var message = exception.GetBaseException().Message;
            var diagnostic = new ToolDiagnostic(tool.Name, message);
            if (!diagnostics.Contains(diagnostic))
            {
                diagnostics.Add(diagnostic);
            }

            ShowDiagnosticsIfAvailable();
            ShowWorkspaceIssue($"Couldn't open {tool.Name}", message);
        }
    }

    /// <summary>Shows an accessible message when the workspace is unavailable.</summary>
    private void ShowWorkspaceIssue(string heading, string detail)
    {
        WorkspaceIssueHeading.Text = heading;
        WorkspaceIssueDetail.Text = detail;
        WorkspaceIssuePanel.Visibility = Visibility.Visible;
        UIElementAutomationPeer.FromElement(WorkspaceIssuePanel)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Shows the diagnostics control when there is a discovery or activation issue.</summary>
    private void ShowDiagnosticsIfAvailable()
    {
        PluginDiagnosticsButton.Visibility = diagnostics.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Opens the guide beside the tools, at the overview or at the guide for the tool in use.</summary>
    /// <remarks>
    /// The App help button asks for the overview. F1 sends no parameter and opens the guide for the selected
    /// tool. One guide window is reused, so asking again brings it forward at the requested topic.
    /// </remarks>
    private void OnHelpRequested(object sender, ExecutedRoutedEventArgs e)
    {
        var topicId = e.Parameter as string ?? (ToolList.SelectedItem as IDeveloperTool)?.Id;

        if (helpWindow is null)
        {
            helpWindow = new HelpWindow(helpLibrary);
            helpWindow.Closed += (_, _) => helpWindow = null;
        }

        helpWindow.ShowTopic(topicId, isTool: e.Parameter is not string);
        helpWindow.Show();
        if (helpWindow.WindowState == WindowState.Minimized)
        {
            helpWindow.WindowState = WindowState.Normal;
        }

        helpWindow.Activate();
    }
    /// <summary>Opens the list of package discovery and workspace activation issues.</summary>
    private void OnPluginDiagnosticsRequested(object sender, RoutedEventArgs e)
    {
        var text = string.Join($"{Environment.NewLine}{Environment.NewLine}",
            diagnostics.Select(issue => $"{issue.PackagePath}{Environment.NewLine}{issue.Message}"));
        ShowInformation("Plugin diagnostics", text);
    }

    /// <summary>Opens an owned dialog with selectable diagnostic text.</summary>
    private void ShowInformation(string title, string text)
    {
        var dialog = new InformationWindow(title, text) { Owner = this };
        dialog.ShowDialog();
    }
}
