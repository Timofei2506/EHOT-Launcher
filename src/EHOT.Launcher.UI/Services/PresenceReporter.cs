using Avalonia.Threading;
using EHOT.Launcher.Auth;
using EHOT.Launcher.Core.Diagnostics;

namespace EHOT.Launcher.UI.Services;

/// <summary>
/// Присутствие в сети: держит heartbeat ehot-social даже если пользователь не открывает
/// вкладки «Чаты»/«Комнаты». 'in_game' — когда жива GameSessionBus, иначе 'launcher'.
/// Активность (дни в игре) сервер считает сам по in_game-пингам.
/// </summary>
public sealed class PresenceReporter : IDisposable
{
    private readonly IEhotAccountService _ehot;
    private readonly ILogService _log;
    private readonly GameSessionBus _bus;

    /// <summary>Игра запущена; автоматический перезапуск лаунчера необходимо отложить.</summary>
    public bool GameIsRunning => _bus.Current is not null;
    private readonly DispatcherTimer _timer;
    private GameSessionSnapshot? _snapshot;
    private bool _sessionLoaded;

    public PresenceReporter(IEhotAccountService ehot, ILogService log, GameSessionBus bus)
    {
        _ehot = ehot;
        _log = log;
        _bus = bus;
        _snapshot = bus.Current;
        _bus.Changed += OnGameSessionChanged;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _timer.Tick += async (_, _) => await SendAsync().ConfigureAwait(true);
    }

    /// <summary>Подтянуть сессию с диска и отправить актуальное присутствие; запускает минутный heartbeat.</summary>
    public async Task StartAsync(CancellationToken ct = default)
    {
        try
        {
            if (!_sessionLoaded)
            {
                await _ehot.LoadSessionAsync(ct).ConfigureAwait(true);
                _sessionLoaded = true;
            }

            await SendAsync(ct).ConfigureAwait(true);
            _timer.Start();
        }
        catch (Exception ex)
        {
            _log.Info("Presence", $"Не удалось стартовать: {ex.Message}");
        }
    }

    /// <summary>Перечитать сессию и обновить присутствие (после входа/выхода из EHOT).</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        try
        {
            await _ehot.LoadSessionAsync(ct).ConfigureAwait(true);
            _sessionLoaded = true;
            await SendAsync(ct).ConfigureAwait(true);
            _timer.Start();
        }
        catch (Exception ex)
        {
            _log.Info("Presence", $"Refresh не удался: {ex.Message}");
        }
    }

    /// <summary>Снять присутствие (выход из EHOT-аккаунта).</summary>
    public async Task ClearAsync(CancellationToken ct = default)
    {
        try
        {
            await _ehot.SendPresenceAsync(null, null, server: null, ct: ct).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.Info("Presence", $"Clear не удался: {ex.Message}");
        }
    }

    private void OnGameSessionChanged(GameSessionSnapshot? snapshot)
    {
        void apply()
        {
            _snapshot = snapshot;
            _ = SendAsync();
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            apply();
        }
        else
        {
            Dispatcher.UIThread.Post(apply);
        }
    }

    private async Task SendAsync(CancellationToken ct = default)
    {
        if (_ehot.Current is null)
        {
            return;
        }

        try
        {
            var inGame = _snapshot is not null;
            await _ehot.SendPresenceAsync(
                inGame ? "in_game" : "launcher",
                inGame ? _snapshot!.GameLabel : null,
                inGame ? _snapshot!.Server : null,
                ct).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.Info("Presence", $"Heartbeat не отправился: {ex.Message}");
        }
    }

    public void Dispose()
    {
        _bus.Changed -= OnGameSessionChanged;
        _timer.Stop();
    }
}
