using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EHOT.Launcher.Auth;
using EHOT.Launcher.Content;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Models;
using EHOT.Launcher.Core.Results;
using EHOT.Launcher.Content.Install;
using EHOT.Launcher.Content.Models;
using EHOT.Launcher.Game.Install;
using EHOT.Launcher.Game.Launch;
using EHOT.Launcher.Game.Minecraft;
using EHOT.Launcher.Game.Profiles;
using EHOT.Launcher.Game.Runtimes;
using EHOT.Launcher.Storage;
using EHOT.Launcher.UI.Services;

namespace EHOT.Launcher.UI.ViewModels;

/// <summary>Главный экран: выбор версии/загрузчика, запуск и 3D-превью персонажа.</summary>
public sealed partial class HomeViewModel : ViewModelBase, INavigationAware
{
    private readonly IAppState _state;
    private readonly IGameLauncher _launcher;
    private readonly GameSessionBus _presenceBus;
    private readonly IAccountSessionProvider _sessions;
    private readonly IMinecraftNewsService _news;
    private readonly ILaunchHistoryRepository _history;
    private readonly IToastService _toasts;
    private readonly INavigationService _navigation;
    private readonly ILogService _log;
    private readonly IMinecraftVersionService _versions;
    private readonly IGameInstaller _installer;
    private readonly ILoaderInstaller _loaders;
    private readonly IProfileManager _profiles;
    private readonly JavaRuntimeManager _javaManager;
    private readonly IContentInstallService _content;
    private readonly IContentProviderRegistry _providers;
    private readonly EHOT.Launcher.Content.Install.IModAutoUpdateService _modUpdater;
    private readonly ISystemReportService _reports;
    private readonly SemaphoreSlim _loadersGate = new(1, 1);
    private List<VersionSummary> _allVersions = [];
    private string? _latestRelease;
    private IReadOnlySet<string> _installedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public HomeViewModel(
        IAppState state,
        IGameLauncher launcher,
        IAccountSessionProvider sessions,
        IMinecraftNewsService news,
        ILaunchHistoryRepository history,
        IToastService toasts,
        INavigationService navigation,
        ILogService log,
        IMinecraftVersionService versions,
        IGameInstaller installer,
        ILoaderInstaller loaders,
        IProfileManager profiles,
        JavaRuntimeManager javaManager,
        IContentInstallService content,
        IContentProviderRegistry providers,
        EHOT.Launcher.Content.Install.IModAutoUpdateService modUpdater,
        ISystemReportService reports,
        GameSessionBus? presenceBus = null)
    {
        _state = state;
        _launcher = launcher;
        _sessions = sessions;
        _news = news;
        _history = history;
        _toasts = toasts;
        _navigation = navigation;
        _log = log;
        _versions = versions;
        _installer = installer;
        _loaders = loaders;
        _profiles = profiles;
        _javaManager = javaManager;
        _content = content;
        _providers = providers;
        _modUpdater = modUpdater;
        _reports = reports;
        _presenceBus = presenceBus ?? new GameSessionBus();

        _launcher.SessionEnded += OnSessionEnded;
        _state.Changed += () => Dispatcher.UIThread.Post(Refresh);

        Refresh();
    }

    public ObservableCollection<NewsItem> News { get; } = [];
    public ObservableCollection<VersionChoice> Versions { get; } = [];
    public ObservableCollection<LoaderOption> LoaderOptions { get; } = [];

    /// <summary>Строки нового списка версий: заголовки линеек + сами версии (плоский список для шаблонов по типу).</summary>
    public ObservableCollection<VersionListRow> VersionRows { get; } = [];

    [ObservableProperty]
    private string _greeting = "Добро пожаловать!";

    [ObservableProperty]
    private bool _isVersionPanelOpen;

    [ObservableProperty]
    private string _versionQuery = string.Empty;

    /// <summary>Фильтр списка версий: all | installed | release | snapshot.</summary>
    [ObservableProperty]
    private string _versionFilter = "all";

    [ObservableProperty]
    private int _installedCount;

    [ObservableProperty]
    private int _shownCount;

    public bool HasShownVersions => ShownCount > 0;

    /// <summary>
    /// Идёт загрузка данных главного экрана (новости, список версий, недавние запуски).
    /// Это НЕ модальное состояние: экран остаётся кликабельным, в отличие от <see cref="ViewModelBase.IsBusy"/>,
    /// который показывает полноэкранный оверлей и применяется только к запуску игры.
    /// </summary>
    [ObservableProperty]
    private bool _isLoadingHome;

    /// <summary>Отдельно про список версий: панель открывается и честно показывает, что список ещё едет.</summary>
    [ObservableProperty]
    private bool _isVersionsLoading;

    /// <summary>Почему список версий не получен (сеть/таймаут) — показываем в панели вместе с кнопкой «Повторить».</summary>
    [ObservableProperty]
    private string? _versionsError;

    public bool HasVersionsError => !string.IsNullOrWhiteSpace(VersionsError);

    /// <summary>«Ничего не найдено» — только когда список реально пуст: не во время загрузки и не при ошибке сети.</summary>
    public bool ShowVersionsEmpty => !HasShownVersions && !IsVersionsLoading && !HasVersionsError;

    partial void OnVersionsErrorChanged(string? value)
    {
        OnPropertyChanged(nameof(HasVersionsError));
        OnPropertyChanged(nameof(ShowVersionsEmpty));
    }

    partial void OnIsVersionsLoadingChanged(bool value) => OnPropertyChanged(nameof(ShowVersionsEmpty));

    partial void OnShownCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasShownVersions));
        OnPropertyChanged(nameof(ShowVersionsEmpty));
    }

    /// <summary>Защита от повторного входа: навигация на главный экран может прийти несколько раз подряд.</summary>
    private int _homeLoadInFlight;

    /// <summary>Потолок загрузки данных главного экрана: дальше показываем ошибку вместо вечного ожидания.</summary>
    private static readonly TimeSpan HomeLoadTimeout = TimeSpan.FromSeconds(30);

    [ObservableProperty]
    private bool _versionBadgeIsInstalled;

    [ObservableProperty]
    private string _versionBadgeText = string.Empty;

    [ObservableProperty]
    private VersionChoice? _selectedVersion;

    [ObservableProperty]
    private LoaderKind _selectedLoader = LoaderKind.Vanilla;

    /// <summary>Надпись на кнопке загрузчика (концепт: дропдаун рядом с версией).</summary>
    [ObservableProperty]
    private string _selectedLoaderLabel = "Vanilla";

    [ObservableProperty]
    private bool _selectedSodium;

    /// <summary>«EHOT Оптимизация»: Fabric + кураторский набор модов производительности (1.20.1+).</summary>
    [ObservableProperty]
    private bool _selectedOptiPack;

    [ObservableProperty]
    private string _hint = "Выберите версию и отправляйтесь в игру.";

    [ObservableProperty]
    private string _profileName = "Профиль по умолчанию";

    [ObservableProperty]
    private string _profileVersion = "—";

    [ObservableProperty]
    private string _accountName = "Без аккаунта";

    [ObservableProperty]
    private string _accountKindLabel = "Локальный";

    [ObservableProperty]
    private string _accountInitials = "?";

    [ObservableProperty]
    private string? _skinPath;

    [ObservableProperty]
    private string _playButtonText = "Играть";

    [ObservableProperty]
    private bool _isGameRunning;

    [ObservableProperty]
    private string _installStatus = "Проверяем игру…";

    [ObservableProperty]
    private double _installProgress;

    [ObservableProperty]
    private bool _isInstalling;

    [ObservableProperty]
    private string _lastLaunchLabel = "Запусков ещё не было";

    [ObservableProperty]
    private string _whatsNewTitle = "Minecraft";

    [ObservableProperty]
    private string _whatsNewSummary = "Новости появятся после загрузки с официального источника Mojang.";

    [ObservableProperty]
    private bool _canPickSodium;

    partial void OnSelectedSodiumChanged(bool value)
    {
        if (value)
        {
            SelectedOptiPack = false;
        }
    }

    partial void OnSelectedOptiPackChanged(bool value)
    {
        if (value)
        {
            SelectedSodium = false;
        }
    }

    private void Refresh()
    {
        var account = _state.CurrentAccount;
        var profile = _state.CurrentProfile;

        Greeting = "Добро пожаловать!";
        AccountName = account?.Username ?? "Без аккаунта";
        AccountKindLabel = account?.Kind == AccountKind.Microsoft ? "Microsoft · лицензия" : "Локальный профиль";
        AccountInitials = string.IsNullOrEmpty(account?.Username) ? "?" : account.Username[..1].ToUpperInvariant();
        SkinPath = account?.LocalSkinPath;

        ProfileName = profile?.Name ?? "Автопрофиль";
        ProfileVersion = profile?.DisplayVersion ?? SelectedVersion?.Id ?? "—";
        IsGameRunning = profile is not null && _launcher.IsRunning(profile.Id);
        PlayButtonText = IsGameRunning ? "Остановить игру" : "Играть";
    }

    public override async Task OnNavigatedToAsync(CancellationToken ct = default) => await LoadHomeAsync(ct).ConfigureAwait(true);

    public async Task OnNavigatedToAsync(object? parameter, CancellationToken ct = default)
    {
        _ = parameter;
        await LoadHomeAsync(ct).ConfigureAwait(true);
    }

    private async Task LoadHomeAsync(CancellationToken ct)
    {
        // Повторный вход (навигация на главный экран может прийти дважды) не запускает вторую загрузку:
        // два параллельных LoadVersionsAsync вставали в очередь за общим семафором манифеста и «съедали» друг друга.
        if (Interlocked.CompareExchange(ref _homeLoadInFlight, 1, 0) != 0)
        {
            Refresh();
            return;
        }

        // IsBusy здесь НЕ ставим намеренно: полноэкранный оверлей лежит поверх всего главного экрана
        // и делал выпадающий список версий некликабельным, пока грузились новости и манифест.
        IsLoadingHome = true;
        try
        {
            Refresh();

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(HomeLoadTimeout);

            await LoadNewsAsync(timeout.Token).ConfigureAwait(true);
            await LoadVersionsAsync(timeout.Token).ConfigureAwait(true);
            await LoadRecentAsync(timeout.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _log.Warn("UI", $"Загрузка главного экрана не уложилась в {HomeLoadTimeout.TotalSeconds:0} с.");
            VersionsError ??= "Список версий не успел загрузиться. Проверьте соединение и нажмите «Повторить».";
        }
        catch (Exception ex)
        {
            _log.Error("UI", "Загрузка главного экрана завершилась ошибкой.", ex);
            ErrorMessage = "Не удалось загрузить данные главного экрана: " + ex.Message;
        }
        finally
        {
            IsLoadingHome = false;
            Interlocked.Exchange(ref _homeLoadInFlight, 0);
        }
    }

    private async Task LoadNewsAsync(CancellationToken ct)
    {
        try
        {
            var items = await _news.GetLatestAsync(6, ct).ConfigureAwait(true);
            News.Clear();
            foreach (var item in items)
            {
                News.Add(item);
            }

            if (items.Count > 0)
            {
                WhatsNewTitle = items[0].Version.Length > 0 ? $"Minecraft {items[0].Version}" : items[0].Title;
                WhatsNewSummary = items[0].Title;
            }
        }
        catch (Exception ex)
        {
            _log.Warn("UI", "Новости не загрузились: " + ex.Message);
        }
    }

    private async Task LoadVersionsAsync(CancellationToken ct)
    {
        IsVersionsLoading = true;
        try
        {
            var result = await _versions.GetManifestAsync(false, ct).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                VersionsError = result.Message ?? "Не удалось загрузить список версий.";
                ErrorMessage = VersionsError;
                InstallStatus = "Список версий недоступен — проверьте сеть.";
                return;
            }

            VersionsError = null;
            _allVersions = [.. result.Value!.Versions];
            _latestRelease = result.Value.Latest?.Release;
            await RefreshInstalledAsync(ct).ConfigureAwait(true);
            await RefreshInstallStatusAsync().ConfigureAwait(true);
            await RefreshLoaderAvailabilityAsync(ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _log.Warn("UI", "Список версий не загрузился: " + ex.Message);
            VersionsError = ex is TimeoutException or OperationCanceledException
                ? "Сервер Mojang не ответил вовремя. Список появится после повтора или из кэша."
                : "Не удалось загрузить список версий: " + ex.Message;
            InstallStatus = "Список версий недоступен — нажмите «Повторить» в списке версий.";
        }
        finally
        {
            IsVersionsLoading = false;
        }
    }

    /// <summary>Пересобрать отфильтрованный список версий и строки для отображения.</summary>
    private void RebuildVersionFilters()
    {
        var query = VersionQuery?.Trim();
        var filter = VersionFilter;
        var current = SelectedVersion?.Id;

        Versions.Clear();
        VersionRows.Clear();

        var choices = new List<VersionChoice>();
        foreach (var version in _allVersions)
        {
            var type = version.Type == "snapshot" ? "snapshot" : "release";
            if (filter == "release" && type != "release") continue;
            if (filter == "snapshot" && type != "snapshot") continue;
            if (filter == "installed" && !_installedIds.Contains(version.Id)) continue;
            if (!VersionListLogic.Matches(version.Id, query)) continue;
            choices.Add(new VersionChoice(version) { IsInstalled = _installedIds.Contains(version.Id) });
            if (choices.Count >= 250) break;
        }

        foreach (var choice in choices)
        {
            Versions.Add(choice);
        }

        // Группировка: линейки по убыванию, снапшоты — в конец.
        var grouped = choices
            .GroupBy(c => VersionListLogic.GroupKey(c.Id))
            .Select(g => (Key: g.Key, Items: (IReadOnlyList<VersionChoice>)g.ToList()))
            .OrderBy(g => g.Key, Comparer<string?>.Create(VersionListLogic.CompareGroupKeys))
            .ToList();

        foreach (var (key, items) in grouped)
        {
            VersionRows.Add(new VersionHeaderRow(VersionListLogic.GroupTitle(key), items.Count));
            foreach (var item in items)
            {
                VersionRows.Add(new VersionItemRow(item));
            }
        }

        ShownCount = choices.Count;
        OnPropertyChanged(nameof(HasShownVersions));
        InstalledCount = _allVersions.Count(v => _installedIds.Contains(v.Id));

        // Выбор сохраняем, пока версия существует в манифесте; иначе — свежий релиз.
        var wanted = current is not null && _allVersions.Any(v => v.Id == current)
            ? current
            : _latestRelease;
        if (SelectedVersion is null || SelectedVersion.Id != wanted)
        {
            SelectedVersion = wanted is null
                ? Versions.FirstOrDefault()
                : Versions.FirstOrDefault(v => v.Id == wanted) ?? new VersionChoice(_allVersions.First(v => v.Id == wanted)) { IsInstalled = _installedIds.Contains(wanted) };
        }

        UpdateVersionBadge();
    }

    private void UpdateVersionBadge()
    {
        var id = SelectedVersion?.Id;
        if (id is null)
        {
            VersionBadgeText = "Выберите версию";
            VersionBadgeIsInstalled = false;
            return;
        }

        VersionBadgeIsInstalled = _installedIds.Contains(id) || (SelectedVersion?.IsInstalled ?? false);
        VersionBadgeText = VersionBadgeIsInstalled ? "Установлена — запустится сразу" : "Скачается при первом запуске";
    }

    private async Task RefreshInstalledAsync(CancellationToken ct = default)
    {
        try
        {
            _installedIds = await _installer.GetInstalledVersionIdsAsync(_state.MinecraftRoot, ct).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.Warn("Versions", $"Сканирование установленных версий не удалось: {ex.Message}");
            _installedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        RebuildVersionFilters();
    }

    partial void OnVersionQueryChanged(string value)
    {
        _ = value;
        RebuildVersionFilters();
    }

    partial void OnVersionFilterChanged(string value)
    {
        _ = value;
        RebuildVersionFilters();
    }

    partial void OnSelectedVersionChanged(VersionChoice? value)
    {
        _ = value;
        UpdateVersionBadge();
        _ = RefreshInstallStatusAsync();
        _ = RefreshLoaderAvailabilityAsync(CancellationToken.None);
    }

    [RelayCommand]
    private void OpenVersionPanel()
    {
        IsVersionPanelOpen = true;
        _ = RefreshInstalledAsync();

        // Панель открывается мгновенно и остаётся кликабельной, даже если список ещё в пути.
        if (_allVersions.Count == 0 && !IsVersionsLoading)
        {
            _ = RetryVersionsAsync();
        }
    }

    /// <summary>Повторно получить список версий (кнопка в панели): без модального оверлея и без вечного ожидания.</summary>
    [RelayCommand]
    private async Task RetryVersionsAsync()
    {
        VersionsError = null;
        ErrorMessage = null;
        using var timeout = new CancellationTokenSource(HomeLoadTimeout);
        await LoadVersionsAsync(timeout.Token).ConfigureAwait(true);
    }

    [RelayCommand]
    private void CloseVersionPanel() => IsVersionPanelOpen = false;

    [RelayCommand]
    private void SelectVersion(VersionChoice? choice)
    {
        if (choice is null)
        {
            return;
        }

        SelectedVersion = choice;
        IsVersionPanelOpen = false;
    }

    [RelayCommand]
    private void SetVersionFilter(string filter) => VersionFilter = filter;

    private async Task RefreshLoaderAvailabilityAsync(CancellationToken ct)
    {
        // Параллельные вызовы (смена версии + смена канала + стартовое обновление)
        // переплетались: Clear() одного запроса затирал Add() другого → чипы дублировались.
        // Сериализуем: полная пересборка под семафором — без гонок и без дублей.
        await _loadersGate.WaitAsync(ct).ConfigureAwait(true);
        try
        {
            await RefreshLoaderAvailabilityCoreAsync(ct).ConfigureAwait(true);
        }
        finally
        {
            _loadersGate.Release();
        }
    }

    private async Task RefreshLoaderAvailabilityCoreAsync(CancellationToken ct)
    {
        LoaderOptions.Clear();
        var id = SelectedVersion?.Id;
        if (string.IsNullOrWhiteSpace(id))
        {
            return;
        }

        LoaderOptions.Add(new LoaderOption("Vanilla", LoaderKind.Vanilla, true, "Официальная сборка без модов"));

        foreach (var loader in new[] { LoaderKind.Fabric, LoaderKind.NeoForge, LoaderKind.Forge, LoaderKind.Quilt })
        {
            try
            {
                var options = await _loaders.GetLoaderVersionsAsync(loader, id, ct).ConfigureAwait(true);
                var ok = options.IsSuccess && options.Value?.Count > 0;
                LoaderOptions.Add(new LoaderOption(loader.ToString(), loader, ok,
                    ok ? $"Доступно сборок: {options.Value!.Count}" : options.Message ?? "Для этой версии сборка недоступна"));
            }
            catch (Exception ex)
            {
                LoaderOptions.Add(new LoaderOption(loader.ToString(), loader, false, ex.Message));
            }
        }

        // Sodium = Fabric + мод Sodium с Modrinth. Доступен там же, где доступен Fabric.
        var fabricOk = LoaderOptions.Any(o => o.Loader == LoaderKind.Fabric && o.IsAvailable);
        CanPickSodium = fabricOk;
        LoaderOptions.Add(new LoaderOption("Sodium", LoaderKind.Fabric, fabricOk,
            fabricOk ? "Fabric + мод Sodium — максимальный FPS" : "Для этой версии Fabric недоступен")
        {
            IsSodium = true
        });

        // EHOT Оптимизация = Fabric + кураторский набор (Sodium, Lithium, FerriteCore, …) с Modrinth.
        var optiOk = fabricOk && VersionListLogic.IsAtLeast(id!, 1, 20, 1);
        LoaderOptions.Add(new LoaderOption("Оптимизация", LoaderKind.Fabric, optiOk,
            optiOk ? "Fabric + подбор EHOT: Sodium, Lithium, FerriteCore и др. (1.20.1+)"
                   : "Для этой версии Fabric недоступен или версия ниже 1.20.1")
        {
            IsOpti = true
        });

        // Подпись на кнопке-дропдауне загрузчика держим в синхроне с текущим выбором.
        var match = LoaderOptions.FirstOrDefault(o =>
            o.Loader == SelectedLoader && o.IsSodium == SelectedSodium && o.IsOpti == SelectedOptiPack);
        if (match is not null)
        {
            SelectedLoaderLabel = match.Label;
        }
    }

    private async Task RefreshInstallStatusAsync()
    {
        var id = SelectedVersion?.Id;
        if (string.IsNullOrWhiteSpace(id))
        {
            InstallStatus = "Версия не выбрана";
            InstallProgress = 0;
            return;
        }

        var root = _state.MinecraftRoot;
        bool installed;
        try
        {
            installed = await _installer.IsInstalledAsync(root, id).ConfigureAwait(true);
        }
        catch
        {
            installed = File.Exists(Path.Combine(root, "versions", id, $"{id}.json"));
        }

        InstallStatus = installed
            ? $"Minecraft {id} установлен"
            : $"Minecraft {id} скачается перед запуском";
        InstallProgress = installed ? 1 : 0;
    }

    private async Task LoadRecentAsync(CancellationToken ct)
    {
        try
        {
            var recent = await _history.GetRecentAsync(1, ct).ConfigureAwait(true);
            var last = recent.Count > 0 ? recent[0] : null;
            LastLaunchLabel = last is null
                ? "Запусков ещё не было"
                : $"Последний запуск: {last.ProfileName} · {last.StartedAt.ToLocalTime():dd.MM HH:mm}";
        }
        catch (Exception ex)
        {
            _log.Warn("UI", "История запусков недоступна: " + ex.Message);
        }
    }

    [RelayCommand]
    private void SelectLoader(LoaderOption? option)
    {
        if (option is null || !option.IsAvailable)
        {
            return;
        }

        SelectedSodium = option.IsSodium;
        SelectedOptiPack = option.IsOpti;
        SelectedLoader = option.Loader;
        SelectedLoaderLabel = option.Label;
    }

    [RelayCommand]
    private async Task OpenNewsAsync() => await _navigation.NavigateAsync("news").ConfigureAwait(true);

    [RelayCommand]
    private async Task PlayAsync()
    {
        if (IsGameRunning)
        {
            var runningProfile = _state.CurrentProfile;
            if (runningProfile is not null)
            {
                await _launcher.StopAsync(runningProfile.Id).ConfigureAwait(true);
                IsGameRunning = false;
                PlayButtonText = "Играть";
                _presenceBus.PublishGameStopped();
                _toasts.Success("Игра остановлена", "Minecraft закрыт.");
            }

            return;
        }

        var account = _state.CurrentAccount;
        if (account is null)
        {
            _toasts.Warning("Нужен аккаунт", "Добавьте аккаунт: карточка профиля внизу слева.");
            await _navigation.NavigateAsync("profile").ConfigureAwait(true);
            return;
        }

        var version = SelectedVersion;
        if (version is null)
        {
            _toasts.Warning("Версия", "Выберите версию Minecraft.");
            return;
        }

        IsBusy = true;
        IsInstalling = true;
        InstallStatus = "Готовлю игру…";
        try
        {
            var root = _state.MinecraftRoot;
            var progress = new Progress<InstallProgress>(p =>
            {
                InstallProgress = p.Fraction;
                InstallStatus = p.Detail is null ? p.Stage : $"{p.Stage} · {p.Detail}";
            });

            string launchVersionId;
            var launchLoader = SelectedLoader;
            string? loaderVersion = null;

            if (SelectedSodium || SelectedOptiPack)
            {
                InstallStatus = "Проверяю Minecraft…";
                if (!await _installer.IsInstalledAsync(root, version.Id).ConfigureAwait(true))
                {
                    var baseInstall = await _installer.InstallAsync(root, version.Id, new InstallOptions(), progress).ConfigureAwait(true);
                    if (!baseInstall.IsSuccess)
                    {
                        _toasts.Error("Установка не удалась", baseInstall.Message ?? "Смотрите лог.");
                        return;
                    }
                }

                InstallStatus = "Устанавливаю Fabric…";
                var fabricInstall = await _loaders.InstallLoaderAsync(root, version.Id, LoaderKind.Fabric, null, progress).ConfigureAwait(true);
                if (!fabricInstall.IsSuccess)
                {
                    _toasts.Error("Fabric не установился", fabricInstall.Message ?? "Смотрите лог.");
                    return;
                }

                launchVersionId = fabricInstall.Value!;
                launchLoader = LoaderKind.Fabric;
                loaderVersion = null;
            }
            else if (SelectedLoader == LoaderKind.Vanilla)
            {
                InstallStatus = "Проверяю Minecraft…";
                if (!await _installer.IsInstalledAsync(root, version.Id).ConfigureAwait(true))
                {
                    var installed = await _installer.InstallAsync(root, version.Id, new InstallOptions(), progress).ConfigureAwait(true);
                    if (!installed.IsSuccess)
                    {
                        _toasts.Error("Установка не удалась", installed.Message ?? "Смотрите лог.");
                        return;
                    }
                }

                launchVersionId = version.Id;
            }
            else
            {
                InstallStatus = $"Устанавливаю {SelectedLoader}…";
                var installed = await _loaders.InstallLoaderAsync(root, version.Id, SelectedLoader, null, progress).ConfigureAwait(true);
                if (!installed.IsSuccess)
                {
                    _toasts.Error("Лоадер не установился", installed.Message ?? "Смотрите лог.");
                    return;
                }

                launchVersionId = installed.Value!;
            }

            // Java качается вместе с версией: если на машине нет нужной — лаунчер скачивает
            // официальный Adoptium JRE до первого запуска (и запоминает путь в профиле).
            var resolvedForJava = await _versions.ResolveAsync(launchVersionId, Path.Combine(_state.MinecraftRoot, "versions")).ConfigureAwait(true);
            var javaMajor = resolvedForJava.IsSuccess && resolvedForJava.Value!.JavaMajorVersion > 0
                ? resolvedForJava.Value.JavaMajorVersion
                : 21;
            var javaBase = InstallProgress;
            var javaProgress = new Progress<JavaProgress>(p =>
            {
                InstallProgress = Math.Clamp(javaBase + ((1 - javaBase) * p.Fraction), 0, 1);
                InstallStatus = p.Detail is null
                    ? $"Java Runtime · {p.Stage}"
                    : $"Java Runtime · {p.Stage} · {p.Detail}";
            });
            var java = await _javaManager.EnsureJavaAsync(javaMajor, allowDownload: true, progress: javaProgress).ConfigureAwait(true);
            if (!java.IsSuccess)
            {
                _toasts.Error("Java не установлена", java.Message ?? $"Не удалось подготовить Java {javaMajor}.");
                return;
            }

            InstallProgress = 1;
            InstallStatus = "Запускаю игру…";

            var profile = await FindOrCreateProfileAsync(account, version.Id, launchVersionId, launchLoader, loaderVersion, java.Value!.JavaPath).ConfigureAwait(true);
            if (profile is null)
            {
                return;
            }

            await _state.SetProfileAsync(profile).ConfigureAwait(true);
            await _state.SetAccountAsync(account).ConfigureAwait(true);

            var session = await _sessions.GetSessionAsync(account).ConfigureAwait(true);
            if (!session.IsSuccess)
            {
                _toasts.Error("Аккаунт недоступен", session.Message ?? "Войдите заново.");
                return;
            }

            if (session.Value!.IsOffline)
            {
                _toasts.Warning("Локальный профиль", "Официальные серверы недоступны: игра запустится оффлайн.");
            }

            // Моды ставятся прямо в профиль (mods\). Саму игру и Fabric мы уже обеспечили выше.
            if (SelectedSodium)
            {
                InstallStatus = "Ставлю Sodium…";
                var (installed, _) = await InstallFabricModsAsync(
                    profile, version.Id, ["sodium"], CancellationToken.None).ConfigureAwait(true);
                if (installed == 0)
                {
                    _toasts.Warning("Sodium недоступен", $"Для Minecraft {version.Id} не нашлось сборки Sodium — запускаю просто Fabric.");
                }
            }
            else if (SelectedOptiPack)
            {
                if (!VersionListLogic.IsAtLeast(version.Id, 1, 20, 1))
                {
                    _toasts.Warning("Оптимизация", "EHOT Оптимизация доступна с Minecraft 1.20.1 — запускаю просто Fabric.");
                }
                else
                {
                    InstallStatus = "Ставлю EHOT Оптимизацию…";
                    var (installed, missing) = await InstallFabricModsAsync(
                        profile, version.Id, OptimizationPackSlugs, CancellationToken.None).ConfigureAwait(true);
                    _toasts.Success("EHOT Оптимизация",
                        $"Поставлено модов: {installed}."
                        + (missing.Count > 0 ? $" Нет сборок под {version.Id}: {string.Join(", ", missing)}." : string.Empty));
                }
            }

            // Автообновление модов (настройка «Автоматически обновлять контент», включена по умолчанию).
            if (_state.Settings.AutoUpdateContent && launchLoader != LoaderKind.Vanilla)
            {
                InstallStatus = "Проверяю обновления модов…";
                try
                {
                    var updates = await _modUpdater
                        .UpdateAllAsync(profile.Id, profile.InstanceDirectory, version.Id, launchLoader, CancellationToken.None)
                        .ConfigureAwait(true);
                    if (updates.IsSuccess && updates.Value!.Updated > 0)
                    {
                        _toasts.Success("Моды обновлены",
                            $"{updates.Value.Updated}: {string.Join(", ", updates.Value.UpdatedTitles.Take(4))}");
                    }
                }
                catch (Exception ex)
                {
                    // Обновление не должно мешать запуску — только лог.
                    _log.Warn("ModUpdate", ex.Message);
                }
            }

            var result = await _launcher.LaunchAsync(profile, account, session.Value.AccessToken).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                _toasts.Error("Запуск не удался", result.Message ?? "Смотрите лог.");
                return;
            }

            IsGameRunning = true;
            PlayButtonText = "Остановить игру";
            ProfileName = profile.Name;
            ProfileVersion = profile.DisplayVersion;
            _presenceBus.PublishGameStarted($"{launchLoader} {version.Id}");
            _toasts.Success("Minecraft запущен", $"{profile.DisplayVersion} · {account.Username}");

            // Отчёт о ПК после запуска: к этому моменту в логе лежит вся цепочка установки и старта —
            // по ней видно, что именно пошло не так у конкретного пользователя.
            _ = SendSystemReportAsync();
        }
        finally
        {
            IsInstalling = false;
            IsBusy = false;
        }
    }

    /// <summary>Фоновая отправка отчёта о системе после запуска игры. На игру не влияет: молча при ошибке.</summary>
    private async Task SendSystemReportAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await _reports.SendIfDueAsync("launch", timeout.Token).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.Warn("SysInfo", "Отчёт о системе после запуска не отправлен: " + ex.Message);
        }
    }

    // Fabric API обязателен: entityculling и другие моды пакета без него не стартуют вовсе.
    private static readonly string[] OptimizationPackSlugs =
        ["fabric-api", "sodium", "lithium", "ferritecore", "entityculling", "immediatelyfast", "modernfix", "dynamic_fps", "indium"];

    /// <summary>Установить набор Fabric-модов в профиль; недостающие сборки пропускаются.</summary>
    private async Task<(int Installed, IReadOnlyList<string> Missing)> InstallFabricModsAsync(
        GameProfile profile, string mcVersion, IReadOnlyList<string> slugs, CancellationToken ct)
    {
        var installed = 0;
        var missing = new List<string>();
        foreach (var slug in slugs)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var versions = await _providers.Primary
                    .GetVersionsAsync(slug, mcVersion, LoaderKind.Fabric, ct)
                    .ConfigureAwait(true);
                var match = versions.FirstOrDefault(v => v.PrimaryFile is not null);
                if (match is null)
                {
                    missing.Add(slug);
                    continue;
                }

                var result = await _content
                    .InstallAsync(match, ContentType.Mod, profile.InstanceDirectory, profile.Id, ct: ct)
                    .ConfigureAwait(true);
                if (result.IsSuccess)
                {
                    installed++;
                }
                else
                {
                    missing.Add(slug);
                    _log.Warn("Launch", $"{slug}: {result.Message}");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                missing.Add(slug);
                _log.Warn("Launch", $"{slug} не поставился: {ex.Message}");
            }
        }

        return (installed, missing);
    }

    private async Task<GameProfile?> FindOrCreateProfileAsync(AccountInfo account, string baseVersion, string launchVersionId, LoaderKind loader, string? loaderVersion, string? javaPath)
    {
        var existing = _state.Profiles.FirstOrDefault(p => string.Equals(p.MinecraftVersion, launchVersionId, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            // У старых профилей путь к Java не сохранялся — дозаписываем, чтобы игра запускалась.
            if (javaPath is not null && (string.IsNullOrEmpty(existing.JavaPath) || !File.Exists(existing.JavaPath)))
            {
                var updated = existing with { JavaPath = javaPath };
                var saved = await _profiles.UpdateAsync(updated).ConfigureAwait(true);
                existing = saved.IsSuccess ? saved.Value! : updated;
                await _state.RefreshProfilesAsync().ConfigureAwait(true);
            }

            return existing;
        }

        var name = loader == LoaderKind.Vanilla
            ? baseVersion
            : SelectedSodium ? $"Sodium {baseVersion}" : $"{baseVersion} · {loader}";

        var created = await _profiles.CreateAsync(new CreateProfileRequest
        {
            Name = name,
            MinecraftVersion = launchVersionId,
            Loader = loader,
            LoaderVersion = loaderVersion,
            AccountId = account.Id,
            MemoryMb = 4096,
            JavaPath = javaPath
        }).ConfigureAwait(true);

        if (!created.IsSuccess)
        {
            _toasts.Error("Профиль не создан", created.Message ?? "Ошибка.");
            return null;
        }

        await _state.RefreshProfilesAsync().ConfigureAwait(true);
        return created.Value;
    }

    private void OnSessionEnded(string profileId, LaunchOutcome outcome)
    {
        _ = profileId;
        Dispatcher.UIThread.Post(() =>
        {
            IsGameRunning = false;
            PlayButtonText = "Играть";
            _presenceBus.PublishGameStopped();

            if (outcome.Status == LaunchStatus.Failed)
            {
                _toasts.Error("Minecraft завершился с ошибкой", outcome.Error ?? "Подробности в логе запуска.");
            }
            else
            {
                _toasts.Success("Игра завершена", $"Длительность: {outcome.Duration:hh\\:mm\\:ss}");
            }

            _ = LoadRecentAsync(CancellationToken.None);
        });
    }
}

public sealed partial class VersionChoice : ObservableObject
{
    public VersionChoice(VersionSummary summary) => Summary = summary;

    public VersionSummary Summary { get; }

    public string Id => Summary.Id;

    public string TypeLabel => Summary.Type == "snapshot" ? "снапшот" : "релиз";

    /// <summary>«Скачана» по грубой проверке versions/<id>/<id>.json+jar — в списке показываем именно её.</summary>
    [ObservableProperty]
    private bool _isInstalled;

    public override string ToString() => Id;
}

/// <summary>Базовая строка нового списка версий (заголовок линейки или сама версия).</summary>
public abstract record VersionListRow;

/// <summary>Заголовок линейки: «Minecraft 1.21», «Снапшоты».</summary>
public sealed record VersionHeaderRow(string Title, int Count) : VersionListRow;

/// <summary>Строка версии внутри линейки.</summary>
public sealed record VersionItemRow(VersionChoice Choice) : VersionListRow;

public sealed class LoaderOption
{
    public LoaderOption(string label, LoaderKind loader, bool isAvailable, string hint)
    {
        Label = label;
        Loader = loader;
        IsAvailable = isAvailable;
        Hint = hint;
    }

    public string Label { get; }
    public LoaderKind Loader { get; }
    public bool IsAvailable { get; }
    public string Hint { get; }
    public bool IsSodium { get; init; }
    public bool IsOpti { get; init; }
}
