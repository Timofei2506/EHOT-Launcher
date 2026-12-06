using EHOT.Launcher.Core.Diagnostics;
using Xunit;

namespace EHOT.Launcher.Tests.Core;

/// <summary>
/// Политика отправки отчёта о ПК: не долбить сервер каждый запуск, но и не молчать,
/// когда у пользователя реально что-то поменялось.
/// </summary>
public sealed class SystemReportPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    private static SystemSpecsSnapshot Snapshot(string ram = "17179869184", string launcher = "0.8.2") => new()
    {
        LauncherVersion = launcher,
        OsName = "Windows",
        OsVersion = "10.0.26100",
        OsArchitecture = "X64",
        Cpu = new CpuSpecs("Intel Core i5-12400", 12, 6, 4_400_000_000),
        RamTotalBytes = long.Parse(ram),
        Gpus = [new GpuSpecs("NVIDIA GeForce RTX 3060", 12L * 1024 * 1024 * 1024, "High", false, "реестр Windows")]
    };

    [Fact]
    public void ManualTrigger_AlwaysSends_EvenWhenAutoDisabled()
    {
        var snapshot = Snapshot();
        var sent = SystemReportPolicy.ShouldSend(
            autoSendEnabled: false,
            trigger: "manual",
            lastFingerprint: snapshot.HardwareFingerprint(),
            lastLauncherVersion: snapshot.LauncherVersion,
            lastSentAt: Now,
            snapshot: snapshot,
            now: Now);

        Assert.True(sent);
    }

    [Fact]
    public void AutoDisabled_NeverSendsInBackground()
    {
        var snapshot = Snapshot();
        foreach (var trigger in new[] { "auto", "launch" })
        {
            var sent = SystemReportPolicy.ShouldSend(false, trigger, null, null, null, snapshot, Now);
            Assert.False(sent);
        }
    }

    [Fact]
    public void FirstReport_Sends()
    {
        var snapshot = Snapshot();
        Assert.True(SystemReportPolicy.ShouldSend(true, "auto", null, null, null, snapshot, Now));
    }

    [Fact]
    public void SameHardwareSoonAfter_DoesNotSendAgain()
    {
        var snapshot = Snapshot();
        var fingerprint = snapshot.HardwareFingerprint();

        var sent = SystemReportPolicy.ShouldSend(
            true, "auto", fingerprint, snapshot.LauncherVersion, Now.AddHours(-1), snapshot, Now);

        Assert.False(sent);
    }

    [Fact]
    public void SameHardwareAfterInterval_Sends()
    {
        var snapshot = Snapshot();
        var fingerprint = snapshot.HardwareFingerprint();

        var sent = SystemReportPolicy.ShouldSend(
            true, "auto", fingerprint, snapshot.LauncherVersion,
            Now - SystemReportPolicy.AutoInterval - TimeSpan.FromMinutes(1), snapshot, Now);

        Assert.True(sent);
    }

    [Fact]
    public void ChangedHardware_SendsImmediately()
    {
        var before = Snapshot();
        var after = Snapshot(ram: "34359738368"); // добавили планку памяти

        var sent = SystemReportPolicy.ShouldSend(
            true, "launch", before.HardwareFingerprint(), before.LauncherVersion, Now.AddMinutes(-5), after, Now);

        Assert.True(sent);
        Assert.NotEqual(before.HardwareFingerprint(), after.HardwareFingerprint());
    }

    [Fact]
    public void LauncherUpdated_SendsImmediately()
    {
        var previous = Snapshot();
        var current = Snapshot(launcher: "0.9.0");

        var sent = SystemReportPolicy.ShouldSend(
            true, "auto", previous.HardwareFingerprint(), previous.LauncherVersion, Now.AddMinutes(-5), current, Now);

        Assert.True(sent);
    }

    [Fact]
    public void Fingerprint_IsStableAndIgnoresTransientFields()
    {
        var a = Snapshot() with { CollectedAt = Now, MinecraftVersion = "1.21.1", Loader = "Fabric" };
        var b = Snapshot() with { CollectedAt = Now.AddHours(3), MinecraftVersion = "1.20.1", Loader = "Vanilla" };

        // Время сбора и выбранная версия игры в отпечаток не входят: иначе отчёт уходил бы каждый запуск.
        Assert.Equal(a.HardwareFingerprint(), b.HardwareFingerprint());
        Assert.Equal(16, a.HardwareFingerprint().Length);
    }
}
