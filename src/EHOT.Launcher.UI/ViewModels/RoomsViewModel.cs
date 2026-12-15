using System.Collections.ObjectModel;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Text.Json;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EHOT.Launcher.Auth;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Models;
using EHOT.Launcher.Core.Results;
using EHOT.Launcher.Core.Platform;
using EHOT.Launcher.Network;
using EHOT.Launcher.UI.Services;

namespace EHOT.Launcher.UI.ViewModels;

/// <summary>
/// Вкладка «Комнаты»: комнаты друзей (вход в один клик), своя комната и миры локальной сети.
/// Адрес своей комнаты лаунчер определяет сам (реклама LAN-мира или локальный порт Minecraft):
/// пользователь вводит только название. Ручной ввод оставлен лишь как редкий режим «внешний адрес».
/// </summary>
public sealed partial class RoomsViewModel : ViewModelBase, IDisposable
{
    private static readonly int[] ProbePorts = [25565, 25566, 25567, 25568, 25569, 25570];

    private readonly IEhotAccountService _ehot;
    private readonly IToastService _toasts;
    private readonly ILogService _log;
    private readonly IClipboardService _clipboard;
    private readonly IAppState _state;
    private readonly FriendRoomsState _rooms;
    private readonly RoomJoinService _join;
    private readonly IRoomInternetRelay? _relay;
    private readonly GameSessionBus _bus;
    private readonly ILanDiscoveryService _lan;
    private readonly DispatcherTimer _heartbeatTimer;
    private readonly DispatcherTimer _pendingTimer;
    private bool _isPublishingPending;
    private readonly IAppPaths? _paths;
    private readonly HashSet<string> _favorites = new(StringComparer.OrdinalIgnoreCase);
    private string? _favoritesUser;

    public ObservableCollection<EhotRoomRow> VisibleFriendRooms { get; } = [];

    [ObservableProperty]
    private string _roomTab = "all";

    public bool ShowLocalList => RoomTab == "all";
    public bool HasVisibleFriendRooms => VisibleFriendRooms.Count > 0;
    public bool NoVisibleFriendRooms => VisibleFriendRooms.Count == 0;
    public string RoomCountLabel => $"Комнат друзей: {FriendRooms.Count}";
    public string EmptyRoomLabel => RoomTab == "favorites"
        ? "Нет доступных избранных комнат. Нажмите звезду у комнаты друга."
        : "Открытых комнат друзей пока нет.";

    partial void OnRoomTabChanged(string value) => RefreshVisibleRooms();

    [RelayCommand]
    private void SelectRoomTab(string tab)
    {
        if (tab is "all" or "friends" or "favorites") RoomTab = tab;
    }

    [RelayCommand]
    private void ToggleFavoriteRoom(EhotRoomRow? row)
    {
        if (row is null) return;
        EnsureFavoritesLoaded();
        if (!_favorites.Add(row.HostNick)) _favorites.Remove(row.HostNick);
        SaveFavorites();
        RefreshVisibleRooms();
    }

    private string? FavoritesFile => _paths is null || string.IsNullOrWhiteSpace(_ehot.Current?.Uuid)
        ? null
        : Path.Combine(_paths.AppDataDirectory, "room-favorites.json");

    private void EnsureFavoritesLoaded()
    {
        var user = _ehot.Current?.Uuid;
        if (string.Equals(_favoritesUser, user, StringComparison.Ordinal)) return;
        _favoritesUser = user;
        _favorites.Clear();
        try
        {
            if (FavoritesFile is { } path && File.Exists(path))
            {
                var all = JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(path));
                if (all is not null && user is not null && all.TryGetValue(user, out var names))
                    _favorites.UnionWith(names);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _log.Info("RoomsFavorites", $"Не удалось загрузить избранное: {ex.Message}");
        }
    }

    private void SaveFavorites()
    {
        if (FavoritesFile is not { } path || _favoritesUser is null) return;
        try
        {
            var all = File.Exists(path)
                ? JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(path)) ?? new()
                : new Dictionary<string, string[]>();
            all[_favoritesUser] = [.. _favorites];
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(all));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _log.Info("RoomsFavorites", $"Не удалось сохранить избранное: {ex.Message}");
            _toasts.Warning("Избранное", "Не удалось сохранить избранные комнаты на этом устройстве.");
        }
    }

    private void RefreshVisibleRooms()
    {
        EnsureFavoritesLoaded();
        VisibleFriendRooms.Clear();
        foreach (var row in FriendRooms)
        {
            row.IsFavorite = _favorites.Contains(row.HostNick);
            if (RoomTab != "favorites" || row.IsFavorite) VisibleFriendRooms.Add(row);
        }
        OnPropertyChanged(nameof(ShowLocalList));
        OnPropertyChanged(nameof(HasVisibleFriendRooms));
        OnPropertyChanged(nameof(NoVisibleFriendRooms));
        OnPropertyChanged(nameof(EmptyRoomLabel));
        OnPropertyChanged(nameof(RoomCountLabel));
    }


    public RoomsViewModel(
        IEhotAccountService ehot,
        IToastService toasts,
        ILogService log,
        IClipboardService clipboard,
        IAppState state,
        FriendRoomsState rooms,
        RoomJoinService join,
        GameSessionBus bus,
        ILanDiscoveryService lan,
        EhotAuthViewModel auth,
        IAppPaths? paths = null,
        IRoomInternetRelay? relay = null)
    {
        _ehot = ehot;
        _toasts = toasts;
        _log = log;
        _clipboard = clipboard;
        _state = state;
        _rooms = rooms;
        _join = join;
        _relay = relay;
        _bus = bus;
        _lan = lan;
        Auth = auth;
        _paths = paths;

        _ehot.Changed += OnEhotChanged;
        _rooms.Changed += OnFriendRoomsChanged;

        // Раз в 15 секунд: держим свою комнату открытой на сервере комнат.
        _heartbeatTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _heartbeatTimer.Tick += async (_, _) => await HeartbeatAsync().ConfigureAwait(true);

        // Комната-ожидание: мир ещё не открыт для сети, но комнату уже можно создать.
        // Таймер не привязан к вкладке: создал комнату → ушёл в «Играть» → запустил игру →
        // открыл мир — лаунчер сам найдёт его и опубликует комнату для друзей.
        _pendingTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _pendingTimer.Tick += async (_, _) => await PollPendingRoomAsync().ConfigureAwait(true);
    }

    /// <summary>Карточка входа в EHOT (общая с профилем и «Чатами»).</summary>
    public EhotAuthViewModel Auth { get; }

    /// <summary>Комнаты друзей — прямой бинд на общий источник.</summary>
    public ObservableCollection<EhotRoomRow> FriendRooms => _rooms.FriendRooms;

    /// <summary>Миры, открытые «Для сети» на этом ПК или в локальной сети.</summary>
    public ObservableCollection<LanWorldRow> LocalWorlds { get; } = [];

    [ObservableProperty]
    private string _roomNameInput = string.Empty;

    [ObservableProperty]
    private string _roomsError = string.Empty;

    [ObservableProperty]
    private bool _isRoomsBusy;

    [ObservableProperty]
    private bool _isScanningLocal;

    [ObservableProperty]
    private bool _hasLocalWorlds;

    [ObservableProperty]
    private string _detectedAddressLabel = string.Empty;

    /// <summary>Редкий режим: свой туннель (playit.gg и podobnoe). По умолчанию адрес определяет лаунчер.</summary>
    [ObservableProperty]
    private bool _showAddressOverride;

    [RelayCommand]
    private void ToggleAddressOverride() => ShowAddressOverride = !ShowAddressOverride;

    [ObservableProperty]
    private string _roomAddressOverride = string.Empty;

    [ObservableProperty]
    private bool _hasMyRoom;

    [ObservableProperty]
    private string _myRoomName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MyRoomIsLocal))]
    private string _myRoomAddress = string.Empty;

    public bool MyRoomIsLocal => RoomAddress.IsLocalOnly(MyRoomAddress);

    /// <summary>Комната создана, но мир ещё не открыт: лаунчер ждёт и опубликует её сам.</summary>
    [ObservableProperty]
    private bool _isPendingRoom;

    [ObservableProperty]
    private string _pendingRoomName = string.Empty;

    [ObservableProperty]
    private string _pendingStatusText = string.Empty;

    public bool IsSignedIn => _ehot.Current is not null;

    /// <summary>Форма создания видна, только когда нет ни живой комнаты, ни ожидающей.</summary>
    public bool ShowCreateForm => !HasMyRoom && !IsPendingRoom;

    [ObservableProperty]
    private bool _isRoomManagementExpanded;

    partial void OnIsPendingRoomChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowCreateForm));
        if (value) IsRoomManagementExpanded = true;
    }

    partial void OnHasMyRoomChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowCreateForm));
        if (value) IsRoomManagementExpanded = true;
    }

    public bool HasFriendRooms => _rooms.FriendRooms.Count > 0;

    public bool NoFriendRooms => _rooms.FriendRooms.Count == 0;

    public override async Task OnNavigatedToAsync(CancellationToken ct = default)
    {
        await _ehot.LoadSessionAsync(ct).ConfigureAwait(true);
        RefreshProfileState();
        if (IsSignedIn)
        {
            _rooms.StartPolling();
            await _rooms.RefreshAsync(ct).ConfigureAwait(true);
            await LoadMyRoomAsync(ct).ConfigureAwait(true);
            _heartbeatTimer.Start();
            if (IsPendingRoom)
            {
                _pendingTimer.Start();
            }
        }

        OnPropertyChanged(nameof(HasFriendRooms));
        OnPropertyChanged(nameof(NoFriendRooms));
        _ = ScanLocalWorldsAsync(ct);
    }

    public override Task OnNavigatedFromAsync()
    {
        // Комната-ожидание живёт вне вкладки: если её таймер остановить здесь,
        // опубликованная позже комната останется без heartbeat и сервер забудет её
        // раньше, чем друг успеет войти.
        if (!HasMyRoom && !IsPendingRoom) _heartbeatTimer.Stop();
        return Task.CompletedTask;
    }

    private void OnEhotChanged()
    {
        RefreshProfileState();
        RefreshVisibleRooms();
        OnPropertyChanged(nameof(HasFriendRooms));
        OnPropertyChanged(nameof(NoFriendRooms));
    }

    private void RefreshProfileState()
    {
        OnPropertyChanged(nameof(IsSignedIn));
        if (!IsSignedIn)
        {
            RoomsError = string.Empty;
            RoomNameInput = string.Empty;
            _relay?.StopHost();
            _relay?.StopGuest();
            _heartbeatTimer.Stop();
            ClearMyRoom();
            CancelPendingRoom(silent: true);
        }
    }

    private void OnFriendRoomsChanged()
    {
        RefreshVisibleRooms();
        OnPropertyChanged(nameof(HasFriendRooms));
        OnPropertyChanged(nameof(NoFriendRooms));
    }

    // --- Локальные миры ---------------------------------------------------

    /// <summary>
    /// Слушаем рекламу LAN-миров (multicast 224.0.2.60:4445) и, если тишина, пробуем локальные порты
    /// Minecraft: мир, открытый «Для сети», видно без ручного ввода адреса.
    /// </summary>
    [RelayCommand]
    private async Task ScanLocalWorldsAsync(CancellationToken ct = default)
    {
        // Защита только для фонового обновления списка: открытие комнаты не должно
        // зависеть от того, идёт ли сейчас фоновый скан (на быстрых машинах была гонка).
        if (IsScanningLocal)
        {
            return;
        }

        IsScanningLocal = true;
        try
        {
            await DetectAddressAsync(ct).ConfigureAwait(true);
        }
        finally
        {
            IsScanningLocal = false;
        }
    }

    /// <summary>
    /// Находит адрес открытого мира: реклама LAN-миров, а при тишине — TCP-проб локальных портов.
    /// Вызывается и фоновым сканом, и открытием комнаты напрямую (без защиты от повтора).
    /// </summary>
    private async Task<string?> DetectAddressAsync(CancellationToken ct)
    {
        var worlds = await _lan.DiscoverAsync(TimeSpan.FromSeconds(2.5), ct).ConfigureAwait(true);
        var rows = worlds.Select(w => new LanWorldRow(w)).ToList();

        if (rows.Count == 0)
        {
            var probed = await ProbeLocalServerAsync(ct).ConfigureAwait(true);
            if (probed is not null)
            {
                rows.Add(new LanWorldRow(new LanWorld("Мир Minecraft на этом ПК", probed, probed.Split(':')[1], true)));
            }
        }

        LocalWorlds.Clear();
        foreach (var row in rows)
        {
            LocalWorlds.Add(row);
        }

        HasLocalWorlds = LocalWorlds.Count > 0;
        // LAN discovery also sees worlds on other computers. Never relay one of those
        // as if it were the user's own; look for a local-address advertisement.
        var ownAddress = _relay is null ? LocalWorlds.FirstOrDefault()?.Address
            : LocalWorlds.Select(r => r.Address).FirstOrDefault(IsAddressOnThisMachine);
        if (ownAddress is null && _relay is not null)
            ownAddress = await ProbeLocalServerAsync(ct).ConfigureAwait(true);
        DetectedAddressLabel = ownAddress ?? string.Empty;
        return ownAddress;
    }

    private static bool IsAddressOnThisMachine(string address)
    {
        var parts = address.Split(':');
        if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out var ip)) return false;
        return IPAddress.IsLoopback(ip) || NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Any(a => a.Address.Equals(ip));
    }

    /// <summary>Тихий TCP-проб локальных портов Minecraft: реклама LAN могла не дойти (VPN, фаервол).</summary>
    private static async Task<string?> ProbeLocalServerAsync(CancellationToken ct)
    {
        foreach (var port in ProbePorts)
        {
            if (ct.IsCancellationRequested)
            {
                return null;
            }

            try
            {
                using var tcp = new TcpClient();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromMilliseconds(350));
                await tcp.ConnectAsync(IPAddress.Loopback, port, timeout.Token).ConfigureAwait(false);
                return $"127.0.0.1:{port}";
            }
            catch
            {
                // порт закрыт — пробуем следующий
            }
        }

        return null;
    }

    /// <summary>«Войти» в локальный мир: тот же быстрый вход, что и в комнату друга.</summary>
    [RelayCommand]
    private async Task JoinLocalWorldAsync(LanWorldRow? row, CancellationToken ct = default)
    {
        if (row is null)
        {
            return;
        }

        await _join.JoinAsync(row.Address, "локальная сеть", ct).ConfigureAwait(true);
    }

    // --- Моя комната ------------------------------------------------------

    private async Task LoadMyRoomAsync(CancellationToken ct)
    {
        var result = await _ehot.GetRoomsAsync(ct).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            return; // тихо: фоновый опрос
        }

        var mine = result.Value?.FirstOrDefault(r => r.Mine);
        if (mine is not null && RoomInternetRelay.IsRelayRoom(mine.Address) && _relay is not null && !_relay.IsHosting)
        {
            // A launcher restart cannot restore the previous local world port safely.
            await _ehot.CloseRoomAsync(ct).ConfigureAwait(true);
            ClearMyRoom();
        }
        else if (mine is not null)
        {
            ApplyMyRoom(mine);
        }
        else
        {
            ClearMyRoom();
        }
    }

    [RelayCommand]
    private async Task RefreshAsync(CancellationToken ct)
    {
        if (!IsSignedIn)
        {
            return;
        }

        await _rooms.RefreshAsync(ct).ConfigureAwait(true);
        await LoadMyRoomAsync(ct).ConfigureAwait(true);
        await ScanLocalWorldsAsync(ct).ConfigureAwait(true);
    }

    /// <summary>
    /// Открыть комнату: адрес лаунчер определяет сам — реклама LAN-мира или локальный порт Minecraft.
    /// Пользователь вводит только название (и всё): раньше сюда приходилось вставлять адрес туннеля руками.
    /// </summary>
    [RelayCommand]
    private async Task OpenRoomAsync(CancellationToken ct)
    {
        // Комната уже ожидает мир — повторное нажатие означает «проверить сейчас».
        if (IsPendingRoom)
        {
            await PollPendingRoomAsync(ct).ConfigureAwait(true);
            return;
        }

        IsRoomsBusy = true;
        RoomsError = string.Empty;
        try
        {
            string? address = null;
            if (ShowAddressOverride)
            {
                address = RoomAddress.Normalize(RoomAddressOverride);
                if (address is null)
                {
                    RoomsError = "Укажите корректный адрес и порт туннеля или VPN, например host:25565.";
                    return;
                }
            }
            else
            {
                address = await DetectAddressAsync(ct).ConfigureAwait(true);
            }

            var name = string.IsNullOrWhiteSpace(RoomNameInput) ? null : RoomNameInput.Trim();

            if (address is null)
            {
                // Мир ещё не открыт — не повод отказывать: создаём комнату-ожидание.
                // Как только игрок откроет мир «Для сети», она сама появится у друзей.
                StartPendingRoom(name);
                return;
            }

            var result = await PublishRoomAsync(address, name, !ShowAddressOverride, ct).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                RoomsError = result.Message ?? "Комната не открылась.";
                return;
            }

            ApplyMyRoom(result.Value!);
            RoomNameInput = string.Empty;
            if (RoomInternetRelay.IsRelayRoom(result.Value!.Address))
                _toasts.Success("Интернет-комната создана", "Реле запускается. Друзья смогут подключиться из раздела «Комнаты».");
            else if (RoomAddress.IsLocalOnly(address))
                _toasts.Warning("Комната в локальной сети", "Для друзей в другом месте нужен общий VPN или внешний туннель и его адрес.");
            else
                _toasts.Success("Комната опубликована", "Адрес доступен друзьям; подключение зависит от настроек сети.");
        }
        finally
        {
            IsRoomsBusy = false;
        }
    }

    private async Task<OperationResult<EhotRoom>> PublishRoomAsync(string address, string? name, bool automatic, CancellationToken ct)
    {
        if (!automatic || _relay is null)
            return await _ehot.OpenRoomAsync(address, name, CurrentMcVersion(), ct).ConfigureAwait(true);
        // Only expose a world actually hosted on this device, never a neighbour's LAN server.
        var parts = address.Split(':');
        if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out _) ||
            !int.TryParse(parts[1], out var port) || port is < 1 or > 65535 ||
            !IsAddressOnThisMachine(address))
            return OperationResult<EhotRoom>.Fail(ErrorCode.Validation, "Найден не локальный мир этого компьютера. Откройте свой мир для сети.");
        try
        {
            using var probe = new TcpClient();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            await probe.ConnectAsync(IPAddress.Loopback, port, timeout.Token).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            return OperationResult<EhotRoom>.Fail(ErrorCode.Network, "Мир не отвечает на этом компьютере. Откройте его для сети и попробуйте снова.");
        }
        var result = await _ehot.OpenRoomAsync(RoomInternetRelay.RoomMarker, name, CurrentMcVersion(), ct).ConfigureAwait(true);
        if (!result.IsSuccess) return result;
        try
        {
            await _relay.StartHostAsync(port, ct).ConfigureAwait(true);
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _relay.StopHost();
            await _ehot.CloseRoomAsync(CancellationToken.None).ConfigureAwait(true);
            throw;
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or SocketException or TimeoutException)
        {
            // Do not leave an advertised room that has no relay.
            _relay.StopHost();
            await _ehot.CloseRoomAsync(CancellationToken.None).ConfigureAwait(true);
            return OperationResult<EhotRoom>.Fail(ErrorCode.Network, "Реле недоступно: " + ex.Message);
        }
    }

    private string? CurrentMcVersion()
        => _state.CurrentProfile?.MinecraftVersion
           ?? _state.Profiles
               .OrderByDescending(p => p.LastLaunchedAt ?? DateTimeOffset.MinValue)
               .Select(p => (string?)p.MinecraftVersion)
               .FirstOrDefault();

    // --- Комната-ожидание --------------------------------------------------

    private void StartPendingRoom(string? name)
    {
        IsPendingRoom = true;
        PendingRoomName = string.IsNullOrWhiteSpace(name) ? "Моя комната" : name;
        UpdatePendingStatus();
        _pendingTimer.Start();
        _toasts.Show("Комната ждёт мир",
            _relay is null ? "Запустите Minecraft и откройте мир «Для сети». Для игры через интернет нужен общий VPN или внешний туннель." : "Запустите Minecraft и откройте мир «Для сети» — интернет-реле подключится автоматически.");
    }

    private void UpdatePendingStatus()
    {
        PendingStatusText = _bus.Current is null
            ? "Запустите игру и откройте мир «Для сети» — лаунчер найдёт его и опубликует комнату сам."
            : "Игра запущена. Откройте мир «Для сети» (Esc → «Открыть для сети») — комната оживёт автоматически.";
    }

    /// <summary>
    /// Тик комнаты-ожидания: ищем открытый мир и, если нашли, публикуем комнату.
    /// Провал публикации не теряет комнату: ожидаем дальше и повторим на следующем тике.
    /// Публичный — тесты дёргают его напрямую вместо ожидания таймера.
    /// </summary>
    public async Task PollPendingRoomAsync(CancellationToken ct = default)
    {
        if (!IsPendingRoom || _isPublishingPending)
        {
            return;
        }

        if (!IsSignedIn)
        {
            CancelPendingRoom(silent: true);
            return;
        }

        _isPublishingPending = true;
        try
        {
            UpdatePendingStatus();
            var address = await DetectAddressAsync(ct).ConfigureAwait(true);
            if (address is null)
            {
                return; // мир ещё не открыт — попробуем на следующем тике
            }

            var name = string.IsNullOrWhiteSpace(PendingRoomName) ? null : PendingRoomName;
            var result = await PublishRoomAsync(address, name, !ShowAddressOverride, ct).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                RoomsError = result.Message ?? "Комната не открылась — пробую ещё раз автоматически.";
                return; // остаёмся в ожидании: следующий тик повторит публикацию
            }

            _pendingTimer.Stop();
            IsPendingRoom = false;
            RoomsError = string.Empty;
            RoomNameInput = string.Empty;
            ApplyMyRoom(result.Value!);
            if (RoomInternetRelay.IsRelayRoom(result.Value!.Address))
                _toasts.Success("Интернет-комната создана", "Мир найден, реле запускается.");
            else if (RoomAddress.IsLocalOnly(address))
                _toasts.Warning("Найден локальный мир", "Друзьям в другой сети нужен общий VPN или внешний туннель.");
            else
                _toasts.Success("Комната опубликована", "Мир найден; проверьте доступность адреса для друзей.");
        }
        finally
        {
            _isPublishingPending = false;
        }
    }

    /// <summary>«Отменить» на карточке ожидания: комната не будет создана.</summary>
    [RelayCommand]
    private void CancelPendingRoom() => CancelPendingRoom(silent: false);

    private void CancelPendingRoom(bool silent)
    {
        if (!IsPendingRoom)
        {
            return;
        }

        _pendingTimer.Stop();
        IsPendingRoom = false;
        PendingRoomName = string.Empty;
        PendingStatusText = string.Empty;
        if (!silent)
        {
            _toasts.Show("Отменено", "Комната не будет создана.");
        }
    }

    [RelayCommand]
    private async Task CloseRoomAsync(CancellationToken ct)
    {
        IsRoomsBusy = true;
        try
        {
            var result = await _ehot.CloseRoomAsync(ct).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                _toasts.Error("Не закрылось", result.Message ?? "Попробуйте ещё раз.");
                return;
            }

            _relay?.StopHost();
            ClearMyRoom();
            IsRoomManagementExpanded = false;
            _toasts.Success("Комната закрыта", "Друзья больше не видят вас в списке.");
        }
        finally
        {
            IsRoomsBusy = false;
            await _rooms.RefreshAsync(ct).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task CopyMyRoomAddressAsync()
    {
        if (RoomInternetRelay.IsRelayRoom(MyRoomAddress))
        {
            _toasts.Show("Интернет-комната", "Друзья подключаются кнопкой в лаунчере, копировать адрес не нужно.");
            return;
        }
        if (MyRoomAddress.Length > 0 && await _clipboard.SetTextAsync(MyRoomAddress).ConfigureAwait(true))
        {
            _toasts.Success("Скопировано", MyRoomAddress);
        }
    }

    [RelayCommand]
    private async Task CopyRoomAddressAsync(EhotRoomRow? row)
    {
        if (row is not null && RoomInternetRelay.IsRelayRoom(row.Address))
        {
            _toasts.Show("Интернет-комната", "Подключайтесь кнопкой «Присоединиться» в лаунчере.");
            return;
        }
        if (row is not null && await _clipboard.SetTextAsync(row.Address).ConfigureAwait(true))
        {
            _toasts.Success("Скопировано", row.Address);
        }
    }

    /// <summary>«Войти»: запускает последнюю версию с --quickPlayMultiplayer <адрес>.</summary>
    [RelayCommand]
    private async Task JoinRoomAsync(EhotRoomRow? row, CancellationToken ct)
    {
        if (row is null)
        {
            return;
        }

        await _join.JoinAsync(row.Address, row.HostNick, ct).ConfigureAwait(true);
    }

    private async Task HeartbeatAsync()
    {
        if (!IsSignedIn || !HasMyRoom)
        {
            return;
        }

        try
        {
            if (RoomInternetRelay.IsRelayRoom(MyRoomAddress) && _relay is not null && !_relay.IsHosting)
            {
                await _ehot.CloseRoomAsync().ConfigureAwait(true);
                ClearMyRoom();
                _toasts.Warning("Комната закрылась", "Связь с интернет-реле остановилась. Откройте комнату снова.");
                return;
            }
            var beat = await _ehot.HeartbeatRoomAsync().ConfigureAwait(true);
            if (beat.Code == ErrorCode.NotFound)
            {
                _relay?.StopHost();
                ClearMyRoom();
                _toasts.Warning("Комната закрылась",
                    "Сервер комнаты забыл о ней (лаунчер выключался). Откройте комнату снова.");
            }
        }
        catch (Exception ex)
        {
            _log.Info("EhotRooms", $"Heartbeat комнаты: {ex.Message}");
        }
    }

    private void ApplyMyRoom(EhotRoom room)
    {
        HasMyRoom = true;
        MyRoomName = room.Name;
        MyRoomAddress = room.Address;
        // Комната может опубликоваться, когда открыта другая вкладка (мир нашёл
        // таймер ожидания). Тогда heartbeat был остановлен при уходе со страницы —
        // запускаем его заново, иначе запись комнаты устареет через 180 секунд.
        if (IsSignedIn) _heartbeatTimer.Start();
    }

    private void ClearMyRoom()
    {
        HasMyRoom = false;
        MyRoomName = string.Empty;
        MyRoomAddress = string.Empty;
    }

    /// <summary>Для тестов: жив ли таймер продления комнаты.</summary>
    internal bool IsHeartbeatRunning => _heartbeatTimer.IsEnabled;

    public void Dispose()
    {
        _ehot.Changed -= OnEhotChanged;
        _rooms.Changed -= OnFriendRoomsChanged;
        _heartbeatTimer.Stop();
        _pendingTimer.Stop();
        _relay?.StopHost();
    }
}

/// <summary>Строка списка локальных миров: MOTD рекламы и адрес для быстрого входа.</summary>
public sealed class LanWorldRow(LanWorld world)
{
    public string Motd => string.IsNullOrWhiteSpace(world.Motd) ? "Мир локальной сети" : world.Motd;
    public string Address => world.Address;
    public string Port => world.AdvertisedPort;
}
