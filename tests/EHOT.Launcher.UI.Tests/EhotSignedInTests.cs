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
using EHOT.Launcher.Core.Results;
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
        var viewModel = new EhotViewModel(
            service,
            new ToastService(),
            new FakeSkinFilePicker(),
            new FakeAppPaths(),
            new NullLogService());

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

        // Выбираем друга — открывается переписка
        var friend = viewModel.Friends.First(f => f.Nick == "LunaVerified");
        await viewModel.SelectFriendCommand.ExecuteAsync(friend);
        Pump(window, TimeSpan.FromSeconds(1));

        Assert.Contains("LunaVerified", viewModel.ChatHeader);
        Assert.NotEmpty(viewModel.Messages);
        Assert.Contains(FindText(window, "привет!"), FindAllText(window));

        // Отправка сообщения дописывает его в ленту
        var before = viewModel.Messages.Count;
        viewModel.Draft = "здарова!";
        await viewModel.SendMessageCommand.ExecuteAsync(null);
        Pump(window, TimeSpan.FromSeconds(1));
        Assert.Equal(before + 1, viewModel.Messages.Count);

        SaveScreen(window);
        window.Close();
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

    private static void SaveScreen(Window window)
    {
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "build", "ui-screens"));
        var target = new RenderTargetBitmap(new Avalonia.PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
        target.Render(window);
        target.Save(
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "build", "ui-screens", "ehot-signed-in.png")),
            PngBitmapEncoderOptions.Default);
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
            Since: DateTimeOffset.Parse("2026-09-01T00:00:00Z"));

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

        public Task<OperationResult<IReadOnlyDictionary<string, int>>> GetUnreadAsync(CancellationToken ct = default)
            => Task.FromResult(OperationResult<IReadOnlyDictionary<string, int>>.Ok(
                new Dictionary<string, int> { ["LunaVerified"] = 3 }));

        // CA1822 подавлен: явная реализация интерфейса IEhotAccountService.
#pragma warning disable CA1822
        public void Dispose() { }
#pragma warning restore CA1822
    }
}
