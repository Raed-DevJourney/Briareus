using System.Net;
using System.Net.Sockets;
using System.Text;
using Briareus.Tools.NetworkMonitor;
using Xunit;

namespace Briareus.Tests;

/// <summary>Covers the passive listener's input boundaries without opening a socket.</summary>
public sealed class NetworkSyslogReceiverTests
{
    /// <summary>Checks the receive loop with a real datagram confined to the local computer.</summary>
    [Fact]
    public async Task Listener_ReceivesOneLoopbackDatagram()
    {
        using var listener = new NetworkSyslogReceiver(IPAddress.Loopback, 0, []);
        using var sender = new UdpClient(AddressFamily.InterNetwork);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var payload = "<14>Briareus loopback event"u8.ToArray();
        await sender.SendAsync(payload, listener.LocalEndpoint, deadline.Token);

        IReadOnlyList<NetworkMonitorEvent> events;
        while ((events = listener.Drain()).Count == 0)
        {
            await Task.Delay(20, deadline.Token);
        }

        var entry = Assert.Single(events);
        Assert.Equal("Briareus loopback event", entry.Message);
        Assert.StartsWith("127.0.0.1", entry.Source, StringComparison.Ordinal);
    }

    /// <summary>Checks priority, sender normalization, and preservation of readable multiline messages.</summary>
    [Fact]
    public void ParseDatagram_PreservesPlainTextAndArrivalTime()
    {
        var now = new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.Zero);
        var message = "<14>1 - device app - - - Port recovered\nDetail\u0007 included";
        var entry = NetworkSyslogReceiver.ParseDatagram(Encoding.UTF8.GetBytes(message), IPAddress.IPv6Loopback, now);

        Assert.NotNull(entry);
        Assert.Equal(now, entry.Timestamp);
        Assert.Equal("::1 · Informational", entry.Source);
        Assert.Equal("1 - device app - - - Port recovered\nDetail  included", entry.Message);
    }

    /// <summary>Checks that invalid priorities and messages without a body are ignored.</summary>
    [Theory]
    [InlineData("unstructured text")]
    [InlineData("<192>outside the Syslog priority range")]
    [InlineData("<-1>invalid priority")]
    [InlineData("<14>  ")]
    [InlineData("<1missing terminator")]
    public void ParseDatagram_IgnoresMalformedMessages(string text)
    {
        Assert.Null(NetworkSyslogReceiver.ParseDatagram(Encoding.UTF8.GetBytes(text), IPAddress.Loopback, DateTimeOffset.UnixEpoch));
    }

    /// <summary>Checks that message size is bounded before decoding.</summary>
    [Fact]
    public void ParseDatagram_IgnoresOversizedMessages()
    {
        var data = Encoding.UTF8.GetBytes("<14>" + new string('x', 4096));
        Assert.Null(NetworkSyslogReceiver.ParseDatagram(data, IPAddress.Loopback, DateTimeOffset.UnixEpoch));
    }
}
