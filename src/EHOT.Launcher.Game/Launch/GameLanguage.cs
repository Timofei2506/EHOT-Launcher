using System.Text;
using EHOT.Launcher.Core.Diagnostics;

namespace EHOT.Launcher.Game.Launch;

/// <summary>Язык игры по умолчанию и Java-локаль для запуска.</summary>
public static class GameLanguage
{
    /// <summary>Код лаунчера («ru», «en», «de»…) → тег языка Minecraft («ru_ru»).</summary>
    public static string ToMinecraftTag(string? launcherLanguage)
        => (launcherLanguage?.Trim().ToLowerInvariant()) switch
        {
            "ru" => "ru_ru",
            "en" => "en_us",
            "de" => "de_de",
            "fr" => "fr_fr",
            "es" => "es_es",
            "uk" => "uk_ua",
            "zh" => "zh_cn",
            "pt" => "pt_br",
            _ => "ru_ru" // продукт русскоязычный, безопасный дефолт
        };

    /// <summary>Код лаунчера → (user.language, user.country) для JVM.</summary>
    public static (string Lang, string Country) ToJavaLocale(string? launcherLanguage)
        => (launcherLanguage?.Trim().ToLowerInvariant()) switch
        {
            "ru" => ("ru", "RU"),
            "en" => ("en", "US"),
            "de" => ("de", "DE"),
            "fr" => ("fr", "FR"),
            "es" => ("es", "ES"),
            "uk" => ("uk", "UA"),
            "zh" => ("zh", "CN"),
            "pt" => ("pt", "BR"),
            _ => ("ru", "RU")
        };

    /// <summary>
    /// Гарантирует, что в папке игры есть options.txt с нужным языком, чтобы
    /// Minecraft стартовал сразу на русском. Имеющийся lang в options.txt не трогаем —
    /// язык, выбранный игроком в настройках игры, уважается.
    /// </summary>
    public static void EnsureGameLanguage(string gameDirectory, string launcherLanguage, ILogService? log = null)
    {
        var tag = ToMinecraftTag(launcherLanguage);
        var path = Path.Combine(gameDirectory, "options.txt");
        try
        {
            if (!File.Exists(path))
            {
                File.WriteAllText(path, $"lang:{tag}\n", Encoding.UTF8);
                return;
            }

            var lines = File.ReadAllLines(path, Encoding.UTF8).ToList();
            var langIndex = lines.FindIndex(l => l.StartsWith("lang:", StringComparison.OrdinalIgnoreCase));
            if (langIndex >= 0)
            {
                return; // язык уже задан игроком — не переопределяем
            }

            lines.Add($"lang:{tag}");
            File.WriteAllLines(path, lines, Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            log?.Warn("Launch", $"Не удалось выставить язык игры в {path}: {ex.Message}");
        }
    }
}
