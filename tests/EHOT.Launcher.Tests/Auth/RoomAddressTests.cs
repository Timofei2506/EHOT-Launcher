using EHOT.Launcher.Auth;
using Xunit;

namespace EHOT.Launcher.Tests.Auth;

/// <summary>
/// Адрес комнаты уходит друзьям и в строку запуска Minecraft —
/// принимать можно только host[:port], всё остальное отбрасываем до сети.
/// </summary>
public sealed class RoomAddressTests
{
    [Theory]
    [InlineData("localhost:25565")]
    [InlineData("localhost")]            // порт по умолчанию — 25565, как у Minecraft
    [InlineData("65.21.170.42:25565")]   // IPv4
    [InlineData("192.168.1.100")]        // IPv4 без порта
    [InlineData("my-world.gl.joinmc.link:43729")]
    [InlineData("playit.gg")]
    [InlineData("a.b-c.d-e.f.example.com:1")]
    [InlineData("u.u.example.com")]      // метки из одного символа — валидны (как «m.co»)
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.com")] // метка 62 символа
    [InlineData("  trimmed.example.com:25565  ")]
    public void Normalize_AcceptsValid(string input)
    {
        Assert.Equal(input.Trim(), RoomAddress.Normalize(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("with space.example.com:25565")]
    [InlineData("evil.com;rm -rf /")]
    [InlineData("evil.com/exploit")]
    [InlineData("a..b.com")]             // пустая метка
    [InlineData(".leading-dot.com")]
    [InlineData("trailing-dot.com.")]
    [InlineData("-bad-label.com")]       // дефис в начале метки
    [InlineData("bad-label-.com")]       // дефис в конце метки
    [InlineData("host:0")]               // порт вне диапазона
    [InlineData("host:65536")]
    [InlineData("host:99999")]
    [InlineData("host:not-a-port")]
    [InlineData("host:")]                // двоеточие без порта
    [InlineData("host::25565")]          // несколько двоеточий
    [InlineData("host:25:65")]
    [InlineData("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb.com")] // метка 64 символа
    public void Normalize_RejectsInvalid(string? input)
    {
        Assert.Null(RoomAddress.Normalize(input));
    }

    [Fact]
    public void Normalize_RejectsOverlongLabel()
    {
        var label = new string('a', 64);
        Assert.Null(RoomAddress.Normalize(label + ".com"));
    }

    [Fact]
    public void Normalize_RejectsOverlongTotal()
    {
        var host = string.Join('.', Enumerable.Repeat("abcd", 70)) + ".com";
        Assert.Null(RoomAddress.Normalize(host));
    }
}
