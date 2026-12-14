using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace EHOT.Launcher.Auth;

/// <summary>
/// Валидация/нормализация адреса игровой комнаты: host[:port],
/// где host — домен или IPv4-подобный набор меток (A-Za-z0-9, дефис, точки).
/// Используется и при публикации комнаты (до сетевого запроса), и в тестах.
/// </summary>
public static partial class RoomAddress
{
    /// <summary>Пример правильного адреса — показываем в плейсхолдерах и подсказках.</summary>
    public const string Example = "имя.gl.joinmc.link:25565";

    /// <summary>
    /// Возвращает адрес без окружающих пробелов (именно как его нужно передавать в игру)
    /// или null, если строка не является корректным host[:port].
    /// Порт по умолчанию (не указан) считается 25565 — как в Minecraft.
    /// </summary>
    public static string? Normalize(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var s = value.Trim();
        if (s.Length == 0 || s.Length > 255)
        {
            return null;
        }

        var host = s;
        var colon = s.LastIndexOf(':');
        if (colon >= 0)
        {
            if (s.IndexOf(':') != colon)
            {
                return null; // IPv6 не поддерживаем: "host:port" только один раз с ':'
            }

            host = s[..colon];
            var portText = s[(colon + 1)..];
            if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                || port < 1 || port > 65535)
            {
                return null;
            }
        }

        if (host.Length == 0)
        {
            return null;
        }

        foreach (var label in host.Split('.'))
        {
            if (label.Length == 0 || label.Length > 63 || !LabelRegex.IsMatch(label))
            {
                return null;
            }
        }

        return s;
    }

    /// <summary>IPv4-адрес локальной сети: не является публичным интернет-адресом.</summary>
    public static bool IsLocalOnly(string? value)
    {
        var normalized = Normalize(value);
        if (normalized is null) return false;
        var host = normalized.Split(':')[0];
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (!IPAddress.TryParse(host, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || b[0] == 127 || (b[0] == 192 && b[1] == 168)
            || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 169 && b[1] == 254);
    }

    [GeneratedRegex("^[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?$", RegexOptions.Compiled)]
    private static partial Regex LabelRegex { get; }
}
