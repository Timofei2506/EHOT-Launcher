using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;

namespace EHOT.Launcher.Network;

/// <summary>Experimental sequential relay sessions. Not yet integrated with room authorization or the UI.</summary>
public static class RoomRelaySessions
{
    /// <summary>Wait for guests and reconnect after each session. The caller owns cancellation and logging.</summary>
    public static async Task RunHostAsync(Uri relay, Func<CancellationToken, Task<string>> getTicket, int worldPort,
        Action<Exception>? onFailure = null, Action? onConnected = null, CancellationToken ct = default)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var ticket = await getTicket(ct).ConfigureAwait(false);
                await RoomRelayTransport.RunHostConnectionAsync(relay, ticket, worldPort, onConnected, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && IsTransient(ex))
            {
                onFailure?.Invoke(ex);
            }
            ct.ThrowIfCancellationRequested();
            // Prevent a broken relay or closed LAN world from causing a tight reconnect loop.
            await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Accept game connections on a caller-owned, already started loopback listener.
    /// One connection is forwarded at a time; this is not multi-player support.
    /// </summary>
    public static async Task RunGuestAsync(TcpListener listener, Uri relay, Func<CancellationToken, Task<string>> getTicket,
        Action<Exception>? onFailure = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(listener);
        if (listener.LocalEndpoint is not IPEndPoint endpoint || !IPAddress.IsLoopback(endpoint.Address))
            throw new ArgumentException("The guest listener must bind only to loopback.", nameof(listener));
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            using var client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            try
            {
                var ticket = await getTicket(ct).ConfigureAwait(false);
                await RoomRelayTransport.RunGuestConnectionAsync(relay, ticket, client, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && IsTransient(ex))
            {
                onFailure?.Invoke(ex);
            }
        }
    }

    private static bool IsTransient(Exception ex)
        => ex is IOException or SocketException or WebSocketException or HttpRequestException or TimeoutException;
}
