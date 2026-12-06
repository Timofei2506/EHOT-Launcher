using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Platform;
using EHOT.Launcher.Platform.Linux;
using EHOT.Launcher.Platform.Shared;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EHOT.Launcher.Tests.Core;

/// <summary>
/// Сборщик характеристик запускается на настоящей машине: проверяем, что он не падает,
/// не выдумывает значения и реально читает данные системы (на Linux — /proc и /sys).
/// </summary>
public sealed class SystemSpecsCollectorTests
{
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

    private static SystemSpecsCollector CreateCollector(IServiceProvider provider)
        => new(
            provider.GetRequiredService<IPlatformInfo>(),
            provider.GetRequiredService<IProcessRunner>(),
            provider.GetRequiredService<IGraphicsDetector>(),
            provider.GetRequiredService<IJavaRuntimeService>(),
            provider.GetRequiredService<IAppPaths>(),
            new NullLog());

    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLinuxPlatform();
        services.AddSingleton<ILogService, NullLog>();
        services.AddSingleton<Microsoft.Extensions.Logging.ILoggerFactory,
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory>();
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>),
            typeof(Microsoft.Extensions.Logging.Abstractions.NullLogger<>));
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<IGraphicsDetector, GraphicsDetector>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Collect_ReturnsRealData_AndNeverThrows()
    {
        using var provider = BuildProvider();
        var collector = CreateCollector(provider);

        var snapshot = await collector.CollectAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(snapshot);
        Assert.False(string.IsNullOrWhiteSpace(snapshot.OsName), "Имя ОС не определено");
        Assert.False(string.IsNullOrWhiteSpace(snapshot.OsArchitecture));
        Assert.False(string.IsNullOrWhiteSpace(snapshot.RuntimeIdentifier));
        Assert.False(string.IsNullOrWhiteSpace(snapshot.LauncherVersion));
        Assert.Equal(Environment.ProcessorCount, snapshot.Cpu.LogicalProcessors);
        Assert.True(snapshot.RamTotalBytes > 0, "Объём памяти должен быть больше нуля");
        Assert.NotEmpty(snapshot.Gpus); // даже без данных возвращаем честную запись «Не определена»
    }

    [Fact]
    public async Task Collect_FingerprintIsStableBetweenCalls()
    {
        using var provider = BuildProvider();
        var collector = CreateCollector(provider);
        var token = TestContext.Current.CancellationToken;

        var first = (await collector.CollectAsync(token)).HardwareFingerprint();
        var second = (await collector.CollectAsync(token)).HardwareFingerprint();

        Assert.Equal(16, first.Length);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task Collect_OnLinux_ReadsProcAndSysfs()
    {
        if (!OperatingSystem.IsLinux())
        {
            return; // раздел специфичен для Linux: на остальных ОС проверяется общий тест выше
        }

        using var provider = BuildProvider();
        var collector = CreateCollector(provider);

        var snapshot = await collector.CollectAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Linux", snapshot.OsName);
        Assert.False(string.IsNullOrWhiteSpace(snapshot.Cpu.Model), "Модель CPU не прочитана из /proc/cpuinfo");
        Assert.True(snapshot.RamAvailableBytes is null || snapshot.RamAvailableBytes > 0);
        Assert.True(snapshot.RamAvailableBytes is null || snapshot.RamAvailableBytes <= snapshot.RamTotalBytes);

        // /etc/os-release есть практически во всех дистрибутивах, включая контейнеры CI.
        if (File.Exists("/etc/os-release"))
        {
            Assert.False(string.IsNullOrWhiteSpace(snapshot.OsEdition), "PRETTY_NAME из /etc/os-release не прочитан");
        }
    }

    [Fact]
    public async Task Collect_RespectsCancellationOfCaller()
    {
        using var provider = BuildProvider();
        var collector = CreateCollector(provider);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => collector.CollectAsync(cancelled.Token));
    }
}
