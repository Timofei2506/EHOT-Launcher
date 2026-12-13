using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Platform;

namespace EHOT.Launcher.Platform.Shared;

/// <summary>
/// Характеристики ПК без внешних утилит и без «выдумывания»:
/// Windows — реестр и kernel32, Linux — /proc и /sys, macOS — sysctl/vm_stat.
/// Каждый раздел собирается независимо: если что-то прочитать не удалось, он просто остаётся пустым.
/// </summary>
public sealed partial class SystemSpecsCollector(
    IPlatformInfo platform,
    IProcessRunner runner,
    IGraphicsDetector graphics,
    IJavaRuntimeService java,
    IAppPaths paths,
    ILogService log) : ISystemSpecsCollector
{
    /// <summary>Потолок всего сбора: диагностика не имеет права задерживать лаунчер.</summary>
    private static readonly TimeSpan CollectTimeout = TimeSpan.FromSeconds(12);

    public async Task<SystemSpecsSnapshot> CollectAsync(CancellationToken ct = default)
    {
        // Отмена вызывающего важнее любой диагностики: не начинаем сбор, если нас уже отменили.
        ct.ThrowIfCancellationRequested();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(CollectTimeout);
        var token = timeout.Token;

        var cpu = await SafeAsync(() => CollectCpuAsync(token), CpuSpecs.Unknown(Environment.ProcessorCount), "CPU", token).ConfigureAwait(false);
        var ramAvailable = await SafeAsync(() => CollectAvailableRamAsync(token), (long?)null, "RAM", token).ConfigureAwait(false);
        var gpus = await SafeAsync(CollectGpusAsync, Array.Empty<GpuSpecs>(), "GPU", token).ConfigureAwait(false);
        var disk = await SafeAsync(() => Task.FromResult(CollectGameDisk()), (DiskSpecs?)null, "Disk", token).ConfigureAwait(false);
        var runtimes = await SafeAsync(() => CollectJavaAsync(token), Array.Empty<JavaRuntimeSpecs>(), "Java", token).ConfigureAwait(false);
        var osEdition = await SafeAsync(CollectOsEdition, (string?)null, "OS", token).ConfigureAwait(false);

        return new SystemSpecsSnapshot
        {
            LauncherVersion = LauncherVersion(),
            OsName = platform.OsName,
            OsVersion = platform.OsVersion,
            OsEdition = osEdition,
            OsArchitecture = platform.Architecture,
            RuntimeIdentifier = platform.RuntimeIdentifier,
            RuntimeVersion = platform.RuntimeVersion,
            Cpu = cpu,
            RamTotalBytes = platform.TotalMemoryBytes,
            RamAvailableBytes = ramAvailable,
            Gpus = gpus,
            GameDisk = disk,
            JavaRuntimes = runtimes
        };
    }

    /// <summary>Обёртка «не урони лаунчер»: ошибка раздела → значение по умолчанию и строка в лог.</summary>
    private async Task<T> SafeAsync<T>(Func<Task<T>> action, T fallback, string section, CancellationToken ct)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            log.Warn("SysInfo", $"Раздел {section} не собран: {ex.Message}");
            return fallback;
        }
    }

    private static string LauncherVersion()
    {
        var version = System.Reflection.Assembly.GetEntryAssembly()?
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion;

        if (string.IsNullOrWhiteSpace(version))
        {
            version = typeof(SystemSpecsCollector).Assembly.GetName().Version?.ToString();
        }

        // InformationalVersion у .NET-сборок бывает с суффиксом «+hash» — для отчёта он не нужен.
        return version?.Split('+')[0] ?? "unknown";
    }

    // --- Процессор -------------------------------------------------------

    private async Task<CpuSpecs> CollectCpuAsync(CancellationToken ct)
    {
        if (platform.IsWindows)
        {
            return CollectCpuWindows();
        }

        return platform.IsMacOS
            ? await CollectCpuMacAsync(ct).ConfigureAwait(false)
            : await CollectCpuLinuxAsync(ct).ConfigureAwait(false);
    }

    private static CpuSpecs CollectCpuWindows()
    {
        var model = ReadRegistryString(
            @"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString");
        var mhz = ReadRegistryDword(
            @"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz");

        return new CpuSpecs(
            string.IsNullOrWhiteSpace(model) ? "Не определён" : model.Trim(),
            Environment.ProcessorCount,
            CountPhysicalCoresWindows(),
            mhz is > 0 ? mhz.Value * 1_000_000L : null);
    }

    private async Task<CpuSpecs> CollectCpuMacAsync(CancellationToken ct)
    {
        var brand = await SysctlAsync("machdep.cpu.brand_string", ct).ConfigureAwait(false);
        var physical = await SysctlIntAsync("hw.physicalcpu", ct).ConfigureAwait(false);
        var logical = await SysctlIntAsync("hw.logicalcpu", ct).ConfigureAwait(false);
        var frequency = await SysctlIntAsync("hw.cpufrequency_max", ct).ConfigureAwait(false);

        return new CpuSpecs(
            string.IsNullOrWhiteSpace(brand) ? "Не определён" : brand.Trim(),
            logical is > 0 && logical <= int.MaxValue ? (int)logical.Value : Environment.ProcessorCount,
            physical is > 0 && physical <= int.MaxValue ? (int)physical.Value : null,
            frequency);
    }

    private async Task<CpuSpecs> CollectCpuLinuxAsync(CancellationToken ct)
    {
        string? model = null;
        int? physical = null;
        long? frequency = null;

        try
        {
            if (File.Exists("/proc/cpuinfo"))
            {
                var text = await File.ReadAllTextAsync("/proc/cpuinfo", ct).ConfigureAwait(false);
                model = FirstGroup(text, @"^(?:model name|Hardware|cpu model)\s*:\s*(.+)$");
                var mhz = FirstGroup(text, @"^cpu MHz\s*:\s*([\d.]+)$");
                if (mhz is not null
                    && double.TryParse(mhz, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                {
                    frequency = (long)(value * 1_000_000);
                }

                physical = CountLinuxPhysicalCores(text);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warn("SysInfo", "/proc/cpuinfo прочитать не удалось: " + ex.Message);
        }

        // Топология ядра точнее cpuinfo на новых системах: cpu0/topology/thread_siblings_list = потоки-братья.
        physical ??= await CountLinuxPhysicalCoresFromSysfsAsync(ct).ConfigureAwait(false);

        return new CpuSpecs(
            string.IsNullOrWhiteSpace(model) ? "Не определён" : model.Trim(),
            Environment.ProcessorCount,
            physical,
            frequency);
    }

    private static int? CountLinuxPhysicalCores(string cpuinfo)
    {
        var pairs = new HashSet<string>(StringComparer.Ordinal);
        string? physicalId = null;
        foreach (var raw in cpuinfo.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("physical id", StringComparison.OrdinalIgnoreCase))
            {
                physicalId = AfterColon(line);
            }
            else if (line.StartsWith("core id", StringComparison.OrdinalIgnoreCase))
            {
                pairs.Add((physicalId ?? "0") + ":" + AfterColon(line));
            }
        }

        return pairs.Count > 0 ? pairs.Count : null;
    }

    private static async Task<int?> CountLinuxPhysicalCoresFromSysfsAsync(CancellationToken ct)
    {
        try
        {
            if (!Directory.Exists("/sys/devices/system/cpu"))
            {
                return null;
            }

            var siblings = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cpu in Directory.EnumerateDirectories("/sys/devices/system/cpu", "cpu[0-9]*"))
            {
                var file = Path.Combine(cpu, "topology", "thread_siblings_list");
                if (!File.Exists(file))
                {
                    continue;
                }

                var content = (await File.ReadAllTextAsync(file, ct).ConfigureAwait(false)).Trim();
                if (content.Length > 0)
                {
                    siblings.Add(content);
                }
            }

            return siblings.Count > 0 ? siblings.Count : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Физические ядра Windows: GetLogicalProcessorInformation, считаем записи RelationProcessorCore.</summary>
    private static int? CountPhysicalCoresWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var length = 0;
        NativeMethods.GetLogicalProcessorInformation(IntPtr.Zero, ref length);
        if (length <= 0)
        {
            return null;
        }

        var buffer = Marshal.AllocHGlobal(length);
        try
        {
            if (!NativeMethods.GetLogicalProcessorInformation(buffer, ref length))
            {
                return null;
            }

            // Раскладка SYSTEM_LOGICAL_PROCESSOR_INFORMATION: маска (IntPtr), relationship (int4),
            // выравнивание, union 16 байт. Данные union не читаем — только тип связи.
            var stride = IntPtr.Size + 4 + (IntPtr.Size == 8 ? 4 : 0) + 16;
            var cores = 0;
            for (var offset = 0; offset + IntPtr.Size + 4 <= length; offset += stride)
            {
                var relationship = Marshal.ReadInt32(buffer, offset + IntPtr.Size);
                if (relationship == 0) // RelationProcessorCore
                {
                    cores++;
                }
            }

            return cores > 0 ? cores : null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static partial class NativeMethods
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        [SupportedOSPlatform("windows")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetLogicalProcessorInformation(IntPtr buffer, ref int returnLength);

        [StructLayout(LayoutKind.Sequential)]
        [SupportedOSPlatform("windows")]
        internal struct MemoryStatusEx
        {
            public uint Length;
            public uint MemoryLoad;
            public ulong TotalPhysicalBytes;
            public ulong AvailablePhysicalBytes;
            public ulong TotalPageFileBytes;
            public ulong AvailablePageFileBytes;
            public ulong TotalVirtualBytes;
            public ulong AvailableVirtualBytes;
            public ulong AvailableExtendedVirtualBytes;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [SupportedOSPlatform("windows")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
    }

    // --- Память ----------------------------------------------------------

    private async Task<long?> CollectAvailableRamAsync(CancellationToken ct)
    {
        if (platform.IsWindows)
        {
            return CollectAvailableRamWindows();
        }

        if (platform.IsMacOS)
        {
            return await CollectAvailableRamMacAsync(ct).ConfigureAwait(false);
        }

        try
        {
            if (!File.Exists("/proc/meminfo"))
            {
                return null;
            }

            var text = await File.ReadAllTextAsync("/proc/meminfo", ct).ConfigureAwait(false);
            var kb = FirstGroup(text, @"^MemAvailable:\s*(\d+)\s*kB$");
            return kb is not null && long.TryParse(kb, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value * 1024
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static long? CollectAvailableRamWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var status = new NativeMethods.MemoryStatusEx
        {
            Length = (uint)Marshal.SizeOf<NativeMethods.MemoryStatusEx>()
        };

        return NativeMethods.GlobalMemoryStatusEx(ref status) ? (long)status.AvailablePhysicalBytes : null;
    }

    private async Task<long?> CollectAvailableRamMacAsync(CancellationToken ct)
    {
        var text = await RunAsync("vm_stat", [], ct).ConfigureAwait(false);
        if (text is null)
        {
            return null;
        }

        var pageSize = await SysctlIntAsync("hw.pagesize", ct).ConfigureAwait(false) ?? 4096;
        long pages = 0;
        foreach (var key in new[] { "Pages free", "Pages inactive", "Pages speculative", "Pages purgeable" })
        {
            var match = Regex.Match(text, Regex.Escape(key) + @":\s*(\d+)\.");
            if (match.Success && long.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
            {
                pages += count;
            }
        }

        return pages > 0 ? pages * pageSize : null;
    }

    // --- Видеокарта, диск, Java ------------------------------------------

    private async Task<GpuSpecs[]> CollectGpusAsync()
    {
        var info = await graphics.DetectAsync(CancellationToken.None).ConfigureAwait(false) ?? GraphicsInfo.Unknown;
        return [new GpuSpecs(info.Name, info.VramBytes, info.Tier.ToString(), info.IsIntegrated, info.Source)];
    }

    private DiskSpecs? CollectGameDisk()
    {
        try
        {
            var root = Path.GetFullPath(string.IsNullOrWhiteSpace(paths.DefaultMinecraftDirectory)
                ? paths.AppDataDirectory
                : paths.DefaultMinecraftDirectory);

            var drive = new DriveInfo(Path.GetPathRoot(root) ?? root);
            if (!drive.IsReady)
            {
                return null;
            }

            return new DiskSpecs(drive.Name.TrimEnd(Path.DirectorySeparatorChar), drive.TotalSize, drive.AvailableFreeSpace);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private async Task<JavaRuntimeSpecs[]> CollectJavaAsync(CancellationToken ct)
    {
        // Поиск Java — самый долгий раздел (опрос java -version у каждого кандидата), поэтому с отдельным потолком.
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(6));
        var runtimes = await java.DiscoverAsync(cts.Token).ConfigureAwait(false);
        return runtimes
            .Select(r => new JavaRuntimeSpecs(r.Path, r.Version, r.MajorVersion, r.Vendor, r.Architecture, r.IsJdk))
            .ToArray();
    }

    private async Task<string?> CollectOsEdition()
    {
        if (platform.IsWindows)
        {
            var product = ReadRegistryString(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductName");
            var display = ReadRegistryString(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion");
            var build = ReadRegistryString(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuild");
            if (product is not null)
            {
                product = NormalizeWindowsProductName(product, build);
            }

            var parts = new[] { product, display, build is null ? null : "сборка " + build }
                .Where(p => !string.IsNullOrWhiteSpace(p));
            return parts.Any() ? string.Join(" · ", parts) : null;
        }

        if (platform.IsMacOS)
        {
            return await RunAsync("sw_vers", ["-productVersion"], CancellationToken.None).ConfigureAwait(false);
        }

        try
        {
            if (!File.Exists("/etc/os-release"))
            {
                return null;
            }

            var text = await File.ReadAllTextAsync("/etc/os-release", CancellationToken.None).ConfigureAwait(false);
            return FirstGroup(text, "^PRETTY_NAME=\"?(.+?)\"?$")?.Trim('"');
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// ProductName в реестре Windows 11 до сих пор начинается с «Windows 10» (Microsoft его не обновила);
    /// настоящий признак — сборка >= 22000. Реальный отчёт показывал «Windows 10 Home SL · 23H2 · сборка 22631»,
    /// хотя 22631 — это Windows 11 23H2.
    /// </summary>
    public static string NormalizeWindowsProductName(string productName, string? build)
        => int.TryParse(build, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number >= 22000
            ? productName.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase)
            : productName;

    // --- Общие помощники -------------------------------------------------

    private async Task<string?> SysctlAsync(string key, CancellationToken ct)
        => (await RunAsync("sysctl", ["-n", key], ct).ConfigureAwait(false))?.Trim();

    private async Task<long?> SysctlIntAsync(string key, CancellationToken ct)
    {
        var text = await SysctlAsync(key, ct).ConfigureAwait(false);
        return text is not null && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : null;
    }

    private async Task<string?> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct)
    {
        try
        {
            var result = await runner.RunAsync(new ProcessRequest(fileName, arguments), ct).ConfigureAwait(false);
            return result.Succeeded ? result.StandardOutput : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            return null;
        }
    }

    private static string? FirstGroup(string text, string pattern)
    {
        var match = Regex.Match(text, pattern, RegexOptions.Multiline);
        return match.Success ? match.Groups[1].Value.Trim() : null;
    }

    private static string? AfterColon(string line)
    {
        var index = line.IndexOf(':');
        return index >= 0 && index + 1 < line.Length ? line[(index + 1)..].Trim() : null;
    }

    private static string? ReadRegistryString(string path, string valueName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(path);
            return key?.GetValue(valueName) as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static int? ReadRegistryDword(string path, string valueName)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(path);
            return key?.GetValue(valueName) switch
            {
                int i => i,
                long l => (int)l,
                _ => null
            };
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
