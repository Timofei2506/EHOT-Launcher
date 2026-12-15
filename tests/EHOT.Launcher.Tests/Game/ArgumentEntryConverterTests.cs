using System.Text.Json;
using EHOT.Launcher.Core.Net;
using EHOT.Launcher.Game.Minecraft;
using Xunit;

namespace EHOT.Launcher.Tests.Game;

/// <summary>
/// Аргументы version.json бывают строкой или объектом с rules. Сериализация должна
/// сохранять форму: иначе записанный файл невозможно прочитать повторно и лаунчер
/// перезагружает его при каждом запуске.
/// </summary>
public sealed class ArgumentEntryConverterTests
{
    [Fact]
    public void StringArgument_RoundTrips()
    {
        const string json = """{"game":["--username","--version"],"jvm":["-Dfoo=bar"]}""";

        var dto = JsonSerializer.Deserialize<ArgumentsDto>(json, JsonDefaults.External);
        Assert.NotNull(dto);
        var written = JsonSerializer.Serialize(dto, JsonDefaults.External);
        var again = JsonSerializer.Deserialize<ArgumentsDto>(written, JsonDefaults.External);

        Assert.NotNull(again);
        Assert.Equal(["--username", "--version"], again!.Game.SelectMany(a => a.Expand()));
        Assert.Equal(["-Dfoo=bar"], again.Jvm.SelectMany(a => a.Expand()));
        Assert.DoesNotContain("rules", written);
    }

    [Fact]
    public void ObjectArgument_WithRules_RoundTrips()
    {
        const string json = """
            {"game":[{"rules":[{"action":"allow","os":{"name":"windows","arch":"x86"}}],"value":["--demo","--x"]}]}
            """;

        var dto = JsonSerializer.Deserialize<ArgumentsDto>(json, JsonDefaults.External);
        Assert.NotNull(dto);
        var written = JsonSerializer.Serialize(dto, JsonDefaults.External);
        var again = JsonSerializer.Deserialize<ArgumentsDto>(written, JsonDefaults.External);

        Assert.NotNull(again);
        var entry = Assert.Single(again!.Game);
        Assert.Equal(["--demo", "--x"], entry.Expand());
        var rule = Assert.Single(entry.Rules);
        Assert.Equal("allow", rule.Action);
        Assert.Equal("windows", rule.Os?.Name);
        Assert.Equal("x86", rule.Os?.Arch);
        Assert.Contains("\"rules\"", written);
        Assert.Contains("\"os\"", written);
    }

    [Fact]
    public void ObjectArgument_WithRulesAndSingleValue_RoundTrips()
    {
        const string json = """
            {"jvm":[{"rules":[{"action":"disallow","features":{"is_demo_user":false}}],"value":"-XX:Demo"}]}
            """;

        var dto = JsonSerializer.Deserialize<ArgumentsDto>(json, JsonDefaults.External);
        Assert.NotNull(dto);
        var written = JsonSerializer.Serialize(dto, JsonDefaults.External);
        var again = JsonSerializer.Deserialize<ArgumentsDto>(written, JsonDefaults.External);

        Assert.NotNull(again);
        var entry = Assert.Single(again!.Jvm);
        Assert.Equal("-XX:Demo", Assert.Single(entry.Expand()));
        var rule = Assert.Single(entry.Rules);
        Assert.Equal("disallow", rule.Action);
        Assert.True(rule.Features is not null && !rule.Features["is_demo_user"]);
        Assert.Contains("\"value\":\"-XX:Demo\"", written);
    }
}
