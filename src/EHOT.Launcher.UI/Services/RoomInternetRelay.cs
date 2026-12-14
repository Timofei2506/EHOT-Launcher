using System.Net;
using System.Net.Sockets;
using EHOT.Launcher.Auth;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Network;

namespace EHOT.Launcher.UI.Services;

public interface IRoomInternetRelay
{
    bool IsHosting { get; }
    Task StartHostAsync(int port, CancellationToken ct = default);
    Task<string> StartGuestAsync(string hostNick, CancellationToken ct = default);
    void StopHost();
    void StopGuest();
}

/// <summary>Owns experimental room relay sessions for the lifetime of the launcher.</summary>
public sealed class RoomInternetRelay : IRoomInternetRelay, IDisposable
{
    private readonly IEhotAccountService accounts;
    private readonly ILogService log;
    private readonly GameSessionBus bus;

    public RoomInternetRelay(IEhotAccountService accounts, ILogService log, GameSessionBus bus)
    {
        this.accounts = accounts;
        this.log = log;
        this.bus = bus;
        bus.Changed += OnGameChanged;
    }

    private void OnGameChanged(GameSessionSnapshot? game)
    {
        if (game is null) StopGuest();
    }

    public const string RoomMarker = "relay.ehot.invalid:25565";
    private static readonly Uri RelayUri = new("wss://ehot-rooms.extingyturnew.workers.dev/");
    private CancellationTokenSource? _hostStop;
    private CancellationTokenSource? _guestStop;
    private TcpListener? _guestListener;

    public bool IsHosting => _hostStop is not null;

    public static bool IsRelayRoom(string? address) => string.Equals(address, RoomMarker, StringComparison.OrdinalIgnoreCase);

    public async Task StartHostAsync(int port, CancellationToken ct = default)
    {
        StopHost();
        await GetTicketAsync("host", null, ct).ConfigureAwait(false); // Fail before reporting success.
        var stop = new CancellationTokenSource();
        _hostStop = stop;
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = RunGuardedAsync(() => RoomRelaySessions.RunHostAsync(RelayUri,
            token => GetTicketAsync("host", null, token), port,
            ex => log.Warn("RoomRelay", $"Связь с реле: {ex.GetType().Name}"),
            () => connected.TrySetResult(), stop.Token), stop.Token, () =>
            {
                Interlocked.CompareExchange(ref _hostStop, null, stop);
                connected.TrySetException(new InvalidOperationException("Связь с реле остановилась."));
            });
        try { await connected.Task.WaitAsync(TimeSpan.FromSeconds(12), ct).ConfigureAwait(false); }
        catch
        {
            StopHost();
            throw;
        }
    }

    public async Task<string> StartGuestAsync(string hostNick, CancellationToken ct = default)
    {
        StopGuest();
        await GetTicketAsync("guest", hostNick, ct).ConfigureAwait(false);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(8);
        var stop = new CancellationTokenSource();
        _guestListener = listener;
        _guestStop = stop;
        _ = RunGuardedAsync(() => RoomRelaySessions.RunGuestAsync(listener, RelayUri,
            token => GetTicketAsync("guest", hostNick, token),
            ex => log.Warn("RoomRelay", $"Подключение к реле: {ex.GetType().Name}"), stop.Token), stop.Token);
        return $"127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
    }

    private async Task<string> GetTicketAsync(string role, string? hostNick, CancellationToken ct)
    {
        var result = await accounts.GetRoomRelayTicketAsync(role, hostNick, ct).ConfigureAwait(false);
        if (!result.IsSuccess || string.IsNullOrEmpty(result.Value?.Ticket))
            throw new HttpRequestException(result.Message ?? "Не удалось получить разрешение на подключение.");
        return result.Value.Ticket;
    }

    private async Task RunGuardedAsync(Func<Task> action, CancellationToken ct, Action? onStopped = null)
    {
        try { await action().ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { log.Warn("RoomRelay", $"Реле остановлено: {ex.GetType().Name}"); }
        finally { onStopped?.Invoke(); }
    }

    public void StopHost() { var stop = Interlocked.Exchange(ref _hostStop, null); stop?.Cancel(); }
    public void StopGuest()
    {
        var stop = Interlocked.Exchange(ref _guestStop, null);
        stop?.Cancel();
        Interlocked.Exchange(ref _guestListener, null)?.Stop();
    }
    public void Dispose() { bus.Changed -= OnGameChanged; StopHost(); StopGuest(); }
}
