using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EHOT.Launcher.Core.Downloads;
using EHOT.Launcher.UI.Services;

namespace EHOT.Launcher.UI.ViewModels;

/// <summary>Менеджер загрузок: очередь, скорость, пауза/возобновление, история.</summary>
public sealed partial class DownloadsViewModel : ViewModelBase
{
    private readonly IDownloadManager _downloads;
    private readonly IDownloadHistoryStore _history;
    private readonly IToastService _toasts;
    private readonly DispatcherTimer _timer;
    private bool _refreshQueued;
    private long _lastRefreshMs;
    private const int MinRefreshMs = 250;

    public DownloadsViewModel(IDownloadManager downloads, IDownloadHistoryStore history, IToastService toasts)
    {
        _downloads = downloads;
        _history = history;
        _toasts = toasts;

        // Публикации идут из фоновых потоков очень часто — схлопываем в одно обновление UI.
        _downloads.Updated += _ => RequestRefresh();
        _downloads.Finished += snapshot =>
        {
            // У массовых установок (библиотеки, тысячи ассетов) тосты-пулемёт: один вызов
            // Show на каждый файл заваливает UI-диспетчер. Тихо помечаем, говорим только об
            // одиночных событиях (Java, OptiFine, мелкие загрузки).
            if (snapshot.State == DownloadState.Completed
                && !IsBulkGroup(snapshot.Group))
            {
                _toasts.Success("Загрузка завершена", snapshot.DisplayName);
            }
        };

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Refresh();
    }

    public ObservableCollection<DownloadSnapshot> Active { get; } = [];

    public ObservableCollection<DownloadGroupRow> InstallGroups { get; } = [];

    public ObservableCollection<DownloadHistoryEntry> History { get; } = [];

    [ObservableProperty]
    private string _summary = "Нет активных загрузок";

    [ObservableProperty]
    private double _totalSpeed;

    /// <summary>Совокупный прогресс активных загрузок (0..1) по файлам с известным размером.</summary>
    [ObservableProperty]
    private double _overallFraction;

    [ObservableProperty]
    private string _overallText = "Нет активных загрузок";

    [ObservableProperty]
    private string _percentText = "";

    public bool HasInstallGroups => InstallGroups.Count > 0;

    public override async Task OnNavigatedToAsync(CancellationToken ct = default)
    {
        _timer.Start();
        RequestRefresh();
        if (History.Count == 0)
        {
            await LoadHistoryAsync().ConfigureAwait(true);
        }
    }

    public override Task OnNavigatedFromAsync()
    {
        _timer.Stop();
        return Task.CompletedTask;
    }

    private static bool IsBulkGroup(string? group)
        => !string.IsNullOrWhiteSpace(group)
            && (group.StartsWith("install-", StringComparison.OrdinalIgnoreCase)
                || group.StartsWith("assets-", StringComparison.OrdinalIgnoreCase)
                || group.StartsWith("content-", StringComparison.OrdinalIgnoreCase)
                || group.StartsWith("loader-", StringComparison.OrdinalIgnoreCase)
                || group.StartsWith("mrpack", StringComparison.OrdinalIgnoreCase));

    /// <summary>Один пункт-обновление в UI-очереди за раз: частые публикации не заваливают диспетчер.</summary>
    private void RequestRefresh()
    {
        if (_refreshQueued)
        {
            return;
        }

        var now = Environment.TickCount64;
        var elapsed = now - _lastRefreshMs;
        _refreshQueued = true;

        if (elapsed >= MinRefreshMs)
        {
            Dispatcher.UIThread.Post(RunQueuedRefresh);
            return;
        }

        // Слишком рано — откладываем один отложенный тик, чтобы не жечь UI-поток
        // тысячами обновлений в моменты массового завершения файлов.
        _ = Task.Run(async () =>
        {
            await Task.Delay(MinRefreshMs - (int)elapsed).ConfigureAwait(false);
            Dispatcher.UIThread.Post(RunQueuedRefresh);
        });
    }

    private void RunQueuedRefresh()
    {
        _refreshQueued = false;
        _lastRefreshMs = Environment.TickCount64;
        Refresh();
    }

    private void Refresh()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            RequestRefresh();
            return;
        }

        var snapshot = _downloads.Snapshot();
        SyncActive(snapshot);

        var running = snapshot.Count(s => s.State == DownloadState.Running);
        var queued = snapshot.Count(s => s.State == DownloadState.Queued);
        TotalSpeed = snapshot.Where(s => s.State == DownloadState.Running).Sum(s => s.BytesPerSecond);
        Summary = running == 0 && queued == 0
            ? "Нет активных загрузок"
            : $"Активных: {running} · В очереди: {queued} · {Converters.BytesToHumanConverter.Format((long)TotalSpeed)}/с";

        RebuildGroups(snapshot);

        var known = snapshot.Where(s => s.TotalBytes is > 0).ToList();
        var totalBytes = known.Sum(s => s.TotalBytes!.Value);
        var received = known.Sum(s => s.BytesReceived);
        OverallFraction = totalBytes > 0 ? Math.Clamp((double)received / totalBytes, 0, 1) : 0;
        PercentText = totalBytes > 0 ? $"{(int)Math.Round(OverallFraction * 100)}%" : "";
        OverallText = running == 0 && queued == 0
            ? "Нет активных загрузок"
            : totalBytes > 0
                ? $"{Converters.BytesToHumanConverter.Format(received)} из {Converters.BytesToHumanConverter.Format(totalBytes)} · {Converters.BytesToHumanConverter.Format((long)TotalSpeed)}/с"
                : $"Загружается файлов: {running + queued} · {Converters.BytesToHumanConverter.Format((long)TotalSpeed)}/с";
    }

    /// <summary>Активная очередь на экране: только незавершённые элементы (и ошибки), максимум 60.
    /// Завершённые — в истории. Коллекция перестраивается целиком, но она маленькая.</summary>
    private void SyncActive(IReadOnlyList<DownloadSnapshot> snapshot)
    {
        var wanted = snapshot
            .Where(s => s.State is DownloadState.Queued
                        or DownloadState.Running
                        or DownloadState.Verifying
                        or DownloadState.Paused
                        or DownloadState.Failed)
            .Take(60)
            .ToList();

        Active.Clear();
        foreach (var item in wanted)
        {
            Active.Add(item);
        }
    }

    /// <summary>Группирует плоскую очередь по логическим установкам: версия (клиент+библиотеки+нативы+ассеты), лоадер, Java, контент, .mrpack.</summary>
    private void RebuildGroups(IReadOnlyList<DownloadSnapshot> snapshot)
    {
        var existing = InstallGroups.ToDictionary(g => g.Key, StringComparer.OrdinalIgnoreCase);
        var groups = new List<DownloadGroupRow>();
        foreach (var item in snapshot)
        {
            if (item.State is DownloadState.Cancelled)
            {
                continue;
            }

            var rawGroup = string.IsNullOrWhiteSpace(item.Group) ? "other" : item.Group;
            var key = EffectiveGroupKey(rawGroup);
            var row = groups.FirstOrDefault(g => g.Key == key);
            if (row is null)
            {
                // Переиспользуем существующую строку, если она была — обновление на месте
                // не пересоздаёт визуальные элементы каждый тик.
                if (existing.TryGetValue(key, out var keep))
                {
                    row = keep;
                    row.FilesTotal = 0;
                    row.FilesDone = 0;
                    row.IsActive = false;
                    row.HasError = false;
                    row.ErrorText = null;
                    row.HasPaused = false;
                    row.TotalBytes = 0;
                    row.ReceivedBytes = 0;
                    row.Speed = 0;
                    row.RawGroups.Clear();
                }
                else
                {
                    row = DownloadGroupRow.For(key);
                }

                groups.Add(row);
            }

            row.RawGroups.Add(rawGroup);
            row.FilesTotal++;
            if (item.State == DownloadState.Completed)
            {
                row.FilesDone++;
            }
            else if (item.State == DownloadState.Failed)
            {
                row.HasError = true;
                row.ErrorText = item.Error;
            }
            else if (item.State == DownloadState.Paused)
            {
                row.HasPaused = true;
            }
            else if (item.State is DownloadState.Running or DownloadState.Verifying or DownloadState.Queued)
            {
                row.IsActive = true;
            }

            if (item.TotalBytes is > 0)
            {
                row.TotalBytes += item.TotalBytes.Value;
                row.ReceivedBytes += Math.Min(item.BytesReceived, item.TotalBytes.Value);
            }

            if (item.State == DownloadState.Running)
            {
                row.Speed += item.BytesPerSecond;
            }
        }

        // Показываем только то, что видно имеет смысл: активное или упавшее. Полностью
        // завершённые установки исчезают в историю.
        var visible = groups
            .Where(g => g.IsActive || g.HasError || (g.FilesTotal > 0 && g.FilesDone < g.FilesTotal))
            .OrderByDescending(g => g.IsActive)
            .ThenBy(g => g.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var row in visible)
        {
            row.FinalizeRow();
        }

        var visibleKeys = new HashSet<string>(visible.Select(r => r.Key), StringComparer.OrdinalIgnoreCase);
        for (var i = InstallGroups.Count - 1; i >= 0; i--)
        {
            if (!visibleKeys.Contains(InstallGroups[i].Key))
            {
                InstallGroups.RemoveAt(i);
            }
        }

        for (var i = 0; i < visible.Count; i++)
        {
            var row = visible[i];
            var idx = InstallGroups.IndexOf(row);
            if (idx < 0)
            {
                InstallGroups.Insert(i, row);
            }
            else if (idx != i)
            {
                InstallGroups.RemoveAt(idx);
                InstallGroups.Insert(i, row);
            }
        }

        OnPropertyChanged(nameof(HasInstallGroups));
    }

    private static string EffectiveGroupKey(string raw)
    {
        if (raw.StartsWith("install-", StringComparison.OrdinalIgnoreCase))
        {
            return "version:" + raw["install-".Length..];
        }

        if (raw.StartsWith("assets-", StringComparison.OrdinalIgnoreCase))
        {
            return "version:" + raw["assets-".Length..];
        }

        if (raw.StartsWith("loader-", StringComparison.OrdinalIgnoreCase))
        {
            return "loader:" + raw["loader-".Length..];
        }

        if (raw.Equals("optifine", StringComparison.OrdinalIgnoreCase))
        {
            return "optifine";
        }

        if (raw.Equals("java", StringComparison.OrdinalIgnoreCase))
        {
            return "java";
        }

        if (raw.StartsWith("content-", StringComparison.OrdinalIgnoreCase))
        {
            return "content:" + raw["content-".Length..];
        }

        if (raw.StartsWith("mrpack-", StringComparison.OrdinalIgnoreCase))
        {
            return "mrpack:" + raw["mrpack-".Length..];
        }

        if (raw.Equals("mrpack", StringComparison.OrdinalIgnoreCase))
        {
            return "mrpack";
        }

        return raw;
    }

    [RelayCommand]
    private void CancelGroup(DownloadGroupRow? row)
    {
        if (row is null)
        {
            return;
        }

        foreach (var raw in row.RawGroups)
        {
            _downloads.CancelGroup(raw);
        }
    }

    [RelayCommand]
    private async Task LoadHistoryAsync()
    {
        var items = await _history.GetRecentAsync(50).ConfigureAwait(true);
        History.Clear();
        foreach (var item in items)
        {
            History.Add(item);
        }
    }

    [RelayCommand]
    private void Pause(DownloadSnapshot snapshot) => _downloads.Pause(snapshot.Id);

    [RelayCommand]
    private void Resume(DownloadSnapshot snapshot) => _downloads.Resume(snapshot.Id);

    [RelayCommand]
    private void Cancel(DownloadSnapshot snapshot) => _downloads.Cancel(snapshot.Id);
}

/// <summary>Одна логическая установка в очереди: версия, лоадер, Java, контент или сборка.</summary>
public sealed partial class DownloadGroupRow : ObservableObject
{
    private DownloadGroupRow(string key, string label, string iconKey, string subtitle)
    {
        Key = key;
        Label = label;
        IconKey = iconKey;
        Subtitle = subtitle;
    }

    public string Key { get; }

    public string Label { get; }

    public string IconKey { get; }

    public string Subtitle { get; }

    public HashSet<string> RawGroups { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int FilesTotal { get; set; }

    public int FilesDone { get; set; }

    public bool IsActive { get; set; }

    public bool HasError { get; set; }

    public bool HasPaused { get; set; }

    public string? ErrorText { get; set; }

    public long TotalBytes { get; set; }

    public long ReceivedBytes { get; set; }

    public double Speed { get; set; }

    [ObservableProperty]
    private double _fraction;

    [ObservableProperty]
    private string _percentText = "";

    [ObservableProperty]
    private string _detailText = "";

    [ObservableProperty]
    private string _speedText = "—";

    [ObservableProperty]
    private string _filesText = "";

    [ObservableProperty]
    private string _stateLabel = "В очереди";

    [ObservableProperty]
    private bool _canCancel = true;

    public static DownloadGroupRow For(string key)
    {
        if (key.StartsWith("version:", StringComparison.OrdinalIgnoreCase))
        {
            var id = key["version:".Length..];
            return new DownloadGroupRow(key, $"Версия {id}", "IconCube", "Клиент, библиотеки, нативы и ассеты");
        }

        if (key.StartsWith("loader:", StringComparison.OrdinalIgnoreCase))
        {
            var id = key["loader:".Length..];
            return new DownloadGroupRow(key, $"Загрузчик {id}", "IconPuzzle", "Fabric / Forge / OptiFine");
        }

        if (key.Equals("optifine", StringComparison.OrdinalIgnoreCase))
        {
            return new DownloadGroupRow(key, "OptiFine", "IconPuzzle", "Оптимизация графики");
        }

        if (key.Equals("java", StringComparison.OrdinalIgnoreCase))
        {
            return new DownloadGroupRow(key, "Java Runtime", "IconDownload", "Платформа для запуска игры");
        }

        if (key.StartsWith("content:", StringComparison.OrdinalIgnoreCase))
        {
            var id = key["content:".Length..];
            return new DownloadGroupRow(key, "Моды и ресурсы", "IconPuzzle", $"Профиль {id}");
        }

        if (key.StartsWith("mrpack:", StringComparison.OrdinalIgnoreCase))
        {
            var id = key["mrpack:".Length..];
            return new DownloadGroupRow(key, "Импорт .mrpack", "IconBox", id);
        }

        if (key.Equals("mrpack", StringComparison.OrdinalIgnoreCase))
        {
            return new DownloadGroupRow(key, "Импорт .mrpack", "IconBox", "Сборка из архива Modrinth");
        }

        return new DownloadGroupRow(key, "Прочее", "IconDownload", key);
    }

    public void FinalizeRow()
    {
        Fraction = TotalBytes > 0 ? Math.Clamp((double)ReceivedBytes / TotalBytes, 0, 1) : 0;
        PercentText = TotalBytes > 0 ? $"{(int)Math.Round(Fraction * 100)}%" : "";
        FilesText = $"{FilesDone} из {FilesTotal} файлов";
        SpeedText = Speed > 0 ? Converters.BytesToHumanConverter.Format((long)Speed) + "/с" : "—";
        DetailText = TotalBytes > 0
            ? $"{Converters.BytesToHumanConverter.Format(ReceivedBytes)} из {Converters.BytesToHumanConverter.Format(TotalBytes)}"
            : "Размер неизвестен";

        StateLabel = HasError ? "Ошибка"
            : HasPaused ? "Пауза"
            : Fraction >= 1 ? "Проверяется / готово"
            : IsActive ? "Загружается"
            : "В очереди";
        CanCancel = IsActive;
    }
}
