using EHOT.Launcher.Update;
using Xunit;

namespace EHOT.Launcher.Tests.Update;

/// <summary>
/// Самообновление на macOS: поиск бандла, выбор каталога установки и тело скрипта подмены.
/// Сам скрипт выполняется только на mac, поэтому здесь проверяем его сборку и логику путей.
/// </summary>
public sealed class MacUpdateTests
{
    [Fact]
    public void ResolveMacBundlePath_FindsAppBundleFromExecutable()
    {
        var bundle = GitHubUpdateService.ResolveMacBundlePath(
            "/Applications/EHOT Launcher.app/Contents/MacOS/EHOT.Launcher");

        Assert.Equal("/Applications/EHOT Launcher.app", bundle);
    }

    [Fact]
    public void ResolveMacBundlePath_UserApplicationsAndSpaces()
    {
        var bundle = GitHubUpdateService.ResolveMacBundlePath(
            "/Users/timofei/Applications/EHOT Launcher.app/Contents/MacOS/EHOT.Launcher");

        Assert.Equal("/Users/timofei/Applications/EHOT Launcher.app", bundle);
    }

    [Fact]
    public void ResolveMacBundlePath_NotInsideBundle_ReturnsNull()
    {
        Assert.Null(GitHubUpdateService.ResolveMacBundlePath("/usr/local/bin/ehot"));
        Assert.Null(GitHubUpdateService.ResolveMacBundlePath(null));
    }

    [Fact]
    public void ResolveMacInstallBase_RunningFromDmgImage_GoesToApplications()
    {
        var installBase = GitHubUpdateService.ResolveMacInstallBase("/Volumes/EHOT Launcher/EHOT Launcher.app");

        Assert.Equal("/Applications", installBase);
    }

    [Fact]
    public void ResolveMacInstallBase_InstalledApp_UpdatesInPlace()
    {
        var installBase = GitHubUpdateService.ResolveMacInstallBase("/Applications/EHOT Launcher.app");

        Assert.Equal("/Applications", installBase);

        var custom = GitHubUpdateService.ResolveMacInstallBase("/Users/timofei/Apps/EHOT Launcher.app");
        Assert.Equal("/Users/timofei/Apps", custom);
    }

    [Fact]
    public void BuildMacUpdateScript_WaitsForExitThenSwapsAndRelaunches()
    {
        var script = GitHubUpdateService.BuildMacUpdateScript(
            launcherPid: 4242,
            dmgPath: "/tmp/updates/v0.8.5/EHOT-Launcher-0.8.5-osx-arm64.dmg",
            bundleName: "EHOT Launcher.app",
            installBase: "/Applications",
            logPath: "/tmp/updates/v0.8.5/apply-update.log");

        // Ждёт выхода лаунчера, а не ломится в работающий бандл.
        Assert.Contains("kill -0 4242", script);
        // Монтирует скачанный образ и берёт из него .app.
        Assert.Contains("hdiutil attach", script);
        Assert.Contains("/tmp/updates/v0.8.5/EHOT-Launcher-0.8.5-osx-arm64.dmg", script);
        Assert.Contains("cp -R \"$SRC\" \"$DEST\"", script);
        // Атомарность: старый бандл отодвигается и возвращается при ошибке копии.
        Assert.Contains("$DEST.old-4242", script);
        // Карантин снимается, иначе Gatekeeper попросит «правый клик → Открыть».
        Assert.Contains("xattr -dr com.apple.quarantine", script);
        // Перезапуск обновлённого лаунчера.
        Assert.Contains("open -n \"$DEST\"", script);
        // Куда ставим и куда пишем лог.
        Assert.Contains("/Applications/EHOT Launcher.app", script);
        Assert.Contains("/tmp/updates/v0.8.5/apply-update.log", script);
        // Плейсхолдеров не осталось.
        Assert.DoesNotContain("__PID__", script);
        Assert.DoesNotContain("__DMG__", script);
        Assert.DoesNotContain("__BASE__", script);
        Assert.DoesNotContain("__BUNDLE__", script);
        Assert.DoesNotContain("__LOG__", script);
    }
}
