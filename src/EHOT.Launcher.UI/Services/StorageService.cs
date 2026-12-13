using EHOT.Launcher.Core.Platform;

namespace EHOT.Launcher.UI.Services;

/// <summary>Одна категория хранилища: папка, её размер и можно ли её безопасно почистить.</summary>
public sealed record StorageCategory(
    string Key,
    string Title,
    string Path,
    long SizeBytes,
    bool Cleanable,
    string Hint);

/// <summary>
/// «Хранилище»: честная картина того, где лаунчер держит файлы, сколько они весят,
/// и безопасная очистка кэша/логов/загрузчиков в один клик.
/// </summary>
public sealed class StorageService(IAppPaths paths)
{
    private readonly IAppPaths _paths = paths;

    public IReadOnlyList<(string Key, string Title, string Path, bool Cleanable, string Hint)> Layout { get; } =
    [
        ("game", "Миры и версии Minecraft", paths.DefaultMinecraftDirectory, false,
            "Сама игра: версии, ассеты, миры. Не чистим — иначе придётся качать заново."),
        ("profiles", "Профили и моды", paths.ProfilesDirectory, false,
            "Профили лаунчера: моды, ресурспаки, настройки профилей."),
        ("cache", "Кэш", paths.CacheDirectory, true,
            "Временные файлы: картинки, ответы серверов. Безопасно удалить — скачается заново по нужде."),
        ("logs", "Логи", paths.LogsDirectory, true,
            "Журналы лаунчера и игр. Старые логи можно смело удалять."),
        ("downloads", "Загрузки", paths.DefaultDownloadsDirectory, true,
            "Скачанные установщики модов и паков. После установки обычно не нужны."),
        ("data", "Данные лаунчера", paths.AppDataDirectory, false,
            "Настройки, база и сессия. Не трогаем без необходимости."),
    ];

    /// <summary>Сканирует размеры категорий._missing_ папки = 0 байт, не ошибка.</summary>
    public Task<IReadOnlyList<StorageCategory>> ScanAsync(CancellationToken ct = default)
        => Task.Run<IReadOnlyList<StorageCategory>>(() =>
        {
            var result = new List<StorageCategory>(Layout.Count);
            foreach (var (key, title, path, cleanable, hint) in Layout)
            {
                ct.ThrowIfCancellationRequested();
                result.Add(new StorageCategory(key, title, path, Measure(path), cleanable, hint));
            }

            return result;
        }, ct);

    /// <summary>Очищает содержимое cleanable-категории. Возвращает число освобождённых байт.</summary>
    public async Task<long> CleanAsync(string key, CancellationToken ct = default)
    {
        var item = Layout.FirstOrDefault(l => string.Equals(l.Key, key, StringComparison.OrdinalIgnoreCase));
        if (item == default || !item.Cleanable)
        {
            return 0;
        }

        return await Task.Run(() =>
        {
            var before = Measure(item.Path);
            if (!Directory.Exists(item.Path))
            {
                return 0L;
            }

            foreach (var file in Directory.EnumerateFiles(item.Path, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                TryDelete(file);
            }

            foreach (var dir in Directory.EnumerateDirectories(item.Path, "*", SearchOption.AllDirectories))
            {
                TryDeleteDir(dir);
            }

            return before - Measure(item.Path);
        }, ct).ConfigureAwait(false);
    }

    public string PathOf(string key)
        => Layout.FirstOrDefault(l => string.Equals(l.Key, key, StringComparison.OrdinalIgnoreCase)).Path ?? _paths.AppDataDirectory;

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch
        {
            // занятый процессом файл пропускаем: очистка не должна ронять лаунчер
        }
    }

    private static void TryDeleteDir(string dir)
    {
        try
        {
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir);
            }
        }
        catch
        {
            // пусто и не удалилось — не страшно
        }
    }

    private static long Measure(string root)
    {
        if (!Directory.Exists(root))
        {
            return 0;
        }

        var total = 0L;
        try
        {
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch
                {
                    // файл исчез между перечислением и замером
                }
            }
        }
        catch
        {
            // часть дерева недоступна — считаем что успели
        }

        return total;
    }

    /// <summary>Человеческий формат размера: «812 МБ», «1,4 ГБ».</summary>
    public static string Format(long bytes)
    {
        string[] units = ["Б", "КБ", "МБ", "ГБ", "ТБ"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var format = unit == 0 || value >= 10 || Math.Abs(value - Math.Round(value)) < 0.05
            ? "F0"
            : "F1";
        return $"{value.ToString(format, System.Globalization.CultureInfo.InvariantCulture)} {units[unit]}";
    }
}
