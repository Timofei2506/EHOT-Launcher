using System.Collections.ObjectModel;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EHOT.Launcher.Auth;
using EHOT.Launcher.Core.Achievements;
using EHOT.Launcher.Core.Models;
using EHOT.Launcher.Core.Results;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Platform;
using EHOT.Launcher.Storage;
using EHOT.Launcher.UI.Services;

namespace EHOT.Launcher.UI.ViewModels;

/// <summary>
/// Единый профиль лаунчера: игровые аккаунты (локальные профили, вход Microsoft),
/// аккаунт EHOT (друзья — во вкладке «Чаты»), скины.
/// </summary>
public sealed partial class ProfileViewModel : ViewModelBase
{
    private readonly IAppState _state;
    private readonly ILocalProfileService _local;
    private readonly IMicrosoftAuthService _microsoft;
    private readonly IProfileLookupService _lookup;
    private readonly IAccountRepository _accounts;
    private readonly IToastService _toasts;
    private readonly ISkinFilePicker _picker;
    private readonly IClipboardService _clipboard;
    private readonly IEhotAccountService _ehot;
    private readonly ILogService _log;
    private readonly IAppPaths _paths;
    private readonly PresenceReporter _presence;
    private readonly IAchievementService _achievements;

    public ProfileViewModel(
        IAppState state,
        ILocalProfileService local,
        IMicrosoftAuthService microsoft,
        IProfileLookupService lookup,
        IAccountRepository accounts,
        IToastService toasts,
        ISkinFilePicker picker,
        IClipboardService clipboard,
        IEhotAccountService ehot,
        ILogService log,
        IAppPaths paths,
        PresenceReporter presence,
        IAchievementService achievements,
        EhotAuthViewModel auth)
    {
        _state = state;
        _local = local;
        _microsoft = microsoft;
        _lookup = lookup;
        _accounts = accounts;
        _toasts = toasts;
        _picker = picker;
        _clipboard = clipboard;
        _ehot = ehot;
        _log = log;
        _paths = paths;
        _presence = presence;
        _achievements = achievements;
        Auth = auth;

        MicrosoftConfigured = microsoft.IsConfigured;
        MicrosoftHint = microsoft.ConfigurationHint ?? string.Empty;

        _ehot.Changed += OnEhotChanged;
    }

    public ObservableCollection<AccountInfo> Accounts { get; } = [];

    /// <summary>Все достижения каталога: открытые ярко, закрытые приглушённо.</summary>
    public ObservableCollection<EhotAchievementRow> Achievements { get; } = [];

    public bool HasUnlockedAchievements => Achievements.Any(item => item.IsUnlocked);

    public int UnlockedAchievements => Achievements.Count(item => item.IsUnlocked);

    public int TotalAchievements { get; } = AchievementCatalog.All.Count;

    public string AchievementProgress => $"{UnlockedAchievements} / {TotalAchievements}";

    public bool MicrosoftConfigured { get; }

    public string MicrosoftHint { get; }

    [ObservableProperty]
    private string _newUsername = string.Empty;

    [ObservableProperty]
    private AccountInfo? _selectedAccount;

    [ObservableProperty]
    private string _deviceCode = string.Empty;

    [ObservableProperty]
    private string _deviceVerificationUri = string.Empty;

    [ObservableProperty]
    private string _loginStatus = string.Empty;

    [ObservableProperty]
    private bool _isLoggingIn;

    [ObservableProperty]
    private string _lookupResult = string.Empty;

    [ObservableProperty]
    private string _skinPath = string.Empty;

    /// <summary>Что известно про введённый ник: официальный аккаунт или свободный (оффлайн) ник.</summary>
    [ObservableProperty]
    private string _usernameStatus = string.Empty;

    [ObservableProperty]
    private bool _hasUsernameStatus;

    /// <summary>true — ник занят официальным аккаунтом, скин и UUID будут скопированы у него.</summary>
    [ObservableProperty]
    private bool _nickIsOfficial;

    /// <summary>Путь к скину выбранного профиля — для превью.</summary>
    [ObservableProperty]
    private string? _selectedSkinPath;

    [ObservableProperty]
    private string _selectedSkinHint = "Скин не задан: на сервере будет стандартный персонаж.";

    partial void OnNewUsernameChanged(string value)
    {
        // Любое изменение ника сбрасывает прошлый вердикт: данные не должны «прилипать».
        UsernameStatus = string.Empty;
        HasUsernameStatus = false;
        NickIsOfficial = false;
    }

    partial void OnSelectedAccountChanged(AccountInfo? value)
    {
        SelectedSkinPath = value?.LocalSkinPath;
        SelectedSkinHint = value switch
        {
            null => "Выберите профиль, чтобы увидеть его скин.",
            { SkinSource: "mojang" } => "Скин скопирован у официального игрока с этим ником — его видят все, у кого есть такой скин.",
            { SkinSource: "local" } => "Свой скин: его видите только вы (на серверах с online-mode чужие игроки его не получат).",
            _ => "Скин не задан: на сервере будет стандартный персонаж."
        };
    }

    public override async Task OnNavigatedToAsync(CancellationToken ct = default)
    {
        await ReloadAsync(ct).ConfigureAwait(true);
        await _ehot.LoadSessionAsync(ct).ConfigureAwait(true);
        RefreshProfileState();
        RefreshStats();
        if (IsSignedIn)
        {
            await DownloadProfileSkinAsync(ct).ConfigureAwait(true);
        }

        await LoadAchievementsAsync(ct).ConfigureAwait(true);
    }

    private async Task LoadAchievementsAsync(CancellationToken ct = default)
    {
        var snapshot = await _achievements.SyncLocalAsync(ct).ConfigureAwait(true);
        Achievements.Clear();
        foreach (var row in AchievementRows.Build(snapshot))
        {
            Achievements.Add(row);
        }

        OnPropertyChanged(nameof(HasUnlockedAchievements));
        OnPropertyChanged(nameof(UnlockedAchievements));
        OnPropertyChanged(nameof(AchievementProgress));
    }

    [RelayCommand]
    private async Task RefreshAchievementsAsync(CancellationToken ct)
    {
        await LoadAchievementsAsync(ct).ConfigureAwait(true);
    }

    private static readonly HttpClient SkinHttp = new() { Timeout = TimeSpan.FromSeconds(20) };

    private async Task ReloadAsync(CancellationToken ct = default)
    {
        var items = await _accounts.GetAllAsync(ct).ConfigureAwait(true);
        Accounts.Clear();
        foreach (var item in items)
        {
            Accounts.Add(item);
        }

        SelectedAccount ??= _state.CurrentAccount ?? Accounts.FirstOrDefault();
        RefreshStats();
    }

    [RelayCommand]
    private async Task CreateLocalAsync()
    {
        var result = await _local.CreateAsync(new LocalProfileRequest(NewUsername)).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            _toasts.Error("Профиль не создан", result.Message ?? "Проверьте ник.");
            return;
        }

        var outcome = result.Value!;
        await _state.RefreshAccountsAsync().ConfigureAwait(true);
        await _state.SetAccountAsync(outcome.Account).ConfigureAwait(true);
        await ReloadAsync().ConfigureAwait(true);
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == outcome.Account.Id) ?? SelectedAccount;

        _toasts.Show(
            outcome.CopiedOfficialSkin ? "Скин скопирован у официального игрока" : "Профиль создан",
            outcome.Note,
            outcome.CopiedOfficialSkin ? ToastKind.Success : ToastKind.Info);

        LookupResult = outcome.Note;
        NewUsername = string.Empty;
    }

    /// <summary>Автоматически переносит скин официального игрока на уже созданный профиль.</summary>
    [RelayCommand]
    private async Task CopyUuidAsync(AccountInfo? account)
    {
        if (account is null)
        {
            return;
        }

        var uuid = account.Uuid.ToString();
        var copied = await _clipboard.SetTextAsync(uuid).ConfigureAwait(true);
        if (copied)
        {
            _toasts.Success("UUID скопирован", uuid);
        }
        else
        {
            _toasts.Error("Не удалось скопировать UUID", "Буфер обмена недоступен.");
        }
    }

    [RelayCommand]
    private async Task CopyOfficialSkinAsync(AccountInfo? account)
    {
        account ??= SelectedAccount;
        if (account is null)
        {
            _toasts.Warning("Профиль", "Выберите профиль.");
            return;
        }

        // UUID официального игрока — отдельно от скина: он нужен даже если текстура не скачается.
        var official = await _lookup.ResolveOfficialAsync(account.Username).ConfigureAwait(true);
        if (official.IsSuccess && official.Value is not null && Guid.TryParse(official.Value.Uuid, out var officialUuid))
        {
            await _local.ApplyOfficialUuidAsync(account.Id, officialUuid).ConfigureAwait(true);
        }

        var remote = await _lookup.FetchSkinAsync(account.Username).ConfigureAwait(true);
        if (!remote.IsSuccess)
        {
            _toasts.Error("Скин не получен", remote.Message ?? "Сервис Mojang недоступен.");
            return;
        }

        if (remote.Value is null)
        {
            _toasts.Warning("Ника нет в официальном сервисе",
                "Такого игрока нет — можно загрузить свой скин: его увидит только этот профиль.");
            return;
        }

        var result = await _local.SaveSkinFromBytesAsync(account.Id, remote.Value.Png,
            remote.Value.IsSlim, source: "mojang").ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            _toasts.Error("Скин не сохранён", result.Message ?? "Ошибка.");
            return;
        }

        await _state.RefreshAccountsAsync().ConfigureAwait(true);
        await ReloadAsync().ConfigureAwait(true);
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == account.Id) ?? SelectedAccount;
        _toasts.Success("Скин скопирован", $"Ник {remote.Value.Username}: скин официального игрока применён.");
    }

    [RelayCommand]
    private async Task CheckUsernameAsync()
    {
        if (string.IsNullOrWhiteSpace(NewUsername))
        {
            return;
        }

        var lookup = await _lookup.LookupAsync(NewUsername.Trim()).ConfigureAwait(true);
        if (!lookup.IsSuccess)
        {
            LookupResult = lookup.Message ?? "Проверка недоступна.";
            UsernameStatus = string.Empty;
            HasUsernameStatus = false;
            NickIsOfficial = false;
            return;
        }

        HasUsernameStatus = true;
        if (lookup.Value is null)
        {
            NickIsOfficial = false;
            UsernameStatus = "Ника нет в официальном сервисе — это свободный ник";
            LookupResult = "При создании профиля UUID будет посчитан в оффлайн-режиме (как у ванильного сервера). " +
                           "Скин можно загрузить свой: его будет видеть только этот профиль.";
            return;
        }

        NickIsOfficial = true;
        UsernameStatus = $"Официальный аккаунт · UUID {lookup.Value.Uuid}";
        LookupResult = "Это ник существующего официального игрока: при создании профиля лаунчер возьмёт его " +
                       "публичный UUID и копию скина, чтобы персонаж выглядел привычно. Вход на серверы с " +
                       "online-mode по-прежнему требует лицензии — это правило сервера.";
    }

    [RelayCommand]
    private async Task SignInMicrosoftAsync()
    {
        if (!MicrosoftConfigured)
        {
            _toasts.Warning("Требуется настройка", MicrosoftHint);
            return;
        }

        IsLoggingIn = true;
        LoginStatus = "Запрашиваем код у Microsoft…";
        try
        {
            var challenge = await _microsoft.StartDeviceCodeAsync().ConfigureAwait(true);
            if (!challenge.IsSuccess)
            {
                _toasts.Error("Microsoft недоступен", challenge.Message ?? "Ошибка.");
                return;
            }

            DeviceCode = challenge.Value!.UserCode;
            DeviceVerificationUri = challenge.Value.VerificationUri;
            LoginStatus = $"Откройте {DeviceVerificationUri} и введите код {DeviceCode}";

            var session = await _microsoft.WaitForAuthenticationAsync(challenge.Value,
                new Progress<string>(s => LoginStatus = s)).ConfigureAwait(true);

            if (!session.IsSuccess)
            {
                _toasts.Error("Вход не выполнен", session.Message ?? "Ошибка авторизации.");
                LoginStatus = session.Message ?? string.Empty;
                return;
            }

            await _state.RefreshAccountsAsync().ConfigureAwait(true);
            await _state.SetAccountAsync(session.Value!.Account).ConfigureAwait(true);
            await ReloadAsync().ConfigureAwait(true);

            LoginStatus = $"Вошли как {session.Value.Account.Username}";
            _toasts.Success("Вход выполнен", session.Value.Account.Username);
        }
        finally
        {
            IsLoggingIn = false;
        }
    }

    [RelayCommand]
    private async Task UseAccountAsync(AccountInfo account)
    {
        await _state.SetAccountAsync(account).ConfigureAwait(true);
        SelectedAccount = account;
        _toasts.Success("Аккаунт выбран", $"{account.Username} · {account.DisplayKind}");
    }

    [RelayCommand]
    private async Task DeleteAccountAsync(AccountInfo account)
    {
        var result = account.Kind == AccountKind.Microsoft
            ? await _local.DeleteAsync(account.Id).ConfigureAwait(true)
            : await _local.DeleteAsync(account.Id).ConfigureAwait(true);

        if (result.IsSuccess)
        {
            if (account.Kind == AccountKind.Microsoft)
            {
                await _microsoft.SignOutAsync(account.Id).ConfigureAwait(true);
            }

            await _state.RefreshAccountsAsync().ConfigureAwait(true);
            await ReloadAsync().ConfigureAwait(true);
            _toasts.Show("Аккаунт удалён", account.Username, ToastKind.Info);
        }
        else
        {
            _toasts.Error("Не удалось удалить", result.Message ?? "Ошибка.");
        }
    }

    /// <summary>Открывает системный диалог: путь больше не нужно вбивать руками.</summary>
    [RelayCommand]
    private async Task PickSkinFileAsync()
    {
        string? path;
        try
        {
            path = await _picker.PickSkinAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _toasts.Error("Диалог не открылся", ex.Message);
            return;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            // Отмена — это нормальный исход, ругаться не нужно.
            return;
        }

        SkinPath = path;
        await ApplySkinAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ApplySkinAsync()
    {
        if (SelectedAccount is null)
        {
            _toasts.Warning("Аккаунт", "Выберите профиль.");
            return;
        }

        if (string.IsNullOrWhiteSpace(SkinPath))
        {
            _toasts.Warning("Файл", "Укажите путь к PNG-скину 64×64.");
            return;
        }

        var result = await _local.SetSkinAsync(SelectedAccount.Id, SkinPath).ConfigureAwait(true);
        if (result.IsSuccess)
        {
            await ReloadAsync().ConfigureAwait(true);
            _toasts.Success("Скин применён", "Файл сохранён локально.");
        }
        else
        {
            _toasts.Error("Скин не применён", result.Message ?? "Проверьте формат PNG.");
        }
    }

    // ======================= EHOT-аккаунт =======================

    /// <summary>Общая карточка входа в EHOT (та же, что во вкладках «Чаты»/«Комнаты»).</summary>
    public EhotAuthViewModel Auth { get; }

    [ObservableProperty]
    private string _profileNick = string.Empty;

    [ObservableProperty]
    private bool _profileVerified;

    [ObservableProperty]
    private string _profileStatusLine = string.Empty;

    [ObservableProperty]
    private string _profileSince = string.Empty;

    [ObservableProperty]
    private string _skinSourceLine = string.Empty;

    [ObservableProperty]
    private string _mojangAccessToken = string.Empty;

    [ObservableProperty]
    private string? _profileSkinPath;

    public bool IsSignedIn => _ehot.Current is not null;

    /// <summary>Открыта панель управления аккаунтами и скинами.</summary>
    [ObservableProperty]
    private bool _isAccountPanelOpen;

    [RelayCommand]
    private void EditProfile() => IsAccountPanelOpen = true;

    /// <summary>Количество созданных игровых профилей.</summary>
    [ObservableProperty]
    private string _statLaunches = "0";

    /// <summary>Учёт времени игры пока не ведётся.</summary>
    [ObservableProperty]
    private string _statInGame = "—";

    /// <summary>Версия профиля, отмеченного избранным.</summary>
    [ObservableProperty]
    private string _statFavoriteVersion = "—";

    /// <summary>Плитка «Премиум»: статус привязки Mojang-лицензии.</summary>
    [ObservableProperty]
    private string _statPremium = "Базовый";

    /// <summary>Имя в шапке профиля: EHOT-ник, иначе активный аккаунт, иначе «Игрок».</summary>
    [ObservableProperty]
    private string _heroName = "Игрок";

    private void OnEhotChanged()
    {
        RefreshProfileState();
        RefreshStats();
    }

    private void RefreshStats()
    {
        var profiles = _state.Profiles;
        StatLaunches = profiles.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);

        // Эти данные не собираются: не выдаём версию профиля за часы игры.
        StatInGame = "—";
        StatFavoriteVersion = profiles.FirstOrDefault(p => p.IsFavorite)?.MinecraftVersion ?? "—";

        StatPremium = _ehot.Current?.VerifiedMojang == true ? "Mojang привязан" : "Не привязан";

        HeroName = !string.IsNullOrWhiteSpace(ProfileNick)
            ? ProfileNick
            : !string.IsNullOrWhiteSpace(_state.CurrentAccount?.Username)
                ? _state.CurrentAccount!.Username
                : "Игрок";
    }

    private void RefreshProfileState()
    {
        var me = _ehot.Current;
        OnPropertyChanged(nameof(IsSignedIn));
        ProfileNick = me?.Nick ?? string.Empty;
        ProfileVerified = me?.VerifiedMojang ?? false;
        ProfileStatusLine = me switch
        {
            null => string.Empty,
            { VerifiedMojang: true, MojangName: { } m } when m != me.Nick => $"Mojang-аккаунт привязан ({m})",
            { VerifiedMojang: true } => "Mojang-аккаунт привязан",
            _ => "EHOT-аккаунт · не привязан к лицензии"
        };
        ProfileSince = me?.CreatedAt is { } created
            ? "В экосистеме с " + created.ToLocalTime().ToString("MMMM yyyy", new System.Globalization.CultureInfo("ru-RU"))
            : string.Empty;
        SkinSourceLine = me?.SkinSource switch
        {
            "mojang" => "Скин синхронизирован с Mojang",
            "custom" => "Собственный скин",
            _ => "Скина нет — будет стандартный персонаж"
        };
    }

    [RelayCommand]
    private async Task SignOutAsync(CancellationToken ct)
    {
        await _presence.ClearAsync(ct).ConfigureAwait(true);
        await _ehot.SignOutAsync(ct).ConfigureAwait(true);
        ProfileSkinPath = null;
        RefreshProfileState();
    }

    /// <summary>Кнопка «Сменить скин»: открывает системный диалог и заливает в EHOT.</summary>
    [RelayCommand]
    private async Task UploadSkinAsync(CancellationToken ct)
    {
        var path = await _picker.PickSkinAsync().ConfigureAwait(true);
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
        RefreshProfileState();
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
        RefreshProfileState();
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
    }
}
