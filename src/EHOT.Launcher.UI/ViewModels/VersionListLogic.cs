using System.Globalization;

namespace EHOT.Launcher.UI.ViewModels;

/// <summary>
/// Чистая логика списка версий для главного экрана: группировка по линейке («1.21», «26»),
/// снапшоты отдельной группой, фильтрация и поиск. Отдельно от ViewModel ради тестов.
/// </summary>
public static class VersionListLogic
{
    /// <summary>Релизная линейка версии («1.21.4» → «1.21», «26.1.2» → «26.1», «25w45a» → null — это снапшот).</summary>
    public static string? GroupKey(string versionId)
    {
        if (string.IsNullOrWhiteSpace(versionId) || versionId[0] == '\0')
        {
            return null;
        }

        if (IsSnapshot(versionId))
        {
            return null;
        }

        // Отрезаем суффиксы вида -pre1 / -rc2.
        var core = versionId.Split('-', StringSplitOptions.RemoveEmptyEntries)[0];
        var parts = core.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 3 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
            && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            return parts[0] + "." + parts[1];
        }

        return core;
    }

    public static string GroupTitle(string? groupKey)
        => groupKey is null ? "Снапшоты" : $"Minecraft {groupKey}";

    /// <summary>Снапшот — это «YYwnn…» (25w45a) или type из манифеста; здесь разбираем именно id.</summary>
    public static bool IsSnapshot(string versionId)
    {
        if (versionId.Length >= 4 && versionId[2] == 'w'
            && char.IsDigit(versionId[0]) && char.IsDigit(versionId[1])
            && char.IsDigit(versionId[3]))
        {
            return true;
        }

        return versionId.StartsWith("rd-", StringComparison.OrdinalIgnoreCase)
               || versionId.StartsWith("inf-", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Поиск: «1.21» найдёт всю линейку, «4» — все версии с четвёркой в названии.</summary>
    public static bool Matches(string versionId, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        return versionId.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Сравнение групп: чем новее линейка, тем раньше. Снапшоты — в конец. Числовое.</summary>
    public static int CompareGroupKeys(string? left, string? right)
    {
        if (left is null && right is null) return 0;
        if (left is null) return 1;
        if (right is null) return -1;

        var l = NumericParts(left);
        var r = NumericParts(right);
        for (var i = 0; i < Math.Max(l.Count, r.Count); i++)
        {
            var a = i < l.Count ? l[i] : 0;
            var b = i < r.Count ? r[i] : 0;
            if (a != b)
            {
                return b.CompareTo(a); // по убыванию
            }
        }

        return string.Compare(right, left, StringComparison.Ordinal);
    }

    /// <summary>Версия не ниже (major, minor, patch). Снапшоты и неизвестные схемы считаем «новыми» — оптимизация там не ломается.</summary>
    public static bool IsAtLeast(string versionId, int major, int minor, int patch)
    {
        if (IsSnapshot(versionId))
        {
            return true;
        }

        var core = versionId.Split('-', StringSplitOptions.RemoveEmptyEntries)[0];
        var p = core.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length < 2
            || !int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var mj)
            || !int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var mn))
        {
            return true; // неизвестная схема (например, будущие 26.x) — считаем новой
        }

        if (mj != major)
        {
            return mj > major;
        }

        if (mn != minor)
        {
            return mn > minor;
        }

        var pt = p.Length > 2 && int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) ? x : 0;
        return pt >= patch;
    }

    private static List<int> NumericParts(string key)
    {
        var parts = new List<int>();
        foreach (var chunk in key.Split('.'))
        {
            parts.Add(int.TryParse(chunk, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0);
        }

        return parts;
    }
}
