using System.Text;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Models;
using EHOT.Launcher.Core.Platform;
using EHOT.Launcher.Storage;

namespace EHOT.Launcher.Game.Profiles;

/// <summary>
/// Одноразовый переезд старого расположения данных («instances\instances\&lt;профиль&gt;»)
/// на чистое:
/// <list type="bullet">
///   <item><c>game\</c> — общие файлы игры (versions, libraries, assets);</item>
///   <item><c>profiles\&lt;имя&gt;\</c> — папка игры каждого профиля (saves, mods, options.txt…);</item>
///   <item><c>logs\</c> — все логи в одном месте (лаунчер, запуски игры).</item>
/// </list>
/// Инстансы старых импортированных сборок жили прямо в <c>instances\&lt;имя&gt;</c>
/// (с полной копией игры внутри) — они распознаются по базе профилей и переезжают
/// в <c>profiles\</c>, а их копии версии удаляются как дубли общей установки.
/// Ничего не перезаписывается; удаляются только пустые «-заглушки» и (при чистом переезде)
/// дублирующиеся деревья versions/libraries/assets внутри профиля — они жёсткие
/// ссылки/копии общей установки в <c>game\</c>.
/// Идемпотентно: повторный запуск после частичного переезда продолжает с того же места.
/// Пользовательские файлы (saves, mods, options.txt, ресурспаки, логи игры) не трогаются.
/// </summary>
public static class DataLayoutMigrator
{
    public sealed record Result(
        bool Ran,
        int FilesMoved,
        int ProfilesMoved,
        int DuplicateFilesRemoved,
        long DuplicateBytesFreed,
        int LaunchLogsMoved,
        int Errors,
        string? Note);

    public static async Task<Result> RunAsync(
        IAppPaths paths,
        ISettingsRepository settings,
        IProfileRepository profiles,
        ILogService log,
        CancellationToken ct = default)
    {
        try
        {
            var cfg = await settings.LoadAsync(ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(cfg.MinecraftDirectory))
            {
                // Кастомный каталог игры: не трогаем его вообще, миграция — только для стандартного.
                log.Info("Migration", "Указан свой каталог игры в настройках — авто-переезд пропущен.");
                return new Result(false, 0, 0, 0, 0, 0, 0, "Кастомный каталог игры — авто-переезд не выполнялся.");
            }

            var legacyRoot = Path.Combine(paths.AppDataDirectory, "instances");
            if (!Directory.Exists(legacyRoot))
            {
                return new Result(false, 0, 0, 0, 0, 0, 0, null);
            }

            var newGame = paths.DefaultMinecraftDirectory;     // …\game
            var newProfiles = paths.ProfilesDirectory;         // …\profiles
            var sharedLogs = paths.LogsDirectory;              // …\logs
            Directory.CreateDirectory(newGame);
            Directory.CreateDirectory(newProfiles);
            Directory.CreateDirectory(sharedLogs);

            var filesMoved = 0;
            var profilesMoved = 0;
            var launchLogsMoved = 0;
            var errors = 0;

            // Инстансы, которые безапелляционно считаем профилями, а не общими файлами:
            // точное совпадение instance_dir с непосредственным ребёнком legacyRoot.
            var knownInstanceDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IReadOnlyList<GameProfile> dbProfiles = [];
            try
            {
                dbProfiles = await profiles.GetAllAsync(ct).ConfigureAwait(false);
                foreach (var p in dbProfiles)
                {
                    knownInstanceDirs.Add(Normalize(p.InstanceDirectory));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Без базы дубликатов не вычислить — но и падать нельзя.
                errors++;
                log.Warn("Migration", $"Не удалось прочитать профили из базы перед переездом: {ex.Message}");
            }

            var movedProfiles = new List<(string OldPath, string Folder)>();

            // --- 1. Общая часть: instances\* → game\ ; инстансы сборок → profiles\ ------
            foreach (var dir in Directory.EnumerateDirectories(legacyRoot))
            {
                ct.ThrowIfCancellationRequested();
                var name = Path.GetFileName(dir);
                if (string.Equals(name, "instances", StringComparison.OrdinalIgnoreCase))
                {
                    continue; // вложенные профили — шаг 2
                }

                if (knownInstanceDirs.Contains(Normalize(dir)))
                {
                    var folder = name;
                    MoveProfileDir(dir, Path.Combine(newProfiles, folder), ref filesMoved, ref errors);
                    movedProfiles.Add((dir, folder));
                    profilesMoved++;
                    continue;
                }

                // переносим папку в game\ С ИМЕНЕМ: game\versions, game\libraries, game\assets…
                MergeDirectory(dir, Path.Combine(newGame, name), ref filesMoved, ref errors);
            }

            foreach (var file in Directory.EnumerateFiles(legacyRoot))
            {
                MoveFile(file, Path.Combine(newGame, Path.GetFileName(file)), ref filesMoved, ref errors);
            }

            // --- 2. Вложенные профили: instances\instances\<папка> → profiles\<папка> -----
            var legacyNested = Path.Combine(legacyRoot, "instances");
            if (Directory.Exists(legacyNested))
            {
                foreach (var profileDir in Directory.EnumerateDirectories(legacyNested))
                {
                    ct.ThrowIfCancellationRequested();
                    var folder = Path.GetFileName(profileDir);
                    MoveProfileDir(profileDir, Path.Combine(newProfiles, folder), ref filesMoved, ref errors);
                    movedProfiles.Add((profileDir, folder));
                    profilesMoved++;
                }
            }

            // --- 3. Внутри переехавших профилей -----------------------------------------
            var duplicatesRemoved = 0;
            long duplicateBytes = 0;
            var safeToDedup = errors == 0; // если общая часть переехала с ошибками — дубли не удаляем

            foreach (var (_, folder) in movedProfiles)
            {
                ct.ThrowIfCancellationRequested();
                var dir = Path.Combine(newProfiles, folder);

                // старая cwd-папка game\ → содержимое поднимаем в корень профиля
                var oldGame = Path.Combine(dir, "game");
                if (Directory.Exists(oldGame))
                {
                    MergeDirectory(oldGame, dir, ref filesMoved, ref errors);
                    TryDeleteEmptyTree(oldGame);
                }

                // логи запусков — в общий logs\ (с префиксом профиля, чтобы не перепутать)
                var oldLogs = Path.Combine(dir, "logs");
                if (Directory.Exists(oldLogs))
                {
                    foreach (var logFile in Directory.EnumerateFiles(oldLogs, "launch-*.log", SearchOption.TopDirectoryOnly))
                    {
                        var target = Path.Combine(sharedLogs, folder + "-" + Path.GetFileName(logFile));
                        var movedOne = 0;
                        MoveFile(logFile, target, ref movedOne, ref errors);
                        launchLogsMoved += movedOne;
                    }
                }

                // дубли shared-установки внутри профиля — удаляем только при чистом переезде
                if (safeToDedup)
                {
                    foreach (var sub in new[] { "versions", "libraries", "assets" })
                    {
                        var dup = Path.Combine(dir, sub);
                        if (!Directory.Exists(dup))
                        {
                            continue;
                        }

                        try
                        {
                            foreach (var f in Directory.EnumerateFiles(dup, "*", SearchOption.AllDirectories))
                            {
                                duplicateBytes += new FileInfo(f).Length;
                                duplicatesRemoved++;
                            }

                            Directory.Delete(dup, recursive: true);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            errors++;
                            log.Warn("Migration", $"Не удалились дубли «{dup}»: {ex.Message}");
                        }
                    }
                }

                // пустые «-заглушки» наверху профиля — удалить; непустые — оставить (это уже game-dir)
                foreach (var sub in new[] { "mods", "resourcepacks", "shaderpacks", "saves", "logs", "config" })
                {
                    var stub = Path.Combine(dir, sub);
                    if (Directory.Exists(stub) && !Directory.EnumerateFileSystemEntries(stub).Any())
                    {
                        try
                        {
                            Directory.Delete(stub);
                        }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                }
            }

            // --- 4. Убрать пустой legacy-корень ------------------------------------------
            TryDeleteEmptyTree(legacyRoot);

            // --- 5. БД: instance_dir → profiles\… -----------------------------------------
            var legacyNestedPrefix = Normalize(legacyNested) + Path.DirectorySeparatorChar;
            var movedByOldPath = movedProfiles
                .GroupBy(p => Normalize(p.OldPath))
                .ToDictionary(g => g.Key, g => g.First().Folder, StringComparer.OrdinalIgnoreCase);
            var dbUpdated = 0;
            try
            {
                foreach (var profile in dbProfiles)
                {
                    var norm = Normalize(profile.InstanceDirectory);
                    string? newDir = null;

                    if (movedByOldPath.TryGetValue(norm, out var folder))
                    {
                        newDir = Path.Combine(newProfiles, folder);
                    }
                    else if (norm.StartsWith(legacyNestedPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        newDir = Path.Combine(newProfiles, norm[legacyNestedPrefix.Length..]);
                    }

                    if (newDir is not null
                        && !string.Equals(norm, Normalize(newDir), StringComparison.OrdinalIgnoreCase))
                    {
                        await profiles.SaveAsync(profile with { InstanceDirectory = newDir }, ct).ConfigureAwait(false);
                        dbUpdated++;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors++;
                log.Warn("Migration", $"Не удалось обновить пути профилей в базе: {ex.Message}");
            }

            var summary = $"Переезд данных: файлов перенесено: {filesMoved}, профилей: {profilesMoved}, " +
                          $"дублей удалено: {duplicatesRemoved} ({duplicateBytes / (1024 * 1024)} МБ), " +
                          $"логов запусков: {launchLogsMoved}, профилей в БД обновлено: {dbUpdated}, ошибок: {errors}";
            log.Info("Migration", summary);
            return new Result(true, filesMoved, profilesMoved, duplicatesRemoved, duplicateBytes, launchLogsMoved, errors, summary);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            log.Error("Migration", "Авто-переезд папки данных не удался", ex);
            return new Result(false, 0, 0, 0, 0, 0, 1, $"Переезд не удался: {ex.Message}");
        }
    }

    private static string Normalize(string path)
        => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static void MoveProfileDir(string source, string destination, ref int filesMoved, ref int errors)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            if (Directory.Exists(destination))
            {
                MergeDirectory(source, destination, ref filesMoved, ref errors);
                TryDeleteEmptyTree(source);
            }
            else
            {
                Directory.Move(source, destination);
                filesMoved++;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errors++;
        }
    }

    /// <summary>Рекурсивно переносит файлы из source в target, ничего не перезаписывая.</summary>
    private static void MergeDirectory(string source, string target, ref int moved, ref int errors)
    {
        Directory.CreateDirectory(target);
        foreach (var dir in Directory.EnumerateDirectories(source))
        {
            MergeDirectory(dir, Path.Combine(target, Path.GetFileName(dir)), ref moved, ref errors);
        }

        foreach (var file in Directory.EnumerateFiles(source))
        {
            MoveFile(file, Path.Combine(target, Path.GetFileName(file)), ref moved, ref errors);
        }

        TryDeleteEmptyTree(source);
    }

    private static void MoveFile(string source, string target, ref int moved, ref int errors)
    {
        try
        {
            if (File.Exists(target) || Directory.Exists(target))
            {
                return; // не перезаписываем чужое
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(source, target);
            moved++;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errors++;
        }
    }

    /// <summary>Удаляет пустые каталоги снизу вверх (не файлы).</summary>
    private static void TryDeleteEmptyTree(string root)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            TryDeleteEmptyTree(dir);
        }

        try
        {
            if (!Directory.EnumerateFileSystemEntries(root).Any())
            {
                Directory.Delete(root);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
