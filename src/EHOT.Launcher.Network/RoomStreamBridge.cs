using System.Net.WebSockets;

namespace EHOT.Launcher.Network;

/// <summary>
/// Experimental TCP over WebSocket bridge. One data frame per direction is in
/// flight: the peer acknowledges only after writing it to its TCP stream.
/// This bounds relay queues but limits throughput on high-latency links.
/// </summary>
public static class RoomStreamBridge
{
    private const int BufferSize = 16 * 1024;
    private const byte Data = 0;
    private const byte Ack = 1;

    public static async Task RunAsync(Stream tcp, WebSocket socket, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tcp);
        ArgumentNullException.ThrowIfNull(socket);
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var writer = new SemaphoreSlim(1, 1);
        var state = new BridgeState(tcp, socket, writer);
        var outgoing = state.CopyToSocketAsync(stopped.Token);
        var incoming = state.CopyToStreamAsync(stopped.Token);
        var first = await Task.WhenAny(outgoing, incoming).ConfigureAwait(false);
        await stopped.CancelAsync().ConfigureAwait(false);
        socket.Abort();
        try { await Task.WhenAll(outgoing, incoming).ConfigureAwait(false); }
        catch (Exception) { /* Both tasks observed; check the first result below. */ }
        cancellationToken.ThrowIfCancellationRequested();
        await first.ConfigureAwait(false);
    }

    private sealed class BridgeState(Stream tcp, WebSocket socket, SemaphoreSlim writer)
    {
        private TaskCompletionSource? _pending;

        private async Task SendAsync(ReadOnlyMemory<byte> frame, CancellationToken ct)
        {
            await writer.WaitAsync(ct).ConfigureAwait(false);
            try { await socket.SendAsync(frame, WebSocketMessageType.Binary, true, ct).ConfigureAwait(false); }
            finally { writer.Release(); }
        }

        public async Task CopyToSocketAsync(CancellationToken ct)
        {
            var buffer = new byte[BufferSize + 1];
            buffer[0] = Data;
            while (true)
            {
                var read = await tcp.ReadAsync(buffer.AsMemory(1), ct).ConfigureAwait(false);
                if (read == 0) return;
                var ack = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                if (Interlocked.CompareExchange(ref _pending, ack, null) is not null)
                    throw new InvalidOperationException("Previous frame is not acknowledged.");
                await SendAsync(buffer.AsMemory(0, read + 1), ct).ConfigureAwait(false);
                await ack.Task.WaitAsync(ct).ConfigureAwait(false);
            }
        }

        public async Task CopyToStreamAsync(CancellationToken ct)
        {
            var frame = new byte[BufferSize + 1];
            while (true)
            {
                var count = 0;
                ValueWebSocketReceiveResult result;
                do
                {
                    if (count == frame.Length) throw new InvalidDataException("Relay frame is too large.");
                    result = await socket.ReceiveAsync(frame.AsMemory(count), ct).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close) return;
                    if (result.MessageType != WebSocketMessageType.Binary) throw new InvalidDataException("Relay accepts only binary frames.");
                    count += result.Count;
                } while (!result.EndOfMessage);
                if (count == 1 && frame[0] == Ack)
                {
                    var pending = Interlocked.Exchange(ref _pending, null);
                    if (pending is null) throw new InvalidDataException("Unexpected acknowledgement.");
                    pending.TrySetResult();
                }
                else if (count > 1 && frame[0] == Data)
                {
                    await tcp.WriteAsync(frame.AsMemory(1, count - 1), ct).ConfigureAwait(false);
                    await SendAsync(new byte[] { Ack }, ct).ConfigureAwait(false);
                }
                else throw new InvalidDataException("Invalid relay frame.");
            }
        }
    }
}
