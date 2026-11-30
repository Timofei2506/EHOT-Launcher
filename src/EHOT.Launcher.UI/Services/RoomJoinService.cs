using EHOT.Launcher.Auth;
using EHOT.Launcher.Core.Models;
using EHOT.Launcher.Core.Platform;
using EHOT.Launcher.Core.Results;
using EHOT.Launcher.Game.Launch;
using EHOT.Launcher.UI.ViewModels;

namespace EHOT.Launcher.UI.Services;

/// <summary>
/// «Войти в комнату»: запускает текущий/последний профиль с --quickPlayMultiplayer &lt;адрес&gt;
/// и публикует присутствие «в игре на &lt;адрес&gt;». Общая логика для вкладок «Чаты»/«Комнаты»
/// и оверлея профиля игрока.
/// </summary>
public sealed class RoomJoinService(IAppState state, IAccountSessionProvider sessions, IGameLauncher launcher, IToastService toasts, GameSessionBus bus)
{
    public async Task JoinAsync(string address, string hostNick, CancellationToken ct = default)
    {
        var profile = state.CurrentProfile
            ?? state.Profiles.OrderByDescending(p => p.LastLaunchedAt ?? DateTimeOffset.MinValue).FirstOrDefault();
        if (profile is null)
        {
            toasts.Warning("Нет установленной версии",
                "Сначала установите и один раз запустите версию на «Играть» — и возвращайтесь сюда.");
            return;
        }

        var account = state.CurrentAccount;
        if (account is null)
        {
            toasts.Warning("Нужен аккаунт", "Выберите аккаунт на вкладке «Профиль».");
            return;
        }

        if (!VersionListLogic.IsAtLeast(profile.MinecraftVersion, 1, 20, 1))
        {
            toasts.Warning("Старая версия Minecraft",
                $"Быстрый вход — на 1.20+; на {profile.MinecraftVersion} подключитесь вручную к {address}.");
            return;
        }

        var session = await sessions.GetSessionAsync(account, ct).ConfigureAwait(true);
        if (!session.IsSuccess)
        {
            toasts.Error("Аккаунт недоступен", session.Message ?? "Войдите заново.");
            return;
        }

        var target = profile with { ExtraGameArgs = [.. profile.ExtraGameArgs, "--quickPlayMultiplayer", address] };
        var result = await launcher.LaunchAsync(target, account, session.Value!.AccessToken, ct: ct).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            toasts.Error("Запуск не удался", result.Message ?? "Смотрите лог.");
            return;
        }

        bus.PublishGameStarted($"{profile.Loader} {profile.MinecraftVersion}", address);
        toasts.Success("Подключаюсь", $"Minecraft запускается и войдёт к {hostNick}.");
    }
}
