using System.Text;
using EHOT.Launcher.Game.Launch;
using Xunit;

namespace EHOT.Launcher.Tests.Game;

/// <summary>Язык игры: Minecraft стартует сразу на русском, выбор игрока не переопределяется.</summary>
public sealed class GameLanguageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ehot-lang-" + Guid.NewGuid().ToString("N")[..8]);

    public GameLanguageTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void ToMinecraftTag_MapsKnownLanguages()
    {
        Assert.Equal("ru_ru", GameLanguage.ToMinecraftTag("ru"));
        Assert.Equal("en_us", GameLanguage.ToMinecraftTag("en"));
        Assert.Equal("de_de", GameLanguage.ToMinecraftTag("de"));
        Assert.Equal("ru_ru", GameLanguage.ToMinecraftTag(null));
        Assert.Equal("ru_ru", GameLanguage.ToMinecraftTag(""));
    }

    [Fact]
    public void ToJavaLocale_MapsLanguageAndCountry()
    {
        Assert.Equal(("ru", "RU"), GameLanguage.ToJavaLocale("ru"));
        Assert.Equal(("en", "US"), GameLanguage.ToJavaLocale("en"));
        Assert.Equal(("ru", "RU"), GameLanguage.ToJavaLocale("xx"));
    }

    [Fact]
    public void EnsureGameLanguage_CreatesOptionsTxt_WithRussianDefault()
    {
        GameLanguage.EnsureGameLanguage(_dir, "ru");
        var options = File.ReadAllText(Path.Combine(_dir, "options.txt"), Encoding.UTF8);
        Assert.Contains("lang:ru_ru", options);
    }

    [Fact]
    public void EnsureGameLanguage_KeepsPlayerChoice()
    {
        var path = Path.Combine(_dir, "options.txt");
        File.WriteAllText(path, "fov:1.0\nlang:en_us\ngamma:1.0\n", Encoding.UTF8);

        GameLanguage.EnsureGameLanguage(_dir, "ru");

        var options = File.ReadAllText(path, Encoding.UTF8);
        Assert.Contains("lang:en_us", options);
        Assert.DoesNotContain("lang:ru_ru", options);
    }

    [Fact]
    public void EnsureGameLanguage_AppendsLang_WhenOptionsTxtHasNoLang()
    {
        var path = Path.Combine(_dir, "options.txt");
        File.WriteAllText(path, "fov:1.0\ngamma:1.0\n", Encoding.UTF8);

        GameLanguage.EnsureGameLanguage(_dir, "ru");

        var options = File.ReadAllText(path, Encoding.UTF8);
        Assert.Contains("fov:1.0", options);
        Assert.Contains("lang:ru_ru", options);
    }
}
