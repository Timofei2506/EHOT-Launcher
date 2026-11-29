using System.Text;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Models;
using EHOT.Launcher.Core.Platform;
using EHOT.Launcher.Game.Profiles;
using EHOT.Launcher.Storage;
using Xunit;

namespace EHOT.Launcher.Tests.Game;

/// <summary>
/// Авто-переезд старой структуры («instances\instances\&lt;профиль&gt;») на новую
/// (game\ / profiles\ / logs\). Именно здесь держится обещание «ничего не теряется».
/// </summary>
public sealed class DataLayoutMigratorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ehot-mig-" + Guid.NewGuid().ToString("N")[..8]);

    public DataLayoutMigratorTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task DefaultLayout_MigratesSharedFilesAndProfiles_AndDeduplicates()
    {
        var legacy = Path.Combine(_root, "instances");
        var nested = Path.Combine(legacy, "instances", "Prof-aaaaaaaaaaaa");
        WriteFile(Path.Combine(legacy, "versions", "1.21.11", "1.21.11.jar"), "client-jar");
        WriteFile(Path.Combine(legacy, "versions", "1.21.11", "1.21.11.json"), "{}");
        WriteFile(Path.Combine(legacy, "libraries", "com", "lib.jar"), "lib-bytes");
        WriteFile(Path.Combine(legacy, "assets", "objects", "ab", "hash"), "asset");
        // профиль: cwd-папка game\ с пользовательскими данными
        WriteFile(Path.Combine(nested, "game", "saves", "world", "level.dat"), "level");
        WriteFile(Path.Combine(nested, "game", "options.txt"), "lang:ru_ru\n");
        WriteFile(Path.Combine(nested, "game", "mods", "sodium.jar"), "sodium");
        // дубли общей установки (жёсткие ссылки/копии) — должны удалиться
        WriteFile(Path.Combine(nested, "versions", "1.21.11", "1.21.11.jar"), "client-jar");
        WriteFile(Path.Combine(nested, "libraries", "com", "lib.jar"), "lib-bytes");
        // лог запуска
        WriteFile(Path.Combine(nested, "logs", "launch-20261129-163047.log"), "log");
        // пустые заглушки наверху профиля
        Directory.CreateDirectory(Path.Combine(nested, "saves"));
        Directory.CreateDirectory(Path.Combine(nested, "shaderpacks"));

        var db = new MemoryProfiles();
        db.Seed(new GameProfile
        {
            Id = "Prof-aaaaaaaaaaaa",
            Name = "Тест",
            MinecraftVersion = "1.21.11",
            Loader = LoaderKind.Vanilla,
            InstanceDirectory = nested,
            AllocatedMemoryMb = 4096
        });

        var paths = new TempAppPaths(_root);
        var result = await DataLayoutMigrator.RunAsync(paths, new MemorySettings(null), db, new NullLog(), TestContext.Current.CancellationToken);

        Assert.True(result.Ran);
        Assert.Equal(0, result.Errors);

        // общие файлы переехали
        Assert.True(File.Exists(Path.Combine(paths.DefaultMinecraftDirectory, "versions", "1.21.11", "1.21.11.jar")));
        Assert.True(File.Exists(Path.Combine(paths.DefaultMinecraftDirectory, "libraries", "com", "lib.jar")));
        Assert.True(File.Exists(Path.Combine(paths.DefaultMinecraftDirectory, "assets", "objects", "ab", "hash")));

        // профиль переехал, пользовательские данные на месте
        var profileDir = Path.Combine(paths.ProfilesDirectory, "Prof-aaaaaaaaaaaa");
        Assert.True(File.Exists(Path.Combine(profileDir, "saves", "world", "level.dat")));
        Assert.True(File.Exists(Path.Combine(profileDir, "options.txt")));
        Assert.True(File.Exists(Path.Combine(profileDir, "mods", "sodium.jar")));

        // дубли удалены, пустые заглушки тоже
        Assert.False(Directory.Exists(Path.Combine(profileDir, "versions")));
        Assert.False(Directory.Exists(Path.Combine(profileDir, "libraries")));
        Assert.False(Directory.Exists(Path.Combine(profileDir, "saves") + Path.DirectorySeparatorChar + "shaderpacks"));
        Assert.True(result.DuplicateFilesRemoved >= 2);

        // лог запуска — в общем logs\ с префиксом профиля
        Assert.True(File.Exists(Path.Combine(paths.LogsDirectory, "Prof-aaaaaaaaaaaa-launch-20261129-163047.log")));

        // база обновлена
        var migrated = await db.GetAsync("Prof-aaaaaaaaaaaa", TestContext.Current.CancellationToken);
        Assert.Equal(Path.GetFullPath(profileDir), Path.GetFullPath(migrated!.InstanceDirectory));

        // старый корень исчез
        Assert.False(Directory.Exists(legacy));
    }

    [Fact]
    public async Task LegacyModpackInstance_IsRecognizedAsProfile_NotAsSharedFiles()
    {
        var legacy = Path.Combine(_root, "instances");
        var pack = Path.Combine(legacy, "МояСборка-bbbbbbbbbbbb");
        WriteFile(Path.Combine(legacy, "versions", "1.20.1", "1.20.1.jar"), "vanilla");
        // импортированная сборка: полная копия игры прямо в корне legacyRoot
        WriteFile(Path.Combine(pack, "versions", "1.20.1", "1.20.1.jar"), "vanilla-copy");
        WriteFile(Path.Combine(pack, "saves", "миры", "level.dat"), "level");
        WriteFile(Path.Combine(pack, "mods", "cool-mod.jar"), "mod");

        var db = new MemoryProfiles();
        db.Seed(new GameProfile
        {
            Id = "bbbbbbbbbbbb",
            Name = "МояСборка",
            MinecraftVersion = "1.20.1",
            Loader = LoaderKind.Fabric,
            InstanceDirectory = pack,
            AllocatedMemoryMb = 4096
        });

        var paths = new TempAppPaths(_root);
        var result = await DataLayoutMigrator.RunAsync(paths, new MemorySettings(null), db, new NullLog(), TestContext.Current.CancellationToken);

        Assert.True(result.Ran);
        Assert.Equal(0, result.Errors);

        // общая часть из корня legacy ушла в game\
        Assert.True(File.Exists(Path.Combine(paths.DefaultMinecraftDirectory, "versions", "1.20.1", "1.20.1.jar")));

        // сама сборка — в profiles\
        var profileDir = Path.Combine(paths.ProfilesDirectory, "МояСборка-bbbbbbbbbbbb");
        Assert.True(File.Exists(Path.Combine(profileDir, "saves", "миры", "level.dat")));
        Assert.True(File.Exists(Path.Combine(profileDir, "mods", "cool-mod.jar")));
        // дубль versions внутри профиля удалён (общая копия в game\)
        Assert.False(Directory.Exists(Path.Combine(profileDir, "versions")));
        // неизвестные папки НЕ попали в game\
        Assert.False(Directory.Exists(Path.Combine(paths.DefaultMinecraftDirectory, "МояСборка-bbbbbbbbbbbb")));

        var migrated = await db.GetAsync("bbbbbbbbbbbb", TestContext.Current.CancellationToken);
        Assert.Equal(Path.GetFullPath(profileDir), Path.GetFullPath(migrated!.InstanceDirectory));
    }

    [Fact]
    public async Task CustomMinecraftDirectory_LeavesEverythingUntouched()
    {
        var legacy = Path.Combine(_root, "instances");
        WriteFile(Path.Combine(legacy, "versions", "1.21.11", "1.21.11.jar"), "client-jar");

        var paths = new TempAppPaths(_root);
        var result = await DataLayoutMigrator.RunAsync(
            paths, new MemorySettings(@"D:\Games\Minecraft"), new MemoryProfiles(), new NullLog(), TestContext.Current.CancellationToken);

        Assert.False(result.Ran);
        Assert.True(File.Exists(Path.Combine(legacy, "versions", "1.21.11", "1.21.11.jar")));
    }

    [Fact]
    public async Task NoLegacyDirectory_NothingToDo()
    {
        var paths = new TempAppPaths(_root);
        var result = await DataLayoutMigrator.RunAsync(paths, new MemorySettings(null), new MemoryProfiles(), new NullLog(), TestContext.Current.CancellationToken);
        Assert.False(result.Ran);
        Assert.Null(result.Note);
    }

    [Fact]
    public async Task RerunAfterPartialMigration_IsIdempotent()
    {
        var legacy = Path.Combine(_root, "instances");
        WriteFile(Path.Combine(legacy, "versions", "1.21.11", "1.21.11.json"), "{}");
        var paths = new TempAppPaths(_root);
        var first = await DataLayoutMigrator.RunAsync(paths, new MemorySettings(null), new MemoryProfiles(), new NullLog(), TestContext.Current.CancellationToken);
        var second = await DataLayoutMigrator.RunAsync(paths, new MemorySettings(null), new MemoryProfiles(), new NullLog(), TestContext.Current.CancellationToken);
        Assert.True(first.Ran);
        Assert.False(second.Ran); // legacy уже нет — перезапуск ничего не делает
        Assert.Equal(0, second.Errors);
    }

    private static void WriteFile(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, Encoding.UTF8);
    }

    private sealed class TempAppPaths : IAppPaths
    {
        private readonly string _root;

        public TempAppPaths(string root)
        {
            _root = root;
        }

        public string AppDataDirectory => _root;
        public string DatabasePath => Path.Combine(_root, "ehot.db");
        public string LogsDirectory => Path.Combine(_root, "logs");
        public string CacheDirectory => Path.Combine(_root, "cache");
        public string DefaultDownloadsDirectory => Path.Combine(_root, "downloads");
        public string DefaultMinecraftDirectory => Path.Combine(_root, "game");
        public string ProfilesDirectory => Path.Combine(_root, "profiles");

        public void EnsureCreated()
        {
            foreach (var dir in new[]
            {
                _root, LogsDirectory, CacheDirectory, DefaultMinecraftDirectory, ProfilesDirectory, DefaultDownloadsDirectory
            })
            {
                Directory.CreateDirectory(dir);
            }
        }
    }

    private sealed class MemorySettings(string? minecraftDirectory) : ISettingsRepository
    {
        public Task<LauncherSettings> LoadAsync(CancellationToken ct = default)
            => Task.FromResult(new LauncherSettings { MinecraftDirectory = minecraftDirectory });

        public Task SaveAsync(LauncherSettings settings, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class MemoryProfiles : IProfileRepository
    {
        private readonly Dictionary<string, GameProfile> _items = new(StringComparer.OrdinalIgnoreCase);

        public void Seed(GameProfile profile) => _items[profile.Id] = profile;

        public Task<IReadOnlyList<GameProfile>> GetAllAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<GameProfile>>(_items.Values.ToList());

        public Task<GameProfile?> GetAsync(string id, CancellationToken ct = default)
            => Task.FromResult(_items.GetValueOrDefault(id));

        public Task SaveAsync(GameProfile profile, CancellationToken ct = default)
        {
            _items[profile.Id] = profile;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string id, CancellationToken ct = default)
        {
            _items.Remove(id);
            return Task.CompletedTask;
        }

        public Task MarkLaunchedAsync(string id, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class NullLog : ILogService
    {
        public IReadOnlyList<LogEntry> Recent => [];

        public event Action<LogEntry>? EntryAdded { add { } remove { } }

        public void Write(LogLevel2 level, string category, string message, Exception? ex = null)
        {
        }

        public void Info(string category, string message)
        {
        }

        public void Warn(string category, string message, Exception? ex = null)
        {
        }

        public void Error(string category, string message, Exception? ex = null)
        {
        }

        public string CurrentLogFile => string.Empty;

        public Task FlushAsync() => Task.CompletedTask;
    }
}
