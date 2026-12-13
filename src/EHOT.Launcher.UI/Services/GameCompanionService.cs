using Avalonia.Threading;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Models;
using EHOT.Launcher.Game.Launch;
using EHOT.Launcher.UI.Views;

namespace EHOT.Launcher.UI.Services;

/// <summary>Стадии запуска Minecraft глазами окна-компаньона.</summary>
public enum CompanionStage
{
    Starting,
    InGame,
}

/// <summary>
/// Управляет плавающим окном-компаньоном: появляется, когда лаунчер отправил запрос
/// на запуск Minecraft, показывает советы, а когда игра реально поднялась — закрывается.
/// Лаунчером при этом можно пользоваться: окно плавающее и его можно таскать.
/// </summary>
public sealed class GameCompanionService : IDisposable
{
    /// <summary>Маркеры в логе Minecraft, означающие «игра поднялась».</summary>
    private static readonly string[] InGameMarkers =
    [
        "Sound engine started",
        "OpenAL initialized",
        "LWJGL OpenAL initialized",
        "Backend library initialized",
        "Created player dictionary",
        "Setting user id",
    ];

    /// <summary>Советы по Minecraft, которые листаются в окне.</summary>
    public static readonly string[] Tips =
    [
        "F2 — скриншот, F3 — экран отладки с FPS и координатами. F5 переключывает вид от первого лица.",
        "Миры стоят в папке «Миры и версии Minecraft» — делай резервные копии перед экспериментами с модами.",
        "Комнаты EHOT: создай комнату и друзья зайдут без IP — даже если мир ты открыл позже создания комнаты.",
        "Лагает? В настройках лаунчера можно уменьшить выделенную память и поставить EHOT Оптимизацию (Sodium).",
        "F3 + H покажет точные id и метаданные предметов — удобно для команд и датапаков.",
        "Shift при надевании предмета в рамку уменьшает его, Alt+Shift — поворачивает.",
        "Нет интернета? Лаунчер работает оффлайн: уже скачанные версии и миры запустятся без сети.",
        "Двойной клик колесом по блоку в креативе достаёт его вместе с NBT (например, голову с именем).",
    ];

    private readonly IGameLauncher _launcher;
    private readonly ILogService _log;
    private readonly DispatcherTimer _tipTimer;
    private readonly DispatcherTimer _closeTimer;
    private CompanionWindow? _window;
    private string? _sessionId;
    private int _tipIndex;
    private bool _disposed;

    public GameCompanionService(IGameLauncher launcher, ILogService log)
    {
        _launcher = launcher;
        _log = log;
        _launcher.SessionStarted += OnSessionStarted;
        _launcher.OutputReceived += OnOutput;
        _launcher.SessionEnded += OnSessionEnded;

        _tipTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(9) };
        _tipTimer.Tick += (_, _) => RotateTip();

        _closeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
        _closeTimer.Tick += (_, _) =>
        {
            _closeTimer.Stop();
            CloseCompanion();
        };
    }

    /// <summary>Чистая логика: по строке лога понять, поднялась ли игра. Тестируется без окон.</summary>
    public static CompanionStage ClassifyLine(string line)
    {
        foreach (var marker in InGameMarkers)
        {
            if (line.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return CompanionStage.InGame;
            }
        }

        return CompanionStage.Starting;
    }

    public bool IsVisible => _window is not null;

    private void OnSessionStarted(LaunchSession session)
        => Dispatcher.UIThread.Post(() => ShowCompanion(session));

    private void OnOutput(string sessionId, Core.Platform.ProcessOutputLine line)
    {
        if (_window is null || !string.Equals(sessionId, _sessionId, StringComparison.Ordinal))
        {
            return;
        }

        if (ClassifyLine(line.Text) == CompanionStage.InGame)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_window is null)
                {
                    return;
                }

                _window.SetDone("Minecraft запущен!");
                _tipTimer.Stop();
                _log.Info("Companion", "Игра поднялась — закрываю окно-компаньон");
                _closeTimer.Start();
            });
        }
    }

    private void OnSessionEnded(string sessionId, LaunchOutcome outcome)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_window is null || !string.Equals(sessionId, _sessionId, StringComparison.Ordinal))
            {
                return;
            }

            // Игра завершилась раньше маркеров: честно говорим и закрываемся.
            _window.SetDone(outcome.Status == LaunchStatus.Exited
                ? $"Игра завершилась (код {outcome.ExitCode?.ToString() ?? "—"})"
                : "Игра остановлена");
            _tipTimer.Stop();
            _closeTimer.Start();
        });
    }

    private void ShowCompanion(LaunchSession session)
    {
        if (_disposed || _window is not null)
        {
            return;
        }

        _sessionId = session.SessionId;
        _window = new CompanionWindow();
        _window.SetStage("Запрос на запуск отправлен — греем печку…", busy: true);
        _window.SetTip(Tips[0]);
        _window.CloseRequested += CloseCompanion;
        _window.Show();
        _tipTimer.Start();
        _log.Info("Companion", $"Окно-компаньон открыто для сессии {session.SessionId}");
    }

    private void RotateTip()
    {
        if (_window is null)
        {
            return;
        }

        _tipIndex = (_tipIndex + 1) % Tips.Length;
        _window.SetTip(Tips[_tipIndex]);
    }

    public void CloseCompanion()
    {
        _tipTimer.Stop();
        _closeTimer.Stop();
        if (_window is null)
        {
            return;
        }

        var window = _window;
        _window = null;
        _sessionId = null;
        window.CloseRequested -= CloseCompanion;
        window.Close();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _launcher.SessionStarted -= OnSessionStarted;
        _launcher.OutputReceived -= OnOutput;
        _launcher.SessionEnded -= OnSessionEnded;
        CloseCompanion();
    }
}
