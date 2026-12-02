using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Briareus.Tools.HtmlEditor;

/// <summary>Hosts a local, isolated HTML preview on the WPF dispatcher.</summary>
/// <param name="control">The preview surface before a browser or source is assigned to it.</param>
internal sealed class HtmlPreviewSession(WebView2 control) : IDisposable
{
    private const string ShellRoot = "https://briareus-preview.invalid/render/";
    private const string PreviewFrameAddress = "about:srcdoc";
    private const string BlankAddress = "about:blank";
    private const int MaximumNavigationBytes = 2 * 1024 * 1024;
    private const int MaximumScriptReports = 12;
    private Task? initialization;
    private CoreWebView2? browser;
    private string? shellAddress;
    private byte[]? shellContent;
    private long renderNumber;
    private ulong? navigationId;
    private bool renderRequested;
    private bool browserExited;
    private bool allowScriptReports;
    private int scriptReports;
    private bool disposed;

    /// <summary>Reports that the most recent accepted preview navigation loaded.</summary>
    internal event Action? PreviewLoaded;

    /// <summary>Reports a local preview failure without including document content.</summary>
    internal event Action<string>? PreviewFailed;

    /// <summary>Reports a script failure relayed by the trusted preview document.</summary>
    internal event Action<string>? ScriptError;

    /// <summary>Starts and configures the private browser before loading any preview content.</summary>
    internal Task InitializeAsync()
    {
        control.Dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(disposed, this);
        return initialization ??= InitializeBrowserAsync();
    }

    /// <summary>Navigates to the application-generated shell containing the sandboxed document.</summary>
    internal void Show(string trustedPreviewHtml, bool allowScripts = false)
    {
        control.Dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(trustedPreviewHtml);
        if (browser is null || browserExited)
        {
            throw new InvalidOperationException("The preview browser is unavailable. Restart Briareus to reopen it.");
        }

        if (trustedPreviewHtml.Length >= MaximumNavigationBytes / sizeof(char) ||
            Encoding.UTF8.GetByteCount(trustedPreviewHtml) >= MaximumNavigationBytes)
        {
            throw new InvalidDataException("This page is too large for the live preview. Shorten the HTML or CSS and try again.");
        }

        navigationId = null;
        renderRequested = true;
        allowScriptReports = allowScripts;
        scriptReports = 0;
        shellAddress = ShellRoot + (++renderNumber).ToString(System.Globalization.CultureInfo.InvariantCulture);
        shellContent = Encoding.UTF8.GetBytes(trustedPreviewHtml);
        try
        {
            browser.Settings.IsScriptEnabled = allowScripts;
            browser.Settings.IsWebMessageEnabled = allowScripts;
            browser.Navigate(shellAddress);
        }
        catch
        {
            renderRequested = false;
            allowScriptReports = false;
            throw;
        }
    }

    /// <summary>Releases the private browser and detaches its event handlers.</summary>
    public void Dispose()
    {
        control.Dispatcher.VerifyAccess();
        if (disposed)
        {
            return;
        }

        disposed = true;
        try
        {
            if (browser is { } current && !browserExited)
            {
                current.ProcessFailed -= OnProcessFailed;
                current.NavigationStarting -= OnNavigationStarting;
                current.NavigationCompleted -= OnNavigationCompleted;
                current.FrameNavigationStarting -= OnFrameNavigationStarting;
                current.NewWindowRequested -= OnNewWindowRequested;
                current.LaunchingExternalUriScheme -= OnLaunchingExternalUriScheme;
                current.PermissionRequested -= OnPermissionRequested;
                current.DownloadStarting -= OnDownloadStarting;
                current.WebResourceRequested -= OnWebResourceRequested;
                current.WebMessageReceived -= OnWebMessageReceived;
            }
        }
        finally
        {
            browser = null;
            control.Dispose();
        }
    }

    /// <summary>Creates an in-private profile separate from other Briareus WebView tools.</summary>
    private async Task InitializeBrowserAsync()
    {
        if (control.CoreWebView2 is not null || control.Source is not null)
        {
            throw new InvalidOperationException("The preview browser must be initialized before a source is assigned.");
        }

        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!Path.IsPathFullyQualified(localData))
        {
            throw new IOException("Windows local application data is unavailable.");
        }

        control.AllowExternalDrop = false;
        const string profileName = "HtmlEditor";
        var userDataFolder = Path.Combine(localData, "Briareus", "WebView2", profileName);
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataFolder,
            options: new CoreWebView2EnvironmentOptions
            {
                AllowSingleSignOnUsingOSPrimaryAccount = false,
                AreBrowserExtensionsEnabled = false
            });
        ObjectDisposedException.ThrowIf(disposed, this);

        var controllerOptions = environment.CreateCoreWebView2ControllerOptions();
        controllerOptions.ProfileName = profileName;
        controllerOptions.IsInPrivateModeEnabled = true;
        await control.EnsureCoreWebView2Async(environment, controllerOptions);
        ObjectDisposedException.ThrowIf(disposed, this);

        var current = control.CoreWebView2 ?? throw new InvalidOperationException("The preview browser could not be initialized.");
        Configure(current);
        browser = current;
    }

    /// <summary>Applies the preview's browser, permissions, and resource policies before the first render.</summary>
    private void Configure(CoreWebView2 current)
    {
        var settings = current.Settings;
        settings.IsScriptEnabled = false;
        settings.IsWebMessageEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.AreDevToolsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsBuiltInErrorPageEnabled = false;

        current.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.All);
        current.WebResourceRequested += OnWebResourceRequested;
        current.WebMessageReceived += OnWebMessageReceived;
        current.NavigationStarting += OnNavigationStarting;
        current.NavigationCompleted += OnNavigationCompleted;
        current.FrameNavigationStarting += OnFrameNavigationStarting;
        current.NewWindowRequested += OnNewWindowRequested;
        current.LaunchingExternalUriScheme += OnLaunchingExternalUriScheme;
        current.PermissionRequested += OnPermissionRequested;
        current.DownloadStarting += OnDownloadStarting;
        current.ProcessFailed += OnProcessFailed;
    }

    /// <summary>Allows only the shell navigation requested by the host.</summary>
    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args)
    {
        args.Cancel = !renderRequested || args.IsRedirected ||
            !string.Equals(args.Uri, shellAddress, StringComparison.Ordinal);
        if (!args.Cancel)
        {
            navigationId = args.NavigationId;
        }
    }

    /// <summary>Reports the result of the current preview, ignoring superseded or blocked navigations.</summary>
    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (args.NavigationId != navigationId)
        {
            return;
        }

        navigationId = null;
        renderRequested = false;
        if (args.IsSuccess)
        {
            PreviewLoaded?.Invoke();
        }
        else
        {
            PreviewFailed?.Invoke("The preview could not load this document. Select Run to try again.");
        }
    }

    /// <summary>Allows loading the sandboxed srcdoc while blocking external frame navigation.</summary>
    private static void OnFrameNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args) =>
        args.Cancel = args.IsRedirected || args.Uri is not (PreviewFrameAddress or BlankAddress);

    /// <summary>Prevents preview links from creating a new browsing context.</summary>
    private static void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs args) =>
        args.Handled = true;

    /// <summary>Prevents links from launching an operating system protocol handler.</summary>
    private static void OnLaunchingExternalUriScheme(object? sender, CoreWebView2LaunchingExternalUriSchemeEventArgs args) =>
        args.Cancel = true;

    /// <summary>Denies permissions without recording a permission decision in the profile.</summary>
    private static void OnPermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs args)
    {
        args.State = CoreWebView2PermissionState.Deny;
        args.SavesInProfile = false;
        args.Handled = true;
    }

    /// <summary>Keeps saving and exporting in the native workspace.</summary>
    private static void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs args) =>
        args.Cancel = true;

    /// <summary>Accepts only bounded plain-text error reports from the preview shell.</summary>
    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (!allowScriptReports || scriptReports >= MaximumScriptReports || args.Source != shellAddress ||
            args.WebMessageAsJson is not { Length: > 0 and <= 4096 } json)
        {
            return;
        }

        try
        {
            using var payload = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 3 });
            var report = payload.RootElement;
            if (report.ValueKind != JsonValueKind.Object ||
                !report.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String ||
                kind.GetString() != "briareusScriptError" || !report.TryGetProperty("message", out var text) ||
                text.ValueKind != JsonValueKind.String || text.GetString() is not { Length: > 0 and <= 500 } message)
            {
                return;
            }

            scriptReports++;
            var line = ReadLocation(report, "line");
            var column = ReadLocation(report, "column");
            ScriptError?.Invoke(line > 0 ? $"{message} (line {line}, column {column})" : message);
        }
        catch (JsonException)
        {
            // The preview's renderer can only submit a well-formed diagnostic message.
        }
    }

    /// <summary>Reads a positive editor location from the bounded diagnostic payload.</summary>
    private static int ReadLocation(JsonElement report, string name) =>
        report.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out var number) && number > 0 ? number : 0;

    /// <summary>Serves the host's in-memory shell and blocks requests for other documents and external assets.</summary>
    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        var address = args.Request.Uri;
        var current = browser ?? (CoreWebView2)sender!;

        if (args.ResourceContext == CoreWebView2WebResourceContext.Document && address == shellAddress &&
            args.Request.Method == "GET" && shellContent is { } bytes)
        {
            args.Response = current.Environment.CreateWebResourceResponse(new MemoryStream(bytes, writable: false), 200, "OK",
                "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff");
            return;
        }

        var allowed = args.ResourceContext switch
        {
            CoreWebView2WebResourceContext.Document => address is BlankAddress or PreviewFrameAddress,
            CoreWebView2WebResourceContext.Image => address.StartsWith("data:", StringComparison.OrdinalIgnoreCase),
            CoreWebView2WebResourceContext.Stylesheet => address.StartsWith("data:text/css;", StringComparison.OrdinalIgnoreCase),
            _ => false
        };

        if (!allowed)
        {
            args.Response = current.Environment.CreateWebResourceResponse(Stream.Null, 403, "Forbidden", "");
        }
    }

    /// <summary>Reports a renderer or browser exit while keeping the native source editors available.</summary>
    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs args)
    {
        if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            browserExited = true;
            PreviewFailed?.Invoke("The preview browser stopped. Restart Briareus to reopen the preview.");
        }
        else if (args.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or
                 CoreWebView2ProcessFailedKind.FrameRenderProcessExited)
        {
            PreviewFailed?.Invoke("The preview renderer stopped. Select Run to recreate the preview.");
        }
    }
}
