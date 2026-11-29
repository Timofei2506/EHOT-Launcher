using System.Text.Json;
using EHOT.Launcher.Core.Downloads;
using EHOT.Launcher.Game.Install;
using EHOT.Launcher.Game.Minecraft;
using EHOT.Launcher.Core.Models;
using Xunit;

namespace EHOT.Launcher.Tests.Game;

/// <summary>
/// Регресс-тесты на «лаунчер перекачивает всё при каждом запуске» (Кент, macOS) и
/// на «баннер обновления висит вечно» (апхост без версии).
/// </summary>
public sealed class LoaderFastPathTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ehot-fastpath-" + Guid.NewGuid().ToString("N"));

    public LoaderFastPathTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* тестовый мусор */ }
    }

    private string CreateLoaderInstall(string versionId, string minecraftVersion, params (string name, string baseUrl)[] libraries)
    {
        var versionsDir = Path.Combine(_root, "versions");
        var loaderDir = Path.Combine(versionsDir, versionId);
        Directory.CreateDirectory(loaderDir);

        var libs = libraries.Select(l => new Dictionary<string, object?>
        {
            ["name"] = l.name,
            ["url"] = l.baseUrl
        }).ToList();

        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["id"] = versionId,
            ["inheritsFrom"] = minecraftVersion,
            ["libraries"] = libs
        });
        File.WriteAllText(Path.Combine(loaderDir, versionId + ".json"), json);

        var librariesDir = Path.Combine(_root, "libraries");
        foreach (var (name, _) in libraries)
        {
            var coordinate = MavenCoordinate.Parse(name);
            var target = Path.Combine(librariesDir, coordinate.ToPath().Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, [0x01, 0x02]);
        }

        return versionId;
    }

    [Fact]
    public void FindInstalledLoaderVersionId_ReturnsNull_WhenNothingInstalled()
    {
        Assert.Null(LoaderInstaller.FindInstalledLoaderVersionId(_root, "1.21.4", LoaderKind.Fabric, null));
    }

    [Fact]
    public void FindInstalledLoaderVersionId_FindsInstalledFabric()
    {
        CreateLoaderInstall("fabric-loader-0.18.2-1.21.4", "1.21.4",
            ("net.fabricmc:fabric-loader:0.18.2", "https://maven.fabricmc.net/"),
            ("org.ow2.asm:asm:9.7.1", "https://maven.fabricmc.net/"));

        var found = LoaderInstaller.FindInstalledLoaderVersionId(_root, "1.21.4", LoaderKind.Fabric, null);

        Assert.Equal("fabric-loader-0.18.2-1.21.4", found);
    }

    [Fact]
    public void FindInstalledLoaderVersionId_DoesNotMatchOtherMinecraft()
    {
        CreateLoaderInstall("fabric-loader-0.18.2-1.21.4", "1.21.4",
            ("net.fabricmc:fabric-loader:0.18.2", "https://maven.fabricmc.net/"));

        // Для другой версии MC тот же лоадер «не найден» — поставит под неё.
        Assert.Null(LoaderInstaller.FindInstalledLoaderVersionId(_root, "1.21.1", LoaderKind.Fabric, null));
    }

    [Fact]
    public void FindInstalledLoaderVersionId_FailsWhenLibraryIsMissing()
    {
        CreateLoaderInstall("fabric-loader-0.18.2-1.21.4", "1.21.4",
            ("net.fabricmc:fabric-loader:0.18.2", "https://maven.fabricmc.net/"),
            ("org.ow2.asm:asm:9.7.1", "https://maven.fabricmc.net/"));

        var missing = Path.Combine(_root, "libraries", "org", "ow2", "asm", "asm", "9.7.1", "asm-9.7.1.jar");
        File.Delete(missing);

        Assert.Null(LoaderInstaller.FindInstalledLoaderVersionId(_root, "1.21.4", LoaderKind.Fabric, null));
    }

    [Fact]
    public async Task VerifyFileIfPossibleAsync_Hashless_AcceptsExistingNonEmptyFile()
    {
        var target = Path.Combine(_root, "loaderlib.jar");
        await File.WriteAllBytesAsync(target, [0x01, 0x02, 0x03], TestContext.Current.CancellationToken);

        var request = new DownloadRequest { Id = "lib-x", Url = new Uri("https://example.invalid/x.jar"), DestinationPath = target };

        Assert.True(await DownloadManager.VerifyFileIfPossibleAsync(target, request, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task VerifyFileIfPossibleAsync_Hashless_RejectsMissingOrEmptyFile()
    {
        var target = Path.Combine(_root, "loaderlib.jar");
        var request = new DownloadRequest { Id = "lib-x", Url = new Uri("https://example.invalid/x.jar"), DestinationPath = target };

        Assert.False(await DownloadManager.VerifyFileIfPossibleAsync(target, request, TestContext.Current.CancellationToken));

        await File.WriteAllBytesAsync(target, [], TestContext.Current.CancellationToken);
        Assert.False(await DownloadManager.VerifyFileIfPossibleAsync(target, request, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task VerifyFileIfPossibleAsync_Hashless_HonorsExpectedSize()
    {
        var target = Path.Combine(_root, "loaderlib.jar");
        await File.WriteAllBytesAsync(target, [0x01, 0x02, 0x03], TestContext.Current.CancellationToken);

        var ok = new DownloadRequest { Id = "lib-x", Url = new Uri("https://example.invalid/x.jar"), DestinationPath = target, ExpectedSize = 3 };
        var wrong = ok with { ExpectedSize = 4 };

        Assert.True(await DownloadManager.VerifyFileIfPossibleAsync(target, ok, TestContext.Current.CancellationToken));
        Assert.False(await DownloadManager.VerifyFileIfPossibleAsync(target, wrong, TestContext.Current.CancellationToken));
    }
}
