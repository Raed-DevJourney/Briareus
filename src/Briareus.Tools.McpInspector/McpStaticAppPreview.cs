using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Briareus.Tools.McpInspector;

/// <summary>Displays inert MCP App markup inside a WebView2 document with no network or host bridge.</summary>
internal sealed class McpStaticAppPreview : IDisposable
{
    private const string ContentPolicy = "default-src 'none'; style-src 'unsafe-inline'; img-src data:; " +
        "base-uri 'none'; form-action 'none'; object-src 'none'; connect-src 'none'";
    private bool allowPreviewNavigation;

    /// <summary>Gets the browser control placed in the preview pane.</summary>
    internal WebView2 Surface { get; } = new();

    /// <summary>Initializes a private, local browser profile and attaches restrictions before navigation.</summary>
    internal async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(root, "Briareus", "WebView2", "McpPreview"));
        cancellationToken.ThrowIfCancellationRequested();
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = true;
        await Surface.EnsureCoreWebView2Async(environment, options);
        cancellationToken.ThrowIfCancellationRequested();

        var browser = Surface.CoreWebView2;
        browser.Settings.AreHostObjectsAllowed = false;
        browser.Settings.IsWebMessageEnabled = false;
        browser.Settings.IsScriptEnabled = false;
        browser.Settings.AreDefaultContextMenusEnabled = false;
        browser.Settings.AreDevToolsEnabled = false;
        browser.Settings.AreBrowserAcceleratorKeysEnabled = false;
        browser.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.All);
        browser.WebResourceRequested += BlockResource;
        browser.NavigationStarting += OnNavigationStarting;
        browser.FrameNavigationStarting += OnFrameNavigationStarting;
        browser.NewWindowRequested += BlockNewWindow;
        browser.DownloadStarting += BlockDownload;
        browser.PermissionRequested += DenyPermission;
    }

    /// <summary>Displays a newly constructed, isolated document with colors from current WPF resources.</summary>
    internal void Show(string html, FrameworkElement host)
    {
        var background = ReadColor(host, "EditorBackgroundBrush", Colors.White);
        var text = ReadColor(host, "PrimaryTextBrush", Colors.Black);
        var accent = ReadColor(host, "AccentBrush", Colors.DarkCyan);
        allowPreviewNavigation = true;
        Surface.NavigateToString(BuildDocument(html, background, text, accent));
    }

    /// <summary>Creates a sandboxed document, encoding resource HTML as a single attribute value.</summary>
    internal static string BuildDocument(string html, string background, string text, string accent)
    {
        var inner = $$"""
            <meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="{{ContentPolicy}}">
            <style>:root{--color-background-primary:{{background}};--color-text-primary:{{text}};
            --color-text-info:{{accent}}} html{background:var(--color-background-primary);color:var(--color-text-primary);font:14px system-ui}</style>
            {{html}}
            """;
        return $$"""
            <!doctype html><html><head><meta charset="utf-8">
            <style>html,body,iframe{box-sizing:border-box;margin:0;width:100%;height:100%;border:0;background:{{background}}}</style>
            </head><body><iframe title="Static app preview" sandbox srcdoc="{{WebUtility.HtmlEncode(inner)}}"></iframe></body></html>
            """;
    }

    /// <summary>Releases the private browser controller and profile.</summary>
    public void Dispose() => Surface.Dispose();

    /// <summary>Allows only the host's one-shot in-memory preview navigation.</summary>
    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args)
    {
        args.Cancel = !allowPreviewNavigation || args.Uri != "about:blank";
        allowPreviewNavigation = false;
    }

    /// <summary>Allows the local sandbox document to load inside its container.</summary>
    private static void OnFrameNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args) =>
        args.Cancel = args.Uri != "about:srcdoc";

    /// <summary>Blocks all resource loads handled by the network stack.</summary>
    private static void BlockResource(object? sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        if (sender is CoreWebView2 browser)
        {
            args.Response = browser.Environment.CreateWebResourceResponse(null, 403, "Blocked by preview", "");
        }
    }

    /// <summary>Blocks attempts to open a browser or popup.</summary>
    private static void BlockNewWindow(object? sender, CoreWebView2NewWindowRequestedEventArgs args) => args.Handled = true;

    /// <summary>Stops any attempted download before it can write to disk.</summary>
    private static void BlockDownload(object? sender, CoreWebView2DownloadStartingEventArgs args) => args.Cancel = true;

    /// <summary>Denies permission requests initiated by displayed markup.</summary>
    private static void DenyPermission(object? sender, CoreWebView2PermissionRequestedEventArgs args) =>
        args.State = CoreWebView2PermissionState.Deny;

    /// <summary>Formats a WPF theme color as a fixed hexadecimal CSS token.</summary>
    private static string ReadColor(FrameworkElement host, string key, Color fallback)
    {
        var color = (host.TryFindResource(key) as SolidColorBrush)?.Color ?? fallback;
        return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }
}
