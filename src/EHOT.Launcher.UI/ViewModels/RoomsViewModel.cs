using System.Collections.ObjectModel;
using System.Net;
using System.Net.Sockets;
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
    private readonly GameSessionBus _bus;
    private readonly ILanDiscoveryService _lan;
    private readonly DispatcherTimer _heartbeatTimer;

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
        EhotAuthViewModel auth)
    {
        _ehot = ehot;
        _toasts = toasts;
        _log = log;
        _clipboard = clipboard;
        _state = state;
        _rooms = rooms;
        _join = join;
        _bus = bus;
        _lan = lan;
        Auth = auth;

        _ehot.Changed += OnEhotChanged;
        _rooms.Changed += OnFriendRoomsChanged;

        // Раз в 15 секунд: держим свою комнату открытой на сервере комнат.
        _heartbeatTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _heartbeatTimer.Tick += async (_, _) => await HeartbeatAsync().ConfigureAwait(true);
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
    private string _myRoomAddress = string.Empty;

    public bool IsSignedIn => _ehot.Current is not null;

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
        }

        OnPropertyChanged(nameof(HasFriendRooms));
        OnPropertyChanged(nameof(NoFriendRooms));
        _ = ScanLocalWorldsAsync(ct);
    }

    public override Task OnNavigatedFromAsync()
    {
        _heartbeatTimer.Stop();
        return Task.CompletedTask;
    }

    private void OnEhotChanged()
    {
        RefreshProfileState();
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
            ClearMyRoom();
        }
    }

    private void OnFriendRoomsChanged()
    {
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
        DetectedAddressLabel = HasLocalWorlds ? LocalWorlds[0].Address : string.Empty;
        return HasLocalWorlds ? LocalWorlds[0].Address : null;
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
        if (mine is not null)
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
        IsRoomsBusy = true;
        RoomsError = string.Empty;
        try
        {
            string? address = null;
            if (ShowAddressOverride && RoomAddress.Normalize(RoomAddressOverride) is { } manual)
            {
                address = manual; // режим «у меня свой туннель»
            }
            else
            {
                address = await DetectAddressAsync(ct).ConfigureAwait(true);
            }

            if (address is null)
            {
                RoomsError = "Не нашли открытый мир. Запустите Minecraft, откройте мир «Для сети» "
                             + "(или запустите сервер на этом ПК) — и нажмите ещё раз: адрес подставится сам.";
                return;
            }

            var mcVersion = _state.CurrentProfile?.MinecraftVersion
                ?? _state.Profiles
                    .OrderByDescending(p => p.LastLaunchedAt ?? DateTimeOffset.MinValue)
                    .Select(p => (string?)p.MinecraftVersion)
                    .FirstOrDefault();
            var name = string.IsNullOrWhiteSpace(RoomNameInput) ? null : RoomNameInput.Trim();
            var result = await _ehot.OpenRoomAsync(address, name, mcVersion, ct).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                RoomsError = result.Message ?? "Комната не открылась.";
                return;
            }

            ApplyMyRoom(result.Value!);
            RoomNameInput = string.Empty;
            _toasts.Success("Комната открыта",
                $"Адрес {address} определён автоматически. Друзья видят вас в «Комнатах» — вход в один клик.");
        }
        finally
        {
            IsRoomsBusy = false;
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

            ClearMyRoom();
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
        if (MyRoomAddress.Length > 0 && await _clipboard.SetTextAsync(MyRoomAddress).ConfigureAwait(true))
        {
            _toasts.Success("Скопировано", MyRoomAddress);
        }
    }

    [RelayCommand]
    private async Task CopyRoomAddressAsync(EhotRoomRow? row)
    {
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
            var beat = await _ehot.HeartbeatRoomAsync().ConfigureAwait(true);
            if (beat.Code == ErrorCode.NotFound)
            {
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
    }

    private void ClearMyRoom()
    {
        HasMyRoom = false;
        MyRoomName = string.Empty;
        MyRoomAddress = string.Empty;
    }

    public void Dispose()
    {
        _ehot.Changed -= OnEhotChanged;
        _rooms.Changed -= OnFriendRoomsChanged;
        _heartbeatTimer.Stop();
    }
}

/// <summary>Строка списка локальных миров: MOTD рекламы и адрес для быстрого входа.</summary>
public sealed class LanWorldRow(LanWorld world)
{
    public string Motd => string.IsNullOrWhiteSpace(world.Motd) ? "Мир локальной сети" : world.Motd;
    public string Address => world.Address;
    public string Port => world.AdvertisedPort;
}
