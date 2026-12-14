using EHOT.Launcher.Auth;
using Xunit;
namespace EHOT.Launcher.UI.Tests;
public sealed class RoomAddressTests
{
    [Theory]
    [InlineData("192.168.0.102:63867", true)]
    [InlineData("10.1.2.3:25565", true)]
    [InlineData("172.31.1.2:25565", true)]
    [InlineData("127.0.0.1:25565", true)]
    [InlineData("172.32.1.2:25565", false)]
    [InlineData("100.64.1.2:25565", false)]
    [InlineData("play.example.com:25565", false)]
    public void DetectsLanAddresses(string address, bool expected) => Assert.Equal(expected, RoomAddress.IsLocalOnly(address));
}
