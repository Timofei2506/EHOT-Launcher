using EHOT.Launcher.Game.Install;
using Xunit;

namespace EHOT.Launcher.Tests.Game;

/// <summary>Быстрый скан versions/ — метка «скачана» в списке версий главного экрана.</summary>
public sealed class InstalledVersionsScanTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ehot-scan-" + Path.GetRandomFileName());

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Scan_FindsOnlyCompleteVersions()
    {
        MakeVersion("1.21.4", withJar: true);
        MakeVersion("1.20.1", withJar: true);
        MakeVersion("26.1", withJar: true);
        MakeVersion("1.19.2", withJar: false);          // есть json, нет jar — не считается
        Directory.CreateDirectory(Path.Combine(_root, "versions", "empty-stub")); // совсем пусто
        MakeVersion("fabric-loader-0.16-1.21.4", withJar: true); // лоадер тоже виден

        var installed = GameInstaller.ScanInstalledVersionIds(_root);

        Assert.Contains("1.21.4", installed);
        Assert.Contains("1.20.1", installed);
        Assert.Contains("26.1", installed);
        Assert.Contains("fabric-loader-0.16-1.21.4", installed);
        Assert.DoesNotContain("1.19.2", installed);
        Assert.DoesNotContain("empty-stub", installed);
        Assert.Equal(4, installed.Count);
    }

    [Fact]
    public void Scan_MissingRoot_ReturnsEmpty()
        => Assert.Empty(GameInstaller.ScanInstalledVersionIds(Path.Combine(_root, "nope")));

    private void MakeVersion(string id, bool withJar)
    {
        var dir = Path.Combine(_root, "versions", id);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, id + ".json"), "{}");
        if (withJar)
        {
            File.WriteAllText(Path.Combine(dir, id + ".jar"), "jar");
        }
    }
}
