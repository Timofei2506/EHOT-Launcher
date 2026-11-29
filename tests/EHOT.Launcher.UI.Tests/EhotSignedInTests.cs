using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia.Headless.XUnit;
using EHOT.Launcher.Auth;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Platform;
using EHOT.Launcher.Core.Models;
using EHOT.Launcher.Core.Results;
using EHOT.Launcher.Game.Launch;
using EHOT.Launcher.UI.Services;
using EHOT.Launcher.UI.ViewModels;
using EHOT.Launcher.UI.Views;
using Xunit;

namespace EHOT.Launcher.UI.Tests;

/// <summary>
/// Отрисовка раздела EHOT в состоянии «вошёл»: профиль, заявки, друзья, переписка.
/// Сервис аккаунта подменён фейком, поэтому тест не ходит в продакшн-бэкенд.
/// </summary>
public sealed class EhotSignedInTests
{
    [AvaloniaFact]
    public async Task SignedInState_RendersProfileFriendsAndChat()
    {
        var service = new FakeEhotAccountService();
        var viewModel = CreateViewModel(service).ViewModel;

        var window = new Window { Width = 1360, Height = 820, Content = new EhotView { DataContext = viewModel } };
        window.Show();

        await viewModel.OnNavigatedToAsync();
        Pump(window, TimeSpan.FromSeconds(2));

        // Профиль: ник игрока виден
        Assert.Contains(FindText(window, "TestPlayer"), FindAllText(window));
        // Входящая заявка видна
        Assert.Contains(FindText(window, "FreshFriend"), FindAllText(window));
        // Друг из списка виден
        Assert.Contains(FindText(window, "LunaVerified"), FindAllText(window));
        Assert.NotNull(FindText(window, "В игре на luna-test.gl.joinmc.link:25565"));
        Assert.NotNull(FindText(window, "4.8"));
        Assert.NotNull(FindText(window, "🔥 5")); // огненная серия в строке друга

        // Выбираем друга — открывается переписка
        var friend = viewModel.Friends.First(f => f.Nick == "LunaVerified");
        await viewModel.SelectFriendCommand.ExecuteAsync(friend);
        Pump(window, TimeSpan.FromSeconds(1));

        Assert.Contains("LunaVerified", viewModel.ChatHeader);
        Assert.NotNull(FindText(window, "5 дней подряд в игре вдвоём"));
        Assert.NotEmpty(viewModel.Messages);
        Assert.Contains(FindText(window, "привет!"), FindAllText(window));

        // Отправка сообщения дописывает его в ленту
        var before = viewModel.Messages.Count;
        viewModel.Draft = "здарова!";
        await viewModel.SendMessageCommand.ExecuteAsync(null);
        Pump(window, TimeSpan.FromSeconds(1));
        Assert.Equal(before + 1, viewModel.Messages.Count);

        SaveScreen(window, "ehot-signed-in.png");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Rooms_OpenJoinAndClose()
    {
        var service = new FakeEhotAccountService();
        var fixture = CreateViewModel(service);
        var viewModel = fixture.ViewModel;

        var window = new Window { Width = 1360, Height = 820, Content = new EhotView { DataContext = viewModel } };
        window.Show();

        await viewModel.OnNavigatedToAsync();
        Pump(window, TimeSpan.FromSeconds(1));

        // Комната друга видна, своей пока нет
        Assert.Single(viewModel.FriendRooms);
        Assert.Equal("luna-test.gl.joinmc.link:25565", viewModel.FriendRooms[0].Address);
        Assert.False(viewModel.HasMyRoom);
        Assert.NotNull(FindText(window, "Комнаты"));
        Assert.NotNull(FindText(window, "luna-test.gl.joinmc.link:25565"));

        // Мусорный адрес отклоняется до сети
        viewModel.RoomNameInput = "Вечерний мир";
        viewModel.RoomAddressInput = "bad address!!";
        await viewModel.OpenRoomCommand.ExecuteAsync(null);
        Assert.False(viewModel.HasMyRoom);
        Assert.NotEqual(string.Empty, viewModel.RoomsError);

        // Открываем свою комнату
        viewModel.RoomAddressInput = "timofei.gl.joinmc.link:25565";
        await viewModel.OpenRoomCommand.ExecuteAsync(null);
        Assert.True(viewModel.HasMyRoom);
        Assert.Equal("timofei.gl.joinmc.link:25565", viewModel.MyRoomAddress);
        Assert.Equal("Вечерний мир", viewModel.MyRoomName);
        Assert.Equal(string.Empty, viewModel.RoomsError);
        Assert.Single(viewModel.FriendRooms); // своя не появляется у друзей

        await viewModel.CopyMyRoomAddressCommand.ExecuteAsync(null);
        Assert.Equal("timofei.gl.joinmc.link:25565", fixture.Clipboard.Text);

        // Вход к другу: игра стартует с --quickPlayMultiplayer <адрес>
        await viewModel.JoinRoomCommand.ExecuteAsync(viewModel.FriendRooms[0]);
        Assert.Equal(1, fixture.Launcher.LaunchCount);
        Assert.NotNull(fixture.Launcher.LaunchedProfile);
        Assert.Equal("test-token", fixture.Launcher.AccessToken);
        Assert.Contains("--quickPlayMultiplayer", fixture.Launcher.LaunchedProfile!.ExtraGameArgs);
        Assert.Contains("luna-test.gl.joinmc.link:25565", fixture.Launcher.LaunchedProfile!.ExtraGameArgs);

        // Закрываем свою комнату
        await viewModel.CloseRoomCommand.ExecuteAsync(null);
        Assert.False(viewModel.HasMyRoom);

        SaveScreen(window, "ehot-rooms.png");
        window.Close();
    }

    private sealed record ViewModelFixture(EhotViewModel ViewModel, FakeGameLauncher Launcher, FakeClipboard Clipboard);

    private static ViewModelFixture CreateViewModel(FakeEhotAccountService service)
    {
        var launcher = new FakeGameLauncher();
        var clipboard = new FakeClipboard();
        var viewModel = new EhotViewModel(
            service,
            new ToastService(),
            new FakeSkinFilePicker(),
            new FakeAppPaths(),
            new NullLogService(),
            new FakeAppState(),
            new FakeAccountSessionProvider(),
            launcher,
            clipboard);
        return new ViewModelFixture(viewModel, launcher, clipboard);
    }

    private static List<TextBlock> FindAllText(Window window) =>
        window.GetVisualDescendants().OfType<TextBlock>().ToList();

    private static TextBlock? FindText(Window window, string substring) =>
        FindAllText(window).FirstOrDefault(t => t.Text?.Contains(substring, StringComparison.Ordinal) == true);

    private static void Pump(Window window, TimeSpan duration)
    {
        var deadline = DateTime.UtcNow + duration;
        while (DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(20);
        }

        window.UpdateLayout();
    }

    private static void SaveScreen(Window window, string fileName)
    {
        // Без явного прогона раскладки bitmap может захватить "дорефрешную" геометрию
        // (колонка комнат после Clear()/пересборки коллекции рендерилась пустой).
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "build", "ui-screens"));
        var target = new RenderTargetBitmap(new Avalonia.PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
        target.Render(window);
        target.Save(
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "build", "ui-screens", fileName)),
            PngBitmapEncoderOptions.Default);
    }

    private sealed class FakeAppState : IAppState
    {
        private static readonly GameProfile Profile = new()
        {
            Id = "profile-1",
            Name = "Тестовый профиль",
            MinecraftVersion = "1.20.1",
            InstanceDirectory = Path.Combine(Path.GetTempPath(), "ehot-ui-test-instance"),
            ExtraGameArgs = [],
            ExtraJvmArgs = [],
            LastLaunchedAt = DateTimeOffset.UtcNow
        };

        private static readonly AccountInfo Account = new()
        {
            Id = "acc-1",
            Username = "TestPlayer",
            Uuid = Guid.NewGuid(),
            Kind = AccountKind.Microsoft
        };

        public LauncherSettings Settings { get; } = LauncherSettings.Default;
        public AccountInfo? CurrentAccount => Account;
        public GameProfile? CurrentProfile => Profile;
        public IReadOnlyList<AccountInfo> Accounts => [Account];
        public IReadOnlyList<GameProfile> Profiles => [Profile];
        public bool IsInitialized => true;
        public string MinecraftRoot => Path.GetTempPath();
#pragma warning disable CS0067
        public event Action? Changed;
#pragma warning restore CS0067
        public Task InitializeAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task RefreshAccountsAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task RefreshProfilesAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task SetAccountAsync(AccountInfo? account, CancellationToken ct = default) => Task.CompletedTask;
        public Task SetProfileAsync(GameProfile? profile, CancellationToken ct = default) => Task.CompletedTask;
        public Task SaveSettingsAsync(LauncherSettings settings, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeAccountSessionProvider : IAccountSessionProvider
    {
        public Task<OperationResult<AccountSession>> GetSessionAsync(AccountInfo account, CancellationToken ct = default)
            => Task.FromResult(OperationResult<AccountSession>.Ok(new AccountSession(account, "test-token", IsOffline: false, null)));
    }

    private sealed class FakeGameLauncher : IGameLauncher
    {
        public GameProfile? LaunchedProfile { get; private set; }
        public string? AccessToken { get; private set; }
        public int LaunchCount { get; private set; }

        public Task<OperationResult<LaunchSession>> LaunchAsync(
            GameProfile profile, AccountInfo account, string accessToken,
            IReadOnlyDictionary<string, string>? extraUserProperties = null, CancellationToken ct = default)
        {
            LaunchCount++;
            LaunchedProfile = profile;
            AccessToken = accessToken;
            return Task.FromResult(OperationResult<LaunchSession>.Ok(
                new LaunchSession("sid-" + LaunchCount, profile.Id, 12345, DateTimeOffset.UtcNow, "log-path")));
        }

        public bool IsRunning(string profileId) => false;
#pragma warning disable CS0067
        public event Action<LaunchSession>? SessionStarted;
        public event Action<string, LaunchOutcome>? SessionEnded;
        public event Action<string, ProcessOutputLine>? OutputReceived;
#pragma warning restore CS0067
        public Task StopAsync(string profileId) => Task.CompletedTask;
        public IReadOnlyList<LaunchSession> ActiveSessions => [];
    }

    private sealed class FakeClipboard : IClipboardService
    {
        public string? Text { get; private set; }
        public Task<bool> SetTextAsync(string text) { Text = text; return Task.FromResult(true); }
        public Task<string?> GetTextAsync() => Task.FromResult(Text);
        public Task<bool> SetBitmapAsync(string path) => Task.FromResult(false);
    }

    private sealed class FakeSkinFilePicker : ISkinFilePicker
    {
        public Task<string?> PickSkinAsync() => Task.FromResult<string?>(null);
    }

    private sealed class FakeAppPaths : IAppPaths
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "ehot-ui-test-" + Path.GetRandomFileName());
        public string AppDataDirectory => _root;
        public string CacheDirectory => Path.Combine(_root, "cache");
        public string LogsDirectory => Path.Combine(_root, "logs");
        public string DefaultMinecraftDirectory => Path.Combine(_root, "mc");
        public string ProfilesDirectory => Path.Combine(_root, "profiles");
        public string DefaultDownloadsDirectory => Path.Combine(_root, "downloads");
        public string DatabasePath => Path.Combine(_root, "ehot.db");
        public void EnsureCreated() => Directory.CreateDirectory(_root);
    }

    private sealed class NullLogService : ILogService
    {
        public IReadOnlyList<LogEntry> Recent { get; } = new List<LogEntry>();
        public event Action<LogEntry>? EntryAdded { add { } remove { } }
        public string CurrentLogFile => Path.Combine(Path.GetTempPath(), "ehot-ui-test.log");
        public void Write(LogLevel2 level, string category, string message, Exception? ex = null) { }
        public void Info(string category, string message) { }
        public void Warn(string category, string message, Exception? ex = null) { }
        public void Error(string category, string message, Exception? ex = null) { }
        public Task FlushAsync() => Task.CompletedTask;
    }

    private sealed class FakeEhotAccountService : IEhotAccountService
    {
        private static readonly EhotPlayer Me = new(
            "TestPlayer", "uuid-me", VerifiedMojang: true, MojangName: "TestPlayer",
            SkinUrl: null, SkinSource: "mojang",
            CreatedAt: DateTimeOffset.Parse("2026-05-01T00:00:00Z"));

        private static readonly EhotPlayer Luna = new(
            "LunaVerified", "uuid-luna", VerifiedMojang: true, MojangName: "LunaVerified",
            SkinUrl: null, SkinSource: "mojang",
            CreatedAt: DateTimeOffset.Parse("2026-06-01T00:00:00Z"),
            Since: DateTimeOffset.Parse("2026-09-01T00:00:00Z"),
            Presence: "in_game",
            PresenceGame: "Fabric 1.21.4",
            PresenceServer: "luna-test.gl.joinmc.link:25565",
            HeartbeatAt: DateTimeOffset.Parse("2026-11-29T10:00:00Z"),
            Reputation: new EhotReputation(4.8, 12),
            ActiveDays: 34,
            MyRating: 4,
            StreakDays: 5);

        private static readonly EhotPlayer Pirate = new(
            "StevePirate", "uuid-steve", VerifiedMojang: false, MojangName: null,
            SkinUrl: null, SkinSource: "custom",
            CreatedAt: DateTimeOffset.Parse("2026-07-01T00:00:00Z"),
            Since: DateTimeOffset.Parse("2026-10-01T00:00:00Z"));

        private readonly List<EhotMessage> _messages =
        [
            new(1, "LunaVerified", "TestPlayer", "привет!", DateTimeOffset.Parse("2026-11-27T10:01:00Z"), Mine: false),
            new(2, "TestPlayer", "LunaVerified", "здарова, как дела?", DateTimeOffset.Parse("2026-11-27T10:02:00Z"), Mine: true),
        ];

        public EhotPlayer? Current { get; private set; }

        public event Action? Changed;

        public Task LoadSessionAsync(CancellationToken ct = default)
        {
            Current = Me;
            Changed?.Invoke();
            return Task.CompletedTask;
        }

        public Task<OperationResult<EhotPlayer>> RegisterAsync(string nick, string password, CancellationToken ct = default)
            => Task.FromResult(OperationResult<EhotPlayer>.Ok(Me));

        public Task<OperationResult<EhotPlayer>> SignInAsync(string nick, string password, CancellationToken ct = default)
            => Task.FromResult(OperationResult<EhotPlayer>.Ok(Me));

        public Task SignOutAsync(CancellationToken ct = default)
        {
            Current = null;
            Changed?.Invoke();
            return Task.CompletedTask;
        }

        public Task<OperationResult<EhotPlayer>> RefreshProfileAsync(CancellationToken ct = default)
            => Task.FromResult(OperationResult<EhotPlayer>.Ok(Me));

        public Task<OperationResult<EhotPlayer>> UploadSkinAsync(string filePath, CancellationToken ct = default)
            => Task.FromResult(OperationResult<EhotPlayer>.Ok(Me with { SkinSource = "custom" }));

        public Task<OperationResult<EhotPlayer>> RefreshMojangSkinAsync(CancellationToken ct = default)
            => Task.FromResult(OperationResult<EhotPlayer>.Ok(Me));

        public Task<OperationResult<EhotPlayer>> LinkMojangAsync(string accessToken, CancellationToken ct = default)
            => Task.FromResult(OperationResult<EhotPlayer>.Ok(Me));

        public Task<OperationResult<IReadOnlyList<EhotPlayer>>> GetFriendsAsync(CancellationToken ct = default)
            => Task.FromResult(OperationResult<IReadOnlyList<EhotPlayer>>.Ok([Luna, Pirate]));

        public Task<OperationResult<EhotRequests>> GetRequestsAsync(CancellationToken ct = default)
            => Task.FromResult(OperationResult<EhotRequests>.Ok(new EhotRequests(
                [new EhotFriendRequest(Guid.NewGuid(), "incoming", DateTimeOffset.Parse("2026-11-26T12:00:00Z"),
                    new EhotPlayer("FreshFriend", "uuid-fresh", false, null, null, null, DateTimeOffset.Parse("2026-11-20T00:00:00Z")))],
                [new EhotFriendRequest(Guid.NewGuid(), "outgoing", DateTimeOffset.Parse("2026-11-25T12:00:00Z"),
                    new EhotPlayer("PendingGuy", "uuid-pending", false, null, null, null, DateTimeOffset.Parse("2026-11-18T00:00:00Z")))])));

        public Task<OperationResult<EhotPlayer>> SendFriendRequestAsync(string nick, CancellationToken ct = default)
            => Task.FromResult(OperationResult<EhotPlayer>.Ok(
                new EhotPlayer(nick, "uuid-new", false, null, null, null, null)));

        public Task<OperationResult<EhotPlayer?>> RespondToRequestAsync(Guid id, bool accept, CancellationToken ct = default)
            => Task.FromResult(OperationResult<EhotPlayer?>.Ok(Luna));

        public Task<OperationResult> RemoveFriendAsync(string nick, CancellationToken ct = default)
            => Task.FromResult(OperationResult.Ok());

        public List<string> PresenceCalls { get; } = [];

        public Task<OperationResult> SendPresenceAsync(string? state, string? game, string? server = null, CancellationToken ct = default)
        {
            PresenceCalls.Add($"{state}|{game}|{server}");
            return Task.FromResult(OperationResult.Ok());
        }

        public Task<OperationResult<EhotReputation>> RateFriendAsync(string nick, int stars, CancellationToken ct = default)
            => Task.FromResult(OperationResult<EhotReputation>.Ok(new EhotReputation(4.9, 13)));

        public Task<OperationResult<IReadOnlyList<EhotMessage>>> GetMessagesAsync(string withNick, int limit = 50, long? before = null, CancellationToken ct = default)
            => Task.FromResult(OperationResult<IReadOnlyList<EhotMessage>>.Ok(_messages));

        public Task<OperationResult<EhotMessage>> SendMessageAsync(string to, string body, CancellationToken ct = default)
        {
            var message = new EhotMessage(_messages.Count + 1, "TestPlayer", to, body, DateTimeOffset.UtcNow, Mine: true);
            _messages.Add(message);
            return Task.FromResult(OperationResult<EhotMessage>.Ok(message));
        }

        public Task<OperationResult> MarkMessagesReadAsync(string withNick, CancellationToken ct = default)
            => Task.FromResult(OperationResult.Ok());

        private EhotRoom? _myRoom;

        public int HeartbeatCount { get; private set; }

        public Task<OperationResult<IReadOnlyDictionary<string, int>>> GetUnreadAsync(CancellationToken ct = default)
            => Task.FromResult(OperationResult<IReadOnlyDictionary<string, int>>.Ok(
                new Dictionary<string, int> { ["LunaVerified"] = 3 }));

        public Task<OperationResult<IReadOnlyList<EhotRoom>>> GetRoomsAsync(CancellationToken ct = default)
        {
            var luna = new EhotRoom("LunaVerified", "uuid-luna", VerifiedMojang: true, SkinUrl: null,
                Name: "Вечерний мир", Address: "luna-test.gl.joinmc.link:25565",
                McVersion: "1.20.1", StartedAt: DateTimeOffset.Parse("2026-11-29T10:00:00Z"), Mine: false);
            var list = new List<EhotRoom> { luna };
            if (_myRoom is not null)
            {
                list.Insert(0, _myRoom);
            }

            return Task.FromResult(OperationResult<IReadOnlyList<EhotRoom>>.Ok(list));
        }

        public Task<OperationResult<EhotRoom>> OpenRoomAsync(string address, string? name, string? mcVersion, CancellationToken ct = default)
        {
            if (RoomAddress.Normalize(address) is null)
            {
                return Task.FromResult(OperationResult<EhotRoom>.Fail(ErrorCode.Validation, "Адрес не прошёл валидацию"));
            }

            _myRoom = new EhotRoom("TestPlayer", "uuid-me", VerifiedMojang: true, SkinUrl: null,
                string.IsNullOrWhiteSpace(name) ? "Мир TestPlayer" : name.Trim(),
                address, mcVersion, DateTimeOffset.UtcNow, Mine: true);
            return Task.FromResult(OperationResult<EhotRoom>.Ok(_myRoom));
        }

        public Task<OperationResult> HeartbeatRoomAsync(CancellationToken ct = default)
        {
            HeartbeatCount++;
            return Task.FromResult(_myRoom is null
                ? OperationResult.Fail(ErrorCode.NotFound, "Нет активной комнаты")
                : OperationResult.Ok());
        }

        public Task<OperationResult> CloseRoomAsync(CancellationToken ct = default)
        {
            _myRoom = null;
            return Task.FromResult(OperationResult.Ok());
        }

        // CA1822 подавлен: явная реализация интерфейса IEhotAccountService.
#pragma warning disable CA1822
        public void Dispose() { }
#pragma warning restore CA1822
    }
}
