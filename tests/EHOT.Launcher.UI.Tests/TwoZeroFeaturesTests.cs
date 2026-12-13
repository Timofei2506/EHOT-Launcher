using EHOT.Launcher.Core.Platform;
using EHOT.Launcher.UI.Services;
using Xunit;

namespace EHOT.Launcher.UI.Tests;

/// <summary>Фичи 2.0: окно-компаньон, оффлайн-режим и хранилище.</summary>
public class TwoZeroFeaturesTests
{
    // --- Окно-компаньон: чистая логика стадий --------------------------------

    [Fact]
    public void Companion_ClassifyLine_DetectsInGameMarkers()
    {
        Assert.Equal(CompanionStage.InGame, GameCompanionService.ClassifyLine("[Client thread/INFO]: Sound engine started"));
        Assert.Equal(CompanionStage.InGame, GameCompanionService.ClassifyLine("OpenAL initialized."));
        Assert.Equal(CompanionStage.Starting, GameCompanionService.ClassifyLine("Loading assets..."));
        Assert.Equal(CompanionStage.Starting, GameCompanionService.ClassifyLine(string.Empty));
    }

    [Fact]
    public void Companion_Tips_NonEmptyAndRotatable()
    {
        Assert.True(GameCompanionService.Tips.Length >= 5);
        Assert.All(GameCompanionService.Tips, tip => Assert.False(string.IsNullOrWhiteSpace(tip)));
    }

    // --- Оффлайн-режим -------------------------------------------------------

    [Fact]
    public async Task OfflineState_FlipsOnProbeResults()
    {
        var ct = TestContext.Current.CancellationToken;
        var online = false;
        var changes = 0;
        var state = new OfflineState(new FriendsAndRoomsTests.NullLogService(), _ => Task.FromResult(online));
        state.Changed += () => changes++;

        Assert.False(state.IsOffline);

        await state.ProbeAsync(ct);
        Assert.True(state.IsOffline);
        Assert.Equal(1, changes);

        // Повторный тот же результат не спамит событиями.
        await state.ProbeAsync(ct);
        Assert.Equal(1, changes);

        online = true;
        await state.ProbeAsync(ct);
        Assert.False(state.IsOffline);
        Assert.Equal(2, changes);
    }

    // --- Хранилище -----------------------------------------------------------

    [Fact]
    public async Task Storage_ScanCleanAndFormat()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), "ehot-storage-test-" + Guid.NewGuid().ToString("N"));
        var cache = Path.Combine(root, "cache");
        var logs = Path.Combine(root, "logs");
        Directory.CreateDirectory(cache);
        Directory.CreateDirectory(logs);
        await File.WriteAllBytesAsync(Path.Combine(cache, "a.bin"), new byte[2048], ct);
        await File.WriteAllBytesAsync(Path.Combine(logs, "old.log"), new byte[1024], ct);

        var storage = new StorageService(new TempAppPaths(root));

        var rows = await storage.ScanAsync(ct);
        var cacheRow = rows.Single(r => r.Key == "cache");
        Assert.Equal(2048, cacheRow.SizeBytes);
        Assert.True(cacheRow.Cleanable);
        Assert.False(rows.Single(r => r.Key == "game").Cleanable);

        var freed = await storage.CleanAsync("cache", ct);
        Assert.Equal(2048, freed);
        Assert.Empty(Directory.GetFiles(cache));

        // Нечистимые категории не чистятся.
        Assert.Equal(0, await storage.CleanAsync("game", ct));
        Assert.Single(Directory.GetFiles(logs)); // логи untouched

        Assert.Equal("2 КБ", StorageService.Format(2048));
        Assert.Equal("0 Б", StorageService.Format(0));

        Directory.Delete(root, recursive: true);
    }

    /// <summary>Минимальные пути поверх временной папки теста.</summary>
    private sealed class TempAppPaths(string root) : IAppPaths
    {
        private readonly string _osName = "TestOS";
        private readonly string _osVersion = "1.0";
        private readonly string _arch = "x64";
        private readonly string _runtime = "10.0";
        private readonly string _rid = "test-x64";

        public string AppDataDirectory => root;
        public string CacheDirectory => Path.Combine(root, "cache");
        public string LogsDirectory => Path.Combine(root, "logs");
        public string DefaultMinecraftDirectory => Path.Combine(root, "game");
        public string ProfilesDirectory => Path.Combine(root, "profiles");
        public string DefaultDownloadsDirectory => Path.Combine(root, "downloads");
        public string DatabasePath => Path.Combine(root, "db.sqlite");
        public string OsName => _osName;
        public string OsVersion => _osVersion;
        public string Architecture => _arch;
        public string RuntimeVersion => _runtime;
        public string RuntimeIdentifier => _rid;

        public void EnsureCreated() => Directory.CreateDirectory(root);
    }
}
