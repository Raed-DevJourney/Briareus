using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Channels;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Briareus.Tools.McpInspector;

/// <summary>Runs the explicitly selected MCP executable directly and connects its stdio to the MCP SDK.</summary>
internal sealed class McpInspectorProcessTransport(McpInspectorTarget target, McpInspectorTransportTrace trace)
    : IClientTransport
{
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(2);
    private const int MaximumErrorLineCharacters = 16 * 1024;

    /// <summary>Gets the name shown in SDK diagnostics.</summary>
    public string Name => "Local stdio";

    /// <summary>Starts the configured process and returns an SDK transport that owns it.</summary>
    public async Task<ITransport> ConnectAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var process = new Process { StartInfo = CreateStartInfo(target) };
        var started = false;
        try
        {
            started = process.Start();
            if (!started)
            {
                throw new IOException("The MCP server process could not be started.");
            }

            var stdout = new CapturedStandardOutput(process.StandardOutput.BaseStream, trace);
            var streamTransport = new StreamClientTransport(process.StandardInput.BaseStream, stdout, trace);
            var connection = await streamTransport.ConnectAsync(cancellationToken).ConfigureAwait(false);
            return new ProcessConnection(process, connection, trace);
        }
        catch
        {
            if (started)
            {
                await StopProcessAsync(process, trace).ConfigureAwait(false);
            }

            process.Dispose();
            throw;
        }
    }

    /// <summary>Configures a direct process start with literal arguments and an allowlisted environment.</summary>
    private static ProcessStartInfo CreateStartInfo(McpInspectorTarget target)
    {
        if (!Path.IsPathFullyQualified(target.Address) ||
            !Path.GetExtension(target.Address).Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(target.Address))
        {
            throw new ArgumentException("Select an existing Windows .exe file using its full path.");
        }

        var executable = Path.GetFullPath(target.Address);
        var workingDirectory = string.IsNullOrWhiteSpace(target.WorkingDirectory)
            ? Path.GetDirectoryName(executable)!
            : target.WorkingDirectory;
        if (!Path.IsPathFullyQualified(workingDirectory) || !Directory.Exists(workingDirectory))
        {
            throw new ArgumentException("Enter an existing working directory using its full path.");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = Path.GetFullPath(workingDirectory),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8
        };

        foreach (var argument in target.Arguments)
        {
            if (argument.Contains('\0'))
            {
                throw new ArgumentException("Process arguments cannot contain a null character.");
            }

            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment.Clear();
        foreach (var (key, value) in StdioClientTransportOptions.GetDefaultEnvironmentVariables())
        {
            startInfo.Environment[key] = value;
        }

        foreach (var (key, value) in target.Environment)
        {
            if (key.Length == 0 || key.Contains('=') || key.Contains('\0') || value.Contains('\0'))
            {
                throw new ArgumentException("Process environment entries must have valid names and values.");
            }

            startInfo.Environment[key] = value;
        }

        return startInfo;
    }

    /// <summary>Closes the input pipe and kills the process tree if the server exceeds its exit grace period.</summary>
    private static async Task StopProcessAsync(Process process, McpInspectorTransportTrace trace)
    {
        try
        {
            if (!process.HasExited)
            {
                process.StandardInput.Close();
                using var timeout = new CancellationTokenSource(ShutdownTimeout);
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    using var timeout = new CancellationTokenSource(ShutdownTimeout);
                    await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                }
            }
            catch (Exception stopFailure) when (stopFailure is System.ComponentModel.Win32Exception or
                InvalidOperationException or OperationCanceledException)
            {
                trace.Record("Diagnostic", "The MCP process did not exit within its shutdown grace period.");
            }
        }
    }

    /// <summary>Drains the diagnostic pipe independently without allocating for unbounded individual lines.</summary>
    private static async Task CaptureStandardErrorAsync(StreamReader reader, McpInspectorTransportTrace trace,
        CancellationToken cancellationToken)
    {
        var buffer = new char[2048];
        var line = new StringBuilder();
        var truncated = false;
        try
        {
            int count;
            while ((count = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) != 0)
            {
                for (var index = 0; index < count; index++)
                {
                    var character = buffer[index];
                    if (character == '\n')
                    {
                        WriteErrorLine(trace, line, truncated);
                        line.Clear();
                        truncated = false;
                    }
                    else if (line.Length < MaximumErrorLineCharacters)
                    {
                        line.Append(character);
                    }
                    else
                    {
                        truncated = true;
                    }
                }
            }

            if (line.Length != 0)
            {
                WriteErrorLine(trace, line, truncated);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or IOException)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                trace.Record("Diagnostic", "The MCP process diagnostic pipe closed.");
            }
        }
    }

    /// <summary>Records one bounded stderr line without adding it to the protocol stream.</summary>
    private static void WriteErrorLine(McpInspectorTransportTrace trace, StringBuilder line, bool truncated) =>
        trace.Record("stderr", line.ToString().TrimEnd('\r'), truncated ? "Capture truncated" : null);

    /// <summary>Owns the SDK wire transport, stderr reader, and process lifecycle.</summary>
    private sealed class ProcessConnection : ITransport
    {
        private readonly Process _process;
        private readonly ITransport _connection;
        private readonly McpInspectorTransportTrace _trace;
        private readonly CancellationTokenSource _stopReadingErrors = new();
        private readonly Task _errors;
        private int _disposed;

        /// <summary>Starts draining stderr as soon as the SDK protocol stream is open.</summary>
        internal ProcessConnection(Process process, ITransport connection, McpInspectorTransportTrace trace)
        {
            _process = process;
            _connection = connection;
            _trace = trace;
            _errors = Task.Run(() => CaptureStandardErrorAsync(process.StandardError, trace, _stopReadingErrors.Token));
        }

        /// <summary>Gets the SDK transport's session identifier.</summary>
        public string? SessionId => _connection.SessionId;

        /// <summary>Gets the SDK channel of parsed stdout messages.</summary>
        public ChannelReader<JsonRpcMessage> MessageReader => _connection.MessageReader;

        /// <summary>Sends a protocol message to the process through the SDK.</summary>
        public Task SendMessageAsync(JsonRpcMessage message, CancellationToken cancellationToken = default) =>
            _connection.SendMessageAsync(message, cancellationToken);

        /// <summary>Stops the process before closing its remaining pipes and transport.</summary>
        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                await StopProcessAsync(_process, _trace).ConfigureAwait(false);
                await _connection.DisposeAsync().ConfigureAwait(false);
                await _errors.WaitAsync(ShutdownTimeout).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                _trace.Record("Diagnostic", "The MCP diagnostic pipe exceeded its shutdown grace period.");
            }
            finally
            {
                await _stopReadingErrors.CancelAsync().ConfigureAwait(false);
                _process.StandardError.Dispose();
                _process.StandardOutput.Dispose();
                _stopReadingErrors.Dispose();
                _process.Dispose();
            }
        }
    }

    /// <summary>Records the original stdout lines and enforces a per-frame size limit before SDK parsing.</summary>
    private sealed class CapturedStandardOutput(Stream source, McpInspectorTransportTrace trace) : Stream
    {
        private const int MaximumFrameBytes = 4 * 1024 * 1024;
        private readonly byte[] _capture = new byte[McpInspectorTransportTrace.MaximumCapturedCharacters];
        private int _frameLength;

        /// <summary>Gets whether the underlying process pipe can be read.</summary>
        public override bool CanRead => source.CanRead;

        /// <summary>Indicates that the pipe cannot be sought.</summary>
        public override bool CanSeek => false;

        /// <summary>Indicates that this pipe cannot be written to.</summary>
        public override bool CanWrite => false;

        /// <summary>Throws because the process pipe has no length.</summary>
        public override long Length => throw new NotSupportedException();

        /// <summary>Throws because the process pipe has no seek position.</summary>
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        /// <summary>Reads available bytes and observes any completed stdout lines.</summary>
        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = source.Read(buffer, offset, count);
            if (count != 0)
            {
                ObserveRead(buffer.AsSpan(offset, read));
            }

            return read;
        }

        /// <summary>Reads available bytes without blocking the SDK message loop.</summary>
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (!buffer.IsEmpty)
            {
                ObserveRead(buffer.Span[..read]);
            }

            return read;
        }

        /// <summary>Reads available bytes for array-based callers.</summary>
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        /// <summary>Needs no flush because the process pipe is read-only.</summary>
        public override void Flush()
        {
        }

        /// <summary>Throws because the process pipe cannot be sought.</summary>
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        /// <summary>Throws because the process pipe length cannot be changed.</summary>
        public override void SetLength(long value) => throw new NotSupportedException();

        /// <summary>Throws because the process pipe is read-only.</summary>
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        /// <summary>Closes the underlying process pipe.</summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                source.Dispose();
            }

            base.Dispose(disposing);
        }

        /// <summary>Enforces the byte cap and tracks complete or partial frames.</summary>
        private void ObserveRead(ReadOnlySpan<byte> bytes)
        {
            if (bytes.IsEmpty && _frameLength != 0)
            {
                CompleteFrame("Missing terminating newline");
            }

            foreach (var value in bytes)
            {
                if (value == (byte)'\n')
                {
                    CompleteFrame();
                    continue;
                }

                if (_frameLength < _capture.Length)
                {
                    _capture[_frameLength] = value;
                }

                if (++_frameLength > MaximumFrameBytes)
                {
                    CompleteFrame("The stdout frame exceeded the 4 MiB limit");
                    throw new InvalidDataException("The MCP process sent a stdout frame larger than 4 MiB.");
                }
            }
        }

        /// <summary>Records the exact decoded line up to the capture limit and resets the frame buffer.</summary>
        private void CompleteFrame(string? details = null)
        {
            if (_frameLength > _capture.Length)
            {
                details = details is null ? "Capture truncated" : $"{details} • Capture truncated";
            }

            var line = Utf8.GetString(_capture, 0, Math.Min(_capture.Length, _frameLength)).TrimEnd('\r');
            trace.Record("Received", line, details);
            _frameLength = 0;
        }
    }
}
