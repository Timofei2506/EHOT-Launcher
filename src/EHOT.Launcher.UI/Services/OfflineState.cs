using Avalonia.Threading;
using EHOT.Launcher.Core.Diagnostics;

namespace EHOT.Launcher.UI.Services;

/// <summary>
/// Есть ли сеть. Лаунчер дружелюбен к оффлайну: разделы, которым нужен интернет,
/// честно показывают режим «оффлайн» и работают с кэшем, а запуск игры не ждёт сеть зря.
/// </summary>
public interface IOfflineState
{
    bool IsOffline { get; }

    event Action? Changed;

    Task ProbeAsync(CancellationToken ct = default);

    void StartPolling();

    void StopPolling();
}

public sealed class OfflineState : IOfflineState, IDisposable
{
    /// <summary>Лёгкие эндпоинты-«пинги»: свой сайт и GitHub (оба нужны лаунчеру в онлайне).</summary>
    private static readonly Uri[] Probes =
    [
        new Uri("https://launcher.mfiserli.de5.net/announcements.json"),
        new Uri("https://api.github.com/zen"),
    ];

    private readonly ILogService _log;
    private readonly Func<CancellationToken, Task<bool>>? _probeOverride;
    private readonly DispatcherTimer _timer;
    private int _probing;
    private bool _isOffline;

    /// <param name="probeOverride">Подмена проверки сети для тестов: true = сеть есть.</param>
    public OfflineState(ILogService log, Func<CancellationToken, Task<bool>>? probeOverride = null)
    {
        _log = log;
        _probeOverride = probeOverride;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _timer.Tick += async (_, _) => await ProbeAsync().ConfigureAwait(true);
    }

    public bool IsOffline => _isOffline;

    public event Action? Changed;

    /// <summary>Одна попытка проверки: любой живой эндпоинт = сеть есть.</summary>
    public async Task ProbeAsync(CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _probing, 1) == 1)
        {
            return;
        }

        try
        {
            if (_probeOverride is not null)
            {
                SetOffline(!await _probeOverride(ct).ConfigureAwait(false));
                return;
            }

            var online = false;
            foreach (var probe in Probes)
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(2.5));
                try
                {
                    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2.5) };
                    using var response = await http.GetAsync(probe, HttpCompletionOption.ResponseHeadersRead, cts.Token)
                        .ConfigureAwait(false);
                    if (response.IsSuccessStatusCode)
                    {
                        online = true;
                        break;
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    // таймаут пинга — это не ошибка, пробуем следующий эндпоинт
                }
                catch (Exception ex)
                {
                    _log.Info("Offline", $"{probe.Host}: {ex.Message}");
                }
            }

            SetOffline(!online);
        }
        finally
        {
            Interlocked.Exchange(ref _probing, 0);
        }
    }

    public void StartPolling() => _timer.Start();

    public void StopPolling() => _timer.Stop();

    private void SetOffline(bool value)
    {
        if (_isOffline == value)
        {
            return;
        }

        _isOffline = value;
        _log.Info("Offline", value ? "Сети нет: включён оффлайн-режим" : "Сеть снова есть");
        if (Dispatcher.UIThread.CheckAccess())
        {
            Changed?.Invoke();
        }
        else
        {
            Dispatcher.UIThread.Post(() => Changed?.Invoke());
        }
    }

    public void Dispose() => _timer.Stop();
}
