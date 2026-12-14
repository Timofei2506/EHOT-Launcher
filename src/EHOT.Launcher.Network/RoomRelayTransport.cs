using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;

namespace EHOT.Launcher.Network;

/// <summary>
/// Experimental transport for a single pair of relay sockets; not connected to the UI.
/// Credentials must be obtained securely and never be published in a room address.
/// </summary>
public static partial class RoomRelayTransport
{
    public static async Task RunHostConnectionAsync(Uri relay, string capability, int worldPort, Action? onConnected = null, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(worldPort);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(worldPort, 65535);
        using var ws = await ConnectAsync(relay, capability, "host", ct, onConnected).ConfigureAwait(false);
        // Only a local Minecraft world can be exposed, not arbitrary network targets.
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, worldPort, ct).ConfigureAwait(false);
        await RoomStreamBridge.RunAsync(tcp.GetStream(), ws, ct).ConfigureAwait(false);
    }

    public static async Task RunGuestConnectionAsync(Uri relay, string capability, TcpClient localClient, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(localClient);
        // A previous connection (for example Minecraft's reachability probe) can
        // still be closing at the relay. Retry only before pairing, never after data
        // forwarding begins, where retrying could silently lose stream bytes.
        var until = DateTimeOffset.UtcNow.AddSeconds(15);
        ClientWebSocket ws;
        while (true)
        {
            try
            {
                ws = await ConnectAsync(relay, capability, "guest", ct).ConfigureAwait(false);
                break;
            }
            catch (WebSocketException) when (!ct.IsCancellationRequested && DateTimeOffset.UtcNow < until)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(350), ct).ConfigureAwait(false);
            }
        }
        using (ws)
            await RoomStreamBridge.RunAsync(localClient.GetStream(), ws, ct).ConfigureAwait(false);
    }

    private static async Task<ClientWebSocket> ConnectAsync(Uri relay, string capability, string role, CancellationToken ct, Action? onConnected = null)
    {
        ArgumentNullException.ThrowIfNull(relay);
        ArgumentNullException.ThrowIfNull(capability);
        if (!relay.IsAbsoluteUri || (relay.Scheme != "wss" && !(relay.Scheme == "ws" && relay.IsLoopback)) ||
            relay.Query.Length != 0 || relay.Fragment.Length != 0 || relay.UserInfo.Length != 0)
            throw new ArgumentException("Relay must be a WSS URL without credentials, query or fragment (WS only on loopback).", nameof(relay));
        if (!CapabilityRegex().IsMatch(capability)) throw new ArgumentException("Invalid relay capability.", nameof(capability));
        var socket = new ClientWebSocket();
        try
        {
            socket.Options.SetRequestHeader("Authorization", "Bearer " + capability);
            var target = new UriBuilder(relay) { Query = "role=" + role }.Uri;
            await socket.ConnectAsync(target, ct).ConfigureAwait(false);
            onConnected?.Invoke();
            var buffer = new byte[32];
            var result = await socket.ReceiveAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
            if (result.MessageType != WebSocketMessageType.Text || !result.EndOfMessage ||
                Encoding.UTF8.GetString(buffer, 0, result.Count) != "ready")
                throw new InvalidDataException("Invalid relay pairing response.");
            return socket;
        }
        catch { socket.Dispose(); throw; }
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,1800}\\.[A-Za-z0-9_-]{43}$", RegexOptions.CultureInvariant)]
    private static partial Regex CapabilityRegex();
}
