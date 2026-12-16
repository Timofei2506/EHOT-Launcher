using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Platform;

namespace EHOT.Launcher.Update;

/// <summary>Настройки канала обновлений.</summary>
public sealed record UpdateOptions
{
    /// <summary>Репозиторий GitHub вида owner/name. Пусто — канал не настроен.</summary>
    public string Repository { get; init; } = string.Empty;

    /// <summary>Куда кладём скачанные файлы (обычно AppData/updates).</summary>
    public string StagingRoot { get; init; } = string.Empty;

    /// <summary>Полный путь к текущему исполняемому файлу приложения.</summary>
    public string? ExecutablePath { get; init; }

    /// <summary>Проверять предрелизы (beta).</summary>
    public bool IncludePrerelease { get; init; } = true;

    public string? GitHubToken { get; init; }

    /// <summary>
    /// Запасной канал — manifest сайта. Нужен, когда GitHub API недоступен
    /// (блокировка провайдером или лимит 60 запросов в час на IP), а сайт открыт.
    /// </summary>
    public Uri? ManifestUrl { get; init; } = new Uri("https://launcher.mfiserli.de5.net/downloads/manifest.json");

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Repository)
                                && Repository.Contains('/', StringComparison.Ordinal)
                                && !string.IsNullOrWhiteSpace(StagingRoot);
}

/// <summary>
/// Автообновление через публичные релизы GitHub.
///
/// Схема: GitHub Releases API → выбрать .zip/.dmg/.exe под нашу платформу → скачать во временную папку →
/// подменить файлы после выхода приложения и перезапустить его.
///
/// Честность: если канал не настроен или сеть недоступна — соответствующий статус, а не «всё хорошо».
/// Хэши проверяются, только если релиз их публикует (`*.sha256` в ассетах).
/// </summary>
public sealed class GitHubUpdateService(
    UpdateOptions options,
    ILogService log,
    IPlatformInfo platform) : IUpdateService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    // Запросы к GitHub идут мимо общего IHttpService: нужны произвольные заголовки,
    // потоковая загрузка крупных архивов и редирект на objects.githubusercontent.com.
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        AutomaticDecompression = System.Net.DecompressionMethods.All,
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 5
    })
    {
        Timeout = TimeSpan.FromMinutes(15)
    };

    public Version CurrentVersion
        => ResolveCurrentVersion(
            Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? typeof(GitHubUpdateService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            Environment.ProcessPath is { } path ? System.Diagnostics.FileVersionInfo.GetVersionInfo(path).ProductVersion : null);

    /// <summary>
    /// Определяет версию сборки. Главный источник — атрибут сборки (туда Directory.Build.props кладёт
    /// «0.7.1+&lt;sha&gt;»): нативный апхост версию продукта НЕ несёт — на Unix FileVersionInfo.ProductVersion
    /// пустой, и лаунчер вечно считал себя 0.1.0, предлагая «обновление» на каждом запуске.
    /// </summary>
    public static Version ResolveCurrentVersion(string? informationalVersion, string? processProductVersion)
        => ParseVersion(informationalVersion) ?? ParseVersion(processProductVersion) ?? new Version(0, 1, 0);

    public bool IsConfigured => options.IsConfigured;

    public async Task<UpdateCheckResult> CheckAsync(bool includePrerelease = true, CancellationToken ct = default)
    {
        if (!IsConfigured)
        {
            return new UpdateCheckResult(
                UpdateAvailability.NotConfigured,
                null,
                CurrentVersion,
                "Канал обновлений не настроен: в сборке не указан репозиторий релизов.");
        }

        var current = CurrentVersion;
        UpdateCheckResult githubResult;
        try
        {
            var url = $"https://api.github.com/repos/{options.Repository}/releases?per_page=10";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.UserAgent.ParseAdd("EHOT-Launcher/" + current);
            if (!string.IsNullOrWhiteSpace(options.GitHubToken))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.GitHubToken);
            }

            // Проверка не должна висеть минутами: для скачивания файлов таймаут отдельный.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var response = await Http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                log.Warn("Update", $"GitHub вернул {(int)response.StatusCode} при проверке релизов.");
                githubResult = new UpdateCheckResult(
                    UpdateAvailability.Failed, null, current,
                    $"Сервер обновлений вернул {(int)response.StatusCode}.");
            }
            else
            {
                var json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                var releases = JsonSerializer.Deserialize<List<GitHubRelease>>(json, JsonOptions) ?? [];
                var checkPrerelease = includePrerelease && options.IncludePrerelease;

                var best = releases
                    .Where(r => !r.Draft)
                    .Where(r => checkPrerelease || !r.Prerelease)
                    .Select(ToReleaseInfo)
                    .Where(r => r is not null)
                    .Select(r => r!)
                    .Where(r => r.Version > current)
                    // В релизе должен быть хотя бы один файл для текущей платформы,
                    // иначе обновление нельзя предложить — пользователь получит ошибку при скачивании.
                    .Where(r => SelectAsset(r.Assets) is not null)
                    .OrderByDescending(r => r.Version)
                    .FirstOrDefault();

                if (best is not null)
                {
                    log.Info("Update", $"Доступно обновление {best.Version} (сейчас {current}).");
                    return new UpdateCheckResult(UpdateAvailability.Available, best, current, null);
                }

                githubResult = new UpdateCheckResult(UpdateAvailability.UpToDate, null, current, "Установлена последняя версия.");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            log.Warn("Update", $"Проверка обновлений не удалась: {ex.Message}");
            githubResult = new UpdateCheckResult(
                UpdateAvailability.Failed, null, current,
                "Не удалось связаться с сервером обновлений: " + ex.Message);
        }

        // GitHub API может быть недоступен (блокировка провайдером, лимит 60 запросов в час
        // на IP), хотя сайт и файлы релиза открываются. Пробуем manifest сайта.
        if (githubResult.Status == UpdateAvailability.Failed)
        {
            var fallback = await CheckManifestAsync(current, ct).ConfigureAwait(false);
            if (fallback is not null)
            {
                return fallback;
            }
        }

        return githubResult;
    }

    /// <summary>
    /// Запасная проверка через manifest сайта: версия, файлы и SHA-256 публикуются вместе
    /// с релизом. Срабатывает только если GitHub API не ответил.
    /// </summary>
    private async Task<UpdateCheckResult?> CheckManifestAsync(Version current, CancellationToken ct)
    {
        if (options.ManifestUrl is null)
        {
            return null;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, options.ManifestUrl);
            request.Headers.Accept.ParseAdd("application/json");
            request.Headers.UserAgent.ParseAdd("EHOT-Launcher/" + current);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var response = await Http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                log.Warn("Update", $"Manifest сайта вернул {(int)response.StatusCode}.");
                return null;
            }

            var json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            var release = BuildReleaseFromManifest(json, current, options.ManifestUrl);
            if (release is null || SelectAsset(release.Assets) is null)
            {
                return null;
            }

            log.Info("Update", $"Обновление {release.Version} найдено через manifest сайта.");
            return new UpdateCheckResult(UpdateAvailability.Available, release, current, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            log.Warn("Update", $"Manifest сайта недоступен: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Разбирает manifest сайта в релиз. Возвращает null, если версия не новее текущей
    /// или в манифесте нет файлов.
    /// </summary>
    internal static ReleaseInfo? BuildReleaseFromManifest(string json, Version current, Uri manifestUrl)
    {
        var manifest = JsonSerializer.Deserialize<ManifestDto>(json, JsonOptions);
        if (manifest is null)
        {
            return null;
        }

        var version = ParseVersion(manifest.Version);
        if (version is null || version <= current)
        {
            return null;
        }

        var authority = new Uri(manifestUrl.GetLeftPart(UriPartial.Authority));
        var assets = (manifest.Files ?? [])
            .Where(f => !string.IsNullOrWhiteSpace(f.Name))
            .Select(f => new ReleaseAsset(
                f.Name,
                new Uri(authority, "downloads/" + Uri.EscapeDataString(f.Name)),
                f.Size,
                0,
                ParseBareSha256(f.Sha256)))
            .ToList();
        if (assets.Count == 0)
        {
            return null;
        }

        return new ReleaseInfo(
            version,
            $"v{version}",
            $"EHOT Launcher {version}",
            manifest.Notes,
            new Uri(authority, "download"),
            manifest.PublishedAt,
            false,
            assets);
    }

    public async Task<UpdatePlan> DownloadAsync(
        ReleaseInfo release,
        IProgress<UpdateProgress>? progress = null,
        CancellationToken ct = default)
    {
        var asset = SelectAsset(release.Assets)
                    ?? throw new InvalidOperationException(
                        $"В релизе {release.TagName} нет файла для этой платформы ({platform.OsName}/{platform.Architecture}).");

        var staging = Path.Combine(options.StagingRoot, release.TagName);
        Directory.CreateDirectory(staging);
        var target = Path.Combine(staging, asset.Name);

        // Файл уже скачан и цел — не тянем его заново на каждый заход в «Обновления».
        if (File.Exists(target) && await VerifyDownloadedFileAsync(target, asset, release, ct).ConfigureAwait(false))
        {
            log.Info("Update", $"Обновление уже скачано и прошло проверку: {target}");
            progress?.Report(new UpdateProgress(UpdateStage.Ready, 1, "Обновление уже скачано"));
            return new UpdatePlan(release, asset, target, staging);
        }

        progress?.Report(new UpdateProgress(UpdateStage.Downloading, 0, $"Скачивание {asset.Name}"));

        using var request = new HttpRequestMessage(HttpMethod.Get, asset.DownloadUrl);
        request.Headers.UserAgent.ParseAdd("EHOT-Launcher/" + CurrentVersion);
        if (!string.IsNullOrWhiteSpace(options.GitHubToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.GitHubToken);
        }

        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength ?? asset.SizeBytes;
        await using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var destination = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            var buffer = new byte[81920];
            long received = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                received += read;
                if (total > 0)
                {
                    progress?.Report(new UpdateProgress(
                        UpdateStage.Downloading,
                        Math.Clamp((double)received / total, 0, 1),
                        $"{received / 1024 / 1024} из {total / 1024 / 1024} МБ"));
                }
            }
        }

        progress?.Report(new UpdateProgress(UpdateStage.Verifying, 1, "Проверка файла"));

        if (!await VerifyDownloadedFileAsync(target, asset, release, ct).ConfigureAwait(false))
        {
            File.Delete(target);
            throw new InvalidOperationException(
                "Скачанное обновление не прошло проверку целостности и было удалено. Попробуйте ещё раз.");
        }

        log.Info("Update", $"Обновление скачано: {target} ({new FileInfo(target).Length} байт)");
        progress?.Report(new UpdateProgress(UpdateStage.Ready, 1, "Готово к установке"));
        return new UpdatePlan(release, asset, target, staging);
    }

    public async Task ApplyAsync(UpdatePlan plan, CancellationToken ct = default)
    {
        if (OperatingSystem.IsMacOS())
        {
            await ApplyMacAsync(plan, ct).ConfigureAwait(false);
            return;
        }

        if (!OperatingSystem.IsWindows())
        {
            // На Linux обновление ставится заменой каталога — это делает установщик
            // или пользователь. Мы не подменяем файлы у работающего приложения вслепую.
            throw new PlatformNotSupportedException(
                "Автоматическая подмена файлов поддерживается для Windows- и macOS-сборок. " +
                "На Linux скачанный файл нужно установить вручную (он уже лежит в папке обновлений).");
        }

        if (!plan.Asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            // .exe-установщик: запускаем его отдельно и выходим — он сам обновит файлы.
            if (!plan.Asset.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Формат обновления не поддерживается: {plan.Asset.Name}");
            }

            log.Info("Update", "Запуск установщика обновления");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(plan.TargetPath)
            {
                UseShellExecute = true
            });
            return;
        }

        var executable = options.ExecutablePath
                         ?? Environment.ProcessPath
                         ?? throw new InvalidOperationException("Не удалось определить путь текущего приложения.");

        var appDirectory = Path.GetDirectoryName(executable)
                           ?? throw new InvalidOperationException("Не удалось определить каталог приложения.");

        // Скрипт ждёт выхода лаунчера, распаковывает архив поверх каталога и запускает приложение снова.
        var script = Path.Combine(plan.StagingDirectory, "apply-update.cmd");
        var logFile = Path.Combine(plan.StagingDirectory, "apply-update.log");
        var scriptBody = $"""
            @echo off
            chcp 65001 >nul
            setlocal
            echo [%DATE% %TIME%] ожидание выхода лаунчера >> "{logFile}"
            :wait
            tasklist /FI "IMAGENAME eq {Path.GetFileName(executable)}" 2>nul | find /I "{Path.GetFileName(executable)}" >nul
            if not errorlevel 1 (
              timeout /t 2 /nobreak >nul
              goto wait
            )
            echo [%DATE% %TIME%] распаковка {plan.TargetPath} >> "{logFile}"
            powershell -NoProfile -ExecutionPolicy Bypass -Command "Expand-Archive -LiteralPath '{plan.TargetPath}' -DestinationPath '{appDirectory}' -Force" >> "{logFile}" 2>&1
            if errorlevel 1 (
              echo [%DATE% %TIME%] ОШИБКА распаковки >> "{logFile}"
              pause
              exit /b 1
            )
            echo [%DATE% %TIME%] запуск лаунчера >> "{logFile}"
            start "" "{executable}"
            exit /b 0
            """;

        await File.WriteAllTextAsync(script, scriptBody, ct).ConfigureAwait(false);

        log.Info("Update", $"Установка обновления через {script}");
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c \"{script}\"")
        {
            UseShellExecute = true,
            CreateNoWindow = true,
            WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
        });
    }

    // ─────────────────────────── macOS: самообновление ───────────────────────────
    //
    // Раньше на mac обновление ставилось только руками: «скачался dmg — перетащи .app».
    // Теперь лаунчер делает это сам: скрипт дожидается выхода лаунчера, монтирует
    // скачанный .dmg (hdiutil), атомарно подменяет бандл (старый отодвигается, новый
    // копируется, при ошибке копии старый возвращается), снимает quarantine-атрибут
    // и запускает обновлённый лаунчер через `open -n`. Скрипт переживает выход лаунчера,
    // потому что запускается отдельным процессом.

    /// <summary>Шаблон bash-скрипта подмены бандла; плейсхолдеры подставляются Replace-ом.</summary>
    private const string MacScriptTemplate = """
        #!/bin/bash
        # Подмена бандла EHOT Launcher после выхода лаунчера. Весь вывод — в лог обновления.
        exec >> "__LOG__" 2>&1
        echo "[$(date '+%Y-%m-%d %H:%M:%S')] жду выхода лаунчера (pid __PID__)"
        while kill -0 __PID__ 2>/dev/null; do sleep 1; done
        sleep 1

        echo "[$(date '+%Y-%m-%d %H:%M:%S')] монтирую __DMG__"
        MOUNT=$(hdiutil attach -readonly -nobrowse -noverify "__DMG__" | awk -F'\t' '{print $NF}' | grep '^/Volumes/' | head -n 1)
        if [ -z "$MOUNT" ]; then echo "ОШИБКА: hdiutil attach"; exit 1; fi

        SRC=$(ls -d "$MOUNT"/*.app 2>/dev/null | head -n 1)
        if [ -z "$SRC" ]; then hdiutil detach "$MOUNT" -quiet; echo "ОШИБКА: в образе нет .app"; exit 1; fi

        DEST="__BASE__/__BUNDLE__"
        mkdir -p "__BASE__"
        if [ -e "$DEST" ]; then
          mv "$DEST" "$DEST.old-__PID__" || { hdiutil detach "$MOUNT" -quiet; echo "ОШИБКА: не удалось отодвинуть старый бандл"; exit 1; }
        fi
        if ! cp -R "$SRC" "$DEST"; then
          [ -e "$DEST.old-__PID__" ] && mv "$DEST.old-__PID__" "$DEST"
          hdiutil detach "$MOUNT" -quiet
          echo "ОШИБКА: копирование нового бандла"
          exit 1
        fi

        # Образ скачан не браузером, но quarantine мог прилипнуть к файлу .dmg:
        # снимаем, иначе Gatekeeper попросит «правый клик → Открыть» после обновления.
        xattr -dr com.apple.quarantine "$DEST" 2>/dev/null
        hdiutil detach "$MOUNT" -quiet
        rm -rf "$DEST.old-__PID__"

        echo "[$(date '+%Y-%m-%d %H:%M:%S')] запускаю $DEST"
        open -n "$DEST"
        """;

    /// <summary>Тело bash-скрипта подмены бандла. Вынесено, чтобы проверять тестами.</summary>
    public static string BuildMacUpdateScript(int launcherPid, string dmgPath, string bundleName, string installBase, string logPath)
        => MacScriptTemplate
            .Replace("__PID__", launcherPid.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("__DMG__", dmgPath, StringComparison.Ordinal)
            .Replace("__BUNDLE__", bundleName, StringComparison.Ordinal)
            .Replace("__BASE__", installBase, StringComparison.Ordinal)
            .Replace("__LOG__", logPath, StringComparison.Ordinal);

    /// <summary>Поднимается от исполняемого файла вверх до каталога «*.app» (бандла).</summary>
    public static string? ResolveMacBundlePath(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return null;
        }

        // Пути macOS всегда с '/': режем строкой, а не DirectoryInfo/Path, чтобы логика
        // была одинаковой на любой платформе (тесты идут на всех трёх ногах CI).
        var path = executablePath.Replace('\\', '/');
        var cut = path.LastIndexOf(".app/", StringComparison.OrdinalIgnoreCase);
        return cut < 0 ? null : path[..(cut + ".app".Length)];
    }

    /// <summary>
    /// Куда ставить новый бандл: если лаунчер запущен прямо с образа (/Volumes/…) — ставим
    /// в /Applications; иначе обновляем на месте (там, где бандл лежит сейчас).
    /// </summary>
    public static string ResolveMacInstallBase(string bundlePath)
    {
        if (bundlePath.StartsWith("/Volumes/", StringComparison.Ordinal))
        {
            return "/Applications";
        }

        var cut = bundlePath.LastIndexOf('/');
        return cut > 0 ? bundlePath[..cut] : "/Applications";
    }

    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    private async Task ApplyMacAsync(UpdatePlan plan, CancellationToken ct)
    {
        if (!plan.Asset.Name.EndsWith(".dmg", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Для macOS-обновления нужен .dmg, а в релизе выбран файл {plan.Asset.Name}.");
        }

        var executable = options.ExecutablePath ?? Environment.ProcessPath;
        var bundle = ResolveMacBundlePath(executable)
                     ?? throw new InvalidOperationException(
                         "Не удалось найти бандл «.app» текущего лаунчера: вероятно, он запущен не из .app. "
                         + "Установите обновление вручную из скачанного .dmg.");

        var bundleName = Path.GetFileName(bundle);
        var installBase = ResolveMacInstallBase(bundle);

        // Права на папку назначения проверяем заранее: иначе скрипт упадёт уже после выхода лаунчера.
        if (!IsDirectoryWritable(installBase) && installBase != "/Applications")
        {
            installBase = "/Applications";
        }

        if (!IsDirectoryWritable(installBase))
        {
            throw new InvalidOperationException(
                $"Нет прав на запись в {installBase}. Установите обновление вручную: скачанный .dmg лежит в папке обновлений.");
        }

        var script = Path.Combine(plan.StagingDirectory, "apply-update.sh");
        var logFile = Path.Combine(plan.StagingDirectory, "apply-update.log");
        var body = BuildMacUpdateScript(Environment.ProcessId, plan.TargetPath, bundleName, installBase, logFile);
        await File.WriteAllTextAsync(script, body, ct).ConfigureAwait(false);
        File.SetUnixFileMode(script,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

        log.Info("Update", $"macOS: подмена бандла скриптом {script} (бандл {bundle} → {installBase})");

        // Отдельный процесс: переживёт выход лаунчера и сделает подмену с перезапуском.
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/bin/bash", $"\"{script}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = plan.StagingDirectory
        });
    }

    private static bool IsDirectoryWritable(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            var probe = Path.Combine(path, ".ehot-update-probe");
            using (File.Create(probe))
            {
            }

            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Выбирает файл под текущую ОС и архитектуру из списка ассетов релиза.
    /// Приоритет: установщик → архив, совпадение по RID (win-x64, osx-arm64, …).
    /// </summary>
    public static ReleaseAsset? SelectAsset(IReadOnlyList<ReleaseAsset> assets)
    {
        var osToken = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";
        var arch = ArchToken();

        var candidates = assets
            .Select(a => (Asset: a, Name: a.Name.ToLowerInvariant()))
            // Имя файла должно содержать ОС и архитектуру: ehоt-0.2.0-osx-arm64.dmg
            .Where(x => x.Name.Contains(osToken, StringComparison.Ordinal)
                        && (x.Name.Contains(arch, StringComparison.Ordinal)
                            || OperatingSystem.IsMacOS() && x.Name.Contains("universal", StringComparison.Ordinal)))
            .ToList();

        // Приоритет: установщик (проще пользователю) → архив (портативно) → образ.
        string[] preferred = OperatingSystem.IsWindows()
            ? [".exe", ".zip"]
            : OperatingSystem.IsMacOS() ? [".dmg", ".zip"] : [".tar.gz", ".zip"];

        foreach (var extension in preferred)
        {
            var match = candidates.FirstOrDefault(x => x.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
            if (match.Asset is not null)
            {
                return match.Asset;
            }
        }

        return null;
    }

    private static string ArchToken() => RuntimeInformation.ProcessArchitecture switch
    {
        Architecture.Arm64 => "arm64",
        Architecture.X64 => "x64",
        Architecture.X86 => "x86",
        _ => "x64"
    };

    /// <summary>Размер + SHA-256 (если релиз её публикует). false — файл подозрительный/битый.</summary>
    private static async Task<bool> VerifyDownloadedFileAsync(string target, ReleaseAsset asset, ReleaseInfo release, CancellationToken ct)
    {
        var actualSize = new FileInfo(target).Length;
        if (asset.SizeBytes > 0 && actualSize != asset.SizeBytes)
        {
            return false;
        }

        if ((asset.Sha256 ?? release.Sha256) is { Length: 64 } expected)
        {
            await using var stream = File.OpenRead(target);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false));
            return hash.Equals(expected, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private static ReleaseInfo? ToReleaseInfo(GitHubRelease release)
    {
        var version = ParseVersion(release.TagName) ?? ParseVersion(release.Name);
        if (version is null)
        {
            return null;
        }

        var assets = release.Assets
            .Select(a => new ReleaseAsset(a.Name, new Uri(a.BrowserDownloadUrl), a.Size, a.Id, ParseSha256Digest(a.Digest)))
            .ToList();
        // Хэш релиза (если опубликован как ассет *.sha256) подставляется в ReleaseInfo.Sha256
        // вызывающей стороной после скачивания самого файла хэша.

        return new ReleaseInfo(
            version,
            release.TagName,
            string.IsNullOrWhiteSpace(release.Name) ? release.TagName : release.Name,
            release.Body,
            new Uri(release.HtmlUrl),
            release.PublishedAt,
            release.Prerelease,
            assets,
            null);
    }

    /// <summary>Разбор SHA-256, который GitHub возвращает для конкретного файла релиза.</summary>
    public static string? ParseSha256Digest(string? digest)
    {
        const string prefix = "sha256:";
        if (digest is null || !digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var hash = digest[prefix.Length..];
        return hash.Length == 64 && hash.All(Uri.IsHexDigit) ? hash : null;
    }

    /// <summary>SHA-256 из manifest сайта — без префикса «sha256:».</summary>
    private static string? ParseBareSha256(string? hash)
        => hash is { Length: 64 } && hash.All(Uri.IsHexDigit) ? hash : null;

    /// <summary>Достаёт версию из тега: v0.1.0-beta.1 → 0.1.0.</summary>
    public static Version? ParseVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var text = raw.Trim().TrimStart('v', 'V');
        var cut = text.IndexOfAny(['-', '+']);
        if (cut > 0)
        {
            text = text[..cut];
        }

        return Version.TryParse(text, out var version) ? version : null;
    }

    private sealed class ManifestDto
    {
        [JsonPropertyName("version")] public string Version { get; init; } = string.Empty;
        [JsonPropertyName("publishedAt")] public DateTimeOffset PublishedAt { get; init; }
        [JsonPropertyName("notes")] public string? Notes { get; init; }
        [JsonPropertyName("files")] public List<ManifestFileDto> Files { get; init; } = [];
    }

    private sealed class ManifestFileDto
    {
        [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;
        [JsonPropertyName("size")] public long Size { get; init; }
        [JsonPropertyName("sha256")] public string? Sha256 { get; init; }
    }

    private sealed record GitHubRelease
    {
        [JsonPropertyName("tag_name")] public string TagName { get; init; } = string.Empty;
        [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;
        [JsonPropertyName("body")] public string? Body { get; init; }
        [JsonPropertyName("html_url")] public string HtmlUrl { get; init; } = string.Empty;
        [JsonPropertyName("draft")] public bool Draft { get; init; }
        [JsonPropertyName("prerelease")] public bool Prerelease { get; init; }
        [JsonPropertyName("published_at")] public DateTimeOffset PublishedAt { get; init; }
        [JsonPropertyName("assets")] public List<GitHubAsset> Assets { get; init; } = [];
    }

    private sealed record GitHubAsset
    {
        [JsonPropertyName("id")] public long Id { get; init; }
        [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;
        [JsonPropertyName("size")] public long Size { get; init; }
        [JsonPropertyName("digest")] public string? Digest { get; init; }
        [JsonPropertyName("browser_download_url")] public string BrowserDownloadUrl { get; init; } = string.Empty;
    }
}
