using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Xml;
using Briareus.Contracts;
using Microsoft.Win32;

namespace Briareus.Tools.ApiClient;

/// <summary>Coordinates composition, explicit sending, and local inspection of HTTP requests.</summary>
public partial class ApiClientView : UserControl, IWorkspaceShutdown
{
    private readonly ObservableCollection<ApiField> queryRows = [];
    private readonly ObservableCollection<ApiField> headerRows = [];
    private readonly ObservableCollection<ApiAttachment> attachments = [];
    private readonly ObservableCollection<ApiHistoryEntry> history = [];
    private CancellationTokenSource? operation;
    private TaskCompletionSource? completion;
    private ApiResponse? response;
    private bool closing;

    /// <summary>Creates a blank request with no network activity.</summary>
    public ApiClientView()
    {
        InitializeComponent();
        QueryGrid.ItemsSource = queryRows;
        HeaderGrid.ItemsSource = headerRows;
        FilesList.ItemsSource = attachments;
        HistoryList.ItemsSource = history;
        UpdateBodyControls();
        UpdateAuthenticationControls();
    }

    /// <inheritdoc />
    public bool RequiresShutdown => operation is not null;

    /// <inheritdoc />
    public async Task ShutdownAsync()
    {
        closing = true;
        var pending = completion?.Task ?? Task.CompletedTask;
        var cancellation = operation?.CancelAsync() ?? Task.CompletedTask;
        await Task.WhenAll(pending, cancellation);
    }

    /// <summary>Adds a query parameter to the local draft.</summary>
    private void OnAddQuery(object sender, RoutedEventArgs e) => AddRow(QueryGrid, queryRows);

    /// <summary>Removes the selected query parameter.</summary>
    private void OnRemoveQuery(object sender, RoutedEventArgs e) => RemoveRow(QueryGrid, queryRows);

    /// <summary>Adds a header to the local draft.</summary>
    private void OnAddHeader(object sender, RoutedEventArgs e) => AddRow(HeaderGrid, headerRows);

    /// <summary>Removes the selected header.</summary>
    private void OnRemoveHeader(object sender, RoutedEventArgs e) => RemoveRow(HeaderGrid, headerRows);

    /// <summary>Adds and selects one bounded editable field.</summary>
    private void AddRow(DataGrid grid, ObservableCollection<ApiField> rows)
    {
        if (rows.Count == 256)
        {
            SetStatus("A request can contain up to 256 rows in each table.", isError: true);
            return;
        }

        var row = new ApiField();
        rows.Add(row);
        grid.SelectedItem = row;
        grid.ScrollIntoView(row);
    }

    /// <summary>Removes the selected field after completing its current edit.</summary>
    private static void RemoveRow(DataGrid grid, ObservableCollection<ApiField> rows)
    {
        CommitEdits(grid);
        if (grid.SelectedItem is ApiField row)
        {
            rows.Remove(row);
        }
    }

    /// <summary>Commits both cell and row changes so a request uses the latest entered cells.</summary>
    private static void CommitEdits(DataGrid grid)
    {
        grid.CommitEdit(DataGridEditingUnit.Cell, exitEditingMode: true);
        grid.CommitEdit(DataGridEditingUnit.Row, exitEditingMode: true);
    }

    /// <summary>Moves query pairs from the address to the table.</summary>
    private void OnSplitQuery(object sender, RoutedEventArgs args)
    {
        var text = UrlBox.Text.Trim();
        var separator = text.IndexOf('?');
        if (separator < 0 || text.Contains('#'))
        {
            SetStatus("Enter a URL with query parameters and without a fragment.");
            return;
        }

        var parsed = ApiRequestInputs.ReadUrlQuery(text[(separator + 1)..]);
        if (parsed.Length + queryRows.Count > 256)
        {
            SetStatus("The URL query and table together exceed 256 rows.", isError: true);
            return;
        }

        UrlBox.Text = text[..separator];
        for (var index = 0; index < parsed.Length; index++)
        {
            queryRows.Insert(index, parsed[index]);
        }
        SetStatus($"Moved {parsed.Length} URL parameter(s) into the query table.");
    }

    /// <summary>Updates controls for the chosen body format.</summary>
    private void OnBodyFormatChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AttachmentPanel is not null)
        {
            UpdateBodyControls();
        }
    }

    /// <summary>Shows only the editors that apply to the current body format.</summary>
    private void UpdateBodyControls()
    {
        var format = (ApiBodyFormat)BodyFormatBox.SelectedIndex;
        AttachmentPanel.Visibility = format is ApiBodyFormat.Multipart or ApiBodyFormat.Binary
            ? Visibility.Visible : Visibility.Collapsed;
        GraphQlPanel.Visibility = format == ApiBodyFormat.GraphQl ? Visibility.Visible : Visibility.Collapsed;
        AttachmentFieldBox.Visibility = format == ApiBodyFormat.Multipart ? Visibility.Visible : Visibility.Collapsed;
        BodyEditor.IsEnabled = format is not (ApiBodyFormat.None or ApiBodyFormat.Binary);
        BodyHint.Text = format switch
        {
            ApiBodyFormat.None => "The request will omit a body.",
            ApiBodyFormat.Json => "The JSON syntax is checked before sending.",
            ApiBodyFormat.Xml => "The XML syntax is checked before sending. External resources are disabled.",
            ApiBodyFormat.Form or ApiBodyFormat.Multipart => "Enter one name=value pair per line.",
            ApiBodyFormat.Binary => "Select one local file to send as binary.",
            ApiBodyFormat.GraphQl => "Enter a GraphQL query or mutation. Optional JSON variables appear below.",
            _ => "The editor sends UTF-8 source text."
        };
    }

    /// <summary>Shows the fields applicable to the current authentication mode.</summary>
    private void OnAuthChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AuthenticationPanel is not null)
        {
            SecretBox.Clear();
            UpdateAuthenticationControls();
        }
    }

    /// <summary>Shows the credential editor and the relevant name field.</summary>
    private void UpdateAuthenticationControls()
    {
        var mode = (ApiAuthenticationMode)AuthenticationBox.SelectedIndex;
        AuthenticationPanel.Visibility = mode == ApiAuthenticationMode.None ? Visibility.Collapsed : Visibility.Visible;
        var nameVisibility = mode is ApiAuthenticationMode.Basic or ApiAuthenticationMode.Header or ApiAuthenticationMode.Query
            ? Visibility.Visible : Visibility.Collapsed;
        AuthNameBox.Visibility = nameVisibility;
        AuthNameLabel.Visibility = nameVisibility;
        AuthNameLabel.Text = mode == ApiAuthenticationMode.Basic ? "Username" : "API key field name";
    }

    /// <summary>Selects one or more local files without reading or sending their contents.</summary>
    private void OnBrowseFiles(object sender, RoutedEventArgs e)
    {
        var multipart = (ApiBodyFormat)BodyFormatBox.SelectedIndex == ApiBodyFormat.Multipart;
        var field = AttachmentFieldBox.Text.Trim();
        if (multipart && field.Length == 0)
        {
            SetStatus("Enter a multipart field name before adding a file.", isError: true);
            return;
        }

        var picker = new OpenFileDialog { Filter = "All files|*.*", Multiselect = multipart, Title = "Select request file" };
        if (!ShowDialog(picker))
        {
            return;
        }

        if (!multipart)
        {
            attachments.Clear();
        }

        if (attachments.Count + picker.FileNames.Length > 20)
        {
            SetStatus("Select up to 20 attachments per request.", isError: true);
            return;
        }

        var mediaType = string.IsNullOrWhiteSpace(MediaTypeBox.Text) ? null : MediaTypeBox.Text.Trim();
        foreach (var path in picker.FileNames)
        {
            attachments.Add(new ApiAttachment(path, field, mediaType));
        }
        SetStatus("Selected files are ready for an explicit Send.");
    }

    /// <summary>Removes the selected attachment from the draft.</summary>
    private void OnRemoveFile(object sender, RoutedEventArgs e)
    {
        if (FilesList.SelectedItem is ApiAttachment attachment)
        {
            attachments.Remove(attachment);
        }
    }

    /// <summary>Loads a local UTF-8 .env file without resolving its values or contacting an endpoint.</summary>
    private async void OnLoadVariables(object sender, RoutedEventArgs e)
    {
        if (operation is not null)
        {
            return;
        }

        var picker = new OpenFileDialog { Filter = "Environment files|*.env;*.txt|All files|*.*", Title = "Load session variables" };
        if (!ShowDialog(picker))
        {
            return;
        }

        await RunAsync(async token =>
        {
            await using var file = new FileStream(picker.FileName, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, FileOptions.Asynchronous);
            if (file.Length > 131_072)
            {
                throw new InvalidDataException("Choose an environment file up to 128 KiB.");
            }

            using var reader = new StreamReader(file, new UTF8Encoding(false, true));
            var variables = await reader.ReadToEndAsync(token);
            ApiRequestInputs.ReadVariables(variables);
            VariablesBox.Text = variables;
            SetStatus("Loaded variables into this session. Draft files omit these values.");
        });
    }

    /// <summary>Sends the request once with a snapshot of the draft and transient inputs.</summary>
    private async void OnSend(object sender, RoutedEventArgs e)
    {
        await RunAsync(async token =>
        {
            var draft = ReadDraft();
            var variables = ApiRequestInputs.ReadVariables(VariablesBox.Text);
            var resolved = ApiRequestInputs.Resolve(draft, variables);
            var destination = ApiClientTransport.ReadEndpoint(resolved.Url).GetLeftPart(UriPartial.Authority);
            var authentication = new ApiAuthentication((ApiAuthenticationMode)AuthenticationBox.SelectedIndex, AuthNameBox.Text.Trim(), SecretBox.Password);
            var selectedFiles = attachments.ToArray();
            SetResponse(null);
            ResponseTabs.SelectedIndex = 0;
            SetStatus($"Sending {draft.Method} to {destination}…");
            var isStreaming = true;
            var progress = new Progress<string>(events =>
            {
                if (!closing && isStreaming && !token.IsCancellationRequested)
                {
                    ResponseSummary.Text = "Receiving server-sent events…";
                    ResponseBodyBox.Text = events;
                    ResponseBodyBox.ScrollToEnd();
                }
            });

            try
            {
                var captured = await ApiClientTransport.SendAsync(resolved, authentication, selectedFiles, token, progress);
                SetResponse(captured);
                CheckResult.Text = ApiResponseInspector.Evaluate(draft, captured);
                var caption = $"{DateTime.Now:t}  {draft.Method}  {destination}  •  {(int)captured.Status}  •  {captured.Elapsed.TotalMilliseconds:N0} ms";
                history.Insert(0, new ApiHistoryEntry(caption, draft));
                if (history.Count > 24)
                {
                    history.RemoveAt(history.Count - 1);
                }

                SetStatus("Response captured.");
            }
            finally
            {
                isStreaming = false;
                if (response is null && ResponseBodyBox.Text.Length != 0)
                {
                    ResponseSummary.Text = "Partial server event stream.";
                }
            }
        });
    }

    /// <summary>Cancels the pending local operation or remote request.</summary>
    private void OnCancel(object sender, RoutedEventArgs e) => operation?.Cancel();

    /// <summary>Clears local request inputs and the current response.</summary>
    private void OnNew(object sender, RoutedEventArgs e)
    {
        if (operation is null)
        {
            ApplyDraft(new ApiRequestDraft(1, "GET", string.Empty, ApiProtocol.Automatic, 30, [], [], ApiBodyFormat.None,
                string.Empty, "{}", string.Empty, string.Empty, string.Empty, string.Empty));
            SetStatus("New request ready.");
            UrlBox.Focus();
        }
    }

    /// <summary>Opens a local request file for editing without executing it.</summary>
    private async void OnOpen(object sender, RoutedEventArgs e)
    {
        if (operation is not null)
        {
            return;
        }

        var picker = new OpenFileDialog { Filter = "API request drafts|*.json|All files|*.*", Title = "Open request draft" };
        if (ShowDialog(picker))
        {
            await RunAsync(async token =>
            {
                ApplyDraft(await ApiDraftFile.OpenAsync(picker.FileName, token));
                SetStatus("Draft opened. Session variables and authentication can be supplied separately.");
            });
        }
    }

    /// <summary>Imports compatible request drafts into the local collection picker.</summary>
    private async void OnImportPostman(object sender, RoutedEventArgs e)
    {
        if (operation is not null)
        {
            return;
        }

        var picker = new OpenFileDialog { Filter = "Postman collection JSON|*.json|All files|*.*", Title = "Import Postman collection" };
        if (ShowDialog(picker))
        {
            await RunAsync(async token =>
            {
                var imported = await ApiPostmanImport.ReadFileAsync(picker.FileName, token);
                ImportedList.ItemsSource = imported;
                ImportedList.SelectedIndex = imported.Count > 0 ? 0 : -1;
                ResponseTabs.SelectedItem = ImportedTab;
                SetStatus($"Imported {imported.Count} request(s). Choose an entry and load it into the editor.");
            });
        }
    }

    /// <summary>Loads the selected imported request as an editable draft without sending it.</summary>
    private void OnLoadImported(object sender, RoutedEventArgs e)
    {
        if (operation is null && ImportedList.SelectedItem is ApiImportedRequest imported)
        {
            ApplyDraft(imported.Draft);
            SetStatus(imported.Note is { Length: > 0 } ? $"Imported draft opened. {imported.Note}" : "Imported draft opened. Review it before sending.");
        }
    }

    /// <summary>Saves the current draft as readable JSON after checking for literal credential fields.</summary>
    private async void OnSave(object sender, RoutedEventArgs e)
    {
        if (operation is not null)
        {
            return;
        }

        var picker = new SaveFileDialog { Filter = "API request draft|*.json", FileName = "request.json", Title = "Save request draft" };
        if (ShowDialog(picker))
        {
            await RunAsync(async token =>
            {
                await ApiDraftFile.SaveAsync(picker.FileName, ReadDraft(), token);
                SetStatus("Request draft saved.");
            });
        }
    }

    /// <summary>Writes the complete captured response bytes to the selected destination.</summary>
    private async void OnSaveResponse(object sender, RoutedEventArgs e)
    {
        if (operation is not null || response is not { } current)
        {
            return;
        }

        var name = current.ContentType switch
        {
            "application/pdf" => "response.pdf",
            "image/png" => "response.png",
            "image/jpeg" => "response.jpg",
            { } type when type.Contains("json", StringComparison.OrdinalIgnoreCase) => "response.json",
            { } type when type.Contains("xml", StringComparison.OrdinalIgnoreCase) => "response.xml",
            { } type when type.StartsWith("text/", StringComparison.OrdinalIgnoreCase) => "response.txt",
            _ => "response.bin"
        };
        var picker = new SaveFileDialog { Filter = "All files|*.*", FileName = name, Title = "Save response body", AddExtension = false };
        if (ShowDialog(picker))
        {
            await RunAsync(async token =>
            {
                await ApiLocalOutput.WriteAsync(picker.FileName, current.Body, token);
                SetStatus($"Saved {current.Body.Length:N0} response bytes.");
            });
        }
    }

    /// <summary>Runs the checks against the captured response without network activity.</summary>
    private void OnEvaluate(object sender, RoutedEventArgs e)
    {
        if (response is null)
        {
            SetStatus("Send a request before evaluating its response.");
            return;
        }

        var draft = CreateDraft(timeout: 30, includeFields: false);
        CheckResult.Text = ApiResponseInspector.Evaluate(draft, response);
        SetStatus("Response checks evaluated.");
    }

    /// <summary>Searches the current response preview from the present selection.</summary>
    private void OnFind(object sender, RoutedEventArgs e)
    {
        var term = ResponseSearch.Text;
        if (term.Length == 0)
        {
            SetStatus("Enter text to find in the response preview.");
            return;
        }

        var text = ResponseBodyBox.Text;
        var start = Math.Min(text.Length, ResponseBodyBox.SelectionStart + ResponseBodyBox.SelectionLength);
        var position = text.IndexOf(term, start, StringComparison.OrdinalIgnoreCase);
        if (position < 0 && start != 0)
        {
            position = text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
        }
        if (position < 0)
        {
            SetStatus("No matching text in the visible response preview.");
            return;
        }

        ResponseBodyBox.Focus();
        ResponseBodyBox.Select(position, term.Length);
        ResponseBodyBox.ScrollToLine(ResponseBodyBox.GetLineIndexFromCharacterIndex(position));
        SetStatus("Matching response text selected.");
    }

    /// <summary>Refreshes the same response when its display format changes.</summary>
    private void OnResponseDisplayChanged(object sender, RoutedEventArgs e)
    {
        if (response is not null)
        {
            ResponseBodyBox.Text = ApiResponseInspector.DisplayBody(response, FormatResponseBox.IsChecked == true);
        }
    }

    /// <summary>Restores a past request to the editor without reissuing it.</summary>
    private void OnLoadHistory(object sender, RoutedEventArgs e)
    {
        if (operation is null && HistoryList.SelectedItem is ApiHistoryEntry entry)
        {
            ApplyDraft(entry.Draft);
            SetStatus("Past request loaded into the editor. Review and send it when ready.");
        }
    }

    /// <summary>Clears the visible request history for this session.</summary>
    private void OnClearHistory(object sender, RoutedEventArgs e)
    {
        history.Clear();
        SetStatus("Request history cleared.");
    }

    /// <summary>Reads and validates current local draft settings before saving or sending.</summary>
    private ApiRequestDraft ReadDraft()
    {
        if (!int.TryParse(TimeoutBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var timeout) || timeout is < 1 or > 300)
        {
            throw new ArgumentException("Enter a request timeout from 1 to 300 seconds in Session.");
        }

        CommitEdits(QueryGrid);
        CommitEdits(HeaderGrid);
        var draft = CreateDraft(timeout, includeFields: true);
        ApiDraftFile.Validate(draft);
        return draft;
    }

    /// <summary>Creates a snapshot from the current editor without attaching transient values.</summary>
    private ApiRequestDraft CreateDraft(int timeout, bool includeFields) => new(ApiRequestDraft.CurrentVersion, MethodBox.Text.Trim(), UrlBox.Text.Trim(),
        (ApiProtocol)ProtocolBox.SelectedIndex, timeout, includeFields ? queryRows.Select(row => row.Snapshot()).ToArray() : [],
        includeFields ? headerRows.Select(row => row.Snapshot()).ToArray() : [], (ApiBodyFormat)BodyFormatBox.SelectedIndex,
        BodyEditor.Text, GraphQlVariablesBox.Text, ExpectedStatusBox.Text.Trim(), MaximumTimeBox.Text.Trim(), PointerBox.Text, ExpectedJsonBox.Text.Trim());

    /// <summary>Applies a validated draft and clears credentials, variables, attachments, and response state.</summary>
    private void ApplyDraft(ApiRequestDraft draft)
    {
        MethodBox.Text = draft.Method;
        UrlBox.Text = draft.Url;
        ProtocolBox.SelectedIndex = (int)draft.Protocol;
        TimeoutBox.Text = draft.TimeoutSeconds.ToString(CultureInfo.InvariantCulture);
        ReplaceRows(queryRows, draft.Query);
        ReplaceRows(headerRows, draft.Headers);
        BodyEditor.Text = draft.Body;
        GraphQlVariablesBox.Text = draft.GraphQlVariables;
        BodyFormatBox.SelectedIndex = (int)draft.BodyFormat;
        ExpectedStatusBox.Text = draft.ExpectedStatus;
        MaximumTimeBox.Text = draft.MaximumMilliseconds;
        PointerBox.Text = draft.JsonPointer;
        ExpectedJsonBox.Text = draft.ExpectedJson;
        AuthenticationBox.SelectedIndex = (int)ApiAuthenticationMode.None;
        AuthNameBox.Clear();
        SecretBox.Clear();
        VariablesBox.Clear();
        attachments.Clear();
        RequestTabs.SelectedIndex = draft.BodyFormat == ApiBodyFormat.None ? 0 : 2;
        SetResponse(null);
    }

    /// <summary>Replaces a bound field table with independent copies of draft rows.</summary>
    private static void ReplaceRows(ObservableCollection<ApiField> target, IEnumerable<ApiField> replacement)
    {
        target.Clear();
        foreach (var row in replacement)
        {
            target.Add(row.Snapshot());
        }
    }

    /// <summary>Refreshes status, headers, response preview, and output availability.</summary>
    private void SetResponse(ApiResponse? captured)
    {
        response = captured;
        SaveResponseButton.IsEnabled = captured is not null;
        if (captured is null)
        {
            ResponseSummary.Text = "No response yet.";
            ResponseHeadersBox.Clear();
            ResponseBodyBox.Clear();
            CheckResult.Text = string.Empty;
            return;
        }

        ResponseSummary.Text = $"HTTP/{captured.Version}  {(int)captured.Status} {captured.Reason}  •  {captured.Body.Length:N0} body bytes"
            + $"{Environment.NewLine}Headers {captured.HeaderDelay.TotalMilliseconds:N0} ms  •  Total {captured.Elapsed.TotalMilliseconds:N0} ms"
            + (captured.ContentType is { } mediaType ? $"  •  {mediaType}" : string.Empty);
        ResponseHeadersBox.Text = captured.Headers;
        ResponseBodyBox.Text = ApiResponseInspector.DisplayBody(captured, FormatResponseBox.IsChecked == true);
    }

    /// <summary>Runs a single operation while displaying bounded errors and enforcing cancellation.</summary>
    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (operation is not null || closing)
        {
            return;
        }

        using var source = new CancellationTokenSource();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        operation = source;
        completion = finished;
        SendButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        try
        {
            await action(source.Token);
        }
        catch (OperationCanceledException)
        {
            SetStatus("Operation cancelled.");
        }
        catch (TimeoutException error)
        {
            SetStatus(error.Message, isError: true);
        }
        catch (HttpRequestException error)
        {
            SetStatus($"The request could not complete ({error.HttpRequestError}). Verify the endpoint and its TLS settings.", isError: true);
        }
        catch (JsonException error)
        {
            SetStatus($"Invalid JSON at line {error.LineNumber.GetValueOrDefault() + 1}, byte {error.BytePositionInLine.GetValueOrDefault() + 1}.", isError: true);
        }
        catch (XmlException error)
        {
            SetStatus($"Invalid XML at line {error.LineNumber}, column {error.LinePosition}.", isError: true);
        }
        catch (Exception error) when (error is ArgumentException or FormatException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetStatus(error.Message.Length <= 1_024 ? error.Message : error.Message[..1_024], isError: true);
        }
        finally
        {
            operation = null;
            completion = null;
            SendButton.IsEnabled = !closing;
            CancelButton.IsEnabled = false;
            finished.TrySetResult();
        }
    }

    /// <summary>Shows an owned file picker when the workspace has a host window.</summary>
    private bool ShowDialog(FileDialog dialog) => (Window.GetWindow(this) is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog()) == true;

    /// <summary>Publishes a multiline operation status to the UI and assistive technology.</summary>
    private void SetStatus(string text, bool isError = false)
    {
        if (closing)
        {
            return;
        }

        StatusText.Text = text;
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, isError ? "ErrorBrush" : "SecondaryTextBrush");
        (UIElementAutomationPeer.FromElement(StatusText) ?? UIElementAutomationPeer.CreatePeerForElement(StatusText))
            ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Contains a prior request and a history label that excludes path and query values.</summary>
    /// <param name="Display">A summary for the history list.</param>
    /// <param name="Draft">The original draft before session values were resolved.</param>
    private sealed record ApiHistoryEntry(string Display, ApiRequestDraft Draft);
}
