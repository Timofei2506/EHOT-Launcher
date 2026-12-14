using Avalonia.Headless.XUnit;
using EHOT.Launcher.Content;
using EHOT.Launcher.Core.Models;
using EHOT.Launcher.UI.Services;
using EHOT.Launcher.UI.ViewModels;
using Xunit;

namespace EHOT.Launcher.UI.Tests;

public sealed class MixedNewsTests
{
    [AvaloniaFact]
    public async Task MixedFeed_FiltersBothSourcesAndOpensLauncherNewsWithoutMojangRequest()
    {
        var mc = new FakeMinecraftNews();
        var vm = new NewsViewModel(mc, new NoTranslation(), new FakeLauncherNews());
        await vm.OnNavigatedToAsync(TestContext.Current.CancellationToken);
        Assert.Equal(3, vm.Items.Count);
        Assert.True(vm.Items[0].IsLauncher);
        Assert.False(vm.RestItems[0].IsLauncher); // both sources immediately visible
        vm.SetTabCommand.Execute("Minecraft");
        Assert.Equal(2, vm.Items.Count);
        Assert.All(vm.Items, card => Assert.False(card.IsLauncher));
        vm.SetTabCommand.Execute("Лаунчер");
        var card = Assert.Single(vm.Items);
        Assert.True(card.IsLauncher);
        await vm.OpenArticleCommand.ExecuteAsync(card);
        Assert.True(vm.IsArticleOpen);
        Assert.Equal("Описание релиза", vm.ArticleBody);
        Assert.Equal(0, mc.ArticleRequests);
        Assert.False(vm.CanToggleArticleLanguage);
        vm.CloseArticleCommand.Execute(null);
        vm.SetTabCommand.Execute("Обновления");
        Assert.Equal(2, vm.Items.Count);
        Assert.Contains(vm.Items, i => i.IsLauncher);
        Assert.Contains(vm.Items, i => !i.IsLauncher);
    }

    [AvaloniaFact]
    public async Task MixedFeed_RemainsUsableWhenMinecraftSourceFails()
    {
        var vm = new NewsViewModel(new FakeMinecraftNews { Fails = true }, new NoTranslation(), new FakeLauncherNews());
        await vm.OnNavigatedToAsync(TestContext.Current.CancellationToken);
        Assert.True(Assert.Single(vm.Items).IsLauncher);
    }

    private sealed class FakeMinecraftNews : IMinecraftNewsService
    {
        public bool Fails { get; init; }
        public int ArticleRequests { get; private set; }
        public Task<IReadOnlyList<NewsItem>> GetLatestAsync(int count = 8, CancellationToken ct = default)
        {
            if (Fails) throw new InvalidOperationException("offline");
            IReadOnlyList<NewsItem> items =
            [
                new("Minecraft release", "1.21", "release", "", DateTimeOffset.Parse("2025-01-02T00:00:00Z"), "release", "release"),
                new("Snapshot", "25w01a", "snapshot", "", DateTimeOffset.Parse("2025-01-01T00:00:00Z"), "snapshot", "snapshot")
            ];
            return Task.FromResult(items);
        }
        public Task<string?> GetArticleHtmlAsync(string contentPath, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<NewsArticle?> GetArticleAsync(string contentPath, CancellationToken ct = default)
        {
            ArticleRequests++;
            return Task.FromResult<NewsArticle?>(null);
        }
    }
    private sealed class NoTranslation : ITranslationService
    {
        public Task<string?> TranslateToRussianAsync(string text, CancellationToken ct = default) => Task.FromResult<string?>(null);
    }
    private sealed class FakeLauncherNews : ILauncherNewsService
    {
        public Task<IReadOnlyList<AnnouncementDto>> GetLatestAsync(CancellationToken ct = default)
        {
            IReadOnlyList<AnnouncementDto> result =
            [new AnnouncementDto { Id = "release-2-0-0", Title = "EHOT 2", Text = "Описание релиза", At = DateTimeOffset.Parse("2025-01-03T00:00:00Z") }];
            return Task.FromResult(result);
        }
    }
}
