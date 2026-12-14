using Xunit;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using EHOT.Launcher.Network;

namespace EHOT.Launcher.Tests.Network;

public sealed class RoomStreamBridgeTests
{
    private static async Task<(TcpClient Client, TcpClient Server)> PairAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var client = new TcpClient();
            var connect = client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            var server = await listener.AcceptTcpClientAsync();
            await connect;
            return (client, server);
        }
        finally { listener.Stop(); }
    }

    [Fact]
    public async Task Bridge_CopiesLargeBinaryStreamsInBothDirections_AndStopsOnCancel()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var (leftApp, leftBridge) = await PairAsync();
        var (rightApp, rightBridge) = await PairAsync();
        var (wireA, wireB) = await PairAsync();
        using (leftApp) using (leftBridge) using (rightApp) using (rightBridge) using (wireA) using (wireB)
        using (var wsA = WebSocket.CreateFromStream(wireA.GetStream(), false, null, TimeSpan.FromSeconds(20)))
        using (var wsB = WebSocket.CreateFromStream(wireB.GetStream(), true, null, TimeSpan.FromSeconds(20)))
        {
            using var stop = new CancellationTokenSource();
            var a = RoomStreamBridge.RunAsync(leftBridge.GetStream(), wsA, stop.Token);
            var b = RoomStreamBridge.RunAsync(rightBridge.GetStream(), wsB, stop.Token);
            var dataA = new byte[180_000]; var dataB = new byte[100_000];
            Random.Shared.NextBytes(dataA); Random.Shared.NextBytes(dataB);
            var readA = new byte[dataA.Length]; var readB = new byte[dataB.Length];
            await Task.WhenAll(
                leftApp.GetStream().WriteAsync(dataA, timeout.Token).AsTask(),
                rightApp.GetStream().WriteAsync(dataB, timeout.Token).AsTask(),
                rightApp.GetStream().ReadExactlyAsync(readA, timeout.Token).AsTask(),
                leftApp.GetStream().ReadExactlyAsync(readB, timeout.Token).AsTask());
            Assert.Equal(dataA, readA); Assert.Equal(dataB, readB);
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => a.WaitAsync(timeout.Token));
            // The opposite socket may observe closure before its cancellation.
            try { await b.WaitAsync(timeout.Token); } catch (OperationCanceledException) { } catch (WebSocketException) { }
        }
    }
    [Theory]
    [InlineData("ws://example.com/", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("wss://example.com/?secret=bad", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("wss://example.com/", "bad")]
    public async Task Transport_RejectsUnsafeEndpointOrInvalidCapability(string endpoint, string capability)
    {
        using var local = new TcpClient();
        await Assert.ThrowsAsync<ArgumentException>(() =>
            RoomRelayTransport.RunGuestConnectionAsync(new Uri(endpoint), capability, local, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Bridge_RejectsTextMessages()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var (app, bridge) = await PairAsync();
        var (wireA, wireB) = await PairAsync();
        using (app) using (bridge) using (wireA) using (wireB)
        using (var wsA = WebSocket.CreateFromStream(wireA.GetStream(), false, null, TimeSpan.FromSeconds(20)))
        using (var wsB = WebSocket.CreateFromStream(wireB.GetStream(), true, null, TimeSpan.FromSeconds(20)))
        {
            var task = RoomStreamBridge.RunAsync(bridge.GetStream(), wsA, timeout.Token);
            await wsB.SendAsync("unexpected"u8.ToArray(), WebSocketMessageType.Text, true, timeout.Token);
            await Assert.ThrowsAsync<InvalidDataException>(() => task.WaitAsync(timeout.Token));
        }
    }
    [Fact]
    public async Task GuestSession_RefusesWildcardListener()
    {
        var listener = new TcpListener(IPAddress.Any, 0);
        listener.Start();
        try
        {
            await Assert.ThrowsAsync<ArgumentException>(() => RoomRelaySessions.RunGuestAsync(
                listener, new Uri("wss://example.com/"), _ => Task.FromResult(new string('A', 43)),
                ct: TestContext.Current.CancellationToken));
        }
        finally { listener.Stop(); }
    }

    [Fact]
    public async Task Host_RefusesInvalidWorldPort()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => RoomRelayTransport.RunHostConnectionAsync(
            new Uri("wss://example.com/"), new string('A', 43), 0, ct: TestContext.Current.CancellationToken));
    }
}
