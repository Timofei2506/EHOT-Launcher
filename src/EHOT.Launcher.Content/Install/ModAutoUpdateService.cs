using EHOT.Launcher.Content.Install;
using EHOT.Launcher.Content.Models;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Models;
using EHOT.Launcher.Core.Results;
using EHOT.Launcher.Storage;

namespace EHOT.Launcher.Content.Install;

public sealed record ModAutoUpdateOutcome(int Updated, IReadOnlyList<string> UpdatedTitles, IReadOnlyList<string> Messages)
{
    public static ModAutoUpdateOutcome Empty { get; } = new(0, [], []);
}

public interface IModAutoUpdateService
{
    /// <summary>Список доступных обновлений (без установки).</summary>
    Task<OperationResult<IReadOnlyList<InstalledContent>>> CheckAsync(
        string profileId, string gameVersion, LoaderKind loader, CancellationToken ct = default);

    /// <summary>Обновить все моды профиля (Modrinth). Сетевая ошибка одного мода не отменяет остальные.</summary>
    Task<OperationResult<ModAutoUpdateOutcome>> UpdateAllAsync(
        string profileId, string instanceDirectory, string gameVersion, LoaderKind loader, CancellationToken ct = default);
}

/// <summary>
/// Автообновление модов при запуске игры (управляется настройкой «Автоматически обновлять контент»).
/// Обновляет только моды с провайдером modrinth: для CurseForge без API-ключа и для вручную
/// положенных jar ответственно не знаем, что внутри — не трогаем.
/// </summary>
public sealed class ModAutoUpdateService(
    IInstalledContentRepository repository,
    IContentProviderRegistry providers,
    IContentInstallService content,
    ILogService log) : IModAutoUpdateService
{
    public async Task<OperationResult<IReadOnlyList<InstalledContent>>> CheckAsync(
        string profileId, string gameVersion, LoaderKind loader, CancellationToken ct = default)
    {
        var installed = await GetUpdatableModsAsync(profileId, ct).ConfigureAwait(false);
        if (installed.Count == 0)
        {
            return OperationResult<IReadOnlyList<InstalledContent>>.Ok([]);
        }

        var updates = new List<InstalledContent>();
        foreach (var item in installed)
        {
            var candidate = await FindCandidateAsync(item, gameVersion, loader, ct).ConfigureAwait(false);
            if (candidate is not null)
            {
                updates.Add(item);
            }
        }

        return OperationResult<IReadOnlyList<InstalledContent>>.Ok(updates);
    }

    public async Task<OperationResult<ModAutoUpdateOutcome>> UpdateAllAsync(
        string profileId, string instanceDirectory, string gameVersion, LoaderKind loader, CancellationToken ct = default)
    {
        if (loader == LoaderKind.Vanilla)
        {
            return OperationResult<ModAutoUpdateOutcome>.Ok(ModAutoUpdateOutcome.Empty);
        }

        List<InstalledContent> installed;
        try
        {
            installed = await GetUpdatableModsAsync(profileId, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            log.Warn("ModUpdate", $"Не удалось прочитать установленные моды: {ex.Message}");
            return OperationResult<ModAutoUpdateOutcome>.Fail(ErrorCode.Io, "Не удалось прочитать список модов.");
        }

        if (installed.Count == 0)
        {
            return OperationResult<ModAutoUpdateOutcome>.Ok(ModAutoUpdateOutcome.Empty);
        }

        var updated = 0;
        var titles = new List<string>();
        var messages = new List<string>();

        foreach (var item in installed)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var candidate = await FindCandidateAsync(item, gameVersion, loader, ct).ConfigureAwait(false);
                if (candidate is null)
                {
                    continue;
                }

                var install = await content
                    .InstallAsync(candidate, ContentType.Mod, instanceDirectory, profileId, resolveDependencies: false, ct: ct)
                    .ConfigureAwait(false);
                if (!install.IsSuccess)
                {
                    messages.Add($"{item.ProjectTitle}: {install.Message ?? "не удалось скачать"}");
                    continue;
                }

                var removed = await content.RemoveAsync(item, instanceDirectory, ct).ConfigureAwait(false);
                if (!removed.IsSuccess)
                {
                    log.Warn("ModUpdate", $"Старый файл {item.FileName} не удалён: {removed.Message}");
                }

                updated++;
                titles.Add(item.ProjectTitle);
                log.Info("ModUpdate", $"Мод обновлён: {item.ProjectTitle} → {candidate.VersionNumber}");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                messages.Add($"{item.ProjectTitle}: {ex.Message}");
                log.Warn("ModUpdate", $"Обновление {item.ProjectTitle} не удалось: {ex.Message}");
            }
        }

        return OperationResult<ModAutoUpdateOutcome>.Ok(new ModAutoUpdateOutcome(updated, titles, messages));
    }

    private async Task<List<InstalledContent>> GetUpdatableModsAsync(string profileId, CancellationToken ct)
    {
        var all = await repository.GetForProfileAsync(profileId, ct).ConfigureAwait(false);
        return all
            .Where(i => i is { Type: ContentType.Mod, Enabled: true }
                        && string.Equals(i.ProviderId, "modrinth", StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private async Task<ContentVersion?> FindCandidateAsync(InstalledContent item, string gameVersion, LoaderKind loader, CancellationToken ct)
    {
        try
        {
            var versions = await providers.Primary.GetVersionsAsync(item.ProjectId, gameVersion, loader, ct).ConfigureAwait(false);
            var candidate = versions
                .Where(v => v.PrimaryFile is not null)
                .OrderByDescending(v => v.PublishedAt ?? DateTimeOffset.MinValue)
                .FirstOrDefault();

            return candidate is not null && !string.Equals(candidate.Id, item.VersionId, StringComparison.Ordinal)
                ? candidate
                : null;
        }
        catch (Exception ex)
        {
            log.Warn("ModUpdate", $"Проверка обновления {item.ProjectTitle} не удалась: {ex.Message}");
            return null;
        }
    }
}
