using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Net;

namespace EHOT.Launcher.UI.Services;

/// <summary>Публичные объявления команды лаунчера; источник тот же, что у центра уведомлений.</summary>
public interface ILauncherNewsService
{
    Task<IReadOnlyList<AnnouncementDto>> GetLatestAsync(CancellationToken ct = default);
}

public sealed class LauncherNewsService(IHttpService http, ILogService log) : ILauncherNewsService
{
    private static readonly Uri FeedUri = new("https://launcher.mfiserli.de5.net/announcements.json");
    private IReadOnlyList<AnnouncementDto> _cache = [];

    public async Task<IReadOnlyList<AnnouncementDto>> GetLatestAsync(CancellationToken ct = default)
    {
        try
        {
            var items = await http.GetJsonAsync<List<AnnouncementDto>>(FeedUri, allowAnyHost: true, ct: ct).ConfigureAwait(false);
            if (items is not null)
                _cache = items.Where(item => !string.IsNullOrWhiteSpace(item.Id) && !string.IsNullOrWhiteSpace(item.Title)).ToArray();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { log.Warn("LauncherNews", "Не удалось загрузить новости лаунчера", ex); }
        return _cache;
    }
}
