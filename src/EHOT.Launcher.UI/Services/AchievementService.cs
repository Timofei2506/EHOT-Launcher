using EHOT.Launcher.Auth;
using EHOT.Launcher.Core.Achievements;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Game.Achievements;
using EHOT.Launcher.UI.ViewModels;

namespace EHOT.Launcher.UI.Services;

/// <summary>Снимок достижений: открытые ID и даты (у локальных миров дат нет).</summary>
public sealed record AchievementSnapshot(
    IReadOnlySet<string> UnlockedIds,
    IReadOnlyDictionary<string, DateTimeOffset> UnlockedAt)
{
    public static AchievementSnapshot Empty { get; } =
        new(new HashSet<string>(StringComparer.Ordinal), new Dictionary<string, DateTimeOffset>());
}

/// <summary>
/// Достижения — только одиночные миры. Лаунчер сам читает файлы advancement-ов,
/// показывает их в профиле и по желанию синхронизирует с EHOT, чтобы друзья видели прогресс.
/// Никакие моды не требуются.
/// </summary>
public interface IAchievementService
{
    Task<AchievementSnapshot> ScanLocalAsync(CancellationToken ct = default);

    /// <summary>Сканирует миры и при необходимости отправляет новые достижения в профиль EHOT.</summary>
    Task<AchievementSnapshot> SyncLocalAsync(CancellationToken ct = default);

    Task<AchievementSnapshot> GetRemoteAsync(string nick, CancellationToken ct = default);
}

public sealed class AchievementService : IAchievementService
{
    private readonly IAppState _state;
    private readonly IEhotAccountService _ehot;
    private readonly ILogService _log;
    private readonly GameSessionBus _bus;
    private string? _lastSyncedFingerprint;

    public AchievementService(IAppState state, IEhotAccountService ehot, ILogService log, GameSessionBus bus)
    {
        _state = state;
        _ehot = ehot;
        _log = log;
        _bus = bus;
        _bus.Changed += OnGameSessionChanged;
        _ehot.Changed += OnAccountChanged;
    }

    public async Task<AchievementSnapshot> ScanLocalAsync(CancellationToken ct = default)
    {
        var profiles = _state.Profiles;
        var all = await Task.Run(() => AdvancementScanner.Scan(profiles, ct), ct).ConfigureAwait(false);
        var known = AchievementCatalog.Normalize(all);
        return new AchievementSnapshot(
            new HashSet<string>(known, StringComparer.Ordinal),
            new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal));
    }

    public async Task<AchievementSnapshot> SyncLocalAsync(CancellationToken ct = default)
    {
        var snapshot = await ScanLocalAsync(ct).ConfigureAwait(false);
        if (_ehot.Current is null)
        {
            return snapshot;
        }

        var fingerprint = string.Join("\n", snapshot.UnlockedIds);
        if (string.Equals(fingerprint, _lastSyncedFingerprint, StringComparison.Ordinal))
        {
            return snapshot;
        }

        var result = await _ehot.SyncAchievementsAsync(snapshot.UnlockedIds, ct).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            _lastSyncedFingerprint = fingerprint;
        }
        else
        {
            _log.Info("EhotAchievements", $"Достижения не синхронизированы: {result.Message}");
        }

        return snapshot;
    }

    public async Task<AchievementSnapshot> GetRemoteAsync(string nick, CancellationToken ct = default)
    {
        var result = await _ehot.GetAchievementsAsync(nick, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return AchievementSnapshot.Empty;
        }

        var dates = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        foreach (var achievement in result.Value ?? [])
        {
            dates[achievement.Id] = achievement.UnlockedAt ?? DateTimeOffset.MinValue;
        }

        return new AchievementSnapshot(
            new HashSet<string>(dates.Keys, StringComparer.Ordinal),
            dates);
    }

    private void OnAccountChanged() => _lastSyncedFingerprint = null;

    private void OnGameSessionChanged(GameSessionSnapshot? session)
    {
        if (session is not null)
        {
            return;
        }

        // Игра закрылась — в мире могли появиться новые достижения. Обновляем в фоне,
        // чтобы страница профиля показала актуальный прогресс без ручного обновления.
        _ = Task.Run(async () =>
        {
            try
            {
                await SyncLocalAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log.Info("EhotAchievements", $"Фоновая синхронизация не удалась: {ex.Message}");
            }
        });
    }
}
