using System.Globalization;
using EHOT.Launcher.Core.Achievements;
using EHOT.Launcher.UI.Services;

namespace EHOT.Launcher.UI.ViewModels;

/// <summary>Карточка достижения на странице профиля (своя или друга).</summary>
public sealed record EhotAchievementRow(
    string Id,
    string Title,
    string Description,
    string Icon,
    bool IsUnlocked,
    string UnlockedLabel);

public static class AchievementRows
{
    private static readonly CultureInfo Russian = new("ru-RU");

    /// <summary>Полный каталог с отметками: открытые — с датой, закрытые — приглушённые.</summary>
    public static IReadOnlyList<EhotAchievementRow> Build(AchievementSnapshot snapshot)
    {
        return AchievementCatalog.All
            .Select(definition =>
            {
                var unlocked = snapshot.UnlockedIds.Contains(definition.Id);
                return new EhotAchievementRow(
                    definition.Id,
                    definition.Title,
                    definition.Description,
                    definition.Icon,
                    unlocked,
                    unlocked ? FormatDate(snapshot.UnlockedAt.GetValueOrDefault(definition.Id)) : "Не открыто");
            })
            .ToArray();
    }

    private static string FormatDate(DateTimeOffset? date)
        => date is { } value && value != DateTimeOffset.MinValue
            ? $"Открыто {value.ToLocalTime().ToString("d MMMM yyyy", Russian)}"
            : "Открыто";
}
