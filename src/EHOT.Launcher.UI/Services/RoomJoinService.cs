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
/// <summary>Проверка доступности адреса комнаты перед запуском Minecraft.</summary>
public interface IRoomReachability
{
    Task<bool> IsReachableAsync(string address, CancellationToken ct = default);
}

/// <summary>По умолчанию: TCP-подключение к адресу комнаты (4 секунды на всё, включая DNS).</summary>
public sealed class TcpRoomReachability : IRoomReachability
{
    public async Task<bool> IsReachableAsync(string address, CancellationToken ct = default)
    {
        var parts = address.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[1], out var port))
        {
            return false;
        }

        try
        {
            using var tcp = new System.Net.Sockets.TcpClient();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            await tcp.ConnectAsync(parts[0], port, timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

public sealed class RoomJoinService(IAppState state, IAccountSessionProvider sessions, IGameLauncher launcher, IToastService toasts, GameSessionBus bus, IRoomReachability? reachability = null, IRoomInternetRelay? relay = null)
{
    private readonly IRoomReachability _reachability = reachability ?? new TcpRoomReachability();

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

        var relayRoom = RoomInternetRelay.IsRelayRoom(address);
        if (relayRoom)
        {
            if (relay is null)
            {
                toasts.Error("Интернет-комната недоступна", "Обновите лаунчер и попробуйте снова.");
                return;
            }
            try { address = await relay.StartGuestAsync(hostNick, ct).ConfigureAwait(true); }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or System.Net.Sockets.SocketException)
            {
                toasts.Error("Не удалось подключить реле", ex.Message);
                return;
            }
        }

        // Раньше при мёртвом адресе Minecraft просто стартовал в меню — «ничего не меняется».
        // Теперь честно проверяем доступность комнаты до запуска и объясняем, что не так.
        if (!relayRoom && !await _reachability.IsReachableAsync(address, ct).ConfigureAwait(true))
        {
            var detail = RoomAddress.IsLocalOnly(address)
                ? $"{address} — локальный адрес хозяина. В разных сетях нужен общий VPN или внешний туннель. Попросите хозяина указать доступный адрес и порт в настройках комнаты."
                : $"Адрес {address} недоступен. Проверьте, что мир открыт для сети и туннель или VPN запущен.";
            toasts.Error("Комната не отвечает", detail);
            return;
        }

        var target = profile with { ExtraGameArgs = [.. profile.ExtraGameArgs, "--quickPlayMultiplayer", address] };
        var result = await launcher.LaunchAsync(target, account, session.Value!.AccessToken, ct: ct).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            if (relayRoom) relay?.StopGuest();
            toasts.Error("Запуск не удался", result.Message ?? "Смотрите лог.");
            return;
        }

        bus.PublishGameStarted($"{profile.Loader} {profile.MinecraftVersion}", address);
        toasts.Success("Подключаюсь", $"Minecraft запускается и войдёт к {hostNick}.");
    }

}
