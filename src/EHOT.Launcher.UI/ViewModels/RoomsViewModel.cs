using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EHOT.Launcher.Auth;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Models;
using EHOT.Launcher.Core.Results;
using EHOT.Launcher.Core.Platform;
using EHOT.Launcher.UI.Services;

namespace EHOT.Launcher.UI.ViewModels;

/// <summary>
/// Вкладка «Комнаты»: комнаты друзей (вход в один клик) и своя комната.
/// Опрос списка комнат — общий FriendRoomsState, здесь только «моя» часть + heartbeat.
/// </summary>
public sealed partial class RoomsViewModel : ViewModelBase, IDisposable
{
    private readonly IEhotAccountService _ehot;
    private readonly IToastService _toasts;
    private readonly ILogService _log;
    private readonly IClipboardService _clipboard;
    private readonly IAppState _state;
    private readonly FriendRoomsState _rooms;
    private readonly RoomJoinService _join;
    private readonly GameSessionBus _bus;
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

    [ObservableProperty]
    private string _roomAddressInput = string.Empty;

    [ObservableProperty]
    private string _roomNameInput = string.Empty;

    [ObservableProperty]
    private string _roomsError = string.Empty;

    [ObservableProperty]
    private bool _isRoomsBusy;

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
            RoomAddressInput = string.Empty;
            RoomNameInput = string.Empty;
            ClearMyRoom();
        }
    }

    private void OnFriendRoomsChanged()
    {
        OnPropertyChanged(nameof(HasFriendRooms));
        OnPropertyChanged(nameof(NoFriendRooms));
    }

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
    }

    [RelayCommand]
    private async Task OpenRoomAsync(CancellationToken ct)
    {
        var address = RoomAddress.Normalize(RoomAddressInput);
        if (address is null)
        {
            RoomsError = $"Адрес вида host:port — например {RoomAddress.Example}.";
            return;
        }

        IsRoomsBusy = true;
        RoomsError = string.Empty;
        try
        {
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
            RoomAddressInput = string.Empty;
            RoomNameInput = string.Empty;
            _toasts.Success("Комната открыта", "Друзья видят вас в «Комнатах» — вход в один клик.");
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
