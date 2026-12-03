using System.Security.Cryptography;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Models;

namespace EHOT.Launcher.Game.Launch;

/// <summary>
/// Встроенный Fabric-мод «EHOT Skins»: перед запуском Fabric-профиля подкладывает
/// jar из ресурсов лаунчера в mods\ профиля (создаёт при необходимости).
///
/// Правила:
///  • только Loader == Fabric и точная версия Minecraft, под которую собран мод;
///  • в mods\ кладутся РОВНО файлы ehot-skins-mc&lt;mc&gt;.jar; чужой jar под другим MC удаляется,
///    чтобы Fabric не ругался на несовместимость;
///  • файл в mods\ обновляется при несовпадении SHA-256 с встроенным (автообновление вместе с лаунчером);
///  • любая ошибка НЕ прерывает запуск — пишется в лог, игра стартует без мода.
/// </summary>
internal static class BuiltinSkinsModInstaller
{
    private const string ResourcePrefix = "EHOT.Launcher.Game.Assets.ehot-skins.";
    private static readonly string[] SupportedVersions = ["1.20.1", "1.21.1"];

    public static async Task EnsureAsync(GameProfile profile, ILogService log, CancellationToken ct = default)
    {
        try
        {
            ct.ThrowIfCancellationRequested();

            if (profile.Loader != LoaderKind.Fabric)
            {
                return; // Vanilla/Forge/NeoForge/Quilt — не трогаем.
            }

            var mc = profile.MinecraftVersion.Trim();
            if (!SupportedVersions.Contains(mc, StringComparer.Ordinal))
            {
                log.Info("EhotSkins", $"Встроенный skin-мод не собран под Minecraft {mc} — пропускаю (игра стартует как обычно).");
                return;
            }

            var modsDir = Path.Combine(profile.InstanceDirectory, "mods");
            Directory.CreateDirectory(modsDir);

            // Убираем чужие варианты нашего mod'а под другие версии MC.
            foreach (var file in Directory.EnumerateFiles(modsDir, "ehot-skins-mc*.jar"))
            {
                var name = Path.GetFileName(file);
                if (!name.Equals($"ehot-skins-mc{mc}.jar", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        File.Delete(file);
                        log.Info("EhotSkins", $"Удалён несовместимый {name} из mods\\ профиля.");
                    }
                    catch (Exception ex)
                    {
                        log.Warn("EhotSkins", $"Не удалось удалить {name}: {ex.Message}");
                    }
                }
            }

            var target = Path.Combine(modsDir, $"ehot-skins-mc{mc}.jar");
            var embeddedBytes = await ReadEmbeddedAsync(mc, ct).ConfigureAwait(false);
            if (embeddedBytes is null)
            {
                log.Warn("EhotSkins", $"Встроенный ресурс ehot-skins-mc{mc}.jar не найден в лаунчере — mod не подложен.");
                return;
            }

            if (File.Exists(target) && await FilesMatchAsync(target, embeddedBytes, ct).ConfigureAwait(false))
            {
                log.Info("EhotSkins", $"ehot-skins-mc{mc}.jar актуален (mods\\ профиля).");
                return;
            }

            var temp = target + ".tmp";
            await File.WriteAllBytesAsync(temp, embeddedBytes, ct).ConfigureAwait(false);
            File.Move(temp, target, overwrite: true);
            log.Info("EhotSkins", $"ehot-skins-mc{mc}.jar установлен в mods\\ профиля ({embeddedBytes.Length} байт).");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Скины — не критично для запуска; не мешаем игре стартовать.
            log.Warn("EhotSkins", $"Мод не подложен ({ex.Message}) — игра стартует без него.");
        }
    }

    private static async Task<byte[]?> ReadEmbeddedAsync(string mc, CancellationToken ct)
    {
        var assembly = typeof(BuiltinSkinsModInstaller).Assembly;
        var name = ResourcePrefix + $"ehot-skins-mc{mc}.jar";
        await using var stream = assembly.GetManifestResourceStream(name);
        if (stream is null)
        {
            return null;
        }

        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory, ct).ConfigureAwait(false);
        return memory.ToArray();
    }

    private static async Task<bool> FilesMatchAsync(string path, byte[] embeddedBytes, CancellationToken ct)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Length != embeddedBytes.Length)
            {
                return false;
            }

            await using var stream = File.OpenRead(path);
            using var sha = SHA256.Create();
            var hash = await sha.ComputeHashAsync(stream, ct).ConfigureAwait(false);
            var embeddedHash = SHA256.HashData(embeddedBytes);
            return hash.AsSpan().SequenceEqual(embeddedHash);
        }
        catch
        {
            return false; // при сомнениях — перезапишем
        }
    }
}
