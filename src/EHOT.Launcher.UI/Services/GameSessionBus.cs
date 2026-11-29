namespace EHOT.Launcher.UI.Services;

/// <summary>Снимок запущенной игры (для присутствия в сети). Server — адрес сервера, если известен (quick-Play).</summary>
public sealed record GameSessionSnapshot(string GameLabel, DateTimeOffset StartedAt, string? Server = null);

/// <summary>
/// Шина «игра запущена/остановлена»: HomeViewModel публикует, EhotViewModel слушает
/// и отправляет presence на ehot-social. Синглтон, потокобезопасность не нужна —
/// подписчики сами переносят события на UI-поток (DispatcherTimer и т.п.).
/// </summary>
public sealed class GameSessionBus
{
    public event Action<GameSessionSnapshot?>? Changed;

    public GameSessionSnapshot? Current { get; private set; }

    public void PublishGameStarted(string gameLabel, string? server = null)
    {
        Current = new GameSessionSnapshot(gameLabel, DateTimeOffset.Now, server);
        Changed?.Invoke(Current);
    }

    public void PublishGameStopped()
    {
        if (Current is null)
        {
            return;
        }

        Current = null;
        Changed?.Invoke(null);
    }
}
