using System.Net;
using System.Net.Sockets;
using System.Text;
using FlaUI.Core.AutomationElements;
using Xunit;
using static Briareus.UiTests.DesktopTestWindow;

namespace Briareus.UiTests;

/// <summary>Exercises the three specification-based workspaces in the published application.</summary>
[Collection("Briareus desktop")]
public sealed class ToolSuiteWorkflowTests
{
    /// <summary>Runs a known SHA-256 vector in the native workspace.</summary>
    [DesktopFact]
    public void Cryptography_HashesText()
    {
        const string expected = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
        WithApp((window, _) =>
        {
            SelectTool(window, "Hashing & Encryption");
            Find(window, "CryptographyHashInput").Patterns.Value.Pattern.SetValue("abc");
            Find(window, "CryptographyHashRun").AsButton().Invoke();
            var digest = Find(window, "CryptographyDigest").Patterns.Value.Pattern;
            WaitFor(() => digest.Value.Value.Contains(expected, StringComparison.OrdinalIgnoreCase),
                "SHA-256 digest matched the known test vector");
        });
    }

    /// <summary>Opens a new painting and verifies navigation into each specialized workspace.</summary>
    [DesktopFact]
    public void ImageStudio_OpensTheSpecializedWorkspaces()
    {
        WithApp((window, _) =>
        {
            SelectTool(window, "Image Studio");
            Assert.True(Find(window, "ImageStudioNewCanvas").IsEnabled);
            Find(window, "ImageStudioSvgTab").AsTabItem().Select();
            Assert.True(Find(window, "ImageStudioPreviewSvg").IsEnabled);
            Assert.Contains("<svg", Find(window, "ImageStudioSvgCode").Patterns.Value.Pattern.Value.Value);
            Find(window, "ImageStudioIconsTab").AsTabItem().Select();
            Assert.True(Find(window, "ImageStudioIconsTab").AsTabItem().IsSelected);
            Find(window, "ImageStudioBatchTab").AsTabItem().Select();
            Assert.True(Find(window, "ImageStudioBatchTab").AsTabItem().IsSelected);
        });
    }

    /// <summary>Sends an explicit request from the UI and inspects the loopback response.</summary>
    [DesktopFact]
    public void ApiClient_SendsAndDisplaysALoopbackResponse()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var response = ServeStatusAsync(listener, timeout.Token);
        try
        {
            WithApp((window, _) =>
            {
                SelectTool(window, "API Client");
                Find(window, "ApiClientUrl").Patterns.Value.Pattern.SetValue($"http://127.0.0.1:{port}/status");
                Find(window, "ApiClientSend").AsButton().Invoke();
                var body = Find(window, "ApiClientResponseBody").Patterns.Value.Pattern;
                WaitFor(() => body.Value.Value.Contains("loopback-ready", StringComparison.Ordinal),
                    "The JSON response appeared in the API Client");
            });
            Assert.StartsWith("GET /status HTTP/1.1", response.GetAwaiter().GetResult());
        }
        finally
        {
            timeout.Cancel();
            listener.Stop();
        }
    }

    /// <summary>Selects a tool through the normal desktop navigation.</summary>
    private static void SelectTool(Window window, string name) =>
        Assert.Single(Find(window, "InstalledTools").AsListBox().Items, item => item.Name == name).Select();

    /// <summary>Returns one JSON response from a local TCP server without external network access.</summary>
    private static async Task<string> ServeStatusAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        using var client = await listener.AcceptTcpClientAsync(cancellationToken);
        await using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var request = await reader.ReadLineAsync(cancellationToken) ?? string.Empty;
        while (await reader.ReadLineAsync(cancellationToken) is { Length: > 0 })
        {
        }

        const string body = """{"status":"loopback-ready"}""";
        var payload = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}");
        await stream.WriteAsync(payload, cancellationToken);
        return request;
    }
}
