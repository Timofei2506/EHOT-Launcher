using System.Collections.ObjectModel;
using Avalonia.Threading;
using EHOT.Launcher.Auth;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.UI.ViewModels;

namespace EHOT.Launcher.UI.Services;

/// <summary>
/// Общий источник «Комнат друзей»: опрашивает ehot-social раз в 15 секунд, держит
/// ObservableCollection для вкладки «Комнаты» и предлагает поиск комнаты по нику друга
/// для подсветки кнопки «Войти» в «Чатах». Первая загрузка тостов не шлёт.
/// </summary>
public sealed class FriendRoomsState : IDisposable
{
    private readonly IEhotAccountService _ehot;
    private readonly IToastService _toasts;
    private readonly ILogService _log;
    private readonly DispatcherTimer _timer;
    private readonly HashSet<string> _knownKeys = new(StringComparer.OrdinalIgnoreCase);
    private bool _announced;

    public FriendRoomsState(IEhotAccountService ehot, IToastService toasts, ILogService log)
    {
        _ehot = ehot;
        _toasts = toasts;
        _log = log;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _timer.Tick += async (_, _) => await TickAsync().ConfigureAwait(true);
    }

    /// <summary>Комнаты друзей (свои сюда не попадают).</summary>
    public ObservableCollection<EhotRoomRow> FriendRooms { get; } = [];

    /// <summary>Поднялась после каждой успешной пересборки списка — вьюшки обновляют привязки.</summary>
    public event Action? Changed;

    public bool HasFriendRooms => FriendRooms.Count > 0;

    public void StartPolling()
    {
        _timer.Start();
        _ = TickAsync();
    }

    public void StopPolling() => _timer.Stop();

    public EhotRoomRow? RoomFor(string nick)
        => FriendRooms.FirstOrDefault(r => string.Equals(r.HostNick, nick, StringComparison.OrdinalIgnoreCase));

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (_ehot.Current is null)
        {
            return;
        }

        var result = await _ehot.GetRoomsAsync(ct).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            return; // тихо: фоновый опрос
        }

        var rows = (result.Value ?? []).Where(r => !r.Mine).Select(r => new EhotRoomRow(r)).ToList();

        var keys = new HashSet<string>(rows.Select(r => $"{r.HostNick}|{r.Address}"), StringComparer.OrdinalIgnoreCase);
        if (_announced)
        {
            foreach (var row in rows)
            {
                if (!_knownKeys.Contains($"{row.HostNick}|{row.Address}"))
                {
                    _toasts.Success("Друг открыл комнату",
                        $"{row.HostNick}: «{row.Name}» — жмите «Войти», чтобы зайти к нему.");
                }
            }
        }

        _knownKeys.Clear();
        foreach (var key in keys)
        {
            _knownKeys.Add(key);
        }

        _announced = true;

        FriendRooms.Clear();
        foreach (var row in rows)
        {
            FriendRooms.Add(row);
        }

        OnChanged();
    }

    /// <summary>Немедленный опрос (fire-and-forget) — например, после входа в аккаунт.</summary>
    public void RefreshSoon() => _ = TickAsync();

    private async Task TickAsync()
    {
        try
        {
            await RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.Info("FriendRooms", $"Опрос комнат: {ex.Message}");
        }
    }

    private void OnChanged() => Changed?.Invoke();

    public void Dispose() => _timer.Stop();
}
