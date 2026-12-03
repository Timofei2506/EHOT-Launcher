using System.Security.Cryptography;
using System.Text;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Models;
using EHOT.Launcher.Game.Launch;
using Xunit;

namespace EHOT.Launcher.Tests.Game;

/// <summary>
/// Встроенный Fabric-мод EHOT Skins: подкладывается в mods\\ Fabric-профиля
/// перед запуском, не трогает ваниль и чужие версии Minecraft.
/// </summary>
public sealed class BuiltinSkinsModInstallerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ehot-skinsinst-" + Guid.NewGuid().ToString("N")[..8]);

    public BuiltinSkinsModInstallerTests()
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
    public async Task Fabric_1_20_1_ModIsCopiedIntoMods()
    {
        var profile = CreateProfile("p1", "1.20.1", LoaderKind.Fabric);

        await BuiltinSkinsModInstaller.EnsureAsync(profile, new NullLog(), TestContext.Current.CancellationToken);

        var jar = Path.Combine(profile.InstanceDirectory, "mods", "ehot-skins-mc1.20.1.jar");
        Assert.True(File.Exists(jar));
        Assert.Equal(EmbeddedBytes("1.20.1"), await File.ReadAllBytesAsync(jar, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Fabric_1_21_1_ReplacesWrongVersionJar()
    {
        var profile = CreateProfile("p2", "1.21.1", LoaderKind.Fabric);
        var mods = Path.Combine(profile.InstanceDirectory, "mods");
        Directory.CreateDirectory(mods);
        // «чужий» вариант под другую версию MC должен удалиться, свой — установиться
        await File.WriteAllTextAsync(Path.Combine(mods, "ehot-skins-mc1.20.1.jar"), "tampered", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(mods, "sodium.jar"), "sodium", TestContext.Current.CancellationToken);

        await BuiltinSkinsModInstaller.EnsureAsync(profile, new NullLog(), TestContext.Current.CancellationToken);

        Assert.True(File.Exists(Path.Combine(mods, "ehot-skins-mc1.21.1.jar")));
        Assert.False(File.Exists(Path.Combine(mods, "ehot-skins-mc1.20.1.jar")));
        Assert.Equal("sodium", await File.ReadAllTextAsync(Path.Combine(mods, "sodium.jar"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Fabric_UnsupportedVersion_NoModNoCrash()
    {
        var profile = CreateProfile("p3", "1.19.4", LoaderKind.Fabric);

        await BuiltinSkinsModInstaller.EnsureAsync(profile, new NullLog(), TestContext.Current.CancellationToken);

        Assert.False(Directory.Exists(Path.Combine(profile.InstanceDirectory, "mods")) &&
                     Directory.EnumerateFiles(Path.Combine(profile.InstanceDirectory, "mods")).Any());
    }

    [Fact]
    public async Task Vanilla_IsNotTouched()
    {
        var profile = CreateProfile("p4", "1.21.1", LoaderKind.Vanilla);

        await BuiltinSkinsModInstaller.EnsureAsync(profile, new NullLog(), TestContext.Current.CancellationToken);

        Assert.False(Directory.Exists(Path.Combine(profile.InstanceDirectory, "mods")));
    }

    [Fact]
    public async Task TamperedModIsRestoredOnNextLaunch()
    {
        var profile = CreateProfile("p5", "1.20.1", LoaderKind.Fabric);

        await BuiltinSkinsModInstaller.EnsureAsync(profile, new NullLog(), TestContext.Current.CancellationToken);
        var jar = Path.Combine(profile.InstanceDirectory, "mods", "ehot-skins-mc1.20.1.jar");
        await File.WriteAllBytesAsync(jar, [1, 2, 3, 4], TestContext.Current.CancellationToken);

        await BuiltinSkinsModInstaller.EnsureAsync(profile, new NullLog(), TestContext.Current.CancellationToken);
        Assert.Equal(EmbeddedBytes("1.20.1"), await File.ReadAllBytesAsync(jar, TestContext.Current.CancellationToken));
    }

    private GameProfile CreateProfile(string id, string mc, LoaderKind loader) => new()
    {
        Id = id,
        Name = "Test " + id,
        MinecraftVersion = mc,
        Loader = loader,
        InstanceDirectory = Path.Combine(_root, id),
        AllocatedMemoryMb = 2048
    };

    private static byte[] EmbeddedBytes(string mc)
    {
        var assembly = typeof(BuiltinSkinsModInstaller).Assembly;
        using var stream = assembly.GetManifestResourceStream($"EHOT.Launcher.Game.Assets.ehot-skins.ehot-skins-mc{mc}.jar")
            ?? throw new InvalidOperationException("embedded skins mod jar missing");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private sealed class NullLog : ILogService
    {
        public IReadOnlyList<LogEntry> Recent => [];

        public event Action<LogEntry>? EntryAdded { add { } remove { } }

        public void Write(LogLevel2 level, string category, string message, Exception? ex = null) { }

        public void Info(string category, string message) { }

        public void Warn(string category, string message, Exception? ex = null) { }

        public void Error(string category, string message, Exception? ex = null) { }

        public string CurrentLogFile => string.Empty;

        public Task FlushAsync() => Task.CompletedTask;
    }
}
