using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;

namespace Briareus.Tools.NetworkMonitor;

/// <summary>Receives bounded UDP Syslog messages from the explicitly registered devices.</summary>
internal sealed class NetworkSyslogReceiver : IDisposable
{
    private const int MaximumDatagramBytes = 4096;
    private static readonly string[] Severities =
        ["Emergency", "Alert", "Critical", "Error", "Warning", "Notice", "Informational", "Debug"];

    private readonly UdpClient client;
    private readonly CancellationTokenSource stopping = new();
    private readonly Channel<NetworkMonitorEvent> events = Channel.CreateBounded<NetworkMonitorEvent>(
        new BoundedChannelOptions(128) { FullMode = BoundedChannelFullMode.DropOldest, SingleWriter = true, SingleReader = true });
    private HashSet<IPAddress> approved = [];
    private bool disposed;

    /// <summary>Binds only the selected local address and starts receiving approved datagrams.</summary>
    internal NetworkSyslogReceiver(IPAddress localAddress, int port, IEnumerable<NetworkTarget> targets)
    {
        UpdateSources(targets);
        client = new UdpClient(localAddress.AddressFamily);
        try
        {
            client.ExclusiveAddressUse = true;
            client.Client.Bind(new IPEndPoint(localAddress, port));
        }
        catch
        {
            client.Dispose();
            stopping.Dispose();
            throw;
        }

        _ = ReceiveAsync(stopping.Token);
    }

    /// <summary>Gets the actual local endpoint bound by the listener.</summary>
    internal IPEndPoint LocalEndpoint => (IPEndPoint)client.Client.LocalEndPoint!;

    /// <summary>Publishes the current enabled address allowlist for the listener thread.</summary>
    internal void UpdateSources(IEnumerable<NetworkTarget> targets)
    {
        var addresses = new HashSet<IPAddress>();
        foreach (var target in targets)
        {
            if (target.Enabled && IPAddress.TryParse(target.Host, out var address))
            {
                addresses.Add(Normalize(address));
            }
        }

        Volatile.Write(ref approved, addresses);
    }

    /// <summary>Returns a batch of events for the dashboard without dequeuing on its UI thread mid-write.</summary>
    internal IReadOnlyList<NetworkMonitorEvent> Drain()
    {
        var drained = new List<NetworkMonitorEvent>();
        while (drained.Count < 128 && events.Reader.TryRead(out var entry))
        {
            drained.Add(entry);
        }

        return drained;
    }

    /// <summary>Closes the listener and any pending receive.</summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        stopping.Cancel();
        client.Dispose();
        stopping.Dispose();
    }

    /// <summary>Interprets the Syslog priority and retains readable, bounded message text.</summary>
    internal static NetworkMonitorEvent? ParseDatagram(ReadOnlySpan<byte> buffer, IPAddress remoteAddress, DateTimeOffset received)
    {
        if (buffer.Length is < 4 or > MaximumDatagramBytes || buffer[0] != (byte)'<')
        {
            return null;
        }

        var terminator = buffer[..Math.Min(buffer.Length, 5)].IndexOf((byte)'>');
        if (terminator < 2 || !int.TryParse(buffer[1..terminator], NumberStyles.None, CultureInfo.InvariantCulture, out var priority) ||
            priority is < 0 or > 191)
        {
            return null;
        }

        var text = Encoding.UTF8.GetString(buffer[(terminator + 1)..]);
        var sanitized = string.Concat(text.Select(character => char.IsControl(character) && character is not ('\n' or '\t')
            ? ' ' : character)).Trim();
        return sanitized.Length == 0 ? null
            : new NetworkMonitorEvent(received, $"{Normalize(remoteAddress)} · {Severities[priority % 8]}", sanitized);
    }

    /// <summary>Receives events outside the dispatcher and discards messages from unregistered senders.</summary>
    private async Task ReceiveAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var packet = await client.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                var remote = Normalize(packet.RemoteEndPoint.Address);
                if ((IPAddress.IsLoopback(remote) || Volatile.Read(ref approved).Contains(remote)) &&
                    ParseDatagram(packet.Buffer, remote, DateTimeOffset.UtcNow) is { } entry)
                {
                    events.Writer.TryWrite(entry);
                }
            }
        }
        catch (Exception exception) when (cancellationToken.IsCancellationRequested &&
            exception is OperationCanceledException or ObjectDisposedException or SocketException)
        {
        }
        catch (SocketException exception)
        {
            events.Writer.TryWrite(new NetworkMonitorEvent(DateTimeOffset.UtcNow, "Syslog listener", exception.Message));
        }
    }

    /// <summary>Matches mapped IPv4 addresses against their IPv4 allowlist entries.</summary>
    private static IPAddress Normalize(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}
