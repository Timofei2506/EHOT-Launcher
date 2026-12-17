using EHOT.Launcher.Core.Models;
using EHOT.Launcher.Game.Achievements;
using Xunit;

namespace EHOT.Launcher.Tests.Game;

/// <summary>Чтение advancement-файлов одиночных миров: только done=true, все миры, битые файлы не мешают.</summary>
public sealed class AdvancementScannerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ehot-adv-" + Guid.NewGuid().ToString("N")[..8]);

    public AdvancementScannerTests() => Directory.CreateDirectory(_root);

    [Fact]
    public void Scan_ReadsDoneAdvancementsFromAllWorldsAndIgnoresBrokenFiles()
    {
        var first = CreateProfile("first");
        Write(first, "world-one", "player.json",
            """
            {
              "minecraft:story/mine_stone": { "done": true, "criteria": { "get_stone": "2026-01-01T00:00:00Z" } },
              "minecraft:story/upgrade_tools": { "done": false, "criteria": {} },
              "minecraft:story/mine_diamond": { "done": true }
            }
            """);
        Write(first, "world-two", "player.json",
            """{ "minecraft:story/mine_stone": { "done": true }, "minecraft:nether/root": { "done": true } }""");
        Write(first, "world-two", "broken.json", "{ definitely not json");
        Write(first, "world-two", "array.json", "[1,2,3]");

        var second = CreateProfile("second");
        Write(second, "only-world", "player.json",
            """{ "minecraft:story/enter_the_end": { "done": true } }""");

        var ids = AdvancementScanner.Scan([first, second], TestContext.Current.CancellationToken);

        Assert.Contains("minecraft:story/mine_stone", ids);
        Assert.Contains("minecraft:story/mine_diamond", ids);
        Assert.Contains("minecraft:nether/root", ids);
        Assert.Contains("minecraft:story/enter_the_end", ids);
        Assert.DoesNotContain("minecraft:story/upgrade_tools", ids);
        Assert.Equal(4, ids.Count);
    }

    [Fact]
    public void Scan_ReturnsEmptyWhenThereAreNoSaves()
    {
        var profile = CreateProfile("empty");
        Assert.Empty(AdvancementScanner.Scan([profile], TestContext.Current.CancellationToken));
    }

    private GameProfile CreateProfile(string id) => new()
    {
        Id = id,
        Name = id,
        MinecraftVersion = "1.21.1",
        InstanceDirectory = Path.Combine(_root, id)
    };

    private static void Write(GameProfile profile, string world, string file, string json)
    {
        var directory = Path.Combine(profile.InstanceDirectory, "saves", world, "advancements");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, file), json);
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
}
