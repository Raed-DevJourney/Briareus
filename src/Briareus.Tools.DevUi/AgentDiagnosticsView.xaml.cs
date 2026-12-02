using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Briareus.Contracts;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace Briareus.Tools.DevUi;

/// <summary>Coordinates the native settings and the private DevUI chat session.</summary>
public partial class AgentDiagnosticsView : UserControl, IWorkspaceShutdown
{
    private static readonly string[] Providers = ["mock", "openaiCompatible", "foundryModel", "foundryPrompt", "foundryHosted"];
    private DevUiProcess? companion;
    private DevUiBrowser? browser;
    private CancellationTokenSource? operation;
    private TaskCompletionSource? completion;
    private bool ready;
    private bool closing;

    /// <summary>Creates the workspace and selects the offline demo.</summary>
    public AgentDiagnosticsView()
    {
        InitializeComponent();
        ready = true;
        ApplyOptionVisibility();
        UpdateButtons();
    }

    /// <inheritdoc />
    public bool RequiresShutdown => companion is not null || operation is not null;

    /// <inheritdoc />
    public async Task ShutdownAsync()
    {
        closing = true;
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        var current = completion;
        if (operation is { } running)
        {
            await running.CancelAsync();
        }

        if (current is not null)
        {
            await current.Task;
        }

        await CloseSessionAsync();
        ApiKeyBox.Clear();
    }

    /// <summary>Synchronizes accessibility settings while the tool is visible.</summary>
    private async void OnLoaded(object sender, RoutedEventArgs args)
    {
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        if (browser is not null)
        {
            await browser.ApplyThemeAsync();
        }
    }

    /// <summary>Stops system theme notifications while the tool is hidden.</summary>
    private void OnUnloaded(object sender, RoutedEventArgs args) =>
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;

    /// <summary>Passes an accessibility change to the active browser on the WPF dispatcher.</summary>
    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SystemParameters.HighContrast))
        {
            _ = Dispatcher.InvokeAsync(() => browser?.ApplyThemeAsync());
        }
    }

    /// <summary>Updates the fields that apply to the selected profile.</summary>
    private void OnOptionsChanged(object sender, SelectionChangedEventArgs args)
    {
        if (ready)
        {
            ApplyOptionVisibility();
        }
    }

    /// <summary>Shows only controls that apply to this agent or provider type.</summary>
    private void ApplyOptionVisibility()
    {
        var selected = ProviderBox.SelectedIndex;
        EndpointFields.Visibility = Visible(selected > 0);
        ModelFields.Visibility = Visible(selected is 1 or 2);
        KeyFields.Visibility = Visible(selected == 1);
        PromptAgentFields.Visibility = Visible(selected == 3);
        FoundryFields.Visibility = Visible(selected > 1);
        ApplicationFields.Visibility = Visible(AuthenticationBox.SelectedIndex == 0);
        EndpointLabel.Content = selected switch
        {
            1 => "Model base _URL",
            4 => "Hosted agent Responses _endpoint",
            _ => "Foundry project _endpoint"
        };
        ProviderNote.Text = selected switch
        {
            1 => "Use an HTTPS OpenAI-compatible endpoint with an API key, or a loopback HTTP endpoint for a local model. Prompts are sent to this endpoint.",
            2 => "Enter the full Azure Foundry project URL and the deployed model name. Chat runs against your selected deployment.",
            3 => "Use the project URL and existing Prompt Agent name. Pin a version or leave it blank to use the service default.",
            4 => "Enter the full HTTPS agent endpoint ending in /protocols/openai or /protocols/openai/responses. The deployed agent handles chat.",
            _ => "Start with a deterministic mock chat and an optional API Response Assistant. Both run on this computer."
        };
    }

    /// <summary>Starts an explicit session with the values shown in Connection.</summary>
    private async void OnStart(object sender, RoutedEventArgs args)
    {
        if (companion is not null)
        {
            return;
        }

        await RunAsync("Starting the local DevUI service…", async token =>
        {
            var profile = ReadProfile();
            profile.Validate();
            var apiKey = ProviderBox.SelectedIndex == 1 ? EmptyToNull(ApiKeyBox.Password) : null;
            if (profile.Provider == "openaiCompatible" && !new Uri(profile.Endpoint!).IsLoopback &&
                apiKey is null)
            {
                throw new InvalidDataException("Enter an API key for the selected HTTPS model endpoint.");
            }

            try
            {
                companion = await DevUiProcess.StartAsync(profile, apiKey, token);
                browser = new DevUiBrowser(companion.Address!, companion.Token);
                BrowserSlot.Content = browser.Control;
                ChatPlaceholder.Visibility = Visibility.Collapsed;
                ChatTab.IsSelected = true;
                await browser.InitializeAsync(token);
                SetStatus(profile.Provider == "mock"
                    ? "Local DevUI demo is ready. Select an agent and enter a message."
                    : "DevUI is ready. This connection sends chat messages to the selected provider.");
            }
            catch
            {
                await CloseSessionAsync();
                throw;
            }
        });
    }

    /// <summary>Cancels startup or closes the active conversation and its process.</summary>
    private async void OnStop(object sender, RoutedEventArgs args)
    {
        if (operation is { } running)
        {
            await running.CancelAsync();
            return;
        }

        await RunAsync("Closing DevUI…", async _ =>
        {
            await CloseSessionAsync();
            SetStatus("DevUI stopped. You can edit or start another connection.");
        });
    }

    /// <summary>Disposes the browser before the host so credentials and requests stay local to the session.</summary>
    private async Task CloseSessionAsync()
    {
        var active = companion;
        companion = null;
        BrowserSlot.Content = null;
        var currentBrowser = browser;
        browser = null;
        ChatPlaceholder.Visibility = Visibility.Visible;
        try
        {
            currentBrowser?.Dispose();
        }
        finally
        {
            if (active is not null)
            {
                await active.DisposeAsync();
            }
        }
    }

    /// <summary>Opens a noncredential settings profile for review.</summary>
    private async void OnOpenProfile(object sender, RoutedEventArgs args)
    {
        var picker = new OpenFileDialog { Title = "Open an Agent Diagnostics profile", Filter = "JSON profile (*.json)|*.json" };
        if (ShowDialog(picker) == true)
        {
            await RunAsync("Reading the profile…", async token =>
            {
                var profile = await DevUiProfile.OpenAsync(picker.FileName, token);
                ApplyProfile(profile);
                ConnectionTab.IsSelected = true;
                SetStatus("Profile loaded. Review the settings before starting DevUI.");
            });
        }
    }

    /// <summary>Saves the current connection configuration.</summary>
    private async void OnSaveProfile(object sender, RoutedEventArgs args)
    {
        var picker = new SaveFileDialog
        {
            Title = "Save the Agent Diagnostics profile", Filter = "JSON profile (*.json)|*.json",
            DefaultExt = ".json", AddExtension = true, FileName = "agent-profile.json"
        };
        if (ShowDialog(picker) == true)
        {
            await RunAsync("Saving the profile…", async token =>
            {
                await ReadProfile().SaveAsync(picker.FileName, token);
                SetStatus("Profile saved. The API key stays in this session.");
            });
        }
    }

    /// <summary>Inserts a safe local JSON example to use with the response assistant.</summary>
    private void OnPromptSample(object sender, RoutedEventArgs args)
    {
        PromptBox.Text = """
            {"status":"ok","orders":[{"id":"A-100","total":29.50},{"id":"A-101","total":15.25}]}
            """;
        SetStatus("Sample loaded. Copy it and paste it into API Response Assistant.");
    }

    /// <summary>Opens a small UTF-8 test prompt without sending it.</summary>
    private async void OnPromptOpen(object sender, RoutedEventArgs args)
    {
        var picker = new OpenFileDialog { Title = "Open a test prompt", Filter = "Text file (*.txt)|*.txt" };
        if (ShowDialog(picker) == true)
        {
            await RunAsync("Reading the prompt…", async token =>
            {
                await using var file = new FileStream(picker.FileName, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (file.Length > 256 * 1024)
                {
                    throw new InvalidDataException("Choose a test prompt under 256 KiB.");
                }

                using var reader = new StreamReader(file);
                var prompt = await reader.ReadToEndAsync(token);
                if (prompt.Length > PromptBox.MaxLength)
                {
                    throw new InvalidDataException("Choose a prompt with at most 65,536 characters.");
                }

                PromptBox.Text = prompt;
                SetStatus("Test prompt loaded.");
            });
        }
    }

    /// <summary>Saves a reusable prompt as UTF-8.</summary>
    private async void OnPromptSave(object sender, RoutedEventArgs args)
    {
        var picker = new SaveFileDialog
        {
            Title = "Save a test prompt", Filter = "Text file (*.txt)|*.txt", DefaultExt = ".txt",
            AddExtension = true, FileName = "test-prompt.txt"
        };
        if (ShowDialog(picker) == true)
        {
            var prompt = PromptBox.Text;
            await RunAsync("Saving the prompt…", async token =>
            {
                await DevUiLocalFile.SaveAsync(picker.FileName, prompt, token);
                SetStatus("Test prompt saved.");
            });
        }
    }

    /// <summary>Copies the prompt for explicit use in a selected chat.</summary>
    private void OnPromptCopy(object sender, RoutedEventArgs args)
    {
        if (PromptBox.Text.Length == 0)
        {
            SetStatus("Write or open a test prompt first.", error: true);
            return;
        }

        try
        {
            Clipboard.SetText(PromptBox.Text);
            SetStatus("Test prompt copied.");
        }
        catch (ExternalException)
        {
            SetStatus("The clipboard is busy. Try copying the prompt again.", error: true);
        }
    }

    /// <summary>Reads only the settings relevant to the selected provider.</summary>
    private DevUiProfile ReadProfile()
    {
        var index = ProviderBox.SelectedIndex;
        var useModel = index is 1 or 2;
        var usePrompt = index == 3;
        var useAzure = index > 1;
        var interactive = AuthenticationBox.SelectedIndex == 0;
        return new DevUiProfile(Providers[Math.Clamp(index, 0, Providers.Length - 1)],
            index > 0 ? EmptyToNull(EndpointBox.Text) : null,
            useModel ? EmptyToNull(ModelBox.Text) : null,
            usePrompt ? EmptyToNull(AgentNameBox.Text) : null,
            usePrompt ? EmptyToNull(AgentVersionBox.Text) : null,
            usePrompt ? EmptyToNull(ComparisonBox.Text) : null,
            useAzure && !interactive ? "azureCli" : "interactive",
            useAzure ? EmptyToNull(TenantBox.Text) : null,
            useAzure && interactive ? EmptyToNull(ClientBox.Text) : null,
            useModel ? EmptyToNull(InstructionsBox.Text) : null,
            ResponseAssistantBox.IsChecked == true);
    }

    /// <summary>Fills the settings form without reusing a previously typed key.</summary>
    private void ApplyProfile(DevUiProfile profile)
    {
        ApiKeyBox.Clear();
        ProviderBox.SelectedIndex = Array.IndexOf(Providers, profile.Provider);
        EndpointBox.Text = profile.Endpoint ?? string.Empty;
        ModelBox.Text = profile.Model ?? string.Empty;
        AgentNameBox.Text = profile.AgentName ?? string.Empty;
        AgentVersionBox.Text = profile.AgentVersion ?? string.Empty;
        ComparisonBox.Text = profile.CompareAgentVersion ?? string.Empty;
        AuthenticationBox.SelectedIndex = profile.Authentication == "azureCli" ? 1 : 0;
        TenantBox.Text = profile.TenantId ?? string.Empty;
        ClientBox.Text = profile.ClientId ?? string.Empty;
        InstructionsBox.Text = profile.SystemInstructions ?? string.Empty;
        ResponseAssistantBox.IsChecked = profile.EnableResponseAssistant;
    }

    /// <summary>Runs one cancellable workspace operation while preserving the current form.</summary>
    private async Task RunAsync(string message, Func<CancellationToken, Task> action)
    {
        if (operation is not null || closing)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        var current = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        operation = cancellation;
        completion = current;
        UpdateButtons();
        SetStatus(message);
        try
        {
            await action(cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            SetStatus("Operation canceled.");
        }
        catch (WebView2RuntimeNotFoundException)
        {
            SetStatus("Agent Diagnostics requires the Microsoft Edge WebView2 Runtime.", error: true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            var detail = exception.GetBaseException().Message;
            if (!string.IsNullOrEmpty(ApiKeyBox.Password))
            {
                detail = detail.Replace(ApiKeyBox.Password, "[redacted]", StringComparison.Ordinal);
            }

            SetStatus(detail.Length <= 1500 ? detail : detail[..1500] + "…", error: true);
        }
        finally
        {
            operation = null;
            completion = null;
            UpdateButtons();
            current.TrySetResult();
        }
    }

    /// <summary>Keeps profiles editable only while the companion is disconnected.</summary>
    private void UpdateButtons()
    {
        var canEdit = !closing && companion is null && operation is null;
        StartButton.IsEnabled = canEdit;
        OpenProfileButton.IsEnabled = canEdit;
        SaveProfileButton.IsEnabled = canEdit;
        StopButton.IsEnabled = !closing && (companion is not null || operation is not null);
        if (ConnectionTab.Content is UIElement form)
        {
            form.IsEnabled = canEdit;
        }
    }

    /// <summary>Reports status using the theme and a polite accessibility announcement.</summary>
    private void SetStatus(string message, bool error = false)
    {
        if (closing)
        {
            return;
        }

        Status.Text = message;
        Status.SetResourceReference(TextBlock.ForegroundProperty, error ? "ErrorBrush" : "SecondaryTextBrush");
        UIElementAutomationPeer.CreatePeerForElement(Status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Associates a file picker with the shell window when it is available.</summary>
    private bool? ShowDialog(FileDialog picker) =>
        Window.GetWindow(this) is { } shell ? picker.ShowDialog(shell) : picker.ShowDialog();

    /// <summary>Returns a trimmed optional field.</summary>
    private static string? EmptyToNull(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Converts a field visibility condition to WPF visibility.</summary>
    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
}
