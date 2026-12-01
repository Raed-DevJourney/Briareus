using System.IO;
using System.Text.Json;
using System.Windows.Automation;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Briareus.Tools.Markdown;

/// <summary>Hosts the offline editor and validates messages crossing the WebView boundary.</summary>
internal sealed class MarkdownWebBridge : IDisposable
{
    private const string EditorHost = "markdown.briareus.invalid";
    private const string EditorUrl = "https://" + EditorHost + "/index.html";
    private const int MaximumMessageLength = MarkdownFiles.MaximumCharacters * 6 + 1024;
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan SnapshotTimeout = TimeSpan.FromSeconds(8);
    private static readonly JsonDocumentOptions MessageOptions = new() { MaxDepth = 8 };
    private readonly TaskCompletionSource editorInitialized = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private SnapshotRequest? pendingSnapshot;
    private CoreWebView2? webView;
    private int nextRequestId;
    private bool disposed;

    /// <summary>Creates the embedded browser surface for the Markdown workspace.</summary>
    internal MarkdownWebBridge()
    {
        Control = new WebView2
        {
            AllowExternalDrop = false,
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x12, 0x19, 0x22),
            IsEnabled = false,
            ToolTip = "Write, edit, or preview the Markdown document."
        };
        AutomationProperties.SetAutomationId(Control, "MarkdownBrowser");
        AutomationProperties.SetName(Control, "Markdown editor surface");
    }

    /// <summary>Gets the editor surface hosted inside the native workspace.</summary>
    internal WebView2 Control { get; }

    /// <summary>Reports new text with the generation of the native document it belongs to.</summary>
    internal event Action<string, int>? MarkdownChanged;

    /// <summary>Reports a file keyboard shortcut requested by the trusted editor.</summary>
    internal event Action<string>? FileCommandRequested;

    /// <summary>Reports an image picker request with its identifier and document revision.</summary>
    internal event Action<int, int>? ImageSelectionRequested;

    /// <summary>Reports a bounded editor message and whether communication became unavailable.</summary>
    internal event Action<string, bool>? EditorError;

    /// <summary>Starts the private browser profile and joins the editor handshake.</summary>
    internal async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var packageDirectory = Path.GetDirectoryName(typeof(MarkdownWebBridge).Assembly.Location)
            ?? throw new IOException("The Markdown Editor package location is unavailable.");
        var webDirectory = Path.Combine(packageDirectory, "Web");
        if (!File.Exists(Path.Combine(webDirectory, "index.html")))
        {
            throw new IOException("The Markdown Editor package is missing its Web assets.");
        }

        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!Path.IsPathFullyQualified(localData))
        {
            throw new IOException("Windows local application data is unavailable.");
        }

        var userData = Path.Combine(localData, "Briareus", "WebView2", "Markdown");
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: userData);
        cancellationToken.ThrowIfCancellationRequested();
        var controllerOptions = environment.CreateCoreWebView2ControllerOptions();
        controllerOptions.IsInPrivateModeEnabled = true;
        await Control.EnsureCoreWebView2Async(environment, controllerOptions);
        cancellationToken.ThrowIfCancellationRequested();
        webView = Control.CoreWebView2;
        ConfigureBrowser(webView, webDirectory);
        webView.Navigate(EditorUrl);
        await editorInitialized.Task.WaitAsync(StartupTimeout, cancellationToken);
    }

    /// <summary>Replaces the browser's editable document and marks subsequent edits with its revision.</summary>
    internal void LoadDocument(string markdown, int revision) =>
        SendMessage(new { type = "load", markdown, revision });

    /// <summary>Returns the selected raster, a validation message, or cancellation to the editor.</summary>
    internal void CompleteImageSelection(int requestId, int revision, string? source = null, string? name = null, string? error = null) =>
        SendMessage(new { type = "imageSelected", requestId, revision, source, name, error });

    /// <summary>Applies the current Windows high contrast preference to the browser content.</summary>
    internal void SetHighContrast(bool enabled)
    {
        Control.DefaultBackgroundColor = enabled
            ? System.Drawing.Color.FromArgb(System.Windows.SystemColors.WindowColor.R,
                System.Windows.SystemColors.WindowColor.G, System.Windows.SystemColors.WindowColor.B)
            : System.Drawing.Color.FromArgb(0x12, 0x19, 0x22);
        if (editorInitialized.Task.IsCompletedSuccessfully)
        {
            SendMessage(new { type = "highContrast", enabled });
        }
    }

    /// <summary>Requests the current editor text before any operation that can save or discard it.</summary>
    internal async Task<string> GetSnapshotAsync(int revision, CancellationToken cancellationToken)
    {
        var request = new SnapshotRequest(++nextRequestId, revision,
            new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously));
        pendingSnapshot = request;
        try
        {
            SendMessage(new { type = "snapshot", requestId = request.Id });
            return await request.Completion.Task.WaitAsync(SnapshotTimeout, cancellationToken);
        }
        finally
        {
            pendingSnapshot = null;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        if (webView is not null)
        {
            webView.NavigationStarting -= OnNavigationStarting;
            webView.FrameNavigationStarting -= OnFrameNavigationStarting;
            webView.NavigationCompleted -= OnNavigationCompleted;
            webView.NewWindowRequested -= OnNewWindowRequested;
            webView.PermissionRequested -= OnPermissionRequested;
            webView.DownloadStarting -= OnDownloadStarting;
            webView.WebResourceRequested -= OnWebResourceRequested;
            webView.WebMessageReceived -= OnWebMessageReceived;
            webView.ProcessFailed -= OnBrowserProcessFailed;
            webView = null;
        }

        Control.Dispose();
    }

    /// <summary>Restricts browsing, privileges, and requests to the installed static editor.</summary>
    private void ConfigureBrowser(CoreWebView2 browser, string webDirectory)
    {
        var settings = browser.Settings;
        settings.AreHostObjectsAllowed = false;
        settings.AreDevToolsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsWebMessageEnabled = true;

        browser.SetVirtualHostNameToFolderMapping(EditorHost, webDirectory, CoreWebView2HostResourceAccessKind.Deny);
        browser.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.All);
        browser.NavigationStarting += OnNavigationStarting;
        browser.FrameNavigationStarting += OnFrameNavigationStarting;
        browser.NavigationCompleted += OnNavigationCompleted;
        browser.NewWindowRequested += OnNewWindowRequested;
        browser.PermissionRequested += OnPermissionRequested;
        browser.DownloadStarting += OnDownloadStarting;
        browser.WebResourceRequested += OnWebResourceRequested;
        browser.WebMessageReceived += OnWebMessageReceived;
        browser.ProcessFailed += OnBrowserProcessFailed;
    }

    /// <summary>Allows the installed editor document as the only top-level navigation.</summary>
    private static void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args) =>
        args.Cancel = !string.Equals(args.Uri, EditorUrl, StringComparison.Ordinal);

    /// <summary>Keeps the editor in a single browsing context.</summary>
    private static void OnFrameNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args) =>
        args.Cancel = true;

    /// <summary>Completes startup with a readable error if the local page cannot load.</summary>
    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (!args.IsSuccess)
        {
            editorInitialized.TrySetException(new IOException("The Markdown Editor's local page could not be loaded."));
        }
    }

    /// <summary>Prevents opening external or additional browser windows.</summary>
    private static void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs args) =>
        args.Handled = true;

    /// <summary>Denies browser permissions for untrusted document content.</summary>
    private static void OnPermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs args) =>
        args.State = CoreWebView2PermissionState.Deny;

    /// <summary>Leaves all file operations to the native toolbar.</summary>
    private static void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs args) =>
        args.Cancel = true;

    /// <summary>Allows only requests to the editor's installed assets and blocks network access.</summary>
    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        if (!Uri.TryCreate(args.Request.Uri, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || !string.Equals(uri.Host, EditorHost, StringComparison.Ordinal) ||
            !uri.IsDefaultPort || uri.UserInfo.Length != 0)
        {
            args.Response = webView!.Environment.CreateWebResourceResponse(Stream.Null, 403, "Forbidden", "");
        }
    }

    /// <summary>Reports renderer loss and cancels any pending request for the current draft.</summary>
    private void OnBrowserProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs args)
    {
        if (args.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or
                                          CoreWebView2ProcessFailedKind.RenderProcessExited))
        {
            return;
        }

        const string reason = "The Markdown editor lost its browser connection.";
        editorInitialized.TrySetException(new IOException(reason));
        pendingSnapshot?.Completion.TrySetException(new IOException(reason));
        EditorError?.Invoke(reason, true);
    }

    /// <summary>Accepts the bounded message protocol only from the known editor page.</summary>
    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (!string.Equals(args.Source, EditorUrl, StringComparison.Ordinal))
        {
            return;
        }

        var json = args.WebMessageAsJson;
        if (json.Length > MaximumMessageLength)
        {
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(json, MessageOptions);
            var message = document.RootElement;
            if (message.ValueKind != JsonValueKind.Object || GetString(message, "type", 16) is not { } type)
            {
                return;
            }

            if (type == "ready")
            {
                editorInitialized.TrySetResult();
            }
            else if (type == "error" && GetString(message, "message", 512) is { } error)
            {
                if (!editorInitialized.TrySetException(new InvalidOperationException(error)))
                {
                    EditorError?.Invoke(error, false);
                }
            }
            else if (editorInitialized.Task.IsCompletedSuccessfully)
            {
                AcceptEditorMessage(message, type);
            }
        }
        catch (JsonException)
        {
            // Failed validation is a protocol error and cannot change the draft.
        }
    }

    /// <summary>Dispatches validated updates, matching snapshots, and known local file commands.</summary>
    private void AcceptEditorMessage(JsonElement message, string type)
    {
        if (type == "pickImage" && GetPositiveInt(message, "requestId", out var imageRequestId) &&
            GetPositiveInt(message, "revision", out var imageRevision))
        {
            _ = Control.Dispatcher.InvokeAsync(() => ImageSelectionRequested?.Invoke(imageRequestId, imageRevision));
            return;
        }

        if (type == "fileCommand" && GetString(message, "command", 10) is { } command &&
            command is "new" or "open" or "save" or "saveAs")
        {
            // Native modal dialogs must open after WebView's event callback returns.
            _ = Control.Dispatcher.InvokeAsync(() => FileCommandRequested?.Invoke(command));
            return;
        }

        if (type is not ("changed" or "snapshot") || !GetPositiveInt(message, "revision", out var revision) ||
            GetString(message, "markdown", MarkdownFiles.MaximumCharacters) is not { } markdown)
        {
            return;
        }

        if (type == "changed")
        {
            MarkdownChanged?.Invoke(markdown, revision);
        }
        else if (pendingSnapshot is { } request && request.Revision == revision &&
                 GetPositiveInt(message, "requestId", out var requestId) && request.Id == requestId)
        {
            request.Completion.TrySetResult(markdown);
        }
    }

    /// <summary>Sends application data as JSON without interpolating executable script.</summary>
    private void SendMessage<T>(T value)
    {
        var browser = webView ?? throw new InvalidOperationException("The Markdown editor is unavailable.");
        browser.PostWebMessageAsJson(JsonSerializer.Serialize(value));
    }

    /// <summary>Reads a string property only when it has the expected type and length.</summary>
    private static string? GetString(JsonElement message, string property, int maximumLength)
    {
        if (message.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String)
        {
            try
            {
                var text = value.GetString();
                return text?.Length <= maximumLength ? text : null;
            }
            catch (InvalidOperationException)
            {
                // A JSON escape that cannot become valid Unicode is not a document edit.
            }
        }

        return null;
    }

    /// <summary>Reads a positive integer property used to identify a revision or request.</summary>
    private static bool GetPositiveInt(JsonElement message, string property, out int number)
    {
        number = 0;
        return message.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number &&
               value.TryGetInt32(out number) && number > 0;
    }

    /// <summary>Associates an editor snapshot response with its original document revision.</summary>
    /// <param name="Id">Unique request identifier.</param>
    /// <param name="Revision">Document revision expected in the snapshot.</param>
    /// <param name="Completion">Pending result for the native workflow.</param>
    private sealed record SnapshotRequest(int Id, int Revision, TaskCompletionSource<string> Completion);
}
