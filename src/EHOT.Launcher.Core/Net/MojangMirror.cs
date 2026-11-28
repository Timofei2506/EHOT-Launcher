namespace EHOT.Launcher.Core.Net;

/// <summary>
/// Зеркало BMCLAPI (bangbang93.com) с идентичной структурой путей, что и у Mojang.
/// Используется как запасной источник: официальные хосты Mojang в ряде регионов
/// недоступны или нестабильны, и у пользователей «версия не качается».
/// Основным источником всегда является официальный Mojang; зеркало — fallback.
/// </summary>
public static class MojangMirror
{
    public const string Host = "bmclapi2.bangbang93.com";

    public static readonly Uri ManifestMirror = new("https://" + Host + "/mc/game/version_manifest_v2.json");

    /// <summary>Возвращает URL зеркала для известных Mojang-хостов или null, если хост не поддерживается.</summary>
    public static Uri? ToMirror(Uri original)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (!string.Equals(original.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var path = original.AbsolutePath;
        return original.Host.ToLowerInvariant() switch
        {
            "piston-meta.mojang.com" when path.StartsWith("/v1/packages/", StringComparison.OrdinalIgnoreCase)
                => new Uri("https://" + Host + path),
            "piston-meta.mojang.com" when path.Equals("/mc/game/version_manifest_v2.json", StringComparison.OrdinalIgnoreCase)
                => ManifestMirror,
            "piston-data.mojang.com" when path.StartsWith("/v1/objects/", StringComparison.OrdinalIgnoreCase)
                => new Uri("https://" + Host + path),
            "libraries.minecraft.net"
                => new Uri("https://" + Host + "/libraries" + path),
            "resources.download.minecraft.net"
                => new Uri("https://" + Host + "/assets" + path),
            _ => null
        };
    }

    /// <summary>Кандидаты для загрузки: официальный URL + зеркало (если есть).</summary>
    public static IReadOnlyList<Uri> Candidates(Uri original)
    {
        var mirror = ToMirror(original);
        return mirror is null || mirror.Equals(original)
            ? [original]
            : [original, mirror];
    }
}
