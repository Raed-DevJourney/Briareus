using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Briareus.Tools.NetworkMonitor;

/// <summary>Reads IPv4 addresses and hardware addresses already present in the Windows neighbor cache.</summary>
internal static class WindowsNeighborCache
{
    private const int MaximumEntries = 512;
    private static readonly TimeSpan CacheTimeout = TimeSpan.FromSeconds(3);

    /// <summary>Lists the local ARP cache using the system executable in read-only display mode.</summary>
    internal static async Task<IReadOnlyList<NetworkNeighbor>> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        var systemFolder = Environment.SystemDirectory;
        if (!Path.IsPathFullyQualified(systemFolder))
        {
            throw new IOException("Could not locate the Windows neighbor cache reader.");
        }

        var command = new ProcessStartInfo
        {
            FileName = Path.Combine(systemFolder, "arp.exe"),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        command.ArgumentList.Add("-a");

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(CacheTimeout);
        using var process = StartReader(command);
        try
        {
            var output = ReadOutputAsync(process.StandardOutput, deadline.Token);
            var errors = process.StandardError.ReadToEndAsync(deadline.Token);
            await Task.WhenAll(output, errors, process.WaitForExitAsync(deadline.Token)).ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                throw new IOException("Windows could not read its IPv4 neighbor cache.");
            }

            return await output.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IOException("The Windows neighbor cache did not respond in time.");
        }
        finally
        {
            StopReader(process);
        }
    }

    /// <summary>Starts only the fixed system process used to read the cache.</summary>
    private static Process StartReader(ProcessStartInfo command)
    {
        try
        {
            return Process.Start(command) ?? throw new IOException("Could not open the Windows neighbor cache reader.");
        }
        catch (Win32Exception exception)
        {
            throw new IOException("Could not open the Windows neighbor cache reader.", exception);
        }
    }

    /// <summary>Reads only a bounded inventory of unique cache entries.</summary>
    private static async Task<IReadOnlyList<NetworkNeighbor>> ReadOutputAsync(StreamReader reader,
        CancellationToken cancellationToken)
    {
        var neighbors = new HashSet<NetworkNeighbor>();
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (neighbors.Count < MaximumEntries && ParseLine(line) is { } neighbor)
            {
                neighbors.Add(neighbor);
            }
        }

        return neighbors.OrderBy(neighbor => neighbor.Address, StringComparer.Ordinal)
            .ThenBy(neighbor => neighbor.MacAddress, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Recognizes an IPv4 host and a unicast Ethernet address without depending on localized headings.</summary>
    internal static NetworkNeighbor? ParseLine(string line)
    {
        var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !IPAddress.TryParse(parts[0], out var address) ||
            address.AddressFamily != AddressFamily.InterNetwork || !NetworkTelemetry.IsUnicast(address) ||
            IPAddress.IsLoopback(address) || !PhysicalAddress.TryParse(parts[1], out var mac))
        {
            return null;
        }

        var hardware = mac.GetAddressBytes();
        if (hardware.Length != 6 || (hardware[0] & 1) != 0 || hardware.All(value => value == 0))
        {
            return null;
        }

        var identity = string.Join(":", hardware.Select(value => value.ToString("X2", CultureInfo.InvariantCulture)));
        return new NetworkNeighbor(address.ToString(), identity);
    }

    /// <summary>Stops the cache reader if it is still running after a timeout or cancellation.</summary>
    private static void StopReader(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            // The reader can exit between the status check and the request to stop it.
        }
    }
}
