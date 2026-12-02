using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Briareus.Tools.DevUi;

/// <summary>Hosts the issued loopback DevUI URL with a private browser profile.</summary>
internal sealed class DevUiBrowser : IDisposable
{
    private readonly Uri address;
    private readonly string token;
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CoreWebView2Environment? environment;
    private bool disposed;

    /// <summary>Initializes a browser limited to the issued HTTP origin.</summary>
    internal DevUiBrowser(Uri address, string token)
    {
        this.address = address;
        this.token = token;
        Control = new WebView2
        {
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x12, 0x19, 0x22)
        };
        System.Windows.Automation.AutomationProperties.SetName(Control, "Microsoft DevUI chat");
        System.Windows.Automation.AutomationProperties.SetAutomationId(Control, "AgentDiagnosticsBrowser");
    }

    /// <summary>Gets the embedded browser for the chat pane.</summary>
    internal WebView2 Control { get; }

    /// <summary>Creates an in-private browser, confines it to its companion, and loads the chat page.</summary>
    internal async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!Path.IsPathFullyQualified(localData))
        {
            throw new IOException("Windows local application data is unavailable.");
        }

        var folder = Path.Combine(localData, "Briareus", "WebView2", "AgentDiagnostics");
        environment = await CoreWebView2Environment.CreateAsync(userDataFolder: folder);
        cancellationToken.ThrowIfCancellationRequested();
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = true;
        await Control.EnsureCoreWebView2Async(environment, options);
        cancellationToken.ThrowIfCancellationRequested();
        var browser = Control.CoreWebView2;
        browser.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark;
        browser.Settings.AreHostObjectsAllowed = false;
        browser.Settings.AreDevToolsEnabled = false;
        browser.Settings.AreDefaultContextMenusEnabled = false;
        browser.Settings.IsPasswordAutosaveEnabled = false;
        browser.Settings.IsGeneralAutofillEnabled = false;
        browser.Settings.IsWebMessageEnabled = false;
        browser.NavigationStarting += (_, args) => args.Cancel = !Allows(args.Uri);
        browser.FrameNavigationStarting += (_, args) => args.Cancel = !Allows(args.Uri);
        browser.NewWindowRequested += (_, args) => args.Handled = true;
        browser.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
        browser.DownloadStarting += (_, args) => args.Cancel = true;
        browser.NavigationCompleted += OnNavigationCompleted;
        browser.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.All);
        browser.WebResourceRequested += OnResourceRequested;
        await browser.AddScriptToExecuteOnDocumentCreatedAsync(ThemeScript());
        cancellationToken.ThrowIfCancellationRequested();
        browser.Navigate(address.AbsoluteUri);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
    }

    /// <summary>Refreshes the visible page with the current Briareus and Windows accessibility colors.</summary>
    internal async Task ApplyThemeAsync()
    {
        if (!disposed && ready.Task.IsCompletedSuccessfully && Control.CoreWebView2 is { } browser)
        {
            try
            {
                await browser.ExecuteScriptAsync(ThemeScript());
            }
            catch (InvalidOperationException)
            {
                // The embedded profile may be closing while Windows updates its appearance.
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                // WebView2 can lose its renderer during a system display change.
            }
        }
    }

    /// <summary>Releases browser resources before the companion stops.</summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        if (Control.CoreWebView2 is { } browser)
        {
            browser.WebResourceRequested -= OnResourceRequested;
            browser.NavigationCompleted -= OnNavigationCompleted;
        }
        Control.Dispose();
    }

    /// <summary>Allows the exact companion origin and authenticates only those requests.</summary>
    private void OnResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        if (Allows(args.Request.Uri))
        {
            args.Request.Headers.SetHeader("X-Briareus-Session", token);
            return;
        }

        args.Response = environment!.CreateWebResourceResponse(Stream.Null, 403, "Forbidden", "");
    }

    /// <summary>Matches the issued scheme, host, and port as one origin.</summary>
    private bool Allows(string? source) => Uri.TryCreate(source, UriKind.Absolute, out var requested) &&
        requested.Scheme == address.Scheme && requested.Host == address.Host && requested.Port == address.Port &&
        requested.UserInfo.Length == 0;

    /// <summary>Completes startup only after WebView2 loads the local page successfully.</summary>
    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (args.IsSuccess && args.HttpStatusCode is >= 200 and < 400)
        {
            ready.TrySetResult();
        }
        else
        {
            ready.TrySetException(new IOException("The local DevUI page could not be loaded."));
        }
    }

    /// <summary>Builds script containing only host-supplied theme colors.</summary>
    private static string ThemeScript()
    {
        var contrast = SystemParameters.HighContrast;
        var background = BrushHex("AppBackgroundBrush", contrast ? SystemColors.WindowColor : Color.FromRgb(16, 21, 28));
        var panel = BrushHex("PanelBackgroundBrush", contrast ? SystemColors.WindowColor : Color.FromRgb(23, 31, 41));
        var text = BrushHex("PrimaryTextBrush", contrast ? SystemColors.WindowTextColor : Color.FromRgb(238, 244, 251));
        var accent = BrushHex("AccentBrush", contrast ? SystemColors.HighlightColor : Color.FromRgb(131, 216, 200));
        var accentText = BrushHex("AccentForegroundBrush", contrast ? SystemColors.HighlightTextColor : Color.FromRgb(13, 38, 35));
        var border = BrushHex("BorderBrush", contrast ? SystemColors.WindowTextColor : Color.FromRgb(64, 81, 104));

        var css = $$"""
            html:root {
                --briareus-background: {{background}};
                --briareus-text: {{text}};
                --background: {{background}} !important;
                --foreground: {{text}} !important;
                --card: {{panel}} !important;
                --card-foreground: {{text}} !important;
                --popover: {{panel}} !important;
                --popover-foreground: {{text}} !important;
                --primary: {{accent}} !important;
                --primary-foreground: {{accentText}} !important;
                --border: {{border}} !important;
                --ring: {{accent}} !important;
                background-color: var(--briareus-background);
                color: var(--briareus-text);
            }
            body { background-color: var(--briareus-background); color: var(--briareus-text); font-family: 'Segoe UI', sans-serif; }
            :focus-visible { outline: 2px solid {{accent}}; outline-offset: 2px; }
            """;
        var value = JsonSerializer.Serialize(css);
        return $$"""
            (() => {
                const applyTheme = () => {
                    if (!document.head) return;
                    let sheet = document.getElementById('briareus-theme');
                    if (!sheet) {
                        sheet = document.createElement('style');
                        sheet.id = 'briareus-theme';
                        document.head.append(sheet);
                    }
                    sheet.textContent = {{value}};
                };
                if (document.head) applyTheme();
                else document.addEventListener('DOMContentLoaded', applyTheme, { once: true });
            })();
            """;
    }

    /// <summary>Converts a trusted shell brush to an opaque CSS color.</summary>
    private static string BrushHex(string key, Color fallback)
    {
        var color = Application.Current?.TryFindResource(key) is SolidColorBrush brush ? brush.Color : fallback;
        return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }
}
