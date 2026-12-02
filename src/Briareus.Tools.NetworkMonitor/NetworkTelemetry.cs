using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Briareus.Tools.NetworkMonitor;

/// <summary>Collects availability and local measurements for the network monitor.</summary>
internal sealed class NetworkTelemetry
{
    private static readonly TimeSpan ResolutionTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ConnectionTimeout = TimeSpan.FromSeconds(2);
    private readonly LocalNetworkSampler local = new();

    /// <summary>Checks the configured host and its optional TCP service.</summary>
    internal async Task<NetworkProbeSample> ProbeAsync(NetworkTarget target, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!target.Enabled)
        {
            throw new InvalidOperationException("Enable the device before checking its availability.");
        }

        if (target.TcpPort is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(target), "The TCP port must be between 1 and 65535.");
        }

        var address = await ResolveAddressAsync(target.Host, cancellationToken).ConfigureAwait(false);
        if (address is null)
        {
            return new NetworkProbeSample(target.Id, DateTimeOffset.UtcNow, false, null,
                target.TcpPort.HasValue ? false : null, "The target did not resolve to a unicast IP address.");
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var pingTask = SendPingAsync(address, cancellationToken);
        var serviceTask = target.TcpPort is int port
            ? CheckTcpAsync(address, port, cancellationToken)
            : Task.FromResult<TcpOutcome?>(null);

        await Task.WhenAll(pingTask, serviceTask).ConfigureAwait(false);
        var ping = await pingTask.ConfigureAwait(false);
        var service = await serviceTask.ConfigureAwait(false);
        var detail = ping.Detail is not null && service?.Detail is { } tcpDetail
            ? $"{ping.Detail} {tcpDetail}"
            : ping.Detail ?? service?.Detail;

        return new NetworkProbeSample(target.Id, DateTimeOffset.UtcNow, ping.LatencyMilliseconds.HasValue,
            ping.LatencyMilliseconds, service?.Succeeded, detail);
    }

    /// <summary>Samples active local interfaces and the Windows host's resource usage.</summary>
    internal LocalNetworkSnapshot ReadLocal(DateTimeOffset timestamp, IReadOnlySet<string>? pausedInterfaceIds = null) =>
        local.Read(timestamp, pausedInterfaceIds);

    /// <summary>Reads the Windows IPv4 neighbor cache without sending discovery traffic.</summary>
    internal Task<IReadOnlyList<NetworkNeighbor>> ReadNeighborsAsync(CancellationToken cancellationToken) =>
        WindowsNeighborCache.ReadAsync(cancellationToken);

    /// <summary>Resolves an explicit host to one unicast address for both checks.</summary>
    private static async Task<IPAddress?> ResolveAddressAsync(string host, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return null;
        }

        var value = host.Trim();
        if (IPAddress.TryParse(value, out var address))
        {
            return IsUnicast(address) ? address : null;
        }

        if (Uri.CheckHostName(value) != UriHostNameType.Dns)
        {
            return null;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(ResolutionTimeout);
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(value, deadline.Token).ConfigureAwait(false);
            return addresses.FirstOrDefault(IsUnicast);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception exception) when (exception is SocketException or ArgumentException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>Accepts addresses that identify a single destination.</summary>
    internal static bool IsUnicast(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var firstOctet = address.GetAddressBytes()[0];
            return firstOctet is > 0 and < 224;
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6 &&
            !address.Equals(IPAddress.IPv6Any) &&
            !address.IsIPv6Multicast;
    }

    /// <summary>Requests one ICMP echo and takes the round-trip time from a successful reply.</summary>
    private static async Task<PingOutcome> SendPingAsync(IPAddress address, CancellationToken cancellationToken)
    {
        using var ping = new Ping();
        try
        {
            var reply = await ping.SendPingAsync(address, PingTimeout, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            return reply.Status == IPStatus.Success
                ? new PingOutcome(reply.RoundtripTime, null)
                : new PingOutcome(null, $"ICMP returned {reply.Status}.");
        }
        catch (PingException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new PingOutcome(null, "Windows could not complete the ICMP check.");
        }
    }

    /// <summary>Attempts one TCP connection to the service configured for the device.</summary>
    private static async Task<TcpOutcome?> CheckTcpAsync(IPAddress address, int port, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(ConnectionTimeout);
        try
        {
            using var client = new TcpClient(address.AddressFamily);
            await client.ConnectAsync(address, port, deadline.Token).ConfigureAwait(false);
            return new TcpOutcome(true, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new TcpOutcome(false, $"The connection to TCP port {port} timed out.");
        }
        catch (SocketException exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new TcpOutcome(false, $"TCP port {port} returned {exception.SocketErrorCode}.");
        }
    }

    /// <summary>Contains the measured ICMP latency or an explanation for an unavailable result.</summary>
    /// <param name="LatencyMilliseconds">Round-trip time from a reply, in milliseconds.</param>
    /// <param name="Detail">Explanation for an unsuccessful check.</param>
    private sealed record PingOutcome(long? LatencyMilliseconds, string? Detail);

    /// <summary>Contains TCP availability and the result shown to the user when a check fails.</summary>
    /// <param name="Succeeded">Whether the selected TCP endpoint accepted a connection.</param>
    /// <param name="Detail">Explanation for an unsuccessful check.</param>
    private sealed record TcpOutcome(bool Succeeded, string? Detail);
}
