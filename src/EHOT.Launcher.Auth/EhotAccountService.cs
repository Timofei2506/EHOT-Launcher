using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Results;
using EHOT.Launcher.Core.Security;

namespace EHOT.Launcher.Auth;

/// <summary>Репутация по оценкам друзей (средняя + число голосов).</summary>
public sealed record EhotReputation(
    [property: JsonPropertyName("avg")] double? Average,
    [property: JsonPropertyName("count")] int Count);

/// <summary>Достижение игрока EHOT, синхронизированное из одиночных миров Minecraft.</summary>
public sealed record EhotAchievement(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("unlockedAt")] DateTimeOffset? UnlockedAt);

/// <summary>
/// Профиль игрока EHOT (DTO от edge-функций). Поля presence/reputation приходят только
/// в ответе /friends (своего Current они не наполняют).
/// </summary>
public sealed record EhotPlayer(
    [property: JsonPropertyName("nick")] string Nick,
    [property: JsonPropertyName("uuid")] string Uuid,
    [property: JsonPropertyName("verifiedMojang")] bool VerifiedMojang,
    [property: JsonPropertyName("mojangName")] string? MojangName,
    [property: JsonPropertyName("skinUrl")] string? SkinUrl,
    [property: JsonPropertyName("skinSource")] string? SkinSource,
    [property: JsonPropertyName("createdAt")] DateTimeOffset? CreatedAt,
    [property: JsonPropertyName("since")] DateTimeOffset? Since = null,
    [property: JsonPropertyName("presence")] string? Presence = null,
    [property: JsonPropertyName("presenceGame")] string? PresenceGame = null,
    [property: JsonPropertyName("presenceServer")] string? PresenceServer = null,
    [property: JsonPropertyName("heartbeatAt")] DateTimeOffset? HeartbeatAt = null,
    [property: JsonPropertyName("reputation")] EhotReputation? Reputation = null,
    [property: JsonPropertyName("activeDays")] int ActiveDays = 0,
    [property: JsonPropertyName("myRating")] int? MyRating = null,
    [property: JsonPropertyName("streakDays")] int StreakDays = 0);

/// <summary>Заявка в друзья.</summary>
public sealed record EhotFriendRequest(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("createdAt")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("player")] EhotPlayer Player);

public sealed record EhotRequests(
    [property: JsonPropertyName("incoming")] List<EhotFriendRequest> Incoming,
    [property: JsonPropertyName("outgoing")] List<EhotFriendRequest> Outgoing);

public sealed record EhotMessage(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("fromNick")] string FromNick,
    [property: JsonPropertyName("toNick")] string ToNick,
    [property: JsonPropertyName("body")] string Body,
    [property: JsonPropertyName("createdAt")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("mine")] bool Mine);

/// <summary>Комната (своя или друга): публичный адрес игры, опубликованный через ehot-social.</summary>
public sealed record EhotRoom(
    [property: JsonPropertyName("hostNick")] string HostNick,
    [property: JsonPropertyName("hostUuid")] string HostUuid,
    [property: JsonPropertyName("verifiedMojang")] bool VerifiedMojang,
    [property: JsonPropertyName("skinUrl")] string? SkinUrl,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("address")] string Address,
    [property: JsonPropertyName("mcVersion")] string? McVersion,
    [property: JsonPropertyName("startedAt")] DateTimeOffset? StartedAt,
    [property: JsonPropertyName("mine")] bool Mine);

/// <summary>
/// Аккаунт экосистемы EHOT: вход/регистрация, профиль и скин, друзья и личные сообщения.
///
/// Сервер — Supabase Edge Functions (ehot-auth / ehot-social). Токен сессии хранится
/// зашифрованным в платформенном ISecretStore (DPAPI/Keychain/AES-GCM-файл).
/// Наружу отдаём только готовые к показу DTO; сетевые детали наружу не торчат.
/// </summary>
public sealed record RoomRelayTicket([property: JsonPropertyName("ticket")] string Ticket,
    [property: JsonPropertyName("expiresAt")] long ExpiresAt);

public interface IEhotAccountService
{
    EhotPlayer? Current { get; }

    event Action? Changed;

    Task LoadSessionAsync(CancellationToken ct = default);
    Task<OperationResult<EhotPlayer>> RegisterAsync(string nick, string password, CancellationToken ct = default);
    Task<OperationResult<EhotPlayer>> SignInAsync(string nick, string password, CancellationToken ct = default);
    Task SignOutAsync(CancellationToken ct = default);

    Task<OperationResult<EhotPlayer>> RefreshProfileAsync(CancellationToken ct = default);
    Task<OperationResult<EhotPlayer>> UploadSkinAsync(string filePath, CancellationToken ct = default);
    Task<OperationResult<EhotPlayer>> RefreshMojangSkinAsync(CancellationToken ct = default);
    Task<OperationResult<EhotPlayer>> LinkMojangAsync(string accessToken, CancellationToken ct = default);

    Task<OperationResult<IReadOnlyList<EhotPlayer>>> GetFriendsAsync(CancellationToken ct = default);
    Task<OperationResult<EhotRequests>> GetRequestsAsync(CancellationToken ct = default);
    Task<OperationResult<EhotPlayer>> SendFriendRequestAsync(string nick, CancellationToken ct = default);
    Task<OperationResult<EhotPlayer?>> RespondToRequestAsync(Guid id, bool accept, CancellationToken ct = default);
    Task<OperationResult> RemoveFriendAsync(string nick, CancellationToken ct = default);

    Task<OperationResult<IReadOnlyList<EhotMessage>>> GetMessagesAsync(string withNick, int limit = 50, long? before = null, CancellationToken ct = default);
    Task<OperationResult<EhotMessage>> SendMessageAsync(string to, string body, CancellationToken ct = default);
    Task<OperationResult> MarkMessagesReadAsync(string withNick, CancellationToken ct = default);
    Task<OperationResult<IReadOnlyDictionary<string, int>>> GetUnreadAsync(CancellationToken ct = default);

    Task<OperationResult<RoomRelayTicket>> GetRoomRelayTicketAsync(string role, string? hostNick, CancellationToken ct = default)
        => Task.FromResult(OperationResult<RoomRelayTicket>.Fail(ErrorCode.Network, "Интернет-комнаты недоступны."));

    /// <summary>Активные комнаты друзей и своя (если есть). Комнаты без heartbeat 3 минуты не возвращаются.</summary>
    Task<OperationResult<IReadOnlyList<EhotRoom>>> GetRoomsAsync(CancellationToken ct = default);
    Task<OperationResult<EhotRoom>> OpenRoomAsync(string address, string? name, string? mcVersion, CancellationToken ct = default);
    /// <summary>Продлевает жизнь своей комнаты. NotFound — комнаты нет (лаунчер был выключен и т.п.).</summary>
    Task<OperationResult> HeartbeatRoomAsync(CancellationToken ct = default);
    Task<OperationResult> CloseRoomAsync(CancellationToken ct = default);

    /// <summary>Отметка присутствия: state = 'launcher' | 'in_game' | null (офлайн). Игру зовут, например, «Fabric 1.21.4».</summary>
    Task<OperationResult> SendPresenceAsync(string? state, string? game, string? server = null, CancellationToken ct = default);
    /// <summary>Оценить друга от 1 до 5 звёзд. Единственная оценка на пару — повторная заменяет прежнюю.</summary>
    Task<OperationResult<EhotReputation>> RateFriendAsync(string nick, int stars, CancellationToken ct = default);

    /// <summary>Загрузить открытые достижения (ID advancement-ов) в профиль EHOT.</summary>
    Task<OperationResult> SyncAchievementsAsync(IReadOnlyCollection<string> ids, CancellationToken ct = default)
        => Task.FromResult(OperationResult.Fail(ErrorCode.Network, "Синхронизация достижений недоступна."));

    /// <summary>Достижения игрока по нику — их видят друзья в его профиле.</summary>
    Task<OperationResult<IReadOnlyList<EhotAchievement>>> GetAchievementsAsync(string nick, CancellationToken ct = default)
        => Task.FromResult(OperationResult<IReadOnlyList<EhotAchievement>>.Fail(ErrorCode.Network, "Достижения недоступны."));

    /// <summary>
    /// Отправить отчёт о ПК (характеристики + полный лог + моды) в диагностику EHOT.
    /// Сервер — edge-функция ehot-sysinfo, запись привязана к uuid игрока из session token.
    /// </summary>
    Task<OperationResult<SystemReportAck>> SendSystemReportAsync(SystemReportPayload report, CancellationToken ct = default);
}

public sealed class EhotAccountService(ISecretStore secrets, ILogService log) : IEhotAccountService, IDisposable
{
    private const string BaseUrl = "https://rhrtkrxpgamqegijhcwx.supabase.co/functions/v1";
    private const string TokenKey = "ehot.session.token";

    // Отдельный HttpClient: хост EHOT не в общем allowlist скачивания игры, и это правильно.
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        AutomaticDecompression = System.Net.DecompressionMethods.All,
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 5
    })
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly SemaphoreSlim _sessionGate = new(1, 1);

    public EhotPlayer? Current { get; private set; }

    public event Action? Changed;

    public async Task LoadSessionAsync(CancellationToken ct = default)
    {
        await _sessionGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var token = await secrets.GetAsync(TokenKey, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(token))
            {
                SetCurrent(null);
                return;
            }

            var result = await SendAuthedAsync<ProfileResponse>("GET", "/ehot-auth/profile", null, ct).ConfigureAwait(false);
            if (result.IsSuccess && result.Value?.Player is { } player)
            {
                SetCurrent(player);
            }
            else if (result.Code == ErrorCode.AuthRequired)
            {
                await secrets.RemoveAsync(TokenKey, ct).ConfigureAwait(false);
                SetCurrent(null);
            }
            // Сеть недоступна — сессию не рвём, Current остаётся null; UI предложит повторить.
        }
        finally
        {
            _sessionGate.Release();
        }
    }

    public async Task<OperationResult<EhotPlayer>> RegisterAsync(string nick, string password, CancellationToken ct = default)
        => await AuthAsync("/ehot-auth/register", nick, password, ct).ConfigureAwait(false);

    public async Task<OperationResult<EhotPlayer>> SignInAsync(string nick, string password, CancellationToken ct = default)
        => await AuthAsync("/ehot-auth/login", nick, password, ct).ConfigureAwait(false);

    public async Task SignOutAsync(CancellationToken ct = default)
    {
        try
        {
            await secrets.RemoveAsync(TokenKey, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            log.Warn("EhotAccount", $"Не удалось удалить токен сессии: {ex.Message}");
        }

        SetCurrent(null);
    }

    public Task<OperationResult<EhotPlayer>> RefreshProfileAsync(CancellationToken ct = default)
        => WrapProfileAsync(SendAuthedAsync<ProfileResponse>("GET", "/ehot-auth/profile", null, ct));

    public async Task<OperationResult<EhotPlayer>> UploadSkinAsync(string filePath, CancellationToken ct = default)
    {
        var token = await TokenAsync(ct).ConfigureAwait(false);
        if (token is null) return OperationResult<EhotPlayer>.Fail(ErrorCode.AuthRequired, "Сначала войдите в EHOT-аккаунт.");

        try
        {
            var bytes = await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false);
            if (bytes.Length > 256 * 1024)
            {
                return OperationResult<EhotPlayer>.Fail(ErrorCode.QuotaExceeded, "Скин больше 256 КБ.");
            }

            var boundary = "----ehot" + Guid.NewGuid().ToString("N");
            using var content = new MultipartFormDataContent(boundary);
            var fileContent = new ByteArrayContent(bytes);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            content.Add(fileContent, "skin", Path.GetFileName(filePath));

            using var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/ehot-auth/skin/upload")
            {
                Content = content
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
            return await ParseProfileAsync(response, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or TaskCanceledException)
        {
            log.Warn("EhotAccount", $"Загрузка скина не удалась: {ex.Message}");
            return OperationResult<EhotPlayer>.Fail(ErrorCode.Network, "Не удалось загрузить скин. Проверьте соединение.");
        }
    }

    public Task<OperationResult<EhotPlayer>> RefreshMojangSkinAsync(CancellationToken ct = default)
        => WrapProfileAsync(SendAuthedAsync<ProfileResponse>("POST", "/ehot-auth/skin/refresh", "{}", ct));

    public Task<OperationResult<EhotPlayer>> LinkMojangAsync(string accessToken, CancellationToken ct = default)
        => WrapProfileAsync(SendAuthedAsync<ProfileResponse>(
            "POST", "/ehot-auth/link-mojang",
            JsonSerializer.Serialize(new { accessToken }), ct));

    public async Task<OperationResult<IReadOnlyList<EhotPlayer>>> GetFriendsAsync(CancellationToken ct = default)
    {
        var result = await SendAuthedAsync<FriendsResponse>("GET", "/ehot-social/friends", null, ct).ConfigureAwait(false);
        return result.IsSuccess
            ? OperationResult<IReadOnlyList<EhotPlayer>>.Ok(result.Value?.Friends ?? [])
            : OperationResult<IReadOnlyList<EhotPlayer>>.Fail(result.Code, result.Message ?? "Не удалось получить список друзей.");
    }

    public async Task<OperationResult<EhotRequests>> GetRequestsAsync(CancellationToken ct = default)
    {
        var result = await SendAuthedAsync<RequestsResponse>("GET", "/ehot-social/requests", null, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return OperationResult<EhotRequests>.Fail(result.Code, result.Message ?? "Не удалось получить заявки.");
        }

        var req = result.Value;
        return OperationResult<EhotRequests>.Ok(new EhotRequests(req?.Incoming ?? [], req?.Outgoing ?? []));
    }

    public async Task<OperationResult<EhotPlayer>> SendFriendRequestAsync(string nick, CancellationToken ct = default)
    {
        var result = await SendAuthedAsync<FriendRequestResponse>(
            "POST", "/ehot-social/requests",
            JsonSerializer.Serialize(new { nick }), ct).ConfigureAwait(false);

        if (!result.IsSuccess)
        {
            return OperationResult<EhotPlayer>.Fail(result.Code, result.Message ?? "Не удалось отправить заявку.");
        }

        // Взаимная заявка = сервер сразу вернул друга; заявка = null-друг в ответе на requestDto.
        var payload = result.Value;
        if (payload?.Friend is { } friend)
        {
            return OperationResult<EhotPlayer>.Ok(friend);
        }

        return payload?.Request is { } request
            ? OperationResult<EhotPlayer>.Ok(request.Player with { Since = null })
            : OperationResult<EhotPlayer>.Fail(ErrorCode.Unknown, "Неожиданный ответ сервера.");
    }

    public async Task<OperationResult<EhotPlayer?>> RespondToRequestAsync(Guid id, bool accept, CancellationToken ct = default)
    {
        var result = await SendAuthedAsync<RespondResponse>(
            "POST", "/ehot-social/requests/respond",
            JsonSerializer.Serialize(new { id, action = accept ? "accept" : "decline" }), ct).ConfigureAwait(false);
        return result.IsSuccess
            ? OperationResult<EhotPlayer?>.Ok(result.Value?.Friend)
            : OperationResult<EhotPlayer?>.Fail(result.Code, result.Message ?? "Не удалось обработать заявку.");
    }

    public async Task<OperationResult> RemoveFriendAsync(string nick, CancellationToken ct = default)
    {
        var result = await SendAuthedAsync<OkResponse>(
            "POST", "/ehot-social/friends/remove",
            JsonSerializer.Serialize(new { nick }), ct).ConfigureAwait(false);
        return result.IsSuccess
            ? OperationResult.Ok()
            : OperationResult.Fail(result.Code, result.Message ?? "Не удалось удалить из друзей.");
    }

    public async Task<OperationResult<IReadOnlyList<EhotMessage>>> GetMessagesAsync(
        string withNick, int limit = 50, long? before = null, CancellationToken ct = default)
    {
        var url = $"/ehot-social/messages?with={Uri.EscapeDataString(withNick)}&limit={Math.Clamp(limit, 1, 100)}"
                  + (before is > 0 ? $"&before={before.Value}" : string.Empty);
        var result = await SendAuthedAsync<MessagesResponse>("GET", url, null, ct).ConfigureAwait(false);
        return result.IsSuccess
            ? OperationResult<IReadOnlyList<EhotMessage>>.Ok(result.Value?.Messages ?? [])
            : OperationResult<IReadOnlyList<EhotMessage>>.Fail(result.Code, result.Message ?? "Не удалось получить переписку.");
    }

    public async Task<OperationResult<EhotMessage>> SendMessageAsync(string to, string body, CancellationToken ct = default)
    {
        var result = await SendAuthedAsync<MessageResponse>(
            "POST", "/ehot-social/messages",
            JsonSerializer.Serialize(new { to, body }), ct).ConfigureAwait(false);
        return result.IsSuccess && result.Value?.Message is { } message
            ? OperationResult<EhotMessage>.Ok(message)
            : OperationResult<EhotMessage>.Fail(result.Code, result.Message ?? "Сообщение не отправлено.");
    }

    public async Task<OperationResult> MarkMessagesReadAsync(string withNick, CancellationToken ct = default)
    {
        var result = await SendAuthedAsync<OkResponse>(
            "POST", "/ehot-social/messages/read",
            JsonSerializer.Serialize(new { with = withNick }), ct).ConfigureAwait(false);
        return result.IsSuccess
            ? OperationResult.Ok()
            : OperationResult.Fail(result.Code, result.Message ?? "Не удалось отметить прочитанным.");
    }

    public async Task<OperationResult<IReadOnlyDictionary<string, int>>> GetUnreadAsync(CancellationToken ct = default)
    {
        var result = await SendAuthedAsync<UnreadResponse>("GET", "/ehot-social/messages/unread", null, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return OperationResult<IReadOnlyDictionary<string, int>>.Fail(result.Code, result.Message ?? "Не удалось получить непрочитанные.");
        }

        return OperationResult<IReadOnlyDictionary<string, int>>.Ok(
            (result.Value?.Items ?? [])
                .Where(i => !string.IsNullOrWhiteSpace(i.Nick))
                .ToDictionary(i => i.Nick, i => i.Count, StringComparer.OrdinalIgnoreCase));
    }

    public Task<OperationResult<RoomRelayTicket>> GetRoomRelayTicketAsync(string role, string? hostNick, CancellationToken ct = default)
        => SendAuthedAsync<RoomRelayTicket>("POST", "/ehot-room-ticket", JsonSerializer.Serialize(new { role, hostNick }), ct);

    public async Task<OperationResult<IReadOnlyList<EhotRoom>>> GetRoomsAsync(CancellationToken ct = default)
    {
        var result = await SendAuthedAsync<RoomsResponse>("GET", "/ehot-social/rooms", null, ct).ConfigureAwait(false);
        return result.IsSuccess
            ? OperationResult<IReadOnlyList<EhotRoom>>.Ok(result.Value?.Rooms ?? [])
            : OperationResult<IReadOnlyList<EhotRoom>>.Fail(result.Code, result.Message ?? "Не удалось получить комнаты.");
    }

    public async Task<OperationResult<EhotRoom>> OpenRoomAsync(string address, string? name, string? mcVersion, CancellationToken ct = default)
    {
        var normalized = RoomAddress.Normalize(address);
        if (normalized is null)
        {
            return OperationResult<EhotRoom>.Fail(ErrorCode.Validation,
                $"Адрес в виде host:port, например {RoomAddress.Example}.");
        }

        var result = await SendAuthedAsync<RoomResponse>(
            "POST", "/ehot-social/rooms",
            JsonSerializer.Serialize(new { address = normalized, name, mcVersion }), ct).ConfigureAwait(false);
        return result.IsSuccess && result.Value?.Room is { } room
            ? OperationResult<EhotRoom>.Ok(room)
            : OperationResult<EhotRoom>.Fail(result.Code, result.Message ?? "Комната не открылась.");
    }

    public async Task<OperationResult> HeartbeatRoomAsync(CancellationToken ct = default)
    {
        var result = await SendAuthedAsync<OkResponse>("POST", "/ehot-social/rooms/heartbeat", "{}", ct).ConfigureAwait(false);
        return result.IsSuccess
            ? OperationResult.Ok()
            : OperationResult.Fail(result.Code, result.Message ?? "Не удалось продлить комнату.");
    }

    public async Task<OperationResult> CloseRoomAsync(CancellationToken ct = default)
    {
        var result = await SendAuthedAsync<OkResponse>("POST", "/ehot-social/rooms/close", "{}", ct).ConfigureAwait(false);
        return result.IsSuccess
            ? OperationResult.Ok()
            : OperationResult.Fail(result.Code, result.Message ?? "Не удалось закрыть комнату.");
    }

    public async Task<OperationResult> SendPresenceAsync(string? state, string? game, string? server = null, CancellationToken ct = default)
    {
        var payload = JsonSerializer.Serialize(new { state, game, server });
        var result = await SendAuthedAsync<OkResponse>("POST", "/ehot-social/presence", payload, ct).ConfigureAwait(false);
        return result.IsSuccess
            ? OperationResult.Ok()
            : OperationResult.Fail(result.Code, result.Message ?? "Не удалось отметить присутствие.");
    }

    public async Task<OperationResult<EhotReputation>> RateFriendAsync(string nick, int stars, CancellationToken ct = default)
    {
        var payload = JsonSerializer.Serialize(new { nick, stars });
        var result = await SendAuthedAsync<RateResponse>("POST", "/ehot-social/friends/rate", payload, ct).ConfigureAwait(false);
        return result.IsSuccess && result.Value?.Reputation is { } reputation
            ? OperationResult<EhotReputation>.Ok(reputation)
            : OperationResult<EhotReputation>.Fail(result.Code, result.Message ?? "Не удалось оценить друга.");
    }

    public async Task<OperationResult> SyncAchievementsAsync(IReadOnlyCollection<string> ids, CancellationToken ct = default)
    {
        // На сервер уходят только ванильные ID из каталога: достижения модов остаются локальными.
        var known = Core.Achievements.AchievementCatalog.Normalize(ids).Take(500).ToArray();
        if (known.Length == 0)
        {
            return OperationResult.Ok();
        }

        var result = await SendAuthedAsync<OkResponse>(
            "POST", "/ehot-achievements",
            JsonSerializer.Serialize(new { ids = known }), ct).ConfigureAwait(false);
        return result.IsSuccess
            ? OperationResult.Ok()
            : OperationResult.Fail(result.Code, result.Message ?? "Не удалось сохранить достижения.");
    }

    public async Task<OperationResult<IReadOnlyList<EhotAchievement>>> GetAchievementsAsync(string nick, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(nick))
        {
            return OperationResult<IReadOnlyList<EhotAchievement>>.Fail(ErrorCode.Validation, "Не указан ник игрока.");
        }

        var result = await SendAuthedAsync<AchievementsResponse>(
            "GET", $"/ehot-achievements?nick={Uri.EscapeDataString(nick.Trim())}", null, ct).ConfigureAwait(false);
        return result.IsSuccess
            ? OperationResult<IReadOnlyList<EhotAchievement>>.Ok(result.Value?.Achievements ?? [])
            : OperationResult<IReadOnlyList<EhotAchievement>>.Fail(result.Code, result.Message ?? "Не удалось получить достижения.");
    }

    public void Dispose() => _sessionGate.Dispose();

    // --- внутренняя кухня -------------------------------------------------

    private async Task<OperationResult<EhotPlayer>> AuthAsync(string path, string nick, string password, CancellationToken ct)
    {
        nick = nick.Trim();
        if (nick.Length == 0 || string.IsNullOrEmpty(password))
        {
            return OperationResult<EhotPlayer>.Fail(ErrorCode.Validation, "Введите ник и пароль.");
        }

        var result = await SendUnauthedAsync<AuthResponse>(
            "POST", path, JsonSerializer.Serialize(new { nick, password }), ct).ConfigureAwait(false);
        if (!result.IsSuccess || result.Value?.Player is null)
        {
            return OperationResult<EhotPlayer>.Fail(result.Code, result.Message ?? "Не удалось войти.");
        }

        try
        {
            await secrets.SetAsync(TokenKey, result.Value.Token!, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            log.Warn("EhotAccount", $"Токен не сохранён: {ex.Message}");
            return OperationResult<EhotPlayer>.Fail(ErrorCode.Io, "Не удалось сохранить сессию на этом компьютере.");
        }

        SetCurrent(result.Value.Player);
        log.Info("EhotAccount", $"Вход в EHOT выполнен: {result.Value.Player.Nick}");
        return OperationResult<EhotPlayer>.Ok(result.Value.Player);
    }

    public async Task<OperationResult<SystemReportAck>> SendSystemReportAsync(SystemReportPayload report, CancellationToken ct = default)
    {
        var payload = JsonSerializer.Serialize(report, Json);
        var result = await SendAuthedAsync<SystemReportAck>("POST", "/ehot-sysinfo/report", payload, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            log.Warn("SysInfo", $"Отчёт о системе не принят сервером: {result.Message}");
        }

        return result;
    }

    private async Task<string?> TokenAsync(CancellationToken ct)
        => await secrets.GetAsync(TokenKey, ct).ConfigureAwait(false);

    private void SetCurrent(EhotPlayer? player)
    {
        Current = player;
        Changed?.Invoke();
    }

    private async Task<OperationResult<EhotPlayer>> WrapProfileAsync(Task<OperationResult<ProfileResponse>> source)
    {
        var result = await source.ConfigureAwait(false);
        if (!result.IsSuccess || result.Value?.Player is null)
        {
            return OperationResult<EhotPlayer>.Fail(result.Code, result.Message ?? "Сервер не ответил.");
        }

        SetCurrent(result.Value.Player);
        return OperationResult<EhotPlayer>.Ok(result.Value.Player);
    }

    private async Task<OperationResult<T>> SendAuthedAsync<T>(string method, string path, string? jsonBody, CancellationToken ct)
    {
        var token = await TokenAsync(ct).ConfigureAwait(false);
        if (token is null)
        {
            return OperationResult<T>.Fail(ErrorCode.AuthRequired, "Сначала войдите в EHOT-аккаунт.");
        }

        return await SendAsync<T>(method, path, jsonBody, token, ct).ConfigureAwait(false);
    }

    private Task<OperationResult<T>> SendUnauthedAsync<T>(string method, string path, string? jsonBody, CancellationToken ct)
        => SendAsync<T>(method, path, jsonBody, null, ct);

    private async Task<OperationResult<T>> SendAsync<T>(string method, string path, string? jsonBody, string? token, CancellationToken ct)
    {
        HttpRequestMessage? request = null;
        try
        {
            request = new HttpRequestMessage(new HttpMethod(method), BaseUrl + path);
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            if (jsonBody is not null)
            {
                request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
            }

            using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
            return await ParseEnvelopeAsync<T>(response, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return OperationResult<T>.Fail(ErrorCode.Timeout, "Сервер EHOT не ответил вовремя.");
        }
        catch (HttpRequestException ex)
        {
            log.Warn("EhotAccount", $"{method} {path}: {ex.Message}");
            return OperationResult<T>.Fail(ErrorCode.Network, "Не удалось связаться с сервером EHOT. Проверьте соединение.");
        }
        finally
        {
            request?.Dispose();
        }
    }

    private async Task<OperationResult<T>> ParseEnvelopeAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        EnvelopeHeader? header = null;
        try
        {
            header = JsonSerializer.Deserialize<EnvelopeHeader>(body, Json);
        }
        catch (JsonException)
        {
            // ниже разберёмся по статусу
        }

        if (header?.Ok == true)
        {
            try
            {
                var payload = JsonSerializer.Deserialize<T>(body, Json);
                return payload is null
                    ? OperationResult<T>.Fail(ErrorCode.Unknown, "Пустой ответ сервера.")
                    : OperationResult<T>.Ok(payload);
            }
            catch (JsonException ex)
            {
                log.Warn("EhotAccount", $"Не разобран ответ сервера: {ex.Message}");
                return OperationResult<T>.Fail(ErrorCode.Unknown, "Сервер вернул неожиданный ответ.");
            }
        }

        var message = header?.Error ?? $"Сервер вернул {(int)response.StatusCode}.";
        if ((int)response.StatusCode == 401)
        {
            return OperationResult<T>.Fail(ErrorCode.AuthRequired, message);
        }

        if ((int)response.StatusCode == 404)
        {
            return OperationResult<T>.Fail(ErrorCode.NotFound, message);
        }

        if ((int)response.StatusCode == 409)
        {
            return OperationResult<T>.Fail(ErrorCode.Conflict, message);
        }

        return OperationResult<T>.Fail(ErrorCode.Network, message);
    }

    private async Task<OperationResult<EhotPlayer>> ParseProfileAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var result = await ParseEnvelopeAsync<ProfileResponse>(response, ct).ConfigureAwait(false);
        if (!result.IsSuccess || result.Value?.Player is null)
        {
            return OperationResult<EhotPlayer>.Fail(result.Code, result.Message ?? "Сервер не ответил.");
        }

        SetCurrent(result.Value.Player);
        return OperationResult<EhotPlayer>.Ok(result.Value.Player);
    }

    // --- DTO ответов ------------------------------------------------------

    private sealed class EnvelopeHeader
    {
        [JsonPropertyName("ok")] public bool Ok { get; set; }
        [JsonPropertyName("error")] public string? Error { get; set; }
    }

    private sealed class AuthResponse
    {
        [JsonPropertyName("token")] public string? Token { get; set; }
        [JsonPropertyName("player")] public EhotPlayer? Player { get; set; }
    }

    private sealed class ProfileResponse
    {
        [JsonPropertyName("player")] public EhotPlayer? Player { get; set; }
    }

    private sealed class FriendsResponse
    {
        [JsonPropertyName("friends")] public List<EhotPlayer>? Friends { get; set; }
    }

    private sealed class RequestsResponse
    {
        [JsonPropertyName("incoming")] public List<EhotFriendRequest>? Incoming { get; set; }
        [JsonPropertyName("outgoing")] public List<EhotFriendRequest>? Outgoing { get; set; }
    }

    private sealed class FriendRequestResponse
    {
        [JsonPropertyName("request")] public EhotFriendRequest? Request { get; set; }
        [JsonPropertyName("friend")] public EhotPlayer? Friend { get; set; }
    }

    private sealed class RespondResponse
    {
        [JsonPropertyName("friend")] public EhotPlayer? Friend { get; set; }
    }

    private sealed class MessagesResponse
    {
        [JsonPropertyName("messages")] public List<EhotMessage>? Messages { get; set; }
    }

    private sealed class MessageResponse
    {
        [JsonPropertyName("message")] public EhotMessage? Message { get; set; }
    }

    private sealed class UnreadItem
    {
        [JsonPropertyName("nick")] public string Nick { get; set; } = string.Empty;
        [JsonPropertyName("count")] public int Count { get; set; }
    }

    private sealed class UnreadResponse
    {
        [JsonPropertyName("items")] public List<UnreadItem>? Items { get; set; }
    }

    private sealed class OkResponse
    {
        [JsonPropertyName("ok")] public bool Ok { get; set; }
    }

    private sealed class RoomsResponse
    {
        [JsonPropertyName("rooms")] public List<EhotRoom>? Rooms { get; set; }
    }

    private sealed class RoomResponse
    {
        [JsonPropertyName("room")] public EhotRoom? Room { get; set; }
    }

    private sealed class RateResponse
    {
        [JsonPropertyName("reputation")] public EhotReputation? Reputation { get; set; }
    }

    private sealed class AchievementsResponse
    {
        [JsonPropertyName("achievements")] public List<EhotAchievement>? Achievements { get; set; }
    }
}
