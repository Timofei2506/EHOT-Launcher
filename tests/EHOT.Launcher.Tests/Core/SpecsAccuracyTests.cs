using EHOT.Launcher.Platform.Shared;
using Xunit;

namespace EHOT.Launcher.Tests.Core;

/// <summary>
/// Регрессии точности телеметрии по реальным отчётам игроков (player_system_specs):
/// отчёт EHOT_EHOTbI4 принёс «Honor Virtual Display Device» вместо видеокарты
/// и «Windows 10 · 23H2 · сборка 22631» вместо Windows 11.
/// </summary>
public sealed class SpecsAccuracyTests
{
    [Theory]
    [InlineData("Honor Virtual Display Device")]
    [InlineData("Microsoft Basic Display Adapter")]
    [InlineData("Microsoft Basic Render Driver")]
    [InlineData("Parsec Virtual Display Adapter")]
    [InlineData("RDP Remote Display Driver")]
    [InlineData("USB Display Adapter")]
    public void IsVirtualAdapter_KnownSoftwareAdapters(string name)
        => Assert.True(GraphicsDetector.IsVirtualAdapter(name));

    [Theory]
    [InlineData("Intel(R) UHD Graphics")]
    [InlineData("NVIDIA GeForce GTX 1650")]
    [InlineData("AMD Radeon RX 6600")]
    [InlineData("Apple M2 Pro")]
    public void IsVirtualAdapter_RealGpusAreNotVirtual(string name)
        => Assert.False(GraphicsDetector.IsVirtualAdapter(name));

    [Fact]
    public void PickAdapter_PrefersRealGpuOverVirtual_HonorMagicBookCase()
    {
        // Реальный порядок значений DEVICEMAP\VIDEO с ноутбука Honor: виртуальный адаптер первым.
        var picked = GraphicsDetector.PickAdapter(["Honor Virtual Display Device", "Intel(R) UHD Graphics"]);
        Assert.Equal("Intel(R) UHD Graphics", picked);
    }

    [Fact]
    public void PickAdapter_AllVirtual_FallsBackToFirst()
    {
        var picked = GraphicsDetector.PickAdapter(["Honor Virtual Display Device"]);
        Assert.Equal("Honor Virtual Display Device", picked);
    }

    [Fact]
    public void PickAdapter_Empty_ReturnsNull()
        => Assert.Null(GraphicsDetector.PickAdapter([]));

    [Theory]
    [InlineData("Windows 10 Home Single Language", "22631", "Windows 11 Home Single Language")]
    [InlineData("Windows 10 Pro", "22000", "Windows 11 Pro")]
    [InlineData("Windows 10 Pro", "19045", "Windows 10 Pro")]
    [InlineData("Windows 11 Pro", "26100", "Windows 11 Pro")]
    [InlineData("Windows 10 Pro", null, "Windows 10 Pro")]
    [InlineData("Windows 10 Pro", "не-число", "Windows 10 Pro")]
    public void NormalizeWindowsProductName_Build22000PlusIsWindows11(string product, string? build, string expected)
        => Assert.Equal(expected, SystemSpecsCollector.NormalizeWindowsProductName(product, build));
}
