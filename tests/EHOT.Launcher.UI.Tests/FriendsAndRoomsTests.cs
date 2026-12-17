using System.Net;
using System.Net.Sockets;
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
using EHOT.Launcher.Network;
using EHOT.Launcher.UI.Services;
using EHOT.Launcher.UI.ViewModels;
using EHOT.Launcher.UI.Views;
using Xunit;

namespace EHOT.Launcher.UI.Tests;

/// <summary>
/// Разделение вкладок «Чаты» и «Комнаты»: вход, друзья, переписка, оверлей профиля игрока,
/// комнаты (открыть / закрыть / войти). Сервис аккаунта подменён фейком — сеть не трогаем.
/// </summary>
public sealed class FriendsAndRoomsTests
{
    [AvaloniaFact]
    public async Task Chats_OpenFriend_NavigatesToProfileAndRates()
    {
        var service = new FakeEhotAccountService();
        var fixture = CreateChatsFixture(service);
        var viewModel = fixture.ViewModel;

        var window = new Window { Width = 1360, Height = 820, Content = new ChatsView { DataContext = viewModel } };
        window.Show();

        await viewModel.OnNavigatedToAsync();
        Pump(window, TimeSpan.FromSeconds(2));

        // Шапка вкладки и друзья на месте
        Assert.NotNull(FindText(window, "Чаты"));
        Assert.Contains(viewModel.Friends, f => f.Nick == "LunaVerified");

        // Строка друга: presence, ★ и огненная серия
        Assert.NotNull(FindText(window, "В игре на luna-test.gl.joinmc.link:25565"));
        Assert.NotNull(FindText(window, "4.8"));
        Assert.NotNull(FindText(window, "🔥 5"));

        // Клик по другу открывает полноценную страницу профиля, а не оверлей.
        var friend = viewModel.Friends.First(f => f.Nick == "LunaVerified");
        viewModel.OpenFriendCommand.Execute(friend);
        Assert.Equal(typeof(FriendProfileViewModel), fixture.Navigation.LastViewModelType);
        Assert.Same(friend, fixture.Navigation.LastParameter);

        // Оценка работает из открытого чата и сохраняется в строке друга.
        await viewModel.SelectFriendCommand.ExecuteAsync(friend);
        Pump(window, TimeSpan.FromSeconds(1));
        await viewModel.RateFriendCommand.ExecuteAsync("5");
        Assert.Equal(5, friend.MyRating);

        // Чат открыт, входящие от друга прочитаны.
        Assert.True(viewModel.HasSelectedFriend);
        Assert.Contains("LunaVerified", viewModel.ChatHeader);
        Assert.NotNull(FindText(window, "привет!"));

        // Входящие до «Написать» числились непрочитанными — теперь нет
        Assert.Equal(0, friend.UnreadCount);

        // Отправка сообщения дописывает его в ленту
        var before = viewModel.Messages.Count;
        viewModel.Draft = "здарова!";
        await viewModel.SendMessageCommand.ExecuteAsync(null);
        Pump(window, TimeSpan.FromSeconds(1));
        Assert.Equal(before + 1, viewModel.Messages.Count);

        SaveScreen(window, "chats-signed-in.png");
        window.Close();
    }

    [AvaloniaFact]
    public async Task FriendProfile_ShowsStatsAchievementsAndActions()
    {
        var service = new FakeEhotAccountService();
        var fixture = CreateChatsFixture(service);
        var achievements = new FakeAchievementService(
        [
            "minecraft:story/mine_diamond",
            "minecraft:nether/root",
            "mod:some/unknown"
        ]);
        var viewModel = new FriendProfileViewModel(
            service, fixture.Navigation, new ToastService(), fixture.Join, achievements);

        var friends = await service.GetFriendsAsync();
        var friend = new EhotFriendRow(friends.Value!.First(player => player.Nick == "LunaVerified"));
        await viewModel.OnNavigatedToAsync(friend);

        Assert.Equal("LunaVerified", viewModel.Friend?.Nick);
        Assert.Equal(2, viewModel.UnlockedAchievements);
        Assert.StartsWith("2 / ", viewModel.AchievementProgress);
        Assert.Equal(2, viewModel.Achievements.Count);
        Assert.Contains(viewModel.Achievements, item => item.Id == "minecraft:story/mine_diamond" && item.IsUnlocked);
        Assert.DoesNotContain(viewModel.Achievements, item => item.Id == "mod:some/unknown");

        var window = new Window { Width = 1360, Height = 820, Content = new FriendProfileView { DataContext = viewModel } };
        window.Show();
        Pump(window, TimeSpan.FromSeconds(1));
        Assert.NotNull(FindText(window, "Профиль друга"));
        Assert.NotNull(FindText(window, "Достижения в одиночной игре"));
        Assert.NotNull(FindText(window, "Алмазы!"));
        SaveScreen(window, "friend-profile-page.png");

        await viewModel.RateCommand.ExecuteAsync("5");
        Assert.Equal(5, viewModel.Friend?.MyRating);

        await viewModel.WriteCommand.ExecuteAsync(null);
        Assert.Equal(typeof(ChatsViewModel), fixture.Navigation.LastViewModelType);
        Assert.Same(viewModel.Friend, fixture.Navigation.LastParameter);

        window.Close();
    }

    [AvaloniaFact]
    public async Task Chats_FriendRoom_JoinButton_LaunchesWithQuickPlay()
    {
        var service = new FakeEhotAccountService();
        var fixture = CreateChatsFixture(service);
        var viewModel = fixture.ViewModel;

        var window = new Window { Width = 1360, Height = 820, Content = new ChatsView { DataContext = viewModel } };
        window.Show();

        await viewModel.OnNavigatedToAsync();
        Pump(window, TimeSpan.FromSeconds(1.5));

        // Комната друга подсвечивается в списке друзей
        var friend = viewModel.Friends.First(f => f.Nick == "LunaVerified");
        Assert.True(friend.HasFriendRoom);
        Assert.Equal("luna-test.gl.joinmc.link:25565", friend.FriendRoom?.Address);

        await viewModel.JoinRoomCommand.ExecuteAsync(friend.FriendRoom);
        Assert.Equal(1, fixture.Launcher.LaunchCount);
        Assert.Contains("--quickPlayMultiplayer", fixture.Launcher.LaunchedProfile!.ExtraGameArgs);
        Assert.Contains("luna-test.gl.joinmc.link:25565", fixture.Launcher.LaunchedProfile!.ExtraGameArgs);

        window.Close();
    }

    [AvaloniaFact]
    public async Task Chats_InvitationsRequirePublishedRoomAndJoinOnlyLiveFriendRoom()
    {
        var service = new FakeEhotAccountService();
        var fixture = CreateChatsFixture(service);
        var vm = fixture.ViewModel;
        var window = new Window { Width = 1360, Height = 820, Content = new ChatsView { DataContext = vm } };
        window.Show();
        await vm.OnNavigatedToAsync();
        var friend = vm.Friends.First(f => f.Nick == "LunaVerified");
        await vm.SelectFriendCommand.ExecuteAsync(friend);
        var before = vm.Messages.Count;
        await vm.InviteToRoomCommand.ExecuteAsync(null);
        Assert.Equal(before, vm.Messages.Count);
        await service.OpenRoomAsync("my.example.com:25565", "Мир", "1.20.1");
        await vm.InviteToRoomCommand.ExecuteAsync(null);
        Assert.Equal(EhotMessageRow.InviteText, vm.Messages.Last().Body);
        Assert.False(vm.Messages.Last().IsRoomInvite);
        service.AddIncomingInvite();
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.True(vm.Messages.Last().IsRoomInvite);
        await vm.JoinInvitationCommand.ExecuteAsync(null);
        Assert.Equal(1, fixture.Launcher.LaunchCount);
        Assert.Contains("luna-test.gl.joinmc.link:25565", fixture.Launcher.LaunchedProfile!.ExtraGameArgs);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Rooms_InvalidManualAddress_DoesNotFallBackToPublishingLanAddress()
    {
        var service = new FakeEhotAccountService();
        var fixture = CreateRoomsFixture(service);
        var vm = fixture.ViewModel;
        await vm.OnNavigatedToAsync();
        fixture.Lan.Worlds.Add(new LanWorld("world", "192.168.0.102:63867", "63867", true));
        vm.ShowAddressOverride = true;
        vm.RoomAddressOverride = "not valid";
        await vm.OpenRoomCommand.ExecuteAsync(null);
        Assert.Empty(service.OpenRoomCalls);
        Assert.False(vm.HasMyRoom);
        Assert.Contains("корректный адрес", vm.RoomsError);
    }

    [AvaloniaFact]
    public async Task Rooms_InternetRelay_PublishesMarkerAndUsesLocalProxy()
    {
        var service = new FakeEhotAccountService();
        var relay = new FakeRelay();
        var fixture = CreateRoomsFixture(service, relay);
        await fixture.ViewModel.OnNavigatedToAsync();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            fixture.Lan.Worlds.Add(new LanWorld("Test", $"127.0.0.1:{port}", port.ToString(System.Globalization.CultureInfo.InvariantCulture), true));
            await fixture.ViewModel.OpenRoomCommand.ExecuteAsync(null);
            Assert.Equal(port, relay.HostPort);
            Assert.Equal(RoomInternetRelay.RoomMarker, fixture.ViewModel.MyRoomAddress);
            Assert.StartsWith(RoomInternetRelay.RoomMarker + "|", service.OpenRoomCalls.Single());
            var fakeRoom = new EhotRoom("LunaVerified", "id", false, null, "Test", RoomInternetRelay.RoomMarker, "1.20.1", DateTimeOffset.UtcNow, false);
            await fixture.ViewModel.JoinRoomCommand.ExecuteAsync(new EhotRoomRow(fakeRoom));
            Assert.Equal("LunaVerified", relay.GuestHost);
            Assert.Contains("127.0.0.1:27001", fixture.Launcher.LaunchedProfile!.ExtraGameArgs);
            Assert.DoesNotContain(RoomInternetRelay.RoomMarker, fixture.Launcher.LaunchedProfile.ExtraGameArgs);
            await fixture.ViewModel.CloseRoomCommand.ExecuteAsync(null);
            Assert.False(relay.IsHosting);
        }
        finally { listener.Stop(); fixture.ViewModel.Dispose(); }
    }

    [AvaloniaFact]
    public async Task Rooms_RelayFailure_RollsBackAdvertisedRoom()
    {
        var service = new FakeEhotAccountService();
        var relay = new FakeRelay { FailHost = true };
        var fixture = CreateRoomsFixture(service, relay);
        await fixture.ViewModel.OnNavigatedToAsync();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            fixture.Lan.Worlds.Add(new LanWorld("Test", $"127.0.0.1:{port}", port.ToString(System.Globalization.CultureInfo.InvariantCulture), true));
            await fixture.ViewModel.OpenRoomCommand.ExecuteAsync(null);
            Assert.False(fixture.ViewModel.HasMyRoom);
            Assert.Contains("Реле недоступно", fixture.ViewModel.RoomsError);
            Assert.DoesNotContain((await service.GetRoomsAsync()).Value!, room => room.Mine);
        }
        finally { listener.Stop(); fixture.ViewModel.Dispose(); }
    }

    private sealed class FakeRelay : IRoomInternetRelay
    {
        public bool IsHosting { get; private set; }
        public bool FailHost { get; init; }
        public int HostPort { get; private set; }
        public string? GuestHost { get; private set; }
        public Task StartHostAsync(int port, CancellationToken ct = default) { if (FailHost) throw new HttpRequestException("test"); HostPort = port; IsHosting = true; return Task.CompletedTask; }
        public Task<string> StartGuestAsync(string hostNick, CancellationToken ct = default) { GuestHost = hostNick; return Task.FromResult("127.0.0.1:27001"); }
        public void StopHost() => IsHosting = false;
        public void StopGuest() { }
    }

    [AvaloniaFact]
    public async Task Rooms_OpenJoinAndClose()
    {
        var service = new FakeEhotAccountService();
        var fixture = CreateRoomsFixture(service);
        var viewModel = fixture.ViewModel;

        var window = new Window { Width = 1360, Height = 820, Content = new RoomsView { DataContext = viewModel } };
        window.Show();

        await viewModel.OnNavigatedToAsync();
        Pump(window, TimeSpan.FromSeconds(1.5));

        // Комната друга видна, своей пока нет
        Assert.Single(viewModel.FriendRooms);
        Assert.Equal("luna-test.gl.joinmc.link:25565", viewModel.FriendRooms[0].Address);
        Assert.Single(viewModel.VisibleFriendRooms);
        viewModel.SelectRoomTabCommand.Execute("favorites");
        Assert.Empty(viewModel.VisibleFriendRooms);
        viewModel.ToggleFavoriteRoomCommand.Execute(viewModel.FriendRooms[0]);
        Assert.Single(viewModel.VisibleFriendRooms);
        Assert.True(viewModel.VisibleFriendRooms[0].IsFavorite);
        viewModel.SelectRoomTabCommand.Execute("all");
        Assert.True(viewModel.ShowLocalList);
        Pump(window, TimeSpan.FromMilliseconds(150));
        Assert.False(viewModel.HasMyRoom);
        Assert.NotNull(FindText(window, "Играй с друзьями"));
        Assert.NotNull(FindText(window, "luna-test.gl.joinmc.link:25565"));

        // Мир уже открыт для сети: адрес находится сам, комната публикуется сразу.
        // (Отдельно комнату-ожидание «мира ещё нет» покрывает Rooms_PendingRoomAutoPublishesWhenWorldOpens.)
        fixture.Lan.Worlds.Add(new LanWorld("Вечерний мир", "timofei.gl.joinmc.link:25565", "25565", true));
        viewModel.RoomNameInput = "Вечерний мир";
        await viewModel.OpenRoomCommand.ExecuteAsync(null);
        Assert.False(viewModel.IsPendingRoom);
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

        SaveScreen(window, "rooms-signed-in.png");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Rooms_PendingRoomAutoPublishesWhenWorldOpens()
    {
        var service = new FakeEhotAccountService();
        var fixture = CreateRoomsFixture(service);
        var viewModel = fixture.ViewModel;

        var window = new Window { Width = 1360, Height = 820, Content = new RoomsView { DataContext = viewModel } };
        window.Show();

        await viewModel.OnNavigatedToAsync();
        Pump(window, TimeSpan.FromSeconds(1.5));

        // 1) Мира ещё нет — комната всё равно создаётся, но «ждёт» адрес.
        //    Пользователь ввёл только название; адрес лаунчер найдёт сам позже.
        viewModel.RoomNameInput = "Пятничный рейд";
        await viewModel.OpenRoomCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsPendingRoom);
        Assert.False(viewModel.ShowCreateForm);
        Assert.False(viewModel.HasMyRoom);
        Assert.Equal(string.Empty, viewModel.RoomsError);
        Pump(window, TimeSpan.FromSeconds(0.5)); // дать раскрывающейся панели построиться
        Assert.NotNull(FindText(window, "Пятничный рейд")); // карточка ожидания видна
        SaveScreen(window, "rooms-pending-waiting.png");

        // 2) Пока мир закрыт, тик ожидания ничего не публикует — комната остаётся ждать.
        await viewModel.PollPendingRoomAsync();
        Assert.True(viewModel.IsPendingRoom);
        Assert.False(viewModel.HasMyRoom);

        // 3) Игрок открыл мир для сети: реклама LAN-мира появляется, и следующий тик
        //    сам подхватывает адрес и публикует комнату — без повторного нажатия.
        fixture.Lan.Worlds.Add(new LanWorld("Пятничный рейд", "timofei.gl.joinmc.link:26001", "26001", true));
        await viewModel.PollPendingRoomAsync();
        Assert.False(viewModel.IsPendingRoom);
        Assert.True(viewModel.HasMyRoom);
        Assert.Equal("Пятничный рейд", viewModel.MyRoomName);
        Assert.Equal("timofei.gl.joinmc.link:26001", viewModel.MyRoomAddress);
        Assert.Equal(string.Empty, viewModel.RoomsError);

        // Своя комната не дублируется в списке «у друзей».
        Assert.Single(viewModel.FriendRooms);
        Assert.Equal("luna-test.gl.joinmc.link:25565", viewModel.FriendRooms[0].Address);

        SaveScreen(window, "rooms-pending-autopublish.png");
        viewModel.Dispose();
        window.Close();
    }

    [AvaloniaFact]
    public async Task Rooms_PendingRoomCanBeCancelled()
    {
        var service = new FakeEhotAccountService();
        var fixture = CreateRoomsFixture(service);
        var viewModel = fixture.ViewModel;

        var window = new Window { Width = 1360, Height = 820, Content = new RoomsView { DataContext = viewModel } };
        window.Show();

        await viewModel.OnNavigatedToAsync();
        Pump(window, TimeSpan.FromSeconds(1.5));

        // Создаём комнату-ожидание, потом передумываем — «Отменить» убирает её без публикации.
        viewModel.RoomNameInput = "Отменённая";
        await viewModel.OpenRoomCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsPendingRoom);

        viewModel.CancelPendingRoomCommand.Execute(null);
        Assert.False(viewModel.IsPendingRoom);
        Assert.True(viewModel.ShowCreateForm);
        Assert.False(viewModel.HasMyRoom);
        Assert.Empty(fixture.Lan.Worlds); // мир так и не открывали

        viewModel.Dispose();
        window.Close();
    }

    [AvaloniaFact]
    public async Task Rooms_PendingRoom_KeepsHeartbeatAliveWhenLeavingTab()
    {
        var service = new FakeEhotAccountService();
        var fixture = CreateRoomsFixture(service);
        var viewModel = fixture.ViewModel;

        await viewModel.OnNavigatedToAsync();
        viewModel.RoomNameInput = "Ждём мир";
        await viewModel.OpenRoomCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsPendingRoom);

        // Пользователь ушёл играть, не дожидаясь открытия мира: комната-ожидание
        // и её таймер должны продолжать работать вне вкладки «Комнаты».
        await viewModel.OnNavigatedFromAsync();
        Assert.True(viewModel.IsPendingRoom);
        Assert.True(viewModel.IsHeartbeatRunning);

        viewModel.Dispose();
    }

    [AvaloniaFact]
    public async Task Rooms_PendingRoom_PublishedWhileAway_KeepsHeartbeatAlive()
    {
        var service = new FakeEhotAccountService();
        var fixture = CreateRoomsFixture(service);
        var viewModel = fixture.ViewModel;

        await viewModel.OnNavigatedToAsync();
        viewModel.RoomNameInput = "Пятничный рейд";
        await viewModel.OpenRoomCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsPendingRoom);

        // Ушли со вкладки до открытия мира. Раньше heartbeat оставался остановленным,
        // и сервер забывал комнату раньше, чем друг успевал войти.
        await viewModel.OnNavigatedFromAsync();
        Assert.False(viewModel.HasMyRoom);

        fixture.Lan.Worlds.Add(new LanWorld("Пятничный рейд", "timofei.gl.joinmc.link:26001", "26001", true));
        await viewModel.PollPendingRoomAsync();
        Assert.False(viewModel.IsPendingRoom);
        Assert.True(viewModel.HasMyRoom);
        Assert.True(viewModel.IsHeartbeatRunning);

        viewModel.Dispose();
    }

    private sealed record ChatsFixture(
        ChatsViewModel ViewModel,
        FakeGameLauncher Launcher,
        FakeClipboard Clipboard,
        FakeNavigationService Navigation,
        RoomJoinService Join);

    private sealed record RoomsFixture(RoomsViewModel ViewModel, FakeGameLauncher Launcher, FakeClipboard Clipboard, FakeLanDiscovery Lan);

    /// <summary>Реклама LAN-миров под управлением теста: сначала пусто, потом «мир открылся».</summary>
    private sealed class FakeLanDiscovery : ILanDiscoveryService
    {
        public List<LanWorld> Worlds { get; } = [];

        public Task<IReadOnlyList<LanWorld>> DiscoverAsync(TimeSpan window, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<LanWorld>>([.. Worlds]);
    }

    private sealed class AlwaysReachable : IRoomReachability
    {
        public Task<bool> IsReachableAsync(string address, CancellationToken ct = default) => Task.FromResult(true);
    }

    private static ChatsFixture CreateChatsFixture(FakeEhotAccountService service)
    {
        var launcher = new FakeGameLauncher();
        var clipboard = new FakeClipboard();
        var toasts = new ToastService();
        var log = new NullLogService();
        var bus = new GameSessionBus();
        var rooms = new FriendRoomsState(service, toasts, log);
        var auth = new EhotAuthViewModel(service, toasts, new PresenceReporter(service, log, bus));
        var join = new RoomJoinService(new FakeAppState(), new FakeAccountSessionProvider(), launcher, toasts, bus, new AlwaysReachable());
        var navigation = new FakeNavigationService();
        var viewModel = new ChatsViewModel(service, toasts, new FakeAppPaths(), log, clipboard, join, rooms, navigation, auth);
        return new ChatsFixture(viewModel, launcher, clipboard, navigation, join);
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public ViewModelBase? Current { get; private set; }

        public NavigationEntry? CurrentEntry { get; private set; }

        public IReadOnlyList<NavigationEntry> Entries { get; } = [];

        public event Action<ViewModelBase>? Navigated;

        public void RaiseNavigated(ViewModelBase viewModel) => Navigated?.Invoke(viewModel);

        public Type? LastViewModelType { get; private set; }

        public object? LastParameter { get; private set; }

        public Task NavigateAsync(string key, object? parameter = null, CancellationToken ct = default)
        {
            LastViewModelType = null;
            LastParameter = parameter;
            return Task.CompletedTask;
        }

        public Task NavigateAsync<TViewModel>(object? parameter = null, CancellationToken ct = default)
            where TViewModel : ViewModelBase
        {
            LastViewModelType = typeof(TViewModel);
            LastParameter = parameter;
            return Task.CompletedTask;
        }
    }

    private static RoomsFixture CreateRoomsFixture(FakeEhotAccountService service, IRoomInternetRelay? relay = null)
    {
        var launcher = new FakeGameLauncher();
        var clipboard = new FakeClipboard();
        var toasts = new ToastService();
        var log = new NullLogService();
        var bus = new GameSessionBus();
        var rooms = new FriendRoomsState(service, toasts, log);
        var auth = new EhotAuthViewModel(service, toasts, new PresenceReporter(service, log, bus));
        var join = new RoomJoinService(new FakeAppState(), new FakeAccountSessionProvider(), launcher, toasts, bus, new AlwaysReachable(), relay);
        var lan = new FakeLanDiscovery();
        var viewModel = new RoomsViewModel(service, toasts, log, clipboard, new FakeAppState(), rooms, join, bus, lan, auth, relay: relay);
        return new RoomsFixture(viewModel, launcher, clipboard, lan);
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

    internal sealed class NullLogService : ILogService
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

    private sealed class FakeAchievementService(IEnumerable<string> unlockedIds) : IAchievementService
    {
        private readonly AchievementSnapshot _snapshot = new(
            new HashSet<string>(unlockedIds, StringComparer.Ordinal),
            new Dictionary<string, DateTimeOffset>
            {
                ["minecraft:story/mine_diamond"] = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero)
            });

        public Task<AchievementSnapshot> ScanLocalAsync(CancellationToken ct = default)
            => Task.FromResult(_snapshot);

        public Task<AchievementSnapshot> SyncLocalAsync(CancellationToken ct = default)
            => Task.FromResult(_snapshot);

        public Task<AchievementSnapshot> GetRemoteAsync(string nick, CancellationToken ct = default)
            => Task.FromResult(_snapshot);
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

        public List<string> SystemReportCalls { get; } = [];

        public Task<OperationResult<SystemReportAck>> SendSystemReportAsync(SystemReportPayload report, CancellationToken ct = default)
        {
            SystemReportCalls.Add($"{report.Trigger}|{report.Specs.OsName}|mods={report.Specs.Mods.Count}");
            return Task.FromResult(OperationResult<SystemReportAck>.Ok(
                new SystemReportAck(DateTimeOffset.UtcNow, SystemReportCalls.Count)));
        }

        public Task<OperationResult<IReadOnlyList<EhotMessage>>> GetMessagesAsync(string withNick, int limit = 50, long? before = null, CancellationToken ct = default)
            => Task.FromResult(OperationResult<IReadOnlyList<EhotMessage>>.Ok(_messages));

        public void AddIncomingInvite() => _messages.Add(new EhotMessage(_messages.Count + 1, "LunaVerified", "TestPlayer", EhotMessageRow.InviteText, DateTimeOffset.UtcNow, Mine: false));

        public Task<OperationResult<EhotMessage>> SendMessageAsync(string to, string body, CancellationToken ct = default)
        {
            var message = new EhotMessage(_messages.Count + 1, "TestPlayer", to, body, DateTimeOffset.UtcNow, Mine: true);
            _messages.Add(message);
            return Task.FromResult(OperationResult<EhotMessage>.Ok(message));
        }

        public Task<OperationResult> MarkMessagesReadAsync(string withNick, CancellationToken ct = default)
            => Task.FromResult(OperationResult.Ok());

        private EhotRoom? _myRoom;

        public List<string> OpenRoomCalls { get; } = [];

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
            OpenRoomCalls.Add($"{address}|{name}|{mcVersion}");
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
