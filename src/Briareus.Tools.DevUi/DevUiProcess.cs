using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Briareus.Tools.DevUi;

/// <summary>Owns one private DevUI companion process and its loopback session.</summary>
internal sealed class DevUiProcess : IAsyncDisposable
{
    private const string ReadyPrefix = "BRIAREUS_DEVUI_URL=";
    private const string ErrorPrefix = "BRIAREUS_DEVUI_ERROR=";
    private readonly Process process;
    private readonly Task standardError;
    private Task? standardOutput;
    private int disposed;

    /// <summary>Retains the process, private token, and its diagnostic pipe.</summary>
    private DevUiProcess(Process process, string token)
    {
        this.process = process;
        Token = token;
        standardError = DrainAsync(process.StandardError);
    }

    /// <summary>Gets the initially advertised local page.</summary>
    internal Uri? Address { get; private set; }

    /// <summary>Gets the private per-process token for access from the embedded view.</summary>
    internal string Token { get; }

    /// <summary>Starts the packaged companion and delivers its configuration over stdin.</summary>
    internal static async Task<DevUiProcess> StartAsync(DevUiProfile profile, string? apiKey,
        CancellationToken cancellationToken)
    {
        profile.Validate();
        var pluginDirectory = Path.GetDirectoryName(typeof(DevUiProcess).Assembly.Location)!;
        var executable = Path.Combine(pluginDirectory, "Host", "Briareus.DevUi.Host.exe");
        if (!File.Exists(executable))
        {
            throw new FileNotFoundException("The installed Agent Diagnostics package is missing the DevUI companion.");
        }

        var config = new ProcessStartInfo(executable)
        {
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        // The dedicated companion chooses its own binding and uses only the pipe for its session token.
        config.Environment.Remove("ASPNETCORE_URLS");
        config.Environment.Remove("ASPNETCORE_HTTP_PORTS");
        config.Environment.Remove("ASPNETCORE_HTTPS_PORTS");
        config.Environment.Remove("DEVUI_AUTH_TOKEN");

        cancellationToken.ThrowIfCancellationRequested();
        var process = Process.Start(config) ?? throw new IOException("The DevUI companion could not be started.");
        var run = new DevUiProcess(process, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(35));
            var startup = profile.CreateStartupMessage(run.Token, apiKey);
            await process.StandardInput.WriteLineAsync(startup.AsMemory(), deadline.Token).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(deadline.Token).ConfigureAwait(false);
            run.Address = await ReadAddressAsync(process.StandardOutput, deadline.Token).ConfigureAwait(false);
            run.standardOutput = DrainAsync(process.StandardOutput);
            return run;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await run.DisposeAsync().ConfigureAwait(false);
            throw new TimeoutException("Agent Diagnostics did not start within 35 seconds.");
        }
        catch
        {
            await run.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Stops the companion through EOF and terminates its process tree if needed.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        try
        {
            try
            {
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // A companion that exited first may have already closed its side of the pipe.
            }
            if (!process.HasExited)
            {
                try
                {
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }

                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                }
            }

            await Task.WhenAll(standardError, standardOutput ?? Task.CompletedTask)
                .WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or
            System.ComponentModel.Win32Exception or TimeoutException)
        {
            System.Diagnostics.Debug.WriteLine("Agent Diagnostics could not finish closing its process pipes.");
        }
        finally
        {
            process.Dispose();
        }
    }

    /// <summary>Reads the ready message and accepts only the dedicated IPv4 loopback route.</summary>
    private static async Task<Uri> ReadAddressAsync(StreamReader input, CancellationToken cancellationToken)
    {
        while (await input.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (line.StartsWith(ErrorPrefix, StringComparison.Ordinal) &&
                line.Length > ErrorPrefix.Length && line.Length <= 512 && !line.Any(char.IsControl))
            {
                throw new IOException(line[ErrorPrefix.Length..]);
            }

            if (line.StartsWith(ReadyPrefix, StringComparison.Ordinal))
            {
                if (line.Length <= 160 && Uri.TryCreate(line[ReadyPrefix.Length..], UriKind.Absolute, out var address) &&
                    address.Scheme == "http" && address.Host == "127.0.0.1" && !address.IsDefaultPort &&
                    address.UserInfo.Length == 0 && address.Query.Length == 0 && address.Fragment.Length == 0 &&
                    address.AbsolutePath is "/devui" or "/devui/")
                {
                    return address;
                }

                throw new IOException("The companion returned an invalid local address.");
            }
        }

        throw new IOException("The DevUI companion exited before it was ready. Check the .NET 11 ASP.NET Core Runtime and the selected connection settings.");
    }

    /// <summary>Drains child diagnostics without exposing or storing their content.</summary>
    private static async Task DrainAsync(StreamReader stream)
    {
        try
        {
            var buffer = new char[1024];
            while (await stream.ReadAsync(buffer.AsMemory()).ConfigureAwait(false) > 0)
            {
            }
        }
        catch (Exception exception) when (exception is ObjectDisposedException or IOException)
        {
            System.Diagnostics.Debug.WriteLine("Agent Diagnostics closed a companion process stream.");
        }
    }
}
