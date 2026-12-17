using EHOT.Launcher.Core.Achievements;
using Xunit;

namespace EHOT.Launcher.Tests.Core;

public sealed class AchievementCatalogTests
{
    [Fact]
    public void Catalog_HasUniqueNonEmptyEntries()
    {
        Assert.NotEmpty(AchievementCatalog.All);
        Assert.Equal(AchievementCatalog.All.Count, AchievementCatalog.All.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.All(AchievementCatalog.All, item =>
        {
            Assert.StartsWith("minecraft:", item.Id, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(item.Title));
            Assert.False(string.IsNullOrWhiteSpace(item.Description));
            Assert.False(string.IsNullOrWhiteSpace(item.Icon));
            Assert.False(string.IsNullOrWhiteSpace(item.Group));
        });
    }

    [Fact]
    public void Normalize_FiltersUnknownIdsAndKeepsCatalogOrder()
    {
        var normalized = AchievementCatalog.Normalize(
        [
            "mod:something/else",
            "minecraft:end/elytra",
            "minecraft:story/mine_stone",
            "minecraft:story/mine_stone"
        ]);

        Assert.Equal(["minecraft:story/mine_stone", "minecraft:end/elytra"], normalized);
        Assert.True(AchievementCatalog.IsKnown("minecraft:story/mine_stone"));
        Assert.False(AchievementCatalog.IsKnown("mod:something/else"));
        Assert.Null(AchievementCatalog.Find("mod:something/else"));
        Assert.Equal("Алмазы!", AchievementCatalog.Find("minecraft:story/mine_diamond")?.Title);
    }
}
