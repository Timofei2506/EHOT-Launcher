using System.Text.Json;
using EHOT.Launcher.Core.Platform;
using EHOT.Launcher.Game.Install;
using Xunit;

namespace EHOT.Launcher.Tests.Game;

public sealed class ForgeLauncherProfileBootstrapTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ehot-forge-profile-" + Guid.NewGuid().ToString("N"));

    public ForgeLauncherProfileBootstrapTests()
    {
        Directory.CreateDirectory(_root);
    }

    [Fact]
    public async Task EnsureAsync_CreatesMinimalProfileWhenNoLauncherProfileExists()
    {
        var created = await ForgeLauncherProfileBootstrap.EnsureAsync(_root, TestContext.Current.CancellationToken);

        var profilePath = Path.Combine(_root, "launcher_profiles.json");
        Assert.True(created);
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(profilePath, TestContext.Current.CancellationToken));
        Assert.Equal(JsonValueKind.Object, document.RootElement.GetProperty("profiles").ValueKind);
        Assert.Empty(document.RootElement.GetProperty("profiles").EnumerateObject());
    }

    [Fact]
    public async Task EnsureAsync_PreservesExistingLauncherProfile()
    {
        var profilePath = Path.Combine(_root, "launcher_profiles.json");
        const string content = "{\"profiles\":{\"existing\":{\"name\":\"Existing\"}}}";
        await File.WriteAllTextAsync(profilePath, content, TestContext.Current.CancellationToken);

        var created = await ForgeLauncherProfileBootstrap.EnsureAsync(_root, TestContext.Current.CancellationToken);

        Assert.False(created);
        Assert.Equal(content, await File.ReadAllTextAsync(profilePath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task EnsureAsync_AcceptsMicrosoftStoreLauncherProfileWithoutCreatingAnotherFile()
    {
        var profilePath = Path.Combine(_root, "launcher_profiles_microsoft_store.json");
        const string content = "{\"profiles\":{}}";
        await File.WriteAllTextAsync(profilePath, content, TestContext.Current.CancellationToken);

        var created = await ForgeLauncherProfileBootstrap.EnsureAsync(_root, TestContext.Current.CancellationToken);

        Assert.False(created);
        Assert.False(File.Exists(Path.Combine(_root, "launcher_profiles.json")));
        Assert.Equal(content, await File.ReadAllTextAsync(profilePath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void FormatInstallerOutput_IncludesBothProcessStreams()
    {
        var result = new ProcessResult(1, "Installer stdout failure", "Installer stderr detail", TimeSpan.FromSeconds(1));

        var output = LoaderInstaller.FormatInstallerOutput(result);

        Assert.Contains("stdout:", output, StringComparison.Ordinal);
        Assert.Contains("Installer stdout failure", output, StringComparison.Ordinal);
        Assert.Contains("stderr:", output, StringComparison.Ordinal);
        Assert.Contains("Installer stderr detail", output, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatInstallerOutputExplainsWhenProcessHasNoOutput()
    {
        var result = new ProcessResult(1, string.Empty, string.Empty, TimeSpan.FromSeconds(1));

        var output = LoaderInstaller.FormatInstallerOutput(result);

        Assert.Contains("stdout/stderr", output, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }
}
