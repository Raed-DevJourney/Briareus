using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Briareus.Tools.McpInspector;
using Microsoft.Web.WebView2.Core;
using Xunit;

namespace Briareus.Tests;

/// <summary>Runs the static MCP App preview in a real embedded browser placed off screen.</summary>
/// <remarks>
/// The sandboxed frame is not reachable through the document tree, so the tests judge the preview by what it paints.
/// </remarks>
public sealed class McpStaticAppPreviewTests
{
    private const int BlockPixelCount = 240 * 160;

    private const string Fixture = """
        <div style="width:240px;height:160px;background:#FF0000"></div>
        <script>document.body.insertAdjacentHTML('beforeend',
            '<div style="width:240px;height:160px;background:#0000FF"></div>')</script>
        """;

    private static readonly TimeSpan BrowserTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan PaintTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Paints styled app markup, leaves its script inert, and still refuses any later navigation.</summary>
    [WebView2Fact]
    public void ShowAsync_RendersMarkupWithoutScriptAndBlocksLaterNavigation() => RunOnStaDispatcher(async cleanup =>
    {
        var profile = Directory.CreateTempSubdirectory("BriareusPreviewTest-");
        var window = CreateOffScreenWindow();
        var preview = new McpStaticAppPreview();
        Process? browserProcess = null;

        // Registered rather than placed in a finally block: a body that times out never reaches its finally.
        cleanup.Add(() => DeleteProfile(profile, browserProcess));
        cleanup.Add(window.Close);
        cleanup.Add(preview.Dispose);
        window.Content = preview.Surface;
        window.Show();

        await preview.InitializeAsync(CancellationToken.None, profile.FullName);
        var browser = preview.Surface.CoreWebView2;
        browserProcess = Process.GetProcessById((int)browser.BrowserProcessId);

        await preview.ShowAsync(Fixture, window, CancellationToken.None);

        var painted = await WaitForMarkupBlockAsync(browser);
        Assert.True(painted.MarkupPixels >= BlockPixelCount / 2, $"The markup block was painted ({painted.MarkupPixels} pixels).");
        Assert.Equal(0, painted.ScriptPixels);

        var blocked = await NavigateAsync(browser, "https://briareus.invalid/");

        Assert.False(blocked.IsSuccess);
        Assert.Equal(CoreWebView2WebErrorStatus.OperationCanceled, blocked.WebErrorStatus);
        Assert.True((await CountBlockPixelsAsync(browser)).MarkupPixels >= BlockPixelCount / 2, "The preview stayed in place.");
    });

    /// <summary>Creates a small window far outside the visible desktop so the browser has a native host.</summary>
    private static Window CreateOffScreenWindow() => new()
    {
        Left = -6000,
        Top = -6000,
        Width = 640,
        Height = 480,
        WindowStyle = WindowStyle.None,
        ShowInTaskbar = false,
        ShowActivated = false
    };

    /// <summary>Waits for the frame to paint the markup block, returning the last count when it never appears.</summary>
    private static async Task<(int MarkupPixels, int ScriptPixels)> WaitForMarkupBlockAsync(CoreWebView2 browser)
    {
        var elapsed = Stopwatch.StartNew();

        while (true)
        {
            var counts = await CountBlockPixelsAsync(browser);
            if (counts.MarkupPixels >= BlockPixelCount / 2 || elapsed.Elapsed > PaintTimeout)
            {
                return counts;
            }

            await Task.Delay(200);
        }
    }

    /// <summary>Counts painted pixels in the markup block's red and in the blue only the fixture script could add.</summary>
    private static async Task<(int MarkupPixels, int ScriptPixels)> CountBlockPixelsAsync(CoreWebView2 browser)
    {
        var response = await browser.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", """{"format":"png"}""");
        using var parsed = JsonDocument.Parse(response);
        using var encoded = new MemoryStream(parsed.RootElement.GetProperty("data").GetBytesFromBase64());

        var frame = BitmapDecoder.Create(encoded, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        var image = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(pixels, image.PixelWidth * 4, 0);

        var markup = 0;
        var script = 0;
        for (var index = 0; index < pixels.Length; index += 4)
        {
            var (blue, green, red) = (pixels[index], pixels[index + 1], pixels[index + 2]);
            if (red > 240 && green < 16 && blue < 16)
            {
                markup++;
            }
            else if (blue > 240 && green < 16 && red < 16)
            {
                script++;
            }
        }

        return (markup, script);
    }

    /// <summary>Requests a top-level navigation and returns how the browser concluded it.</summary>
    private static async Task<CoreWebView2NavigationCompletedEventArgs> NavigateAsync(CoreWebView2 browser, string address)
    {
        var completion = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>();

        void OnCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args) => completion.TrySetResult(args);

        browser.NavigationCompleted += OnCompleted;
        try
        {
            browser.Navigate(address);
            return await completion.Task.WaitAsync(BrowserTimeout);
        }
        finally
        {
            browser.NavigationCompleted -= OnCompleted;
        }
    }

    /// <summary>Removes the temporary browser profile once the browser process has exited and released it.</summary>
    private static void DeleteProfile(DirectoryInfo profile, Process? browserProcess)
    {
        using (browserProcess)
        {
            browserProcess?.WaitForExit(BrowserTimeout);
        }

        for (var attempt = 0; attempt < 40; attempt++)
        {
            try
            {
                profile.Delete(recursive: true);
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(250);
            }
        }
    }

    /// <summary>Runs an asynchronous test body on a single-threaded apartment that pumps WPF messages.</summary>
    /// <param name="body">
    /// The test. It adds the actions that release its resources to the list it receives; they run on the same
    /// thread, last added first, whether the body passed, failed, or timed out.
    /// </param>
    private static void RunOnStaDispatcher(Func<List<Action>, Task> body)
    {
        ExceptionDispatchInfo? failure = null;
        var cleanup = new List<Action>();
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            var frame = new DispatcherFrame();

            async Task RunBodyAsync()
            {
                try
                {
                    await body(cleanup).WaitAsync(BrowserTimeout);
                }
                catch (Exception error)
                {
                    failure = ExceptionDispatchInfo.Capture(error);
                }
                finally
                {
                    frame.Continue = false;
                }
            }

            _ = RunBodyAsync();
            Dispatcher.PushFrame(frame);
            for (var index = cleanup.Count - 1; index >= 0; index--)
            {
                try
                {
                    cleanup[index]();
                }
                catch (Exception error)
                {
                    failure ??= ExceptionDispatchInfo.Capture(error);
                }
            }

            dispatcher.InvokeShutdown();
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(BrowserTimeout + BrowserTimeout), "The embedded browser test completed.");
        failure?.Throw();
    }
}
