using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EHOT.Launcher.Auth;
using EHOT.Launcher.Core.Achievements;
using EHOT.Launcher.UI.Services;

namespace EHOT.Launcher.UI.ViewModels;

/// <summary>
/// Полноценная страница друга вместо всплывающей карточки: статус, репутация,
/// совместная серия, комната и достижения, синхронизированные из его одиночных миров.
/// </summary>
public sealed partial class FriendProfileViewModel : ViewModelBase, INavigationAware
{
    private static readonly CultureInfo Russian = new("ru-RU");

    private readonly IEhotAccountService _ehot;
    private readonly INavigationService _navigation;
    private readonly IToastService _toasts;
    private readonly RoomJoinService _join;
    private readonly IAchievementService _achievements;

    public FriendProfileViewModel(
        IEhotAccountService ehot,
        INavigationService navigation,
        IToastService toasts,
        RoomJoinService join,
        IAchievementService achievements)
    {
        _ehot = ehot;
        _navigation = navigation;
        _toasts = toasts;
        _join = join;
        _achievements = achievements;
    }

    public ObservableCollection<EhotAchievementRow> Achievements { get; } = [];

    [ObservableProperty]
    private EhotFriendRow? _friend;

    public bool HasFriend => Friend is not null;

    public bool HasFriendRoom => Friend?.HasFriendRoom == true;

    public bool HasAchievements => Achievements.Count > 0;

    public int TotalAchievements { get; } = AchievementCatalog.All.Count;

    public int UnlockedAchievements => Achievements.Count;

    public int RemainingAchievements => Math.Max(0, TotalAchievements - UnlockedAchievements);

    public string AchievementProgress => $"{UnlockedAchievements} / {TotalAchievements}";

    public string SinceLine => Friend?.Since is { } since
        ? $"В друзьях с {since.ToLocalTime().ToString("d MMMM yyyy", Russian)}"
        : "В друзьях";

    public string StreakLine => Friend?.HasStreak == true ? Friend.StreakLine : "Пока нет серии";

    public string AchievementHint => Friend is null
        ? string.Empty
        : UnlockedAchievements == 0
            ? "Пока нет открытых достижений в одиночных мирах."
            : $"Ещё не открыто: {RemainingAchievements}";

    partial void OnFriendChanged(EhotFriendRow? value)
    {
        OnPropertyChanged(nameof(HasFriend));
        OnPropertyChanged(nameof(HasFriendRoom));
        OnPropertyChanged(nameof(SinceLine));
        OnPropertyChanged(nameof(StreakLine));
    }

    public async Task OnNavigatedToAsync(object? parameter, CancellationToken ct = default)
    {
        if (parameter is EhotFriendRow row)
        {
            Friend = row;
        }
        else if (parameter is string nick)
        {
            var friends = await _ehot.GetFriendsAsync(ct).ConfigureAwait(true);
            if (friends.IsSuccess)
            {
                Friend = friends.Value!
                    .Select(player => new EhotFriendRow(player))
                    .FirstOrDefault(candidate => string.Equals(candidate.Nick, nick, StringComparison.OrdinalIgnoreCase));
            }
        }

        await RefreshAsync(ct).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RefreshAsync(CancellationToken ct)
    {
        if (Friend is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var friends = await _ehot.GetFriendsAsync(ct).ConfigureAwait(true);
            if (friends.IsSuccess)
            {
                var fresh = friends.Value!
                    .Select(player => new EhotFriendRow(player))
                    .FirstOrDefault(candidate => string.Equals(candidate.Nick, Friend.Nick, StringComparison.OrdinalIgnoreCase));
                if (fresh is not null)
                {
                    Friend = fresh;
                }
            }

            var achievements = await _achievements.GetRemoteAsync(Friend.Nick, ct).ConfigureAwait(true);
            Achievements.Clear();
            foreach (var item in AchievementRows.Build(achievements).Where(item => item.IsUnlocked))
            {
                Achievements.Add(item);
            }

            OnPropertyChanged(nameof(HasAchievements));
            OnPropertyChanged(nameof(UnlockedAchievements));
            OnPropertyChanged(nameof(RemainingAchievements));
            OnPropertyChanged(nameof(AchievementProgress));
            OnPropertyChanged(nameof(AchievementHint));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task BackAsync(CancellationToken ct) => _navigation.NavigateAsync("chats", null, ct);

    [RelayCommand]
    private Task WriteAsync(CancellationToken ct)
        => Friend is null ? Task.CompletedTask : _navigation.NavigateAsync<ChatsViewModel>(Friend, ct);

    [RelayCommand]
    private async Task JoinRoomAsync(CancellationToken ct)
    {
        var room = Friend?.FriendRoom;
        if (room is null)
        {
            return;
        }

        await _join.JoinAsync(room.Address, room.HostNick, ct).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RateAsync(string? starsText, CancellationToken ct)
    {
        if (Friend is null || !int.TryParse(starsText, out var stars) || stars is < 1 or > 5)
        {
            return;
        }

        var result = await _ehot.RateFriendAsync(Friend.Nick, stars, ct).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            _toasts.Error("Не оценилось", result.Message ?? "Попробуйте ещё раз.");
            return;
        }

        Friend.MyRating = stars;
        Friend.ReputationAverage = result.Value!.Average;
        Friend.ReputationCount = result.Value.Count;
        _toasts.Success("Оценка сохранена", $"{Friend.Nick}: {stars}★. Репутация обновится у всех друзей.");
    }

    [RelayCommand]
    private async Task RemoveFriendAsync(CancellationToken ct)
    {
        if (Friend is null)
        {
            return;
        }

        var nick = Friend.Nick;
        var result = await _ehot.RemoveFriendAsync(nick, ct).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            _toasts.Error("Не получилось", result.Message ?? "Друг не удалён.");
            return;
        }

        _toasts.Success("Удалён из друзей", nick);
        await _navigation.NavigateAsync("chats", null, ct).ConfigureAwait(true);
    }
}
