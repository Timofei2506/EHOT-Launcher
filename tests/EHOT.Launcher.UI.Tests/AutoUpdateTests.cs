using Avalonia.Headless.XUnit;
using EHOT.Launcher.UI.Services;
using EHOT.Launcher.UI.ViewModels;
using EHOT.Launcher.Update;
using Xunit;

namespace EHOT.Launcher.UI.Tests;

public sealed class AutoUpdateTests
{
    [AvaloniaFact]
    public async Task AutoUpdate_InstallsOnlyVerifiedReleaseWhenNoGameRuns()
    {
        var updater = new FakeUpdater(new string('a', 64));
        var vm = new UpdateViewModel(updater, new ToastService(), new FriendsAndRoomsTests.NullLogService());
        await vm.RunAutomaticUpdateAsync(true, () => false, TestContext.Current.CancellationToken);
        Assert.Equal(1, updater.Checks);
        Assert.Equal(1, updater.Downloads);
        Assert.Equal(1, updater.Applies);
    }

    [AvaloniaTheory]
    [InlineData(false, false, false)]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    public async Task AutoUpdate_DoesNotApplyForUnsupportedOsRunningGameOrMissingHash(bool supported, bool gameRunning, bool hasHash)
    {
        var updater = new FakeUpdater(hasHash ? new string('a', 64) : null);
        var vm = new UpdateViewModel(updater, new ToastService(), new FriendsAndRoomsTests.NullLogService());
        await vm.RunAutomaticUpdateAsync(supported, () => gameRunning, TestContext.Current.CancellationToken);
        Assert.Equal(1, updater.Downloads);
        Assert.Equal(0, updater.Applies);
        Assert.True(vm.IsReady);
    }

    [AvaloniaFact]
    public async Task Update_CheckFailure_ShowsBannerAndCanBeDismissed()
    {
        var updater = new FakeUpdater(new string('a', 64), failCheck: true);
        var vm = new UpdateViewModel(updater, new ToastService(), new FriendsAndRoomsTests.NullLogService());

        await vm.CheckCommand.ExecuteAsync(null);

        Assert.True(vm.HasUpdateError);
        Assert.True(vm.IsVisible);
        Assert.Contains("Не удалось проверить", vm.StatusText);
        Assert.Equal("GitHub вернул 403.", vm.ErrorText);

        vm.DismissCommand.Execute(null);
        Assert.False(vm.HasUpdateError);
        Assert.False(vm.IsVisible);
    }

    private sealed class FakeUpdater(string? hash, bool failCheck = false) : IUpdateService
    {
        public Version CurrentVersion => new(1, 0, 0);
        public bool IsConfigured => true;
        public int Checks { get; private set; }
        public int Downloads { get; private set; }
        public int Applies { get; private set; }
        public Task<UpdateCheckResult> CheckAsync(bool includePrerelease = true, CancellationToken ct = default)
        {
            Checks++;
            if (failCheck)
            {
                return Task.FromResult(new UpdateCheckResult(
                    UpdateAvailability.Failed, null, CurrentVersion, "GitHub вернул 403."));
            }

            var asset = new ReleaseAsset("test.zip", new Uri("https://example.invalid/test.zip"), 100, 1, hash);
            var release = new ReleaseInfo(new Version(2, 0, 0), "v2.0.0", "Test", null,
                new Uri("https://example.invalid/release"), DateTimeOffset.UtcNow, false, [asset]);
            return Task.FromResult(new UpdateCheckResult(UpdateAvailability.Available, release));
        }
        public Task<UpdatePlan> DownloadAsync(ReleaseInfo release, IProgress<UpdateProgress>? progress = null, CancellationToken ct = default)
        {
            Downloads++;
            return Task.FromResult(new UpdatePlan(release, release.Assets[0], "test.zip", "."));
        }
        public Task ApplyAsync(UpdatePlan plan, CancellationToken ct = default)
        {
            Applies++;
            return Task.CompletedTask;
        }
    }
}
