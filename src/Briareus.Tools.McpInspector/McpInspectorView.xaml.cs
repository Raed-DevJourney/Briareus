using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using Briareus.Contracts;
using Microsoft.Win32;
using ModelContextProtocol.Protocol;

namespace Briareus.Tools.McpInspector;

/// <summary>Coordinates the Inspector's explicit connection, capability, request, and trace workflows.</summary>
public partial class McpInspectorView : UserControl, IWorkspaceShutdown
{
    private readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private McpInspectorSession? session;
    private McpInspectorTrace trace = new();
    private McpInspectorTraceEntry[] previousEntries = [];
    private CancellationTokenSource? operation;
    private TaskCompletionSource? operationCompletion;
    private Task? shutdown;
    private bool operationCancelable;
    private IReadOnlyList<string> knownSecrets = [];
    private Window? owner;
    private bool ready;
    private bool closing;
    private bool handshaking;
    private bool disconnecting;
    private bool selectingTrace;
    private string localAddress = string.Empty;
    private string httpAddress = string.Empty;
    private bool localTransport = true;
    private bool watching;

    /// <summary>Creates a disconnected workspace with no implicit target.</summary>
    public McpInspectorView()
    {
        InitializeComponent();
        refreshTimer.Tick += OnRefreshTimer;
        ready = true;
        UpdateControls();
    }

    /// <summary>Gets the capability displayed in the browser.</summary>
    private McpInspectorItem? SelectedItem => ItemsList.SelectedItem as McpInspectorItem;

    /// <summary>Gets whether an operation already occupies the request surface.</summary>
    private bool IsBusy => operation is not null;

    /// <inheritdoc />
    public bool RequiresShutdown => session is not null || operationCompletion is not null;

    /// <inheritdoc />
    public Task ShutdownAsync() => shutdown ??= ShutdownCoreAsync();

    /// <summary>Starts observing traffic while the cached workspace is visible.</summary>
    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (owner is null && Window.GetWindow(this) is { } window)
        {
            owner = window;
            owner.Closed += OnHostClosed;
        }

        refreshTimer.Start();
        RefreshTrace();
    }

    /// <summary>Stops visual polling without changing the user's connection.</summary>
    private void OnUnloaded(object sender, RoutedEventArgs args) => refreshTimer.Stop();

    /// <summary>Releases the window subscription and handles shutdown initiated outside the normal close path.</summary>
    private async void OnHostClosed(object? sender, EventArgs args)
    {
        if (owner is not null)
        {
            owner.Closed -= OnHostClosed;
        }

        try
        {
            await ShutdownAsync();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            System.Diagnostics.Debug.WriteLine("The MCP connection could not complete shutdown.");
        }
    }

    /// <summary>Cancels an in-flight operation and waits for any transport that the workspace owns.</summary>
    private async Task ShutdownCoreAsync()
    {
        SetStatus("Closing the MCP connection…");
        closing = true;
        refreshTimer.Stop();

        var running = operationCompletion?.Task ?? Task.CompletedTask;
        var cancel = operation?.CancelAsync() ?? Task.CompletedTask;
        var connected = session;
        session = null;
        ExtensionsWorkspace.Bind(null);
        var disconnect = connected?.DisposeAsync().AsTask() ?? Task.CompletedTask;
        await Task.WhenAll(running, cancel, disconnect);
    }

    /// <summary>Changes the fields associated with a transport while retaining each address draft.</summary>
    private void OnTransportChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!ready)
        {
            return;
        }

        var toLocal = TransportSelector.SelectedIndex == 0;
        if (toLocal != localTransport)
        {
            if (localTransport)
            {
                localAddress = AddressInput.Text;
                AddressInput.Text = httpAddress;
            }
            else
            {
                httpAddress = AddressInput.Text;
                AddressInput.Text = localAddress;
            }

            localTransport = toLocal;
        }

        var localVisibility = toLocal ? Visibility.Visible : Visibility.Collapsed;
        StdioFields.Visibility = localVisibility;
        StdioOptions.Visibility = localVisibility;
        BrowseButton.Visibility = localVisibility;
        HttpOptions.Visibility = toLocal ? Visibility.Collapsed : Visibility.Visible;
        AddressLabel.Text = toLocal ? "Executable path" : "Server endpoint";
        AddressInput.ToolTip = toLocal ? "Enter the full executable path" : "Enter the exact HTTP or HTTPS MCP endpoint";
    }

    /// <summary>Lets the operator choose the executable used for standard I/O.</summary>
    private void OnBrowse(object sender, RoutedEventArgs args)
    {
        var picker = new OpenFileDialog
        {
            Title = "Select the MCP server executable",
            Filter = "Windows executables (*.exe)|*.exe|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (ShowDialog(picker) == true)
        {
            AddressInput.Text = picker.FileName;
        }
    }

    /// <summary>Validates the current connection settings and starts an explicit handshake.</summary>
    private async void OnConnect(object sender, RoutedEventArgs args)
    {
        if (session is not null)
        {
            return;
        }

        await RunOperationAsync("Connecting to the server…", async token =>
        {
            var target = ReadTarget();
            var options = ReadOptions();
            var secrets = target.Headers.Values.Concat(target.Environment.Values);
            if (target.OAuth?.ClientSecret is { } clientSecret)
            {
                secrets = secrets.Append(clientSecret);
            }

            knownSecrets = McpInspectorPresentation.FindSecretValues(secrets);
            OAuthClientSecretInput.Clear();
            trace = new McpInspectorTrace(knownSecrets);
            RefreshTrace(force: true);
            handshaking = true;
            UpdateControls();

            var capture = trace;
            var connected = await McpInspectorSession.ConnectAsync(target, options, capture.Record, token);
            if (closing || token.IsCancellationRequested)
            {
                await connected.DisposeAsync();
                token.ThrowIfCancellationRequested();
                return;
            }

            session = connected;
            Information.Text = McpInspectorActions.FormatResult(connected.Information);
            if (ParametersInput.Text.Trim() == "{}" && MethodInput.Text is "ping" or "server/discover")
            {
                MethodInput.Text = connected.IsModern ? "server/discover" : "ping";
            }
            SetStatus("Connected. Open Explore to list server capabilities or Request to send a call.");
        });
    }

    /// <summary>Closes the connection and keeps captured traffic available for inspection.</summary>
    private async void OnDisconnect(object sender, RoutedEventArgs args)
    {
        if (session is not { } connected)
        {
            return;
        }

        await RunOperationAsync("Closing the connection…", async _ =>
        {
            session = null;
            disconnecting = true;
            UpdateControls();
            try
            {
                await connected.DisposeAsync();
            }
            finally
            {
                ItemsList.ItemsSource = null;
                Information.Text = "Connect to inspect the protocol, capabilities, and server instructions.";
            }

            SetStatus("Disconnected. Captured traffic remains available.");
        }, cancelable: false);
    }

    /// <summary>Cancels the running request or connection so the SDK can release it.</summary>
    private void OnCancel(object sender, RoutedEventArgs args)
    {
        if (operationCancelable && operation is { IsCancellationRequested: false } pending)
        {
            pending.Cancel();
            CancelButton.IsEnabled = false;
            SetStatus("Stopping the current operation…");
        }
    }

    /// <summary>Resets the browser when the capability type changes.</summary>
    private void OnKindChanged(object sender, SelectionChangedEventArgs args)
    {
        if (ready)
        {
            ItemsList.ItemsSource = null;
            ShowSelectedItem();
        }
    }

    /// <summary>Lists every bounded page of the selected capability from the current server.</summary>
    private async void OnList(object sender, RoutedEventArgs args)
    {
        if (session is not { } connected || KindSelector.SelectedIndex < 0)
        {
            return;
        }

        var kind = (McpInspectorPrimitive)KindSelector.SelectedIndex;
        await RunOperationAsync("Listing server capabilities…", async token =>
        {
            var discovered = await McpInspectorActions.ListAsync(connected, kind, token);
            token.ThrowIfCancellationRequested();
            ItemsList.ItemsSource = discovered;
            ItemsList.SelectedIndex = discovered.Count > 0 ? 0 : -1;
            SetStatus(discovered.Count == 0 ? "The server returned no items for this capability." : $"Loaded {discovered.Count:N0} items.");
        });
    }

    /// <summary>Shows the definition and safe default arguments for the selected item.</summary>
    private void OnItemChanged(object sender, SelectionChangedEventArgs args) => ShowSelectedItem();

    /// <summary>Updates the definition panel without sending a request.</summary>
    private void ShowSelectedItem()
    {
        if (!ready)
        {
            return;
        }

        var item = SelectedItem;
        SelectedHeading.Text = item?.Name ?? "Capability details";
        Definition.Text = item is null ? string.Empty : McpInspectorActions.FormatResult(item.Definition);
        ItemInput.Text = "{}";
        ItemInputLabel.Text = item?.Kind == McpInspectorPrimitive.Templates ? "Template variables (JSON object)" : "Arguments (JSON object)";
        Result.Clear();
        ResultSummary.Text = string.Empty;
        ExecuteLabel.Text = item?.Kind switch
        {
            McpInspectorPrimitive.Resources or McpInspectorPrimitive.Templates => "_Read",
            McpInspectorPrimitive.Prompts => "_Get prompt",
            _ => "_Execute tool"
        };
        UpdateControls();
    }

    /// <summary>Updates the send action to reflect whether the composer expects a response.</summary>
    private void OnSendModeChanged(object sender, RoutedEventArgs args)
    {
        if (!ready)
        {
            return;
        }

        var isNotification = SendAsNotification.IsChecked == true;
        SendLabel.Text = isNotification ? "_Send notification" : "_Send request";
        AutomationProperties.SetName(SendButton, isNotification ? "Send notification" : "Send request");
    }

    /// <summary>Invokes the selected tool, reads a resource, or obtains a prompt on explicit execution.</summary>
    private async void OnExecute(object sender, RoutedEventArgs args)
    {
        if (session is not { } connected || SelectedItem is not { } item)
        {
            return;
        }

        var input = ItemInput.Text;
        var validate = ValidateInput.IsChecked == true;
        Result.Clear();
        ResultSummary.Text = string.Empty;
        await RunOperationAsync("Sending the capability request…", async token =>
        {
            var result = await McpInspectorActions.ExecuteAsync(connected, item, input, validate, token);
            var outputIssue = await Task.Run(() => McpInspectorActions.ReadOutputIssue(item, result), token);
            token.ThrowIfCancellationRequested();
            Result.Text = McpInspectorActions.FormatResult(result);
            ResultSummary.Text = McpInspectorPresentation.DescribeContent(result);
            if (item.Kind == McpInspectorPrimitive.Tools && McpInspectorActions.IsToolError(result))
            {
                SetStatus("The server returned a tool execution error. Read the result for details.", isError: true);
            }
            else if (McpInspectorActions.RequiresClientInput(result))
            {
                SetStatus("The server requests additional input. Read the result for the requested fields and request state.");
            }
            else if (outputIssue is not null)
            {
                SetStatus(McpInspectorPresentation.MaskText(outputIssue, knownSecrets), isError: true);
            }
            else
            {
                SetStatus("Received the capability result.");
            }
        });
    }

    /// <summary>Requests updates for the selected resource.</summary>
    private async void OnSubscribe(object sender, RoutedEventArgs args) => await SetSubscriptionAsync(subscribe: true);

    /// <summary>Stops updates for the selected resource.</summary>
    private async void OnUnsubscribe(object sender, RoutedEventArgs args) => await SetSubscriptionAsync(subscribe: false);

    /// <summary>Sends a subscription request and keeps subsequent updates visible in Traffic.</summary>
    private async Task SetSubscriptionAsync(bool subscribe)
    {
        if (session is not { } connected || SelectedItem is not { Kind: McpInspectorPrimitive.Resources } item)
        {
            return;
        }

        await RunOperationAsync("Updating the resource subscription…", async token =>
        {
            if (connected.IsModern)
            {
                if (subscribe)
                {
                    var accepted = await connected.StartSubscriptionAsync(new()
                    {
                        ResourceSubscriptions = [item.Address]
                    }, token);
                    if (accepted.ResourceSubscriptions?.Contains(item.Address, StringComparer.Ordinal) != true)
                    {
                        await connected.StopSubscriptionAsync();
                        SetStatus("The server did not accept updates for that resource.", isError: true);
                        return;
                    }
                }
                else
                {
                    await connected.StopSubscriptionAsync();
                }

                SetStatus(subscribe ? "Watching the selected resource. Updates appear in Traffic." : "Stopped watching.");
                return;
            }

            await McpInspectorActions.SetSubscriptionAsync(connected, item.Address, subscribe, token);
            SetStatus(subscribe ? "Subscribed. Resource updates appear in Traffic." : "Unsubscribed from the resource.");
        });
    }

    /// <summary>Opens one modern subscription for the list-change notifications the server advertises.</summary>
    private async void OnWatchLists(object sender, RoutedEventArgs args)
    {
        if (session is not { IsModern: true } connected)
        {
            return;
        }

        await RunOperationAsync("Opening the notification stream…", async token =>
        {
            var capabilities = connected.Client.ServerCapabilities;
            var filter = new SubscriptionsListenNotifications
            {
                ToolsListChanged = capabilities?.Tools?.ListChanged == true ? true : null,
                PromptsListChanged = capabilities?.Prompts?.ListChanged == true ? true : null,
                ResourcesListChanged = capabilities?.Resources?.ListChanged == true ? true : null
            };
            if (!HasListNotifications(filter))
            {
                SetStatus("This server does not advertise list-change notifications.", isError: true);
                return;
            }

            var accepted = await connected.StartSubscriptionAsync(filter, token);
            if (!HasListNotifications(accepted))
            {
                await connected.StopSubscriptionAsync();
                SetStatus("The server did not accept any list-change notifications.", isError: true);
                return;
            }

            SetStatus("Watching list changes. See Traffic for updates, then select List to refresh.");
        });
    }

    /// <summary>Stops the active subscription regardless of the current resource selection.</summary>
    private async void OnStopWatching(object sender, RoutedEventArgs args)
    {
        if (session is not { IsModern: true } connected)
        {
            return;
        }

        await RunOperationAsync("Closing the notification stream…", async _ =>
        {
            await connected.StopSubscriptionAsync();
            SetStatus("Stopped watching.");
        }, cancelable: false);
    }

    /// <summary>Determines whether a subscription includes a capability list-change category.</summary>
    private static bool HasListNotifications(SubscriptionsListenNotifications filter) =>
        filter.ToolsListChanged == true || filter.PromptsListChanged == true || filter.ResourcesListChanged == true;

    /// <summary>Sends a structured request after parsing the method and JSON object.</summary>
    private async void OnSend(object sender, RoutedEventArgs args)
    {
        if (session is not { } connected)
        {
            return;
        }

        RequestResult.Clear();
        var isNotification = SendAsNotification.IsChecked == true;
        await RunOperationAsync(isNotification ? "Sending the notification…" : "Sending the request…", async token =>
        {
            var method = McpInspectorPresentation.ReadMethod(MethodInput.Text);
            JsonElement? parameters = string.IsNullOrWhiteSpace(ParametersInput.Text)
                ? null : McpInspectorActions.ReadParameters(ParametersInput.Text);
            if (isNotification)
            {
                await connected.NotifyAsync(method, parameters, token);
                SetStatus($"Sent the notification {method}.");
                return;
            }

            var response = await connected.RequestAsync(method, parameters, token);
            token.ThrowIfCancellationRequested();
            RequestResult.Text = McpInspectorActions.FormatResult(response);
            SetStatus($"Received the response for {method}.");
        });
    }

    /// <summary>Loads a completion template for the selected prompt or resource template without sending it.</summary>
    private void OnPrepareCompletion(object sender, RoutedEventArgs args)
    {
        if (SelectedItem is not { } item || item.Kind is not (McpInspectorPrimitive.Prompts or McpInspectorPrimitive.Templates))
        {
            SetStatus("Select a prompt or resource template in Explore to prepare a completion request.", isError: true);
            return;
        }

        LoadComposer("completion/complete", McpInspectorPresentation.CreateCompletionParameters(item));
        SetStatus("Completion prepared. Set the argument name and value, then send the request.");
    }

    /// <summary>Prepares a legacy level change or modern request-scoped log level.</summary>
    private void OnPrepareLogLevel(object sender, RoutedEventArgs args)
    {
        if (session?.IsModern == true)
        {
            var empty = JsonSerializer.SerializeToElement(new Dictionary<string, string>());
            LoadComposer("server/discover", McpInspectorActions.WithLogLevel(empty, "info"));
            SetStatus("Prepared a request-scoped log level. Change the method and parameters as needed.");
        }
        else
        {
            LoadComposer("logging/setLevel", JsonSerializer.SerializeToElement(new { level = "info" }));
            SetStatus("Logging request prepared. Review the level before sending.");
        }
    }

    /// <summary>Refreshes wire traffic without dispatching one UI event per network frame.</summary>
    private void OnRefreshTimer(object? sender, EventArgs args)
    {
        if (watching != (session?.HasModernSubscription == true))
        {
            UpdateControls();
        }

        RefreshTrace();
    }

    /// <summary>Applies a change to the traffic search text.</summary>
    private void OnTraceFilterChanged(object sender, TextChangedEventArgs args) => RefreshTrace(force: true);

    /// <summary>Applies a change to the traffic type filter.</summary>
    private void OnTraceTypeChanged(object sender, SelectionChangedEventArgs args) => RefreshTrace(force: true);

    /// <summary>Rebuilds the list only when the traffic or its filter changes.</summary>
    private void RefreshTrace(bool force = false)
    {
        if (!ready || closing || (!force && WorkspaceTabs.SelectedItem != TrafficTab))
        {
            return;
        }

        var current = trace.Items.ToArray();
        if (!force && previousEntries.SequenceEqual(current))
        {
            return;
        }

        previousEntries = current;
        var selected = (TrafficList.SelectedItem as McpTraceRow)?.Entry;
        var search = TraceFilter.Text.Trim();
        var kind = TraceType.SelectedIndex;
        var rows = current.Where(entry => McpInspectorPresentation.MatchesTrace(entry, kind, search))
            .Select(entry => new McpTraceRow(entry)).ToArray();
        selectingTrace = true;
        TrafficList.ItemsSource = rows;
        if (selected is not null)
        {
            TrafficList.SelectedItem = rows.FirstOrDefault(row => row.Entry == selected);
        }

        selectingTrace = false;
        TraceCount.Text = rows.Length == current.Length ? $"{rows.Length:N0} messages" : $"{rows.Length:N0} of {current.Length:N0} messages";
        ShowTraceSelection();
    }

    /// <summary>Updates the payload and metadata when a different trace row is selected.</summary>
    private void OnTraceSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!selectingTrace)
        {
            ShowTraceSelection();
        }
    }

    /// <summary>Displays the selected wire entry as plain text.</summary>
    private void ShowTraceSelection()
    {
        if (!ready)
        {
            return;
        }

        var entry = (TrafficList.SelectedItem as McpTraceRow)?.Entry;
        TracePayload.Text = entry?.Payload ?? string.Empty;
        TraceDetails.Text = entry is null ? string.Empty : McpInspectorPresentation.DescribeTrace(entry);
        ReplayButton.IsEnabled = !IsBusy && entry is not null && McpInspectorPresentation.TryReadReplay(entry, out _, out _);
    }

    /// <summary>Copies a sent request into the editable composer without replaying it automatically.</summary>
    private void OnReplay(object sender, RoutedEventArgs args)
    {
        if (TrafficList.SelectedItem is McpTraceRow row && McpInspectorPresentation.TryReadReplay(row.Entry, out var method, out var parameters))
        {
            LoadComposer(method, parameters);
            SetStatus("Loaded the captured request. Review its parameters before selecting Send request.");
        }
    }

    /// <summary>Displays an editable request in the composer.</summary>
    private void LoadComposer(string method, JsonElement? parameters)
    {
        MethodInput.Text = method;
        ParametersInput.Text = parameters is { } value ? McpInspectorActions.FormatResult(value) : string.Empty;
        SendAsNotification.IsChecked = false;
        RequestResult.Clear();
        WorkspaceTabs.SelectedItem = RequestTab;
        MethodInput.Focus();
    }

    /// <summary>Clears the local traffic list.</summary>
    private void OnClearTrace(object sender, RoutedEventArgs args)
    {
        trace.Clear();
        RefreshTrace(force: true);
        SetStatus("Cleared captured traffic.");
    }

    /// <summary>Opens a portable trace as data without opening its server connection.</summary>
    private async void OnImport(object sender, RoutedEventArgs args)
    {
        if (IsBusy)
        {
            return;
        }

        var picker = new OpenFileDialog { Title = "Open an MCP trace", Filter = "MCP trace (*.json)|*.json", CheckFileExists = true };
        if (ShowDialog(picker) != true)
        {
            return;
        }

        await RunOperationAsync("Reading the trace…", async token =>
        {
            var raw = await McpInspectorPresentation.ReadTraceFileAsync(picker.FileName, token);
            token.ThrowIfCancellationRequested();
            trace.Import(raw);
            RefreshTrace(force: true);
            SetStatus($"Opened {Path.GetFileName(picker.FileName)}.");
        });
    }

    /// <summary>Writes a redacted trace to a user-selected file atomically.</summary>
    private async void OnExport(object sender, RoutedEventArgs args)
    {
        if (IsBusy)
        {
            return;
        }

        var picker = new SaveFileDialog { Title = "Export redacted MCP trace", Filter = "MCP trace (*.json)|*.json", FileName = "mcp-trace.json" };
        if (ShowDialog(picker) != true)
        {
            return;
        }

        await RunOperationAsync("Saving the trace…", async token =>
        {
            await McpInspectorPresentation.WriteTraceFileAsync(picker.FileName, trace.ExportJson(), token);
            SetStatus($"Saved the redacted trace to {Path.GetFileName(picker.FileName)}.");
        });
    }

    /// <summary>Reads a complete transport target from the current draft fields.</summary>
    private McpInspectorTarget ReadTarget()
    {
        var transport = (McpInspectorTransport)TransportSelector.SelectedIndex;
        var address = AddressInput.Text.Trim();
        var isStdio = transport == McpInspectorTransport.StandardIo;
        if (isStdio && !Path.IsPathFullyQualified(address))
        {
            throw new ArgumentException("Enter the full path of the local MCP server executable.");
        }

        if (!isStdio && (!Uri.TryCreate(address, UriKind.Absolute, out var endpoint) ||
            (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps) ||
            endpoint.UserInfo.Length != 0 || endpoint.Fragment.Length != 0))
        {
            throw new ArgumentException("Enter an HTTP or HTTPS MCP endpoint. Use the HTTP headers field for credentials.");
        }

        if (!int.TryParse(TimeoutInput.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) || seconds is < 1 or > 300)
        {
            throw new ArgumentException("Enter a request timeout from 1 to 300 seconds.");
        }

        var empty = new Dictionary<string, string>();
        return new McpInspectorTarget(transport, address,
            isStdio ? McpInspectorPresentation.ReadArgumentArray(ExecutableArguments.Text) : [],
            isStdio && !string.IsNullOrWhiteSpace(WorkingDirectory.Text) ? WorkingDirectory.Text.Trim() : null,
            isStdio ? McpInspectorPresentation.ReadStringMap(EnvironmentInput.Text, "Environment overrides") : empty,
            isStdio ? empty : McpInspectorPresentation.ReadStringMap(HeadersInput.Text, "HTTP headers"),
            (McpInspectorEra)EraSelector.SelectedIndex, TimeSpan.FromSeconds(seconds),
            !isStdio && EnableOAuth.IsChecked == true ? ReadOAuthSettings() : null);
    }

    /// <summary>Reads optional OAuth parameters without storing secrets in a profile or exporting them.</summary>
    private McpInspectorOAuthConfiguration ReadOAuthSettings()
    {
        if (!int.TryParse(OAuthPortInput.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int port) ||
            port is < 0 or > 65535)
        {
            throw new ArgumentException("Enter an OAuth loopback port between 0 and 65535.");
        }

        Uri? issuer = ReadOAuthUri(OAuthIssuerInput.Text, "trusted issuer", allowLoopbackHttp: true);
        Uri? metadata = ReadOAuthUri(OAuthMetadataInput.Text, "client metadata document", allowLoopbackHttp: false);
        var clientId = OAuthClientIdInput.Text.Trim();
        var secret = OAuthClientSecretInput.Password;
        if (secret.Length != 0 && clientId.Length == 0)
        {
            throw new ArgumentException("Enter the registered OAuth client ID when providing its secret.");
        }

        var scopes = OAuthScopesInput.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return new McpInspectorOAuthConfiguration(issuer, clientId.Length == 0 ? null : clientId,
            secret.Length == 0 ? null : secret, metadata, scopes, port);
    }

    /// <summary>Validates a configured issuer or metadata address without making network requests.</summary>
    private static Uri? ReadOAuthUri(string text, string description, bool allowLoopbackHttp)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            (uri.Scheme != Uri.UriSchemeHttps && (!allowLoopbackHttp || uri.Scheme != Uri.UriSchemeHttp || !uri.IsLoopback)))
        {
            throw new ArgumentException($"Enter a valid OAuth {description} URI without credentials, a query, or a fragment.");
        }

        return uri;
    }

    /// <summary>Reads optional capabilities which the user has explicitly enabled.</summary>
    private McpInspectorOptions ReadOptions()
    {
        var rootsEnabled = AdvertiseRoots.IsChecked == true;
        return new McpInspectorOptions(rootsEnabled ? McpInspectorPresentation.ReadRoots(RootsInput.Text) : [], rootsEnabled,
            string.IsNullOrWhiteSpace(MockSamplingInput.Text) ? null : MockSamplingInput.Text, ElicitationMode.SelectedIndex == 1,
            ElicitationMode.SelectedIndex == 2 ? ReviewElicitationAsync : null);
    }

    /// <summary>Pauses an SDK continuation while the operator reviews its form in the desktop UI.</summary>
    private async ValueTask<ElicitResult> ReviewElicitationAsync(ElicitRequestParams? request, CancellationToken token)
    {
        var review = Dispatcher.InvokeAsync(
            () => McpInspectorElicitationDialog.Review(owner, request, token),
            DispatcherPriority.Normal, token);
        return await review.Task.ConfigureAwait(false);
    }

    /// <summary>Runs one cancellable action at a time and surfaces failures without losing the view.</summary>
    private async Task RunOperationAsync(string pendingStatus, Func<CancellationToken, Task> run, bool cancelable = true)
    {
        if (IsBusy || closing)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        operation = cancellation;
        operationCompletion = completion;
        operationCancelable = cancelable;
        UpdateControls();
        SetStatus(pendingStatus);
        try
        {
            await run(cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            SetStatus(cancellation.IsCancellationRequested ? "Operation cancelled." : "The operation exceeded its timeout.");
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            SetStatus(McpInspectorPresentation.MaskText(exception.Message, knownSecrets), isError: true);
        }
        finally
        {
            operation = null;
            operationCompletion = null;
            handshaking = false;
            disconnecting = false;
            if (!closing)
            {
                UpdateControls();
                RefreshTrace(force: true);
            }

            completion.TrySetResult();
        }
    }

    /// <summary>Enables actions according to connection and selection state.</summary>
    private void UpdateControls()
    {
        if (!ready)
        {
            return;
        }

        var connected = session is not null;
        var canSend = connected && !IsBusy;
        var modern = session?.IsModern == true;
        watching = session?.HasModernSubscription == true;
        ExtensionsWorkspace.Bind(session?.Client, knownSecrets);
        ExtensionsWorkspace.IsEnabled = canSend;
        ConnectButton.IsEnabled = !connected && !IsBusy;
        DisconnectButton.IsEnabled = canSend;
        CancelButton.IsEnabled = operationCancelable && operation?.IsCancellationRequested == false;
        TransportSelector.IsEnabled = ConnectButton.IsEnabled;
        AddressInput.IsReadOnly = !ConnectButton.IsEnabled;
        BrowseButton.IsEnabled = ConnectButton.IsEnabled;
        ExecutableArguments.IsReadOnly = !ConnectButton.IsEnabled;
        AdvancedSettings.IsEnabled = ConnectButton.IsEnabled;
        KindSelector.IsEnabled = !IsBusy;
        ItemsList.IsEnabled = !IsBusy;
        ListButton.IsEnabled = canSend;
        ExecuteButton.IsEnabled = canSend && SelectedItem is not null;
        ItemInput.IsReadOnly = IsBusy || SelectedItem?.Kind == McpInspectorPrimitive.Resources;
        ValidateInput.IsEnabled = !IsBusy && SelectedItem?.Kind == McpInspectorPrimitive.Tools;
        SubscribeButton.IsEnabled = canSend && SelectedItem?.Kind == McpInspectorPrimitive.Resources &&
            (!modern || (!watching && session?.Client.ServerCapabilities?.Resources?.Subscribe == true));
        UnsubscribeButton.IsEnabled = canSend && !modern && SelectedItem?.Kind == McpInspectorPrimitive.Resources;
        WatchListsButton.IsEnabled = canSend && modern && !watching;
        StopWatchingButton.IsEnabled = canSend && modern && watching;
        SendButton.IsEnabled = canSend;
        SendAsNotification.IsEnabled = !IsBusy;
        MethodInput.IsReadOnly = IsBusy;
        ParametersInput.IsReadOnly = IsBusy;
        ExportButton.IsEnabled = !IsBusy;
        ConnectionState.Text = disconnecting ? "Disconnecting" : handshaking ? "Connecting" : connected ? "Connected" : "Disconnected";
        ConnectionState.SetResourceReference(TextBlock.ForegroundProperty, connected ? "AccentBrush" : "SecondaryTextBrush");
        ShowTraceSelection();
    }

    /// <summary>Displays a multiline status and announces changes to assistive tools.</summary>
    private void SetStatus(string message, bool isError = false)
    {
        if (closing)
        {
            return;
        }

        Status.Text = message;
        Status.SetResourceReference(TextBlock.ForegroundProperty, isError ? "ErrorBrush" : "SecondaryTextBrush");
        (UIElementAutomationPeer.FromElement(Status) ?? UIElementAutomationPeer.CreatePeerForElement(Status))
            ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Shows a file dialog owned by the shell window when available.</summary>
    private bool? ShowDialog(FileDialog dialog) => owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
}
