using System.Text;

namespace EHOT.Launcher.Game.Install;

internal static class ForgeLauncherProfileBootstrap
{
    private static readonly byte[] EmptyProfiles = Encoding.UTF8.GetBytes("{\"profiles\":{}}\n");

    public static async Task<bool> EnsureAsync(string minecraftDirectory, CancellationToken ct = default)
    {
        var launcherProfiles = Path.Combine(minecraftDirectory, "launcher_profiles.json");
        var microsoftStoreProfiles = Path.Combine(minecraftDirectory, "launcher_profiles_microsoft_store.json");
        if (File.Exists(launcherProfiles) || File.Exists(microsoftStoreProfiles))
        {
            return false;
        }

        Directory.CreateDirectory(minecraftDirectory);
        var temporary = launcherProfiles + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, EmptyProfiles, ct).ConfigureAwait(false);
            try
            {
                File.Move(temporary, launcherProfiles);
                return true;
            }
            catch (IOException) when (File.Exists(launcherProfiles) || File.Exists(microsoftStoreProfiles))
            {
                return false;
            }
        }
        finally
        {
            if (File.Exists(temporary))
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (IOException)
                {
                }
            }
        }
    }
}
