using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Models;
using EHOT.Launcher.UI.Services;

namespace EHOT.Launcher.UI.ViewModels;

/// <summary>Оболочка: навигация, обновление лаунчера, тосты, шапка окна.</summary>
public sealed partial class MainWindowViewModel : ViewModelBase
{
    private readonly INavigationService _navigation;
    private readonly IAppState _state;
    private readonly IToastService _toasts;
    private readonly ILogService _log;
    private readonly Core.Downloads.IDownloadManager _downloads;
    private readonly PresenceReporter _presence;
    private readonly ISystemReportService _reports;
    private readonly NotificationCenter _notifications;
    private readonly IOfflineState _offline;

    public MainWindowViewModel(
        INavigationService navigation,
        IAppState state,
        IToastService toasts,
        ILogService log,
        UpdateViewModel updates,
        Core.Downloads.IDownloadManager downloads,
        PresenceReporter presence,
        ISystemReportService reports,
        NotificationCenter notifications,
        IOfflineState offline)
    {
        _navigation = navigation;
        _state = state;
        _toasts = toasts;
        _log = log;
        _downloads = downloads;
        _presence = presence;
        _reports = reports;
        _notifications = notifications;
        _offline = offline;
        Updates = updates;

        // Оффлайн-режим: чип в тайтлбаре и честное поведение разделов без сети.
        _offline.Changed += OnOfflineChanged;
        _offline.StartPolling();
        _ = _offline.ProbeAsync();

        // Колокольчик: события лаунчера оседают в центре уведомлений, объявления дочитываются с сайта.
        _notifications.AttachToasts();
        _notifications.Changed += () => Dispatcher.UIThread.Post(() =>
        {
            UnreadCount = _notifications.UnreadCount;
            HasNotifications = _notifications.Items.Count > 0;
        });

        NavigationItems = new ObservableCollection<NavigationItemViewModel>(
            _navigation.Entries.Select(e => new NavigationItemViewModel(e, () => _ = NavigateAsync(e.Key))));

        if (NavigationItems.Count > 0)
        {
            NavigationItems[0].IsSelected = true;
        }

        _navigation.Navigated += vm =>
        {
            CurrentPage = vm;
            var currentKey = _navigation.CurrentEntry?.Key;
            foreach (var item in NavigationItems)
            {
                item.IsSelected = string.Equals(item.Key, currentKey, StringComparison.OrdinalIgnoreCase);
            }
        };
        Toasts = _toasts.Items;
        _state.Changed += OnStateChanged;
        _ = InitializeAsync();
    }

    /// <summary>Нет сети: лаунчер работает с кэшем, игры и скачанный контент запускаются.</summary>
    public bool IsOffline => _offline.IsOffline;

    /// <summary>Версия лаунчера для сайдбара и сплэша.</summary>
    public string AppVersionText { get; } =
        typeof(MainWindowViewModel).Assembly.GetName().Version is { } v
            ? $"{v.Major}.{v.Minor}.{v.Build}"
            : "2.0";

    private void OnOfflineChanged()
        => Dispatcher.UIThread.Post(() =>
        {
            OnPropertyChanged(nameof(IsOffline));
            if (_offline.IsOffline)
            {
                _toasts.Show("Оффлайн-режим",
                    "Сети нет — лаунчер работает с кэшем: уже скачанные версии, миры и комнаты локальной сети доступны.");
            }
        });

    public ObservableCollection<NavigationItemViewModel> NavigationItems { get; }

    public ObservableCollection<Toast> Toasts { get; }

    [ObservableProperty]
    private ViewModelBase? _currentPage;

    [ObservableProperty]
    private string _accountName = "Локальный профиль";

    [ObservableProperty]
    private string _accountKindLabel = "Локальный";

    [ObservableProperty]
    private string _accountInitials = "?";

    [ObservableProperty]
    private string? _accountSkinPath;

    [ObservableProperty]
    private string? _searchText;

    [ObservableProperty]
    private bool _isSearchOpen;

    /// <summary>Баннер автообновления в шапке.</summary>
    public UpdateViewModel Updates { get; }

    /// <summary>Центр уведомлений: всплывающее окно по колокольчику.</summary>
    public System.Collections.ObjectModel.ObservableCollection<NotificationItem> Notifications => _notifications.Items;

    [ObservableProperty]
    private bool _isNotificationsOpen;

    [ObservableProperty]
    private int _unreadCount;

    [ObservableProperty]
    private bool _hasNotifications;

    private async Task InitializeAsync()
    {
        IsBusy = true;
        try
        {
            await _state.InitializeAsync().ConfigureAwait(true);
            ApplyState();
            // Presence поднимаем сразу: «в лаунчере» видно друзьям без открытия вкладок.
            _ = _presence.StartAsync();
            await _navigation.NavigateAsync("home").ConfigureAwait(true);

            // Проверка обновлений — после первого показа окна, чтобы старт был мгновенным.
            if (Updates.IsSupported && _state.Settings.AutoInstallLauncherUpdates)
            {
                await Updates.RunAutomaticUpdateAsync(
                    OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(),
                    () => _presence.GameIsRunning, CancellationToken.None).ConfigureAwait(true);
            }
            else if (_state.Settings.CheckLauncherUpdates && Updates.IsSupported)
            {
                await Updates.CheckCommand.ExecuteAsync(null).ConfigureAwait(true);
            }

            // Объявления команды EHOT — фоном: колокольчик загорится, когда придут.
            _ = _notifications.FetchAnnouncementsAsync();

            // Отчёт о ПК — в самом конце старта и в фоне: экран уже показан, на скорость не влияет.
            _ = SendSystemReportAsync();
        }
        catch (Exception ex)
        {
            _log.Error("UI", "Ошибка старта лаунчера", ex);
            ErrorMessage = "Не удалось загрузить настройки: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Фоновая отправка характеристик ПК. Никогда не блокирует старт и не показывает ошибок:
    /// если пользователь не вошёл в EHOT или сеть недоступна, просто ничего не уходит.
    /// </summary>
    private async Task SendSystemReportAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            await _reports.SendIfDueAsync("auto", timeout.Token).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.Warn("SysInfo", "Отчёт о системе при старте не отправлен: " + ex.Message);
        }
    }

    private void OnStateChanged()
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplyState();
        }
        else
        {
            Dispatcher.UIThread.Post(ApplyState);
        }
    }

    private void ApplyState()
    {
        var account = _state.CurrentAccount;
        AccountName = account?.Username ?? "Без аккаунта";
        AccountKindLabel = account switch
        {
            { Kind: AccountKind.Microsoft } => "Microsoft · лицензия",
            { Kind: AccountKind.Local } => "Локальный (оффлайн)",
            _ => "Не выбран"
        };

        AccountInitials = string.IsNullOrEmpty(account?.Username)
            ? "?"
            : account!.Username[..1].ToUpperInvariant();
        AccountSkinPath = account?.LocalSkinPath;
    }

    [RelayCommand]
    private async Task NavigateAsync(string key)
    {
        foreach (var item in NavigationItems)
        {
            item.IsSelected = string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase);
        }

        await _navigation.NavigateAsync(key).ConfigureAwait(true);


    }

    /// <summary>Останавливает загрузки при закрытии, не удаляя недокачанные файлы.</summary>
    public void PrepareForExit() => _downloads.ShutdownForExit();

    [RelayCommand]
    private void ToggleSearch() => IsSearchOpen = !IsSearchOpen;

    [RelayCommand]
    private async Task SubmitSearchAsync()
    {
        var query = SearchText?.Trim();
        if (string.IsNullOrEmpty(query))
        {
            return;
        }

        IsSearchOpen = false;
        await _navigation.NavigateAsync("catalog", query).ConfigureAwait(true);
    }

    [RelayCommand]
    private void DismissToast(Toast toast) => Toasts.Remove(toast);

    [RelayCommand]
    private void OpenProfile() => _ = NavigateAsync("profile");

    /// <summary>Колокольчик: всплывающая панель со всеми уведомлениями; открытие помечает их прочитанными.</summary>
    [RelayCommand]
    private void OpenNotifications()
    {
        IsNotificationsOpen = !IsNotificationsOpen;
        if (IsNotificationsOpen)
        {
            _notifications.MarkAllRead();
        }
    }

    [RelayCommand]
    private void CloseNotifications() => IsNotificationsOpen = false;

    [RelayCommand]
    private void OpenDownloads() => _ = NavigateAsync("downloads");
}

public sealed partial class NavigationItemViewModel(NavigationEntry entry, Action onSelected) : ObservableObject
{
    public NavigationEntry Entry { get; } = entry;

    public string Key => Entry.Key;

    public string Title => Entry.Title;

    public string IconKey => Entry.IconKey;

    [ObservableProperty]
    private bool _isSelected;

    [RelayCommand]
    private void Select()
    {
        IsSelected = true;
        onSelected();
    }
}
