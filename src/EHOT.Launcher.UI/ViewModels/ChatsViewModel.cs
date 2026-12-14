using System.Collections.ObjectModel;
using System.Net.Http;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EHOT.Launcher.Auth;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Platform;
using EHOT.Launcher.UI.Services;

namespace EHOT.Launcher.UI.ViewModels;

/// <summary>
/// Вкладка «Чаты»: список друзей, заявки и переписка. Профиль друга открывается
/// оверлей-карточкой (OpenFriendCommand); оттуда — «Написать», «Войти», «Убрать из друзей».
/// </summary>
public sealed partial class ChatsViewModel : ViewModelBase, IDisposable
{
    private static readonly HttpClient SkinHttp = new() { Timeout = TimeSpan.FromSeconds(20) };

    private readonly IEhotAccountService _ehot;
    private readonly IToastService _toasts;
    private readonly IAppPaths _paths;
    private readonly ILogService _log;
    private readonly IClipboardService _clipboard;
    private readonly RoomJoinService _join;
    private readonly FriendRoomsState _rooms;
    private readonly DispatcherTimer _unreadTimer;
    private readonly DispatcherTimer _chatTimer;
    private readonly DispatcherTimer _friendAgeTimer;
    private bool _loadingChat;

    public ChatsViewModel(
        IEhotAccountService ehot,
        IToastService toasts,
        IAppPaths paths,
        ILogService log,
        IClipboardService clipboard,
        RoomJoinService join,
        FriendRoomsState rooms,
        EhotAuthViewModel auth)
    {
        _ehot = ehot;
        _toasts = toasts;
        _paths = paths;
        _log = log;
        _clipboard = clipboard;
        _join = join;
        _rooms = rooms;
        Auth = auth;

        _ehot.Changed += OnEhotChanged;
        _rooms.Changed += OnFriendRoomsChanged;

        _unreadTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        _unreadTimer.Tick += async (_, _) => await RefreshUnreadAsync().ConfigureAwait(true);

        _chatTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _chatTimer.Tick += async (_, _) => await ReloadChatSilentlyAsync().ConfigureAwait(true);

        // Раз в 30 секунд освежаем «Был в сети …» — иначе подпись застывает на минутах.
        _friendAgeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _friendAgeTimer.Tick += (_, _) =>
        {
            foreach (var row in Friends)
            {
                row.RefreshRelativeLabels();
            }
        };
    }

    /// <summary>Карточка входа в EHOT (общая с профилем и «Комнатами»).</summary>
    public EhotAuthViewModel Auth { get; }

    public ObservableCollection<EhotFriendRow> Friends { get; } = [];

    public ObservableCollection<EhotRequestRow> IncomingRequests { get; } = [];

    public ObservableCollection<EhotRequestRow> OutgoingRequests { get; } = [];

    public ObservableCollection<EhotMessageRow> Messages { get; } = [];

    [ObservableProperty]
    private string _newFriendNick = string.Empty;

    [ObservableProperty]
    private EhotFriendRow? _selectedFriend;

    [ObservableProperty]
    private EhotFriendRow? _openedProfile;

    [ObservableProperty]
    private int _unreadTotal;

    [ObservableProperty]
    private bool _hasUnreadTotal;

    [ObservableProperty]
    private string _draft = string.Empty;

    [ObservableProperty]
    private bool _isChatBusy;

    public bool IsSignedIn => _ehot.Current is not null;

    public bool HasFriends => Friends.Count > 0;

    public bool HasIncoming => IncomingRequests.Count > 0;

    public bool HasOutgoing => OutgoingRequests.Count > 0;

    public bool HasSelectedFriend => SelectedFriend is not null;

    public bool HasOpenedProfile => OpenedProfile is not null;

    public bool OpenedHasRoom => OpenedProfile?.FriendRoom is not null;

    public string ChatHeader => SelectedFriend is null ? string.Empty : $"Переписка с {SelectedFriend.Nick}";

    partial void OnOpenedProfileChanged(EhotFriendRow? value)
    {
        OnPropertyChanged(nameof(HasOpenedProfile));
        OnPropertyChanged(nameof(OpenedHasRoom));
    }

    // ---------- жизненный цикл ----------

    public override async Task OnNavigatedToAsync(CancellationToken ct = default)
    {
        await _ehot.LoadSessionAsync(ct).ConfigureAwait(true);
        RefreshProfileState();
        if (IsSignedIn)
        {
            _rooms.StartPolling();
            _rooms.RefreshSoon();
            await RefreshAllAsync(ct).ConfigureAwait(true);
        }

        _unreadTimer.Start();
        _chatTimer.Start();
        _friendAgeTimer.Start();
    }

    public override Task OnNavigatedFromAsync()
    {
        _unreadTimer.Stop();
        _chatTimer.Stop();
        _friendAgeTimer.Stop();
        return Task.CompletedTask;
    }

    private void OnEhotChanged() => RefreshProfileState();

    private void RefreshProfileState()
    {
        OnPropertyChanged(nameof(IsSignedIn));
        if (!IsSignedIn)
        {
            Friends.Clear();
            IncomingRequests.Clear();
            OutgoingRequests.Clear();
            Messages.Clear();
            SelectedFriend = null;
            OpenedProfile = null;
            UnreadTotal = 0;
            HasUnreadTotal = false;
        }
    }

    private void OnFriendRoomsChanged()
    {
        foreach (var row in Friends)
        {
            row.FriendRoom = _rooms.RoomFor(row.Nick);
        }

        if (OpenedProfile is not null)
        {
            OnPropertyChanged(nameof(OpenedHasRoom));
        }
    }

    // ---------- друзья ----------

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

        CloseProfileIf(row);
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

    /// <summary>Открыть оверлей-карточку профиля игрока.</summary>
    [RelayCommand]
    private void OpenFriend(EhotFriendRow row) => OpenedProfile = row;

    [RelayCommand]
    private void CloseProfile() => OpenedProfile = null;

    /// <summary>«Написать» из оверлея: выбираем друга в чат и закрываем карточку.</summary>
    [RelayCommand]
    private async Task WriteToFriendAsync(EhotFriendRow row, CancellationToken ct)
    {
        OpenedProfile = null;
        await SelectFriendAsync(row, ct).ConfigureAwait(true);
    }

    private void CloseProfileIf(EhotFriendRow row)
    {
        if (ReferenceEquals(OpenedProfile, row))
        {
            OpenedProfile = null;
        }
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

    /// <summary>«Войти» из оверлея / из строки друга: запускает последнюю версию с --quickPlayMultiplayer.</summary>
    [RelayCommand]
    private async Task JoinRoomAsync(EhotRoomRow? row, CancellationToken ct)
    {
        if (row is null)
        {
            return;
        }

        await _join.JoinAsync(row.Address, row.HostNick, ct).ConfigureAwait(true);
    }

    /// <summary>Оценить игрока из оверлея: 1–5 звёзд. Повторная оценка заменяет прежнюю.</summary>
    [RelayCommand]
    private async Task RateFriendAsync(string? starsText)
    {
        var friend = OpenedProfile ?? SelectedFriend;
        if (friend is null)
        {
            return;
        }

        if (!int.TryParse(starsText, out var stars) || stars < 1 || stars > 5)
        {
            return;
        }

        var result = await _ehot.RateFriendAsync(friend.Nick, stars).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            _toasts.Error("Не оценилось", result.Message ?? "Попробуйте ещё раз.");
            return;
        }

        friend.MyRating = stars;
        friend.ReputationAverage = result.Value!.Average;
        friend.ReputationCount = result.Value.Count;
        _toasts.Success("Оценка сохранена", $"{friend.Nick}: {stars}★. Репутация обновится у всех друзей.");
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
    private async Task RefreshAsync(CancellationToken ct)
    {
        await RefreshAllAsync(ct).ConfigureAwait(true);
        if (SelectedFriend is not null)
        {
            await ReloadChatAsync(ct).ConfigureAwait(true);
        }
    }

    // ---------- чат ----------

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

    /// <summary>Приглашение отправляется через личный чат только при реально опубликованной комнате.</summary>
    [RelayCommand]
    private async Task InviteToRoomAsync(CancellationToken ct)
    {
        var friend = SelectedFriend;
        if (friend is null || IsChatBusy) return;
        IsChatBusy = true;
        try
        {
            var rooms = await _ehot.GetRoomsAsync(ct).ConfigureAwait(true);
            if (!rooms.IsSuccess)
            {
                _toasts.Error("Не удалось проверить комнату", rooms.Message ?? "Проверьте соединение.");
                return;
            }
            if (rooms.Value?.Any(r => r.Mine) != true)
            {
                _toasts.Warning("Комната не открыта", "Сначала создайте комнату и откройте мир для сети в разделе «Комнаты».");
                return;
            }
            var result = await _ehot.SendMessageAsync(friend.Nick, EhotMessageRow.InviteText, ct).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                _toasts.Error("Приглашение не отправлено", result.Message ?? "Проверьте соединение.");
                return;
            }
            _toasts.Success("Приглашение отправлено", friend.Nick);
            if (ReferenceEquals(friend, SelectedFriend)) await ReloadChatAsync(ct).ConfigureAwait(true);
        }
        finally { IsChatBusy = false; }
    }

    /// <summary>Адрес берётся из свежего списка комнат, а не из текста сообщения.</summary>
    [RelayCommand]
    private async Task JoinInvitationAsync(CancellationToken ct)
    {
        var friend = SelectedFriend;
        if (friend is null) return;
        var result = await _ehot.GetRoomsAsync(ct).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            _toasts.Error("Не удалось проверить комнату", result.Message ?? "Проверьте соединение.");
            return;
        }
        var room = result.Value?.FirstOrDefault(r => !r.Mine && string.Equals(r.HostNick, friend.Nick, StringComparison.OrdinalIgnoreCase));
        if (room is null || RoomAddress.Normalize(room.Address) is not { } address)
        {
            _toasts.Warning("Комната недоступна", "Друг закрыл комнату или она ещё не опубликована.");
            return;
        }
        await _join.JoinAsync(address, room.HostNick, ct).ConfigureAwait(true);
    }

    // ---------- загрузка данных ----------

    private async Task RefreshAllAsync(CancellationToken ct)
    {
        await RefreshFriendsAsync(ct).ConfigureAwait(true);
        _rooms.RefreshSoon();
    }

    private async Task RefreshFriendsAsync(CancellationToken ct)
    {
        var friends = await _ehot.GetFriendsAsync(ct).ConfigureAwait(true);
        var requests = await _ehot.GetRequestsAsync(ct).ConfigureAwait(true);

        if (friends.IsSuccess)
        {
            var previous = SelectedFriend?.Nick;
            var opened = OpenedProfile?.Nick;
            Friends.Clear();
            foreach (var f in friends.Value!)
            {
                var row = new EhotFriendRow(f);
                row.FriendRoom = _rooms.RoomFor(row.Nick);
                Friends.Add(row);
            }

            SelectedFriend = previous is null ? null : Friends.FirstOrDefault(r => r.Nick == previous);
            OpenedProfile = opened is null ? null : Friends.FirstOrDefault(r => r.Nick == opened);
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

    public void Dispose()
    {
        _ehot.Changed -= OnEhotChanged;
        _rooms.Changed -= OnFriendRoomsChanged;
        _unreadTimer.Stop();
        _chatTimer.Stop();
        _friendAgeTimer.Stop();
    }
}
