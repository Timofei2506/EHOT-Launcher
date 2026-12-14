using CommunityToolkit.Mvvm.ComponentModel;
using EHOT.Launcher.Auth;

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
        _presence = player.Presence;
        _presenceGame = player.PresenceGame;
        _presenceServer = player.PresenceServer;
        _heartbeatAt = player.HeartbeatAt;
        _reputationAverage = player.Reputation?.Average;
        _reputationCount = player.Reputation?.Count ?? 0;
        _activeDays = player.ActiveDays;
        _myRating = player.MyRating;
        _streakDays = player.StreakDays;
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

    [ObservableProperty]
    private string? _presence;

    [ObservableProperty]
    private string? _presenceGame;

    [ObservableProperty]
    private string? _presenceServer;

    private readonly DateTimeOffset? _heartbeatAt;

    [ObservableProperty]
    private double? _reputationAverage;

    [ObservableProperty]
    private int _reputationCount;

    [ObservableProperty]
    private int _activeDays;

    [ObservableProperty]
    private int? _myRating;

    [ObservableProperty]
    private int _streakDays;

    [ObservableProperty]
    private EhotRoomRow? _friendRoom;

    public bool IsOnline => Presence is not null;

    public bool IsInGame => Presence == "in_game";

    public bool HasFriendRoom => FriendRoom is not null;

    public bool HasStreak => StreakDays >= 2;

    /// <summary>«🔥 3» — видимая подсказка об огненной серии (два+ дня подряд вдвоём в игре).</summary>
    public string StreakChip => HasStreak ? $"🔥 {StreakDays}" : string.Empty;

    public string StreakLine => HasStreak
        ? $"🔥 {StreakDays} д{(StreakDays % 10 == 1 && StreakDays % 100 != 11 ? "ень" : StreakDays % 10 is 2 or 3 or 4 && StreakDays % 100 is not (12 or 13 or 14) ? "ня" : "ней")} подряд в игре вдвоём"
        : string.Empty;

    public string PresenceLabel => Presence switch
    {
        "in_game" when PresenceServer is { Length: > 0 } server => $"В игре на {server}",
        "in_game" => PresenceGame is { Length: > 0 } game ? $"В игре · {game}" : "В игре",
        "launcher" => "В лаунчере",
        _ => LastSeenLabel
    };

    /// <summary>«Был в сети 5 мин назад» — когда офлайн.</summary>
    public string LastSeenLabel
        => _heartbeatAt is { } at ? $"Был в сети {RelativeTime(at)}" : "Ещё ни разу не был в сети";

    private static string RelativeTime(DateTimeOffset at)
    {
        var local = at.ToLocalTime();
        var span = DateTimeOffset.Now - local;
        if (span.TotalMinutes < 1) return "только что";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} мин назад";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours} ч назад";
        if (span.TotalDays < 2) return $"вчера в {local:HH:mm}";
        return local.ToString("d MMMM в HH:mm", new System.Globalization.CultureInfo("ru-RU"));
    }

    public Avalonia.Media.IBrush PresenceBrush => Presence == "in_game"
        ? Avalonia.Media.Brush.Parse("#34D399")
        : Presence == "launcher" ? Avalonia.Media.Brush.Parse("#7DD3FC") : Avalonia.Media.Brush.Parse("#565656");

    public string ReputationLine => ReputationAverage is { } avg
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"★ {avg:0.0} ({ReputationCount}) · {ActiveDays}д в игре")
        : $"★ нет оценок · {ActiveDays}д в игре";

    public string MyRatingLine => MyRating is { } mine ? $"Ваша оценка: {mine}★" : "Оцените первым";

    partial void OnUnreadCountChanged(int value) => HasUnread = value > 0;

    partial void OnPresenceChanged(string? value)
    {
        OnPropertyChanged(nameof(IsOnline));
        OnPropertyChanged(nameof(IsInGame));
        OnPropertyChanged(nameof(PresenceLabel));
        OnPropertyChanged(nameof(PresenceBrush));
    }

    partial void OnPresenceGameChanged(string? value) => OnPropertyChanged(nameof(PresenceLabel));

    partial void OnPresenceServerChanged(string? value) => OnPropertyChanged(nameof(PresenceLabel));

    partial void OnStreakDaysChanged(int value)
    {
        OnPropertyChanged(nameof(HasStreak));
        OnPropertyChanged(nameof(StreakChip));
        OnPropertyChanged(nameof(StreakLine));
    }

    partial void OnReputationAverageChanged(double? value) => OnPropertyChanged(nameof(ReputationLine));

    partial void OnReputationCountChanged(int value) => OnPropertyChanged(nameof(ReputationLine));

    partial void OnActiveDaysChanged(int value) => OnPropertyChanged(nameof(ReputationLine));

    partial void OnMyRatingChanged(int? value) => OnPropertyChanged(nameof(MyRatingLine));

    partial void OnFriendRoomChanged(EhotRoomRow? value) => OnPropertyChanged(nameof(HasFriendRoom));

    /// <summary>Пересчитать относительные подписи («Был в сети …») без похода на сервер.</summary>
    public void RefreshRelativeLabels() => OnPropertyChanged(nameof(PresenceLabel));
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
public sealed record EhotMessageRow(string Body, string TimeLabel, bool Mine)
{
    public const string InviteText = "🎮 Приглашаю тебя в мою комнату EHOT!";
    public bool IsRoomInvite => !Mine && Body == InviteText;
}

/// <summary>Строка «Комнаты»: друг в игре, куда можно зайти в один клик.</summary>
public sealed partial class EhotRoomRow : ObservableObject
{
    public EhotRoomRow(EhotRoom room)
    {
        HostNick = room.HostNick;
        Name = room.Name;
        Address = room.Address;
        McVersion = room.McVersion;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavoriteGlyph))]
    private bool _isFavorite;

    public string FavoriteGlyph => IsFavorite ? "★" : "☆";

    public string HostNick { get; }

    public string Name { get; }

    public string Address { get; }

    public string? McVersion { get; }

    public string Initial => HostNick.Length > 0 ? HostNick[..1].ToUpperInvariant() : "?";

    public string DetailLine => McVersion is { Length: > 0 } v ? $"Minecraft {v}" : "Minecraft";
}
