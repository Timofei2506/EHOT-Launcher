using EHOT.Launcher.Content.Install;
using EHOT.Launcher.Content.Models;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Models;
using EHOT.Launcher.Core.Results;
using EHOT.Launcher.Storage;
using Xunit;

namespace EHOT.Launcher.Tests.Content;

/// <summary>Автообновление модов: обновляет только modrinth-моды, пропускает ручные, не падает на сетевых ошибках.</summary>
public sealed class ModAutoUpdateServiceTests
{
    [Fact]
    public async Task UpdateAll_UpdatesModrinthMod_RemovesOldRecord()
    {
        var old = new InstalledContent
        {
            Id = "old-1", ProfileId = "p1", Type = ContentType.Mod, ProviderId = "modrinth",
            ProjectId = "sodium", VersionId = "v-old", ProjectTitle = "Sodium",
            FileName = "sodium-old.jar", RelativePath = "mods/sodium-old.jar", Enabled = true
        };
        var repo = new FakeRepository(old);
        var provider = new FakeProvider("v-new", "0.6.13");
        var content = new FakeContentInstallService();
        var sut = new ModAutoUpdateService(repo, new FakeRegistry(provider), content, new NullLog());

        var result = await sut.UpdateAllAsync("p1", "/tmp/mc", "1.21.4", LoaderKind.Fabric, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Value!.Updated);
        Assert.Equal("Sodium", Assert.Single(result.Value.UpdatedTitles));
        Assert.Equal(["v-new"], content.InstalledVersionIds);
        Assert.Equal(["old-1"], content.RemovedIds); // старый файл+запись удалены через RemoveAsync
    }

    [Fact]
    public async Task UpdateAll_SameVersionAvailable_LeavesEverythingAlone()
    {
        var current = new InstalledContent
        {
            Id = "cur-1", ProfileId = "p1", Type = ContentType.Mod, ProviderId = "modrinth",
            ProjectId = "lithium", VersionId = "v-same", ProjectTitle = "Lithium",
            FileName = "lithium.jar", RelativePath = "mods/lithium.jar", Enabled = true
        };
        var sut = new ModAutoUpdateService(
            new FakeRepository(current),
            new FakeRegistry(new FakeProvider("v-same", "0.12")),
            new FakeContentInstallService(),
            new NullLog());

        var result = await sut.UpdateAllAsync("p1", "/tmp/mc", "1.21.4", LoaderKind.Fabric, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.Value!.Updated);
    }

    [Fact]
    public async Task UpdateAll_ManualModsAndVanillaLoader_AreIgnored()
    {
        var manual = new InstalledContent
        {
            Id = "man-1", ProfileId = "p1", Type = ContentType.Mod, ProviderId = "manual",
            ProjectId = "x", VersionId = "y", ProjectTitle = "HandPlaced",
            FileName = "x.jar", RelativePath = "mods/x.jar", Enabled = true
        };
        var sut = new ModAutoUpdateService(
            new FakeRepository(manual),
            new FakeRegistry(new FakeProvider("v-new", "1.0")),
            new FakeContentInstallService(),
            new NullLog());

        var modded = await sut.UpdateAllAsync("p1", "/tmp/mc", "1.21.4", LoaderKind.Fabric, TestContext.Current.CancellationToken);
        var vanilla = await sut.UpdateAllAsync("p1", "/tmp/mc", "1.21.4", LoaderKind.Vanilla, TestContext.Current.CancellationToken);

        Assert.Equal(0, modded.Value!.Updated);
        Assert.Equal(0, vanilla.Value!.Updated);
    }

    [Fact]
    public async Task UpdateAll_ProviderFailure_DoesNotThrow()
    {
        var mod = new InstalledContent
        {
            Id = "m1", ProfileId = "p1", Type = ContentType.Mod, ProviderId = "modrinth",
            ProjectId = "boom", VersionId = "v1", ProjectTitle = "Boom",
            FileName = "boom.jar", RelativePath = "mods/boom.jar", Enabled = true
        };
        var sut = new ModAutoUpdateService(
            new FakeRepository(mod),
            new FakeRegistry(new ThrowingProvider()),
            new FakeContentInstallService(),
            new NullLog());

        var result = await sut.UpdateAllAsync("p1", "/tmp/mc", "1.21.4", LoaderKind.Fabric, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Value!.Updated);
    }

    [Fact]
    public async Task UpdateAll_SlowProvider_StopsAfterBudget_WithoutBreakingLaunch()
    {
        var mod = new InstalledContent
        {
            Id = "slow-1", ProfileId = "p1", Type = ContentType.Mod, ProviderId = "modrinth",
            ProjectId = "slow", VersionId = "v1", ProjectTitle = "SlowMod",
            FileName = "slow.jar", RelativePath = "mods/slow.jar", Enabled = true
        };
        var sut = new ModAutoUpdateService(
            new FakeRepository(mod),
            new FakeRegistry(new SlowProvider()),
            new FakeContentInstallService(),
            new NullLog())
        {
            UpdateCheckBudget = TimeSpan.FromMilliseconds(100)
        };

        var result = await sut.UpdateAllAsync("p1", "/tmp/mc", "1.21.4", LoaderKind.Fabric, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Value!.Updated);
        Assert.Contains(result.Value.Messages, m => m.Contains("слишком долго", StringComparison.Ordinal));
    }

    // ── fakes ──

    private sealed class FakeRepository(params InstalledContent[] items) : IInstalledContentRepository
    {
        public Task<IReadOnlyList<InstalledContent>> GetForProfileAsync(string profileId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<InstalledContent>>(items.ToList());

        public Task SaveAsync(InstalledContent content, CancellationToken ct = default) => Task.CompletedTask;

        public Task DeleteAsync(string id, CancellationToken ct = default) => Task.CompletedTask;

        public Task SetEnabledAsync(string id, bool enabled, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeProvider(string versionId, string versionNumber) : IContentProvider
    {
        public string Id => "modrinth";
        public string DisplayName => "Modrinth";
        public bool IsAvailable => true;
        public string? UnavailableReason => null;
        public ContentType[] SupportedTypes => [ContentType.Mod];

        public Task<ContentSearchPage> SearchAsync(ContentSearchQuery query, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<ContentProject?> GetProjectAsync(string idOrSlug, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<ContentVersion>> GetVersionsAsync(string projectId, string? minecraftVersion = null, LoaderKind? loader = null, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ContentVersion>>(
            [
                new ContentVersion
                {
                    ProviderId = "modrinth", Id = versionId, ProjectId = projectId, ProjectTitle = projectId,
                    Name = versionNumber, VersionNumber = versionNumber,
                    GameVersions = [minecraftVersion ?? "1.21.4"], Loaders = [loader?.ToString().ToLowerInvariant() ?? "fabric"],
                    Type = ContentType.Mod, PublishedAt = DateTimeOffset.UtcNow,
                    Files = [new ContentFile { Url = "https://example.invalid/m.jar", FileName = "m.jar", Primary = true, Size = 10 }]
                }
            ]);

        public Task<ContentVersion?> GetVersionAsync(string versionIdArg, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class ThrowingProvider : IContentProvider
    {
        public string Id => "modrinth";
        public string DisplayName => "Modrinth";
        public bool IsAvailable => true;
        public string? UnavailableReason => null;
        public ContentType[] SupportedTypes => [ContentType.Mod];

        public Task<ContentSearchPage> SearchAsync(ContentSearchQuery query, CancellationToken ct = default) => throw new HttpRequestException("boom");
        public Task<ContentProject?> GetProjectAsync(string idOrSlug, CancellationToken ct = default) => throw new HttpRequestException("boom");
        public Task<IReadOnlyList<ContentVersion>> GetVersionsAsync(string projectId, string? minecraftVersion = null, LoaderKind? loader = null, CancellationToken ct = default)
            => throw new HttpRequestException("boom");
        public Task<ContentVersion?> GetVersionAsync(string versionId, CancellationToken ct = default) => throw new HttpRequestException("boom");
    }

    /// <summary>Провайдер, который никогда не отвечает: имитирует зависший запрос Modrinth.</summary>
    private sealed class SlowProvider : IContentProvider
    {
        public string Id => "modrinth";
        public string DisplayName => "Modrinth";
        public bool IsAvailable => true;
        public string? UnavailableReason => null;
        public ContentType[] SupportedTypes => [ContentType.Mod];

        public Task<ContentSearchPage> SearchAsync(ContentSearchQuery query, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ContentProject?> GetProjectAsync(string idOrSlug, CancellationToken ct = default) => throw new NotSupportedException();

        public async Task<IReadOnlyList<ContentVersion>> GetVersionsAsync(string projectId, string? minecraftVersion = null, LoaderKind? loader = null, CancellationToken ct = default)
        {
            await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            return [];
        }

        public Task<ContentVersion?> GetVersionAsync(string versionId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class FakeRegistry(IContentProvider primary) : IContentProviderRegistry
    {
        public IReadOnlyList<IContentProvider> Providers { get; } = [primary];
        public IContentProvider Primary => primary;
        public IContentProvider? Get(string id) => string.Equals(id, primary.Id, StringComparison.OrdinalIgnoreCase) ? primary : null;
    }

    private sealed class FakeContentInstallService : IContentInstallService
    {
        public List<string> InstalledVersionIds { get; } = [];
        public List<string> RemovedIds { get; } = [];

        public Task<OperationResult<ContentInstallOutcome>> InstallAsync(ContentVersion version, ContentType type, string instanceDirectory, string profileId, bool resolveDependencies = true, IProgress<ContentInstallProgress>? progress = null, CancellationToken ct = default)
        {
            InstalledVersionIds.Add(version.Id);
            return Task.FromResult(OperationResult<ContentInstallOutcome>.Ok(new ContentInstallOutcome(1, 0, [])));
        }

        public Task<OperationResult> RemoveAsync(InstalledContent content, string instanceDirectory, CancellationToken ct = default)
        {
            RemovedIds.Add(content.Id);
            return Task.FromResult(OperationResult.Ok());
        }

        public Task<OperationResult> SetEnabledAsync(InstalledContent content, string instanceDirectory, bool enabled, CancellationToken ct = default)
            => Task.FromResult(OperationResult.Ok());

        public IReadOnlyList<(string ProjectId, string VersionId)> CheckForUpdates(IEnumerable<InstalledContent> installed, IEnumerable<ContentVersion> latest)
            => [];
    }

    private sealed class NullLog : ILogService
    {
        public IReadOnlyList<LogEntry> Recent { get; } = new List<LogEntry>();
        public event Action<LogEntry>? EntryAdded { add { } remove { } }
        public string CurrentLogFile => Path.Combine(Path.GetTempPath(), "ehot-test.log");
        public void Write(LogLevel2 level, string category, string message, Exception? ex = null) { }
        public void Info(string category, string message) { }
        public void Warn(string category, string message, Exception? ex = null) { }
        public void Error(string category, string message, Exception? ex = null) { }
        public Task FlushAsync() => Task.CompletedTask;
    }
}
