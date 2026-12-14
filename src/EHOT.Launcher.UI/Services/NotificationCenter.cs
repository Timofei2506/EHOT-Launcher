using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Net;
using EHOT.Launcher.Core.Platform;

namespace EHOT.Launcher.UI.Services;

/// <summary>Запись центра уведомлений: всплывашки по колокольчику и объявления с сайта EHOT.</summary>
public sealed partial class NotificationItem : ObservableObject
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Text { get; init; }
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
    public ToastKind Kind { get; init; } = ToastKind.Info;

    /// <summary>Объявление прилетело с сайта EHOT (их видят все пользователи лаунчера).</summary>
    public bool IsRemote { get; init; }

    [ObservableProperty]
    private bool _isRead;

    public string TimeLabel => At.ToLocalTime().ToString("dd.MM HH:mm");
    public string Accent => Kind switch
    {
        ToastKind.Success => "#3DD68C",
        ToastKind.Warning => "#FFC24B",
        ToastKind.Error => "#F25555",
        _ => "#FF9A45"
    };
}

/// <summary>
/// Центр уведомлений: собирает события лаунчера (те же, что показываются тостами) и объявления
/// команды EHOT с сайта. Прочитанность хранится локально, чтобы колокольчик не шумел повторно.
/// </summary>
public sealed class NotificationCenter(IToastService toasts, IAppPaths paths, IHttpService http, ILogService log)
{
    private const string AnnouncementsUrl = "https://launcher.mfiserli.de5.net/announcements.json";
    private const int MaxItems = 60;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public ObservableCollection<NotificationItem> Items { get; } = [];

    public event Action? Changed;

    private readonly HashSet<string> _readIds = LoadReadIds(paths);
    private readonly HashSet<string> _seenIds = [];

    public int UnreadCount => Items.Count(i => !i.IsRead);

    /// <summary>Подписка на тосты: всё, что лаунчер сказал всплывашкой, оседает в центре уведомлений.</summary>
    public void AttachToasts()
    {
        toasts.Items.CollectionChanged += (_, args) =>
        {
            if (args.NewItems is null)
            {
                return;
            }

            foreach (var item in args.NewItems.OfType<Toast>())
            {
                Push(new NotificationItem
                {
                    Id = $"toast-{Guid.NewGuid():N}",
                    Title = item.Title,
                    Text = item.Message,
                    Kind = item.Kind
                });
            }
        };
    }

    /// <summary>Объявления команды EHOT: статический json на сайте, без аккаунта и без Supabase.</summary>
    public async Task FetchAnnouncementsAsync(CancellationToken ct = default)
    {
        try
        {
            var response = await http.GetStringAsync(new Uri(AnnouncementsUrl), allowAnyHost: true, ct: ct).ConfigureAwait(false);
            if (!response.IsSuccess)
            {
                return;
            }

            var remote = JsonSerializer.Deserialize<List<AnnouncementDto>>(response.Content, Json);
            if (remote is null)
            {
                return;
            }

            foreach (var announcement in remote.OrderByDescending(a => a.At))
            {
                Push(new NotificationItem
                {
                    Id = announcement.Id,
                    Title = announcement.Title,
                    Text = announcement.Text,
                    At = announcement.At,
                    Kind = announcement.Kind,
                    IsRemote = true
                });
            }
        }
        catch (Exception ex)
        {
            log.Write(LogLevel2.Debug, "Notify", $"Объявления не получены: {ex.Message}");
        }
    }

    public void MarkAllRead()
    {
        var changed = false;
        foreach (var item in Items.Where(i => !i.IsRead))
        {
            item.IsRead = true;
            changed = true;
            if (item.IsRemote)
            {
                _readIds.Add(item.Id);
            }
        }

        if (changed)
        {
            SaveReadIds(paths, _readIds);
            Changed?.Invoke();
        }
    }

    private void Push(NotificationItem item)
    {
        void Apply()
        {
            if (!_seenIds.Add(item.Id))
            {
                return;
            }

            if (_readIds.Contains(item.Id))
            {
                item.IsRead = true;
            }

            Items.Insert(0, item);
            while (Items.Count > MaxItems)
            {
                Items.RemoveAt(Items.Count - 1);
            }

            Changed?.Invoke();
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            Apply();
        }
        else
        {
            Dispatcher.UIThread.Post(Apply);
        }
    }

    private static string ReadIdsPath(IAppPaths paths) => Path.Combine(paths.CacheDirectory, "read-notifications.json");

    private static HashSet<string> LoadReadIds(IAppPaths paths)
    {
        try
        {
            var file = ReadIdsPath(paths);
            if (!File.Exists(file))
            {
                return [];
            }

            var ids = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(file), Json);
            return ids is null ? [] : [.. ids];
        }
        catch
        {
            return [];
        }
    }

    private static void SaveReadIds(IAppPaths paths, HashSet<string> ids)
    {
        try
        {
            Directory.CreateDirectory(paths.CacheDirectory);
            File.WriteAllText(ReadIdsPath(paths), JsonSerializer.Serialize(ids.ToList(), Json));
        }
        catch
        {
            // без сохранённой прочитанности просто покажем объявления ещё раз
        }
    }
}

public sealed record AnnouncementDto
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; init; } = string.Empty;

    [JsonPropertyName("text")]
    public string Text { get; init; } = string.Empty;

    [JsonPropertyName("at")]
    public DateTimeOffset At { get; init; }

    [JsonPropertyName("kind")]
    public ToastKind Kind { get; init; }

    [JsonPropertyName("category")]
    public string? Category { get; init; }
}

