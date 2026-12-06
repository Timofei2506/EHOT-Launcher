using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace EHOT.Launcher.Core.Diagnostics;

/// <summary>Процессор: то, что реально удалось прочитать из системы (модель, ядра, потоки, частота).</summary>
public sealed record CpuSpecs(
    string Model,
    int LogicalProcessors,
    int? PhysicalCores,
    long? MaxFrequencyHz)
{
    public static CpuSpecs Unknown(int logicalProcessors) => new("Не определён", logicalProcessors, null, null);
}

/// <summary>Видеокарта (одна или несколько: гибридная графика ноутбуков даёт две записи).</summary>
public sealed record GpuSpecs(
    string Name,
    long VramBytes,
    string Tier,
    bool IsIntegrated,
    string Source);

/// <summary>Диск, на котором живут файлы игры: нехватка места — частая причина падений установки.</summary>
public sealed record DiskSpecs(string Root, long TotalBytes, long FreeBytes);

/// <summary>Экран(ы): разрешение и масштаб. Масштаб ≠ 100% регулярно ломает вёрстку и клики.</summary>
public sealed record ScreenSpecs(int Width, int Height, double Scaling, int ScreenCount);

/// <summary>Найденный Java-рантайм: без подходящей Java игра не стартует, и это надо видеть сразу.</summary>
public sealed record JavaRuntimeSpecs(
    string Path,
    string Version,
    int MajorVersion,
    string Vendor,
    string Architecture,
    bool IsJdk);

/// <summary>Установленный мод профиля (локальный учёт лаунчера).</summary>
public sealed record ModEntry(
    string Title,
    string FileName,
    string VersionId,
    string Provider,
    bool Enabled);

/// <summary>
/// Снимок характеристик ПК и окружения лаунчера. Собирается best-effort: любой раздел может быть
/// пустым/неизвестным — лучше честное «не определено», чем выдуманное значение.
/// </summary>
public sealed record SystemSpecsSnapshot
{
    // --- Лаунчер и ОС ---
    public string LauncherVersion { get; init; } = string.Empty;
    public string UpdateChannel { get; init; } = string.Empty;
    public string OsName { get; init; } = string.Empty;
    public string OsVersion { get; init; } = string.Empty;
    public string? OsEdition { get; init; }
    public string OsArchitecture { get; init; } = string.Empty;
    public string RuntimeIdentifier { get; init; } = string.Empty;
    public string RuntimeVersion { get; init; } = string.Empty;

    // --- Железо ---
    public CpuSpecs Cpu { get; init; } = CpuSpecs.Unknown(0);
    public long RamTotalBytes { get; init; }
    public long? RamAvailableBytes { get; init; }
    public IReadOnlyList<GpuSpecs> Gpus { get; init; } = [];
    public DiskSpecs? GameDisk { get; init; }
    public ScreenSpecs? Screen { get; init; }
    public IReadOnlyList<JavaRuntimeSpecs> JavaRuntimes { get; init; } = [];

    // --- Контекст запуска (что именно чиним) ---
    public string? MinecraftVersion { get; init; }
    public string? Loader { get; init; }
    public int MaxMemoryMb { get; init; }
    public int InstalledVersionsCount { get; init; }
    public IReadOnlyList<ModEntry> Mods { get; init; } = [];

    public DateTimeOffset CollectedAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// Отпечаток железа в том виде, в каком он уходит на сервер (поле <c>hardwareFingerprint</c>).
    /// Отдельным свойством — чтобы сериализатор положил его в JSON рядом с остальными полями.
    /// </summary>
    [JsonPropertyName("hardwareFingerprint")]
    public string Fingerprint => HardwareFingerprint();

    /// <summary>
    /// Отпечаток железа (ОС/CPU/RAM/GPU/диск/Java). По нему видно, что у пользователя
    /// что-то сменилось, и не шлём одинаковый отчёт по кругу.
    /// </summary>
    public string HardwareFingerprint()
    {
        var builder = new StringBuilder();
        builder.Append(OsName).Append('|').Append(OsVersion).Append('|').Append(OsArchitecture).Append('|')
            .Append(Cpu.Model).Append('|').Append(Cpu.LogicalProcessors).Append('|').Append(Cpu.PhysicalCores).Append('|')
            .Append(RamTotalBytes).Append('|');

        foreach (var gpu in Gpus.OrderBy(g => g.Name, StringComparer.Ordinal))
        {
            builder.Append(gpu.Name).Append('/').Append(gpu.VramBytes).Append(';');
        }

        builder.Append(GameDisk?.TotalBytes ?? 0).Append('|');
        foreach (var java in JavaRuntimes.OrderBy(j => j.Version, StringComparer.Ordinal))
        {
            builder.Append(java.MajorVersion).Append('/').Append(java.Vendor).Append(';');
        }

        return SystemSpecsHash.Of(builder.ToString());
    }
}

/// <summary>Отчёт, который уходит на сервер: характеристики + полный лог сессии + моды.</summary>
public sealed record SystemReportPayload
{
    public SystemSpecsSnapshot Specs { get; init; } = new();

    /// <summary>Полный лог текущей сессии (хвост файла, если не влезает в лимит).</summary>
    public string? LogText { get; init; }

    /// <summary>Лог обрезан по размеру — сервер это видит и не принимает обрезок за полный.</summary>
    public bool LogTruncated { get; init; }

    /// <summary>Причина отправки: auto (старт лаунчера), launch (после запуска игры), manual (кнопка в настройках).</summary>
    public string Trigger { get; init; } = "manual";
}

/// <summary>Считает короткие стабильные отпечатки (SHA-256 → 16 hex-символов).</summary>
public static class SystemSpecsHash
{
    public static string Of(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes)[..16];
    }
}

/// <summary>
/// Политика отправки отчёта: чистая функция, чтобы поведение можно было проверить тестами.
/// Автоотправка не долбит сервер каждый запуск — только если сменилось железо, обновился лаунчер
/// или с прошлого отчёта прошло достаточно времени.
/// </summary>
public static class SystemReportPolicy
{
    /// <summary>Минимальный интервал между автоматическими отправками одинакового отчёта.</summary>
    public static readonly TimeSpan AutoInterval = TimeSpan.FromHours(6);

    /// <summary>Потолок размера лога в отчёте (сервер режет жёстче, но не гоняем лишнее по сети).</summary>
    public const int MaxLogBytes = 512 * 1024;

    public static bool ShouldSend(
        bool autoSendEnabled,
        string trigger,
        string? lastFingerprint,
        string? lastLauncherVersion,
        DateTimeOffset? lastSentAt,
        SystemSpecsSnapshot snapshot,
        DateTimeOffset now)
    {
        // Ручная отправка — всегда: пользователь явно попросил.
        if (string.Equals(trigger, "manual", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!autoSendEnabled)
        {
            return false;
        }

        // Ещё не отправляли ни разу — отправляем.
        if (lastSentAt is null || string.IsNullOrEmpty(lastFingerprint))
        {
            return true;
        }

        // Сменилось железо или версия лаунчера — отчёт полезен сразу.
        var fingerprint = snapshot.HardwareFingerprint();
        if (!string.Equals(fingerprint, lastFingerprint, StringComparison.Ordinal))
        {
            return true;
        }

        if (!string.Equals(snapshot.LauncherVersion, lastLauncherVersion, StringComparison.Ordinal))
        {
            return true;
        }

        return now - lastSentAt.Value >= AutoInterval;
    }
}

/// <summary>Ответ сервера на отправку отчёта.</summary>
public sealed record SystemReportAck(
    [property: JsonPropertyName("updatedAt")] DateTimeOffset? UpdatedAt,
    [property: JsonPropertyName("reportCount")] int ReportCount);
