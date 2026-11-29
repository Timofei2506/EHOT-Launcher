using System.Collections.ObjectModel;
using System.Net.Http;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EHOT.Launcher.Auth;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Platform;
using EHOT.Launcher.Core.Results;
using EHOT.Launcher.Game.Launch;
using EHOT.Launcher.UI.Services;

namespace EHOT.Launcher.UI.ViewModels;

/// <summary>Строка в списке друзей.</summary>
public sealed partial class EhotFriendRow : ObservableObject
{
    public EhotFriendRow(EhotPlayer player)
    {
        Nick = player.Nick;
        Verified = player.VerifiedMojang;
        SkinUrl = player.SkinUrl;
        Since = player.Since;
    }

    public string Nick { get; }

    public bool Verified { get; }

    public string? SkinUrl { get; }

    public DateTimeOffset? Since { get; }

    public string Initial => Nick.Length > 0 ? Nick[..1].ToUpperInvariant() : "?";

    [ObservableProperty]
    private int _unreadCount;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private string? _skinPath;

    [ObservableProperty]
    private bool _hasUnread;

    partial void OnUnreadCountChanged(int value) => HasUnread = value > 0;
}

/// <summary>Заявка в друзья (входящая или исходящая).</summary>
public sealed partial class EhotRequestRow : ObservableObject
{
    public EhotRequestRow(EhotFriendRequest request)
    {
        Id = request.Id;
        Nick = request.Player.Nick;
        Verified = request.Player.VerifiedMojang;
        Created = request.CreatedAt.ToLocalTime().ToString("d MMMM", new System.Globalization.CultureInfo("ru-RU"));
    }

    public Guid Id { get; }

    public string Nick { get; }

    public bool Verified { get; }

    public string Created { get; }

    public string Initial => Nick.Length > 0 ? Nick[..1].ToUpperInvariant() : "?";
}

/// <summary>Сообщение в переписке.</summary>
public sealed record EhotMessageRow(string Body, string TimeLabel, bool Mine);

/// <summary>Строка «Комнаты»: друг в игре, куда можно зайти в один клик.</summary>
public sealed class EhotRoomRow
{
    public EhotRoomRow(EhotRoom room)
    {
        HostNick = room.HostNick;
        Name = room.Name;
        Address = room.Address;
        McVersion = room.McVersion;
    }

    public string HostNick { get; }

    public string Name { get; }

    public string Address { get; }

    public string? McVersion { get; }

    public string Initial => HostNick.Length > 0 ? HostNick[..1].ToUpperInvariant() : "?";

    public string DetailLine => McVersion is { Length: > 0 } v ? $"Minecraft {v}" : "Minecraft";
}

/// <summary>
/// Экосистема EHOT: вход и регистрация, профиль и скин, друзья и личные сообщения.
/// Общается с сервером через IEhotAccountService; токен хранится в защищённом хранилище ОС.
/// </summary>
public sealed partial class EhotViewModel : ViewModelBase, IDisposable
{
    private static readonly HttpClient SkinHttp = new() { Timeout = TimeSpan.FromSeconds(20) };

    private readonly IEhotAccountService _ehot;
    private readonly IToastService _toasts;
    private readonly ISkinFilePicker _skinPicker;
    private readonly IAppPaths _paths;
    private readonly ILogService _log;
    private readonly IAppState _state;
    private readonly IAccountSessionProvider _sessions;
    private readonly IGameLauncher _launcher;
    private readonly IClipboardService _clipboard;
    private readonly DispatcherTimer _unreadTimer;
    private readonly DispatcherTimer _chatTimer;
    private readonly DispatcherTimer _roomsTimer;
    private bool _loadingChat;

    public EhotViewModel(
        IEhotAccountService ehot,
        IToastService toasts,
        ISkinFilePicker skinPicker,
        IAppPaths paths,
        ILogService log,
        IAppState state,
        IAccountSessionProvider sessions,
        IGameLauncher launcher,
        IClipboardService clipboard)
    {
        _ehot = ehot;
        _toasts = toasts;
        _skinPicker = skinPicker;
        _paths = paths;
        _log = log;
        _state = state;
        _sessions = sessions;
        _launcher = launcher;
        _clipboard = clipboard;

        _ehot.Changed += OnEhotChanged;

        _unreadTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        _unreadTimer.Tick += async (_, _) => await RefreshUnreadAsync().ConfigureAwait(true);

        _chatTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _chatTimer.Tick += async (_, _) => await ReloadChatSilentlyAsync().ConfigureAwait(true);

        _roomsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _roomsTimer.Tick += async (_, _) => await TickRoomsAsync().ConfigureAwait(true);
    }

    // ---------- профиль ----------

    public bool IsSignedIn => _ehot.Current is not null;

    public string ProfileNick => _ehot.Current?.Nick ?? string.Empty;

    public bool ProfileVerified => _ehot.Current?.VerifiedMojang == true;

    public string ProfileStatusLine
        => !IsSignedIn ? string.Empty
            : ProfileVerified
                ? $"Mojang-аккаунт привязан{(_ehot.Current?.MojangName is { } m && m != ProfileNick ? $" ({m})" : string.Empty)}"
                : "EHOT-аккаунт · не привязан к лицензии";

    public string ProfileSince
        => _ehot.Current?.CreatedAt is { } created
            ? "В экосистеме с " + created.ToLocalTime().ToString("MMMM yyyy", new System.Globalization.CultureInfo("ru-RU"))
            : string.Empty;

    public string SkinSourceLine
        => _ehot.Current?.SkinSource switch
        {
            "mojang" => "Скин синхронизирован с Mojang",
            "custom" => "Собственный скин",
            _ => "Скина нет — будет стандартный персонаж"
        };

    [ObservableProperty]
    private string? _profileSkinPath;

    // ---------- вход ----------

    [ObservableProperty]
    private string _nick = string.Empty;

    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    private string _authError = string.Empty;

    [ObservableProperty]
    private bool _isAuthBusy;

    [ObservableProperty]
    private string _mojangAccessToken = string.Empty;

    // ---------- друзья ----------

    public ObservableCollection<EhotFriendRow> Friends { get; } = [];

    public ObservableCollection<EhotRequestRow> IncomingRequests { get; } = [];

    public ObservableCollection<EhotRequestRow> OutgoingRequests { get; } = [];

    [ObservableProperty]
    private string _newFriendNick = string.Empty;

    [ObservableProperty]
    private EhotFriendRow? _selectedFriend;

    [ObservableProperty]
    private int _unreadTotal;

    [ObservableProperty]
    private bool _hasUnreadTotal;

    public bool HasIncoming => IncomingRequests.Count > 0;

    public bool HasOutgoing => OutgoingRequests.Count > 0;

    public bool HasFriends => Friends.Count > 0;

    // ---------- комнаты ----------

    public ObservableCollection<EhotRoomRow> FriendRooms { get; } = [];

    [ObservableProperty]
    private bool _hasMyRoom;

    [ObservableProperty]
    private string _myRoomName = string.Empty;

    [ObservableProperty]
    private string _myRoomAddress = string.Empty;

    [ObservableProperty]
    private string _roomAddressInput = string.Empty;

    [ObservableProperty]
    private string _roomNameInput = string.Empty;

    [ObservableProperty]
    private string _roomsError = string.Empty;

    [ObservableProperty]
    private bool _isRoomsBusy;

    public bool HasFriendRooms => FriendRooms.Count > 0;

    public bool NoFriendRooms => !HasFriendRooms;

    // ---------- чат ----------

    public ObservableCollection<EhotMessageRow> Messages { get; } = [];

    [ObservableProperty]
    private string _draft = string.Empty;

    [ObservableProperty]
    private bool _isChatBusy;

    public bool HasSelectedFriend => SelectedFriend is not null;

    public string ChatHeader => SelectedFriend is null ? string.Empty : $"Переписка с {SelectedFriend.Nick}";

    // ---------- жизненный цикл ----------

    public override async Task OnNavigatedToAsync(CancellationToken ct = default)
    {
        await _ehot.LoadSessionAsync(ct).ConfigureAwait(true);
        RefreshProfileState();
        if (IsSignedIn)
        {
            await RefreshAllAsync(ct).ConfigureAwait(true);
        }

        _unreadTimer.Start();
        _chatTimer.Start();
        _roomsTimer.Start();
        if (IsSignedIn)
        {
            await RefreshRoomsAsync(ct).ConfigureAwait(true);
        }
    }

    public override Task OnNavigatedFromAsync()
    {
        _unreadTimer.Stop();
        _chatTimer.Stop();
        _roomsTimer.Stop();
        return Task.CompletedTask;
    }

    private void OnEhotChanged()
    {
        RefreshProfileState();
    }

    private void RefreshProfileState()
    {
        OnPropertyChanged(nameof(IsSignedIn));
        OnPropertyChanged(nameof(ProfileNick));
        OnPropertyChanged(nameof(ProfileVerified));
        OnPropertyChanged(nameof(ProfileStatusLine));
        OnPropertyChanged(nameof(ProfileSince));
        OnPropertyChanged(nameof(SkinSourceLine));
    }

    // ---------- команды: вход/регистрация ----------

    [RelayCommand]
    private Task SignInAsync(CancellationToken ct) => AuthenticateAsync(isRegister: false, ct);

    [RelayCommand]
    private Task RegisterAsync(CancellationToken ct) => AuthenticateAsync(isRegister: true, ct);

    private async Task AuthenticateAsync(bool isRegister, CancellationToken ct)
    {
        AuthError = string.Empty;
        if (string.IsNullOrWhiteSpace(Nick) || string.IsNullOrEmpty(Password))
        {
            AuthError = "Введите ник и пароль.";
            return;
        }

        IsAuthBusy = true;
        try
        {
            var result = isRegister
                ? await _ehot.RegisterAsync(Nick, Password, ct).ConfigureAwait(true)
                : await _ehot.SignInAsync(Nick, Password, ct).ConfigureAwait(true);

            if (!result.IsSuccess)
            {
                AuthError = result.Message ?? "Не удалось выполнить операцию.";
                return;
            }

            Password = string.Empty;
            _toasts.Success(isRegister ? "Аккаунт создан" : "С возвращением",
                $"Вы в EHOT как {result.Value!.Nick}.");
            await RefreshAllAsync(ct).ConfigureAwait(true);
            await DownloadProfileSkinAsync(ct).ConfigureAwait(true);
        }
        finally
        {
            IsAuthBusy = false;
        }
    }

    [RelayCommand]
    private async Task SignOutAsync(CancellationToken ct)
    {
        await _ehot.SignOutAsync(ct).ConfigureAwait(true);
        Friends.Clear();
        IncomingRequests.Clear();
        OutgoingRequests.Clear();
        Messages.Clear();
        SelectedFriend = null;
        UnreadTotal = 0;
        ProfileSkinPath = null;
        OnPropertyChanged(nameof(HasFriends));
        OnPropertyChanged(nameof(HasIncoming));
        OnPropertyChanged(nameof(HasOutgoing));
    }

    // ---------- команды: профиль и скин ----------

    [RelayCommand]
    private async Task UploadSkinAsync(CancellationToken ct)
    {
        var path = await _skinPicker.PickSkinAsync().ConfigureAwait(true);
        if (path is null)
        {
            return;
        }

        var result = await _ehot.UploadSkinAsync(path, ct).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            _toasts.Error("Скин не загружен", result.Message ?? "Проверьте файл (PNG 64×64 или 64×32).");
            return;
        }

        _toasts.Success("Скин обновлён", "Новый скин виден в профиле EHOT.");
        await DownloadProfileSkinAsync(ct).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RefreshMojangSkinAsync(CancellationToken ct)
    {
        var result = await _ehot.RefreshMojangSkinAsync(ct).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            _toasts.Warning("Скин не обновлён", result.Message ?? "У ника нет лицензионного профиля на Mojang.");
            return;
        }

        _toasts.Success("Скин синхронизирован", "Скин взят с вашего профиля Mojang.");
        await DownloadProfileSkinAsync(ct).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task LinkMojangAsync(CancellationToken ct)
    {
        var token = MojangAccessToken.Trim();
        if (token.Length < 20)
        {
            _toasts.Warning("Нужен токен", "Вставьте accessToken лицензионного аккаунта Minecraft.");
            return;
        }

        var result = await _ehot.LinkMojangAsync(token, ct).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            _toasts.Error("Mojang не принят", result.Message ?? "Проверьте токен.");
            return;
        }

        MojangAccessToken = string.Empty;
        _toasts.Success("Mojang привязан", "Теперь профиль показывает лицензию и тянет скин с Mojang.");
        RefreshProfileState();
        await DownloadProfileSkinAsync(ct).ConfigureAwait(true);
    }

    // ---------- команды: друзья ----------

    [RelayCommand]
    private async Task AddFriendAsync(CancellationToken ct)
    {
        var target = NewFriendNick.Trim();
        if (target.Length == 0)
        {
            return;
        }

        var result = await _ehot.SendFriendRequestAsync(target, ct).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            _toasts.Error("Заявка не отправлена", result.Message ?? "Неизвестная ошибка.");
            return;
        }

        NewFriendNick = string.Empty;
        _toasts.Success("Готово", $"Заявка для {result.Value!.Nick} отправлена (взаимные заявки сразу становятся дружбой).");
        await RefreshFriendsAsync(ct).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task AcceptRequestAsync(EhotRequestRow row, CancellationToken ct)
        => await RespondAsync(row, accept: true, ct).ConfigureAwait(true);

    [RelayCommand]
    private async Task DeclineRequestAsync(EhotRequestRow row, CancellationToken ct)
        => await RespondAsync(row, accept: false, ct).ConfigureAwait(true);

    private async Task RespondAsync(EhotRequestRow row, bool accept, CancellationToken ct)
    {
        var result = await _ehot.RespondToRequestAsync(row.Id, accept, ct).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            _toasts.Error("Не получилось", result.Message ?? "Заявка не обработана.");
            return;
        }

        if (accept)
        {
            _toasts.Success("Друг добавлен", $"Теперь вы и {row.Nick} — друзья в EHOT.");
        }

        await RefreshFriendsAsync(ct).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RemoveFriendAsync(EhotFriendRow row, CancellationToken ct)
    {
        var result = await _ehot.RemoveFriendAsync(row.Nick, ct).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            _toasts.Error("Не получилось", result.Message ?? "Друг не удалён.");
            return;
        }

        if (ReferenceEquals(SelectedFriend, row))
        {
            SelectedFriend = null;
            Messages.Clear();
            OnPropertyChanged(nameof(HasSelectedFriend));
            OnPropertyChanged(nameof(ChatHeader));
        }

        _toasts.Success("Удалён из друзей", row.Nick);
        await RefreshFriendsAsync(ct).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task SelectFriendAsync(EhotFriendRow row, CancellationToken ct)
    {
        SelectedFriend = row;
        foreach (var candidate in Friends)
        {
            candidate.IsSelected = ReferenceEquals(candidate, row);
        }

        OnPropertyChanged(nameof(HasSelectedFriend));
        OnPropertyChanged(nameof(ChatHeader));
        await ReloadChatAsync(ct).ConfigureAwait(true);

        // Открыли переписку — входящие от этого друга больше не «непрочитанные».
        row.UnreadCount = 0;
        RecomputeUnreadTotal();
        await _ehot.MarkMessagesReadAsync(row.Nick, ct).ConfigureAwait(true);
    }

    // ---------- команды: комнаты ----------

    [RelayCommand]
    private async Task RefreshRoomsAsync(CancellationToken ct = default)
    {
        if (!IsSignedIn)
        {
            return;
        }

        var result = await _ehot.GetRoomsAsync(ct).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            return; // тихо: фоновый опрос не должен засорять ошибки
        }

        var rooms = result.Value ?? [];
        FriendRooms.Clear();
        foreach (var room in rooms.Where(r => !r.Mine))
        {
            FriendRooms.Add(new EhotRoomRow(room));
        }

        var mine = rooms.FirstOrDefault(r => r.Mine);
        if (mine is not null)
        {
            ApplyMyRoom(mine);
        }
        else
        {
            ClearMyRoom();
        }

        OnPropertyChanged(nameof(HasFriendRooms));
        OnPropertyChanged(nameof(NoFriendRooms));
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
            await RefreshRoomsAsync(ct).ConfigureAwait(true);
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

    [RelayCommand]
    private async Task JoinRoomAsync(EhotRoomRow? row, CancellationToken ct)
    {
        if (row is null)
        {
            return;
        }

        var profile = _state.CurrentProfile
            ?? _state.Profiles.OrderByDescending(p => p.LastLaunchedAt ?? DateTimeOffset.MinValue).FirstOrDefault();
        if (profile is null)
        {
            _toasts.Warning("Нет установленной версии",
                "Сначала установите и один раз запустите версию на «Играть» — и возвращайтесь сюда.");
            return;
        }

        var account = _state.CurrentAccount;
        if (account is null)
        {
            _toasts.Warning("Нужен аккаунт", "Выберите аккаунт на вкладке «Аккаунт».");
            return;
        }

        if (!VersionListLogic.IsAtLeast(profile.MinecraftVersion, 1, 20, 1))
        {
            _toasts.Warning("Старая версия Minecraft",
                $"Быстрый вход — на 1.20+; на {profile.MinecraftVersion} подключитесь вручную к {row.Address}.");
            return;
        }

        var session = await _sessions.GetSessionAsync(account, ct).ConfigureAwait(true);
        if (!session.IsSuccess)
        {
            _toasts.Error("Аккаунт недоступен", session.Message ?? "Войдите заново.");
            return;
        }

        var target = profile with { ExtraGameArgs = [.. profile.ExtraGameArgs, "--quickPlayMultiplayer", row.Address] };
        var result = await _launcher.LaunchAsync(target, account, session.Value!.AccessToken, ct: ct).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            _toasts.Error("Запуск не удался", result.Message ?? "Смотрите лог.");
            return;
        }

        _toasts.Success("Подключаюсь", $"Minecraft запускается и войдёт к {row.HostNick}.");
    }

    private async Task TickRoomsAsync()
    {
        if (!IsSignedIn)
        {
            return;
        }

        try
        {
            if (HasMyRoom)
            {
                var beat = await _ehot.HeartbeatRoomAsync().ConfigureAwait(true);
                if (beat.Code == ErrorCode.NotFound)
                {
                    ClearMyRoom();
                    _toasts.Warning("Комната закрылась",
                        "Сервер комнаты забыл о ней (лаунчер выключался). Откройте комнату снова.");
                }
            }

            await RefreshRoomsAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.Info("EhotRooms", $"Фоновое обновление комнат: {ex.Message}");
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

    // ---------- команды: чат ----------

    [RelayCommand]
    private async Task SendMessageAsync(CancellationToken ct)
    {
        var friend = SelectedFriend;
        var text = Draft.Trim();
        if (friend is null || text.Length == 0)
        {
            return;
        }

        IsChatBusy = true;
        try
        {
            var result = await _ehot.SendMessageAsync(friend.Nick, text, ct).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                _toasts.Error("Сообщение не отправлено", result.Message ?? "Проверьте соединение.");
                return;
            }

            Draft = string.Empty;
            await ReloadChatAsync(ct).ConfigureAwait(true);
        }
        finally
        {
            IsChatBusy = false;
        }
    }

    [RelayCommand]
    private async Task RefreshAsync(CancellationToken ct)
    {
        await RefreshAllAsync(ct).ConfigureAwait(true);
        if (SelectedFriend is not null)
        {
            await ReloadChatAsync(ct).ConfigureAwait(true);
        }
    }

    // ---------- загрузка данных ----------

    private async Task RefreshAllAsync(CancellationToken ct)
    {
        await RefreshFriendsAsync(ct).ConfigureAwait(true);
        await DownloadProfileSkinAsync(ct).ConfigureAwait(true);
        await RefreshRoomsAsync(ct).ConfigureAwait(true);
    }

    private async Task RefreshFriendsAsync(CancellationToken ct)
    {
        var friends = await _ehot.GetFriendsAsync(ct).ConfigureAwait(true);
        var requests = await _ehot.GetRequestsAsync(ct).ConfigureAwait(true);

        if (friends.IsSuccess)
        {
            var previous = SelectedFriend?.Nick;
            Friends.Clear();
            foreach (var f in friends.Value!)
            {
                Friends.Add(new EhotFriendRow(f));
            }

            SelectedFriend = previous is null ? null : Friends.FirstOrDefault(r => r.Nick == previous);
            foreach (var row in Friends)
            {
                row.IsSelected = SelectedFriend is not null && ReferenceEquals(row, SelectedFriend);
            }

            _ = DownloadFriendSkinsAsync(friends.Value!);

            OnPropertyChanged(nameof(HasSelectedFriend));
            OnPropertyChanged(nameof(ChatHeader));
        }

        if (requests.IsSuccess)
        {
            IncomingRequests.Clear();
            foreach (var r in requests.Value!.Incoming)
            {
                IncomingRequests.Add(new EhotRequestRow(r));
            }

            OutgoingRequests.Clear();
            foreach (var r in requests.Value!.Outgoing)
            {
                OutgoingRequests.Add(new EhotRequestRow(r));
            }
        }

        await RefreshUnreadAsync(ct).ConfigureAwait(true);

        OnPropertyChanged(nameof(HasFriends));
        OnPropertyChanged(nameof(HasIncoming));
        OnPropertyChanged(nameof(HasOutgoing));
    }

    private async Task RefreshUnreadAsync(CancellationToken ct = default)
    {
        if (!IsSignedIn)
        {
            return;
        }

        var unread = await _ehot.GetUnreadAsync(ct).ConfigureAwait(true);
        if (!unread.IsSuccess)
        {
            return;
        }

        foreach (var row in Friends)
        {
            row.UnreadCount = unread.Value!.GetValueOrDefault(row.Nick, 0);
        }

        RecomputeUnreadTotal();
    }

    private void RecomputeUnreadTotal()
    {
        UnreadTotal = Friends.Sum(f => f.UnreadCount);
        HasUnreadTotal = UnreadTotal > 0;
    }

    private async Task ReloadChatAsync(CancellationToken ct = default)
    {
        var friend = SelectedFriend;
        if (friend is null)
        {
            return;
        }

        var result = await _ehot.GetMessagesAsync(friend.Nick, limit: 100, ct: ct).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            return;
        }

        Messages.Clear();
        foreach (var m in result.Value!)
        {
            Messages.Add(ToRow(m));
        }
    }

    /// <summary>Тихая подгрузка чата раз в пару секунд, если открыт: список перестраиваем только при изменениях.</summary>
    private async Task ReloadChatSilentlyAsync()
    {
        if (!IsSignedIn || SelectedFriend is null || _loadingChat)
        {
            return;
        }

        _loadingChat = true;
        try
        {
            var friend = SelectedFriend;
            var result = await _ehot.GetMessagesAsync(friend.Nick, limit: 100).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                return;
            }

            var incoming = result.Value!;
            if (incoming.Count == Messages.Count
                && Messages.Count > 0
                && Messages[^1].Body == incoming[^1].Body
                && Messages[0].Body == incoming[0].Body)
            {
                return; // ничего не изменилось
            }

            Messages.Clear();
            foreach (var m in incoming)
            {
                Messages.Add(ToRow(m));
            }

            await _ehot.MarkMessagesReadAsync(friend.Nick).ConfigureAwait(true);
            friend.UnreadCount = 0;
            RecomputeUnreadTotal();
        }
        catch (Exception ex)
        {
            _log.Info("EhotChat", $"Фоновое обновление чата: {ex.Message}");
        }
        finally
        {
            _loadingChat = false;
        }
    }

    private static EhotMessageRow ToRow(EhotMessage m)
        => new(m.Body,
            m.CreatedAt.ToLocalTime().ToString("HH:mm", new System.Globalization.CultureInfo("ru-RU")),
            m.Mine);

    /// <summary>Тянем скины друзей в кэш и показываем лица в списке (не больше 30).</summary>
    private async Task DownloadFriendSkinsAsync(IReadOnlyList<EhotPlayer> players)
    {
        var count = 0;
        foreach (var player in players)
        {
            if (count >= 30 || string.IsNullOrWhiteSpace(player.SkinUrl))
            {
                continue;
            }

            count++;
            try
            {
                var dir = _paths.CacheDirectory;
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, $"ehot-friend-{player.Uuid}.png");
                if (!File.Exists(path))
                {
                    var bytes = await SkinHttp.GetByteArrayAsync(player.SkinUrl).ConfigureAwait(true);
                    await File.WriteAllBytesAsync(path, bytes).ConfigureAwait(true);
                }

                var row = Friends.FirstOrDefault(r => r.Nick == player.Nick);
                if (row is not null && row.SkinPath != path)
                {
                    row.SkinPath = path;
                }
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException or TaskCanceledException or UnauthorizedAccessException)
            {
                _log.Info("EhotFriends", $"Скин {player.Nick} не скачался: {ex.Message}");
            }
        }
    }

    private async Task DownloadProfileSkinAsync(CancellationToken ct)
    {
        var url = _ehot.Current?.SkinUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            ProfileSkinPath = null;
            return;
        }

        try
        {
            var bytes = await SkinHttp.GetByteArrayAsync(url, ct).ConfigureAwait(true);
            var dir = _paths.CacheDirectory;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"ehot-skin-{_ehot.Current?.Uuid ?? "skin"}.png");
            await File.WriteAllBytesAsync(path, bytes, ct).ConfigureAwait(true);
            ProfileSkinPath = path;
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or TaskCanceledException or UnauthorizedAccessException)
        {
            _log.Info("EhotSkin", $"Скин не скачался: {ex.Message}");
            ProfileSkinPath = null;
        }
    }

    public void Dispose()
    {
        _ehot.Changed -= OnEhotChanged;
        _unreadTimer.Stop();
        _chatTimer.Stop();
        _roomsTimer.Stop();
    }
}
