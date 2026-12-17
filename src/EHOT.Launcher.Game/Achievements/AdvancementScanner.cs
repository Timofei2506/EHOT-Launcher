using System.Text.Json;
using EHOT.Launcher.Core.Models;

namespace EHOT.Launcher.Game.Achievements;

/// <summary>
/// Читает достижения одиночных миров Minecraft: saves/&lt;мир&gt;/advancements/&lt;uuid&gt;.json.
/// Это обычные файлы игры — никакой мод или сервер не нужен. Повреждённые и чужие файлы
/// просто пропускаются: один плохой JSON не должен ломать весь профиль.
/// </summary>
public sealed class AdvancementScanner
{
    /// <summary>Защита от случайных огромных файлов: advancement-файлы всегда маленькие.</summary>
    public const long MaxFileBytes = 4 * 1024 * 1024;

    /// <summary>Собирает все открытые advancement-ы из всех профилей и всех одиночных миров.</summary>
    public static IReadOnlyList<string> Scan(IEnumerable<GameProfile> profiles, CancellationToken ct = default)
    {
        var ids = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var profile in profiles)
        {
            ct.ThrowIfCancellationRequested();
            var savesDirectory = Path.Combine(profile.InstanceDirectory, "saves");
            if (!Directory.Exists(savesDirectory))
            {
                continue;
            }

            foreach (var worldDirectory in Directory.EnumerateDirectories(savesDirectory))
            {
                ct.ThrowIfCancellationRequested();
                var advancementsDirectory = Path.Combine(worldDirectory, "advancements");
                if (!Directory.Exists(advancementsDirectory))
                {
                    continue;
                }

                foreach (var file in Directory.EnumerateFiles(advancementsDirectory, "*.json"))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        foreach (var id in ReadIds(file))
                        {
                            ids.Add(id);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                    {
                        // Файл мира может быть повреждён или занят игрой — не мешаем остальным.
                    }
                }
            }
        }

        return ids.ToArray();
    }

    /// <summary>
    /// Читает один файл advancements. Формат: {"minecraft:story/root":{"done":true,"criteria":{...}}}.
    /// Открытым считается только done=true; наличие criteria без done — ещё не достижение.
    /// </summary>
    public static IEnumerable<string> ReadIds(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > MaxFileBytes)
        {
            yield break;
        }

        using var document = JsonDocument.Parse(
            File.ReadAllText(path),
            new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });

        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (property.Value.TryGetProperty("done", out var done)
                && done.ValueKind == JsonValueKind.True)
            {
                yield return property.Name;
            }
        }
    }
}
