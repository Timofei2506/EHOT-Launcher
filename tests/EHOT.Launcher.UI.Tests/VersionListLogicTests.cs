using EHOT.Launcher.UI.ViewModels;
using Xunit;

namespace EHOT.Launcher.UI.Tests;

/// <summary>Чистая логика нового списка версий: линейки, снапшоты, поиск, порог оптимизации.</summary>
public sealed class VersionListLogicTests
{
    [Theory]
    [InlineData("1.21.4", "1.21")]
    [InlineData("1.20.1", "1.20")]
    [InlineData("1.21.4-pre3", "1.21")]
    [InlineData("26.1.2", "26.1")]
    [InlineData("25w45a", null)]
    [InlineData("26w14a", null)]
    public void GroupKey_SplitsByLine(string id, string? expected)
        => Assert.Equal(expected, VersionListLogic.GroupKey(id));

    [Theory]
    [InlineData("25w45a", true)]
    [InlineData("26w14a", true)]
    [InlineData("1.21.4", false)]
    [InlineData("26.1", false)]
    public void IsSnapshot_DetectsSnapshotIds(string id, bool expected)
        => Assert.Equal(expected, VersionListLogic.IsSnapshot(id));

    [Theory]
    [InlineData("1.21.4", "1.2", true)]
    [InlineData("1.21.4", "1.21", true)]
    [InlineData("1.21.4", "4", true)]
    [InlineData("1.21.4", "1.22", false)]
    [InlineData("1.21.4", "", true)]
    public void Matches_SubstringSearch(string id, string query, bool expected)
        => Assert.Equal(expected, VersionListLogic.Matches(id, query));

    [Fact]
    public void CompareGroupKeys_NewestFirst_SnapshotsLast()
    {
        var keys = new string?[] { "1.20", "26.1", null, "1.21", "1.7" };
        var ordered = keys.OrderBy(k => k, Comparer<string?>.Create(VersionListLogic.CompareGroupKeys)).ToList();
        Assert.Equal(["26.1", "1.21", "1.20", "1.7", null], ordered);
    }

    [Theory]
    [InlineData("1.20.1", true)]
    [InlineData("1.20.4", true)]
    [InlineData("1.21.4", true)]
    [InlineData("26.1", true)]
    [InlineData("25w45a", true)]
    [InlineData("1.20.0", false)]
    [InlineData("1.19.4", false)]
    [InlineData("1.16.5", false)]
    public void IsAtLeast_OptimizationFloor(string id, bool expected)
        => Assert.Equal(expected, VersionListLogic.IsAtLeast(id, 1, 20, 1));

    [Fact]
    public void GroupTitle_NamesLinesAndSnapshots()
    {
        Assert.Equal("Minecraft 1.21", VersionListLogic.GroupTitle("1.21"));
        Assert.Equal("Снапшоты", VersionListLogic.GroupTitle(null));
    }
}
