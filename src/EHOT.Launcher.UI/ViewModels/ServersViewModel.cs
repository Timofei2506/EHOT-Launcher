using System.Collections.ObjectModel;
using Avalonia.Threading;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EHOT.Launcher.Game.Servers;
using EHOT.Launcher.UI.Services;

namespace EHOT.Launcher.UI.ViewModels;

/// <summary>Свои серверы: ping по Minecraft Server List Ping, избранное, быстрый copy адреса.</summary>
public sealed partial class ServersViewModel : ViewModelBase
{
    private readonly IServerCatalogService _servers;
    private readonly IServerPinger _pinger;
    private readonly IToastService _toasts;
    private readonly IClipboardService _clipboard;
    private IReadOnlyList<ServerEntry> _all = [];

    public ServersViewModel(IServerCatalogService servers, IServerPinger pinger, IToastService toasts, IClipboardService clipboard)
    {
        _servers = servers;
        _pinger = pinger;
        _toasts = toasts;
        _clipboard = clipboard;
    }

    public ObservableCollection<ServerViewItem> Items { get; } = [];

    /// <summary>Курируемые стартовые серверы (русские): пинг и иконка — в реальном времени.</summary>
    public ObservableCollection<StarterServerItem> RecommendedItems { get; } =
        new(StarterServers.All.Select(s => new StarterServerItem(s)));
    public ObservableCollection<string> Tabs { get; } = ["Мои серверы", "Избранные", "Рекомендуемые"];

    [ObservableProperty]
    private string _selectedTab = "Мои серверы";

    [ObservableProperty]
    private bool _isRecommendedTab;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _isEditorOpen;

    [ObservableProperty]
    private string? _editingId;

    [ObservableProperty]
    private string _editorName = string.Empty;

    [ObservableProperty]
    private string _editorHost = string.Empty;

    [ObservableProperty]
    private string _editorPort = "25565";

    [ObservableProperty]
    private string _editorDescription = string.Empty;

    [ObservableProperty]
    private ServerViewItem? _itemPendingDelete;

    [ObservableProperty]
    private bool _isChecking;

    [ObservableProperty]
    private bool _hasItems;

    public override async Task OnNavigatedToAsync(CancellationToken ct = default)
    {
        Load();
        await PingAllAsync(ct).ConfigureAwait(true);
    }

    partial void OnSelectedTabChanged(string value)
    {
        IsRecommendedTab = string.Equals(value, "Рекомендуемые", StringComparison.OrdinalIgnoreCase);
        ApplyFilter();
    }

    partial void OnSearchTextChanged(string value)
    {
        _ = value;
        ApplyFilter();
    }

    private void Load()
    {
        _all = _servers.List();
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var query = SearchText.Trim();
        IEnumerable<ServerEntry> filtered = _all;

        if (string.Equals(SelectedTab, "Избранные", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(s => s.IsFavorite);
        }

        if (query.Length > 0)
        {
            filtered = filtered.Where(s =>
                s.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || s.Host.Contains(query, StringComparison.OrdinalIgnoreCase)
                || s.Description.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        Items.Clear();
        foreach (var entry in filtered.OrderByDescending(s => s.IsFavorite).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
        {
            Items.Add(new ServerViewItem(entry));
        }

        HasItems = Items.Count > 0;

        // Поиск действует и во вкладке «Рекомендуемые»: скрываем несовпавших.
        var query2 = query;
        foreach (var starter in RecommendedItems)
        {
            starter.SearchMatch = query2.Length == 0
                || starter.Name.Contains(query2, StringComparison.OrdinalIgnoreCase)
                || starter.Host.Contains(query2, StringComparison.OrdinalIgnoreCase)
                || starter.Kind.Contains(query2, StringComparison.OrdinalIgnoreCase);
        }
    }

    [RelayCommand]
    private void SetTab(string? tab)
    {
        if (tab is not null)
        {
            SelectedTab = tab;
        }
    }

    [RelayCommand]
    private void OpenAddEditor()
    {
        EditingId = null;
        EditorName = string.Empty;
        EditorHost = string.Empty;
        EditorPort = "25565";
        EditorDescription = string.Empty;
        IsEditorOpen = true;
    }

    [RelayCommand]
    private void OpenEditEditor(ServerViewItem? item)
    {
        if (item is null)
        {
            return;
        }

        EditingId = item.Id;
        EditorName = item.Name;
        EditorHost = item.Host;
        EditorPort = item.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        EditorDescription = item.Description;
        IsEditorOpen = true;
    }

    [RelayCommand]
    private void CloseEditor() => IsEditorOpen = false;

    [RelayCommand]
    private async Task SaveEditorAsync()
    {
        var name = EditorName.Trim();
        var host = EditorHost.Trim();
        if (name.Length == 0 || host.Length == 0)
        {
            _toasts.Warning("Сервер", "Укажите название и адрес сервера.");
            return;
        }

        if (!int.TryParse(EditorPort, out var port) || port is < 1 or > 65535)
        {
            _toasts.Warning("Порт", "Порт должен быть числом от 1 до 65535.");
            return;
        }

        if (EditingId is null)
        {
            await _servers.AddAsync(name, host, port, EditorDescription).ConfigureAwait(true);
            _toasts.Success("Сервер добавлен", $"{name} · {host}:{port}");
        }
        else
        {
            var current = _all.FirstOrDefault(s => s.Id == EditingId);
            if (current is not null)
            {
                await _servers.UpdateAsync(current with
                {
                    Name = name,
                    Host = host,
                    Port = port,
                    Description = EditorDescription.Trim()
                }).ConfigureAwait(true);
                _toasts.Success("Сервер сохранён", $"{name} · {host}:{port}");
            }
        }

        IsEditorOpen = false;
        Load();
        await PingAllAsync(CancellationToken.None).ConfigureAwait(true);
    }

    public async Task PingRecommendedAsync(CancellationToken ct = default)
    {
        if (RecommendedItems.Count == 0)
        {
            return;
        }

        using var gate = new SemaphoreSlim(RecommendedItems.Count, RecommendedItems.Count);
        var tasks = RecommendedItems.Select(async item =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                item.IsChecking = true;
                var status = await _pinger.PingAsync(item.Host, item.Port, ct).ConfigureAwait(false);
                await Dispatcher.UIThread.InvokeAsync(() => item.ApplyStatus(status));
            }
            finally
            {
                gate.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task PingAllAsync(CancellationToken ct = default)
    {
        if (Items.Count == 0)
        {
            await PingRecommendedAsync(ct).ConfigureAwait(true);
            return;
        }

        IsChecking = true;
        try
        {
            using var gate = new SemaphoreSlim(6, 6);
            var tasks = Items.Select(async item =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var status = await _pinger.PingAsync(item.Host, item.Port, ct).ConfigureAwait(false);
                    await Dispatcher.UIThread.InvokeAsync(() => item.ApplyStatus(status));
                }
                finally
                {
                    gate.Release();
                }
            });

            await Task.WhenAll(tasks).ConfigureAwait(true);
        }
        finally
        {
            IsChecking = false;
        }

        await PingRecommendedAsync(ct).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task CopyRecommendedAsync(StarterServerItem? item)
    {
        if (item is null)
        {
            return;
        }

        var copied = await _clipboard.SetTextAsync(item.Address).ConfigureAwait(true);
        _toasts.Show(copied ? "Адрес скопирован" : "Не удалось скопировать", item.Address, copied ? ToastKind.Success : ToastKind.Info);
    }

    [RelayCommand]
    private async Task AddRecommendedAsync(StarterServerItem? item)
    {
        if (item is null)
        {
            return;
        }

        var duplicate = _all.FirstOrDefault(s =>
            s.Port == item.Port && string.Equals(s.Host, item.Host, StringComparison.OrdinalIgnoreCase));
        if (duplicate is not null)
        {
            _toasts.Show("Уже в списке", $"{item.Name} ({item.Address}) уже есть в «Мои серверы».");
            return;
        }

        await _servers.AddAsync(item.Name, item.Host, item.Port, $"{item.Kind} · рекомендуемый сервер").ConfigureAwait(true);
        _toasts.Success("Сервер добавлен", $"{item.Name} · {item.Address}");
        SelectedTab = "Мои серверы";
        Load();
        await PingAllAsync(CancellationToken.None).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task PingRecommendedOneAsync(StarterServerItem? item)
    {
        if (item is null)
        {
            return;
        }

        item.IsChecking = true;
        try
        {
            var status = await _pinger.PingAsync(item.Host, item.Port).ConfigureAwait(true);
            item.ApplyStatus(status);
        }
        finally
        {
            item.IsChecking = false;
        }
    }

    [RelayCommand]
    private async Task PingOneAsync(ServerViewItem? item)
    {
        if (item is null)
        {
            return;
        }

        item.IsChecking = true;
        try
        {
            var status = await _pinger.PingAsync(item.Host, item.Port).ConfigureAwait(true);
            item.ApplyStatus(status);
        }
        finally
        {
            item.IsChecking = false;
        }
    }

    [RelayCommand]
    private async Task ToggleFavoriteAsync(ServerViewItem? item)
    {
        if (item is null)
        {
            return;
        }

        var updated = item.ToEntry() with { IsFavorite = !item.IsFavorite };
        await _servers.UpdateAsync(updated).ConfigureAwait(true);
        Load();
    }

    [RelayCommand]
    private async Task CopyAddressAsync(ServerViewItem? item)
    {
        if (item is null)
        {
            return;
        }

        var copied = await _clipboard.SetTextAsync(item.Address).ConfigureAwait(true);
        if (copied)
        {
            _toasts.Success("Адрес скопирован", item.Address);
        }
        else
        {
            _toasts.Warning("Не удалось скопировать", item.Address);
        }
    }

    [RelayCommand]
    private void AskDelete(ServerViewItem? item)
    {
        if (item is not null)
        {
            ItemPendingDelete = item;
        }
    }

    [RelayCommand]
    private void CancelDelete() => ItemPendingDelete = null;

    [RelayCommand]
    private async Task ConfirmDeleteAsync()
    {
        var item = ItemPendingDelete;
        if (item is null)
        {
            return;
        }

        try
        {
            await _servers.RemoveAsync(item.Id).ConfigureAwait(true);
            _toasts.Show("Сервер удалён", item.Address, ToastKind.Info);
            Load();
        }
        finally
        {
            ItemPendingDelete = null;
        }
    }
}

public sealed partial class ServerViewItem : ObservableObject
{
    public ServerViewItem(ServerEntry entry)
    {
        Id = entry.Id;
        Name = entry.Name;
        Host = entry.Host;
        Port = entry.Port;
        Description = entry.Description;
        IsFavorite = entry.IsFavorite;
        CreatedAt = entry.CreatedAt;
        StatusLabel = "Проверяю…";
        StatusDetail = string.Empty;
        IsOnline = false;
        IsChecking = true;
    }

    public string Id { get; }
    public string Name { get; }
    public string Host { get; }
    public int Port { get; }
    public string Description { get; }
    public DateTimeOffset CreatedAt { get; }

    [ObservableProperty]
    private bool _isFavorite;

    [ObservableProperty]
    private bool _isOnline;

    [ObservableProperty]
    private bool _isChecking;

    [ObservableProperty]
    private string _statusLabel;

    [ObservableProperty]
    private string _statusDetail;

    public string Address => $"{Host}:{Port}";

    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();

    public ServerEntry ToEntry() => new()
    {
        Id = Id,
        Name = Name,
        Host = Host,
        Port = Port,
        Description = Description,
        IsFavorite = IsFavorite,
        CreatedAt = CreatedAt
    };

    public void ApplyStatus(ServerStatus status)
    {
        IsOnline = status.Online;
        IsChecking = false;
        if (status.Online)
        {
            StatusLabel = status.PlayersOnline is { } online && status.PlayersMax is { } max
                ? $"{online} / {max} игроков"
                : "Онлайн";
            StatusDetail = string.IsNullOrWhiteSpace(status.Version)
                ? $"Отклик {status.LatencyMs} мс"
                : $"{status.Version} · {status.LatencyMs} мс";
            ServerMotd = string.IsNullOrWhiteSpace(status.Description) ? null : status.Description;
        }
        else
        {
            StatusLabel = "Недоступен";
            StatusDetail = status.Error ?? "нет ответа";
            ServerMotd = null;
        }
    }

    [ObservableProperty]
    private string? _serverMotd;
}

/// <summary>Стартовый сервер из курируемого списка. Пинг живой, иконка приходит от сервера (favicon).</summary>
public sealed partial class StarterServerItem : ObservableObject
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Bitmap?> IconCache = new(StringComparer.Ordinal);

    public StarterServerItem(StarterServer server)
    {
        Name = server.Name;
        Host = server.Host;
        Port = server.Port;
        Kind = server.Kind;
        StatusLabel = "Проверяю…";
    }

    public string Name { get; }
    public string Host { get; }
    public int Port { get; }
    public string Kind { get; }

    public string Address => $"{Host}:{Port}";

    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();

    [ObservableProperty]
    private bool _isOnline;

    [ObservableProperty]
    private bool _isChecking = true;

    [ObservableProperty]
    private bool _searchMatch = true;

    [ObservableProperty]
    private string _statusLabel;

    [ObservableProperty]
    private string _statusDetail = string.Empty;

    [ObservableProperty]
    private string? _serverMotd;

    [ObservableProperty]
    private Bitmap? _icon;

    public void ApplyStatus(ServerStatus status)
    {
        IsOnline = status.Online;
        IsChecking = false;
        if (status.Online)
        {
            StatusLabel = status.PlayersOnline is { } online && status.PlayersMax is { } max
                ? $"{online} / {max} игроков"
                : "Онлайн";
            StatusDetail = string.IsNullOrWhiteSpace(status.Version)
                ? $"Отклик {status.LatencyMs} мс"
                : $"{status.Version} · {status.LatencyMs} мс";
            ServerMotd = string.IsNullOrWhiteSpace(status.Description) ? null : status.Description;
        }
        else
        {
            StatusLabel = "Недоступен";
            StatusDetail = status.Error ?? "нет ответа";
            ServerMotd = null;
        }

        var icon = DecodeFavicon(status.FaviconBase64);
        if (icon is not null)
        {
            Icon = icon;
        }
    }

    private static Bitmap? DecodeFavicon(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64))
        {
            return null;
        }

        if (IconCache.TryGetValue(base64, out var cached))
        {
            return cached;
        }

        try
        {
            var bytes = Convert.FromBase64String(base64);
            using var ms = new MemoryStream(bytes);
            var bitmap = new Bitmap(ms);
            IconCache[base64] = bitmap;
            return bitmap;
        }
        catch (Exception)
        {
            IconCache[base64] = null;
            return null;
        }
    }
}
