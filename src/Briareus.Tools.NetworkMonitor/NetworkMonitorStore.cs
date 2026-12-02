using System.IO;
using System.Text.Json;

namespace Briareus.Tools.NetworkMonitor;

/// <summary>Loads and atomically replaces the local monitoring workspace.</summary>
internal sealed class NetworkMonitorStore
{
    private const long MaximumFileBytes = 64 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim writeGate = new(1);
    private readonly string directory;
    private readonly string path;

    /// <summary>Uses the Windows application data folder or an explicit directory for an isolated workspace.</summary>
    internal NetworkMonitorStore(string? directory = null)
    {
        if (directory is null)
        {
            var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localData))
            {
                throw new IOException("Windows application data is unavailable for Network Monitor.");
            }

            directory = Path.Combine(localData, "Briareus", "NetworkMonitor");
        }

        this.directory = Path.GetFullPath(directory);
        path = Path.Combine(this.directory, "workspace.json");
    }

    /// <summary>Loads supported workspace data or returns null when no local workspace has been written.</summary>
    internal async Task<NetworkMonitorData?> LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                32 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (input.Length > MaximumFileBytes)
            {
                throw new InvalidDataException("The saved monitoring workspace exceeds its storage limit.");
            }

            var data = await JsonSerializer.DeserializeAsync<NetworkMonitorData>(input, JsonOptions, cancellationToken)
                .ConfigureAwait(false) ?? throw new InvalidDataException("The saved monitoring workspace is empty.");
            data.EnsureSupported();
            return data;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The saved monitoring workspace contains invalid JSON.", exception);
        }
    }

    /// <summary>Serializes one immutable snapshot into a sibling file before replacing the workspace.</summary>
    internal async Task SaveAsync(NetworkMonitorData data, CancellationToken cancellationToken = default)
    {
        data.EnsureSupported();
        await writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var temporary = Path.Combine(directory, $"workspace-{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            Directory.CreateDirectory(directory);
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             32 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                created = true;
                await JsonSerializer.SerializeAsync(output, data, JsonOptions, cancellationToken).ConfigureAwait(false);
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                if (output.Length > MaximumFileBytes)
                {
                    throw new InvalidDataException("The monitoring workspace exceeds its storage limit.");
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
            created = false;
        }
        finally
        {
            if (created)
            {
                RemoveTemporaryFile(temporary);
            }

            writeGate.Release();
        }
    }

    /// <summary>Cleans up a failed or cancelled write without masking its failure.</summary>
    private static void RemoveTemporaryFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // If cleanup also fails, the original write error is more useful to the caller.
        }
    }
}
