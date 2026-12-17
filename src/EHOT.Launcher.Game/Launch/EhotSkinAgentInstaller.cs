using System.Security.Cryptography;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Platform;

namespace EHOT.Launcher.Game.Launch;

internal static class EhotSkinAgentInstaller
{
    private const string ResourceName = "EHOT.Launcher.Game.Assets.ehot-skins.ehot-skin-agent.jar";

    public static async Task<string?> EnsureAsync(IAppPaths paths, ILogService log, CancellationToken ct = default)
    {
        try
        {
            await using var resource = typeof(EhotSkinAgentInstaller).Assembly.GetManifestResourceStream(ResourceName);
            if (resource is null)
            {
                log.Warn("EhotSkins", "Skin-agent не встроен в эту сборку — vanilla-скины EHOT отключены.");
                return null;
            }

            using var memory = new MemoryStream();
            await resource.CopyToAsync(memory, ct).ConfigureAwait(false);
            var bytes = memory.ToArray();
            var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            var directory = Path.Combine(paths.CacheDirectory, "ehot-skins");
            Directory.CreateDirectory(directory);

            var target = Path.Combine(directory, $"ehot-skin-agent-{hash[..16]}.jar");
            if (!File.Exists(target))
            {
                var temporary = target + $".{Guid.NewGuid():N}.tmp";
                try
                {
                    await File.WriteAllBytesAsync(temporary, bytes, ct).ConfigureAwait(false);
                    try
                    {
                        File.Move(temporary, target);
                    }
                    catch (IOException) when (File.Exists(target))
                    {
                        File.Delete(temporary);
                    }

                    log.Info("EhotSkins", $"Skin-agent установлен ({bytes.Length} байт, SHA-256 {hash[..16]}).");
                }
                finally
                {
                    if (File.Exists(temporary))
                    {
                        File.Delete(temporary);
                    }
                }
            }

            return target;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            log.Warn("EhotSkins", $"Skin-agent не установлен ({ex.Message}) — игра стартует без интеграции скинов.");
            return null;
        }
    }
}
