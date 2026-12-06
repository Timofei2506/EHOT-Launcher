using System.IO;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using EHOT.Launcher.Auth;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Models;
using EHOT.Launcher.Core.Platform;
using EHOT.Launcher.Core.Results;
using EHOT.Launcher.Game.Install;
using EHOT.Launcher.Storage;
using EHOT.Launcher.UI.ViewModels;

namespace EHOT.Launcher.UI.Services;

public interface ISystemReportService
{
    /// <summary>Когда последний отчёт ушёл на сервер (для текста в настройках).</summary>
    DateTimeOffset? LastSentAt { get; }

    /// <summary>
    /// Фоновая отправка: только если пользователь вошёл в EHOT, автоотправка включена
    /// и с прошлого отчёта что-то изменилось (железо/версия лаунчера) или прошло достаточно времени.
    /// Ошибки не показываются пользователю — диагностика не должна мешать играть.
    /// </summary>
    Task SendIfDueAsync(string trigger, CancellationToken ct = default);

    /// <summary>Ручная отправка из настроек: шлёт всегда и возвращает результат для показа.</summary>
    Task<OperationResult<SystemReportAck>> SendNowAsync(CancellationToken ct = default);
}

/// <summary>
/// Сбор и отправка отчёта о ПК: характеристики, полный лог сессии, установленные моды и версии.
/// По нему видно, что именно чинить у конкретного пользователя, не переписываясь с ним часами.
/// </summary>
public sealed class SystemReportService(
    ISystemSpecsCollector specs,
    IEhotAccountService account,
    IAppState state,
    IInstalledContentRepository contentRepository,
    IGameInstaller installer,
    ILogService log) : ISystemReportService
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public DateTimeOffset? LastSentAt => state.Settings.LastDiagnosticsSentAt;

    public async Task SendIfDueAsync(string trigger, CancellationToken ct = default)
    {
        if (!await EnsureSessionAsync(ct).ConfigureAwait(true))
        {
            return; // без входа в EHOT привязать отчёт к пользователю не к кому
        }

        if (!state.Settings.SendDiagnosticsAutomatically)
        {
            return;
        }

        if (!await _gate.WaitAsync(0, ct).ConfigureAwait(true))
        {
            return; // отправка уже идёт
        }

        try
        {
            var snapshot = await BuildSnapshotAsync(ct).ConfigureAwait(true);
            if (!SystemReportPolicy.ShouldSend(
                    state.Settings.SendDiagnosticsAutomatically,
                    trigger,
                    state.Settings.LastDiagnosticsFingerprint,
                    state.Settings.LastDiagnosticsLauncherVersion,
                    state.Settings.LastDiagnosticsSentAt,
                    snapshot,
                    DateTimeOffset.UtcNow))
            {
                return;
            }

            var result = await SendAsync(snapshot, trigger, ct).ConfigureAwait(true);
            if (result.IsSuccess)
            {
                log.Info("SysInfo", $"Отчёт о системе отправлен ({trigger}).");
            }
        }
        catch (Exception ex)
        {
            log.Warn("SysInfo", $"Фоновая отправка отчёта не удалась: {ex.Message}");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<OperationResult<SystemReportAck>> SendNowAsync(CancellationToken ct = default)
    {
        if (!await EnsureSessionAsync(ct).ConfigureAwait(true))
        {
            return OperationResult<SystemReportAck>.Fail(ErrorCode.AuthRequired,
                "Войдите в EHOT-аккаунт: отчёт привязывается к игроку.");
        }

        await _gate.WaitAsync(ct).ConfigureAwait(true);
        try
        {
            var snapshot = await BuildSnapshotAsync(ct).ConfigureAwait(true);
            return await SendAsync(snapshot, "manual", ct).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            log.Warn("SysInfo", "Не удалось отправить отчёт: " + ex.Message);
            return OperationResult<SystemReportAck>.Fail(ErrorCode.Unknown,
                "Не удалось собрать или отправить отчёт: " + ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Сессия EHOT поднимается в фоне вместе со стартом лаунчера, поэтому к моменту отправки
    /// её может ещё не быть. Пробуем прочитать сами — иначе автоотчёт молча терялся бы каждый запуск.
    /// </summary>
    private async Task<bool> EnsureSessionAsync(CancellationToken ct)
    {
        if (account.Current is not null)
        {
            return true;
        }

        try
        {
            await account.LoadSessionAsync(ct).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            log.Warn("SysInfo", "Сессию EHOT прочитать не удалось: " + ex.Message);
        }

        return account.Current is not null;
    }

    // --- Сбор ------------------------------------------------------------

    private async Task<SystemSpecsSnapshot> BuildSnapshotAsync(CancellationToken ct)
    {
        var snapshot = await specs.CollectAsync(ct).ConfigureAwait(true);
        var profile = state.CurrentProfile;

        IReadOnlyList<ModEntry> mods = [];
        if (profile is not null)
        {
            try
            {
                var installed = await contentRepository.GetForProfileAsync(profile.Id, ct).ConfigureAwait(true);
                mods = installed
                    .Where(i => i.Type == ContentType.Mod)
                    .Select(i => new ModEntry(i.ProjectTitle, i.FileName, i.VersionId, i.ProviderId, i.Enabled))
                    .ToArray();
            }
            catch (Exception ex)
            {
                log.Warn("SysInfo", "Список модов не прочитан: " + ex.Message);
            }
        }

        var installedVersions = 0;
        try
        {
            installedVersions = (await installer.GetInstalledVersionIdsAsync(state.MinecraftRoot, ct).ConfigureAwait(true)).Count;
        }
        catch (Exception ex)
        {
            log.Warn("SysInfo", "Список установленных версий не прочитан: " + ex.Message);
        }

        return snapshot with
        {
            Screen = ReadScreen(),
            MinecraftVersion = profile?.MinecraftVersion ?? snapshot.MinecraftVersion,
            Loader = profile?.Loader.ToString(),
            MaxMemoryMb = profile?.AllocatedMemoryMb ?? state.Settings.MaxMemoryMb,
            InstalledVersionsCount = installedVersions,
            Mods = mods,
            UpdateChannel = state.Settings.CheckLauncherUpdates ? "auto" : "manual",
            CollectedAt = DateTimeOffset.UtcNow
        };
    }

    /// <summary>Экран и масштаб: масштаб ≠ 100% регулярно ломает вёрстку и клики, это надо видеть в отчёте.</summary>
    private static ScreenSpecs? ReadScreen()
    {
        try
        {
            if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop
                || desktop.MainWindow is not { } window
                || window.Screens is not { } screens)
            {
                return null;
            }

            var screen = screens.ScreenFromWindow(window) ?? screens.Primary;
            if (screen is null)
            {
                return null;
            }

            return new ScreenSpecs(screen.Bounds.Width, screen.Bounds.Height, screen.Scaling, screens.All.Count);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // --- Отправка --------------------------------------------------------

    private async Task<OperationResult<SystemReportAck>> SendAsync(
        SystemSpecsSnapshot snapshot, string trigger, CancellationToken ct)
    {
        var (logText, truncated) = ReadLog();
        var payload = new SystemReportPayload
        {
            Specs = snapshot,
            LogText = logText,
            LogTruncated = truncated,
            Trigger = trigger
        };

        var result = await account.SendSystemReportAsync(payload, ct).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            return result;
        }

        // Отметку «отправлено» сохраняем, только если сервер реально принял отчёт.
        await state.SaveSettingsAsync(state.Settings with
        {
            LastDiagnosticsFingerprint = snapshot.HardwareFingerprint(),
            LastDiagnosticsLauncherVersion = snapshot.LauncherVersion,
            LastDiagnosticsSentAt = DateTimeOffset.UtcNow
        }, ct).ConfigureAwait(true);

        return result;
    }

    /// <summary>Полный лог текущей сессии; если файл больше лимита — хвост (самое свежее важнее).</summary>
    private (string? Text, bool Truncated) ReadLog()
    {
        try
        {
            var path = log.CurrentLogFile;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return (null, false);
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length <= SystemReportPolicy.MaxLogBytes)
            {
                using var reader = new StreamReader(stream, Encoding.UTF8);
                return (reader.ReadToEnd(), false);
            }

            stream.Seek(-SystemReportPolicy.MaxLogBytes, SeekOrigin.End);
            using var tailReader = new StreamReader(stream, Encoding.UTF8);
            var tail = tailReader.ReadToEnd();
            // Первую строку выбрасываем: она обрезана посередине.
            var newline = tail.IndexOf('\n');
            return (newline >= 0 && newline + 1 < tail.Length ? tail[(newline + 1)..] : tail, true);
        }
        catch (Exception ex)
        {
            log.Warn("SysInfo", "Лог для отчёта прочитать не удалось: " + ex.Message);
            return (null, false);
        }
    }
}
