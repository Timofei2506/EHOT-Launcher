using Avalonia.Headless.XUnit;
using EHOT.Launcher.Content.Models;
using EHOT.Launcher.Core.Models;
using EHOT.Launcher.UI.Services;
using EHOT.Launcher.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace EHOT.Launcher.UI.Tests;

public sealed class CatalogReliabilityTests
{
    [AvaloniaFact]
    public async Task Catalog_DoesNotHideResultsByCurrentProfile_AndShowsErrors()
    {
        var services = AppBootstrap.BuildServiceProvider();
        var state = services.GetRequiredService<IAppState>();
        await state.SetProfileAsync(new GameProfile { Id = "test", Name = "test", MinecraftVersion = "snapshot-without-mods", InstanceDirectory = "test" });
        var provider = new FakeProvider();
        var vm = ActivatorUtilities.CreateInstance<ModsViewModel>(services, new Registry(provider));
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.Null(provider.LastQuery!.MinecraftVersion);
        Assert.Single(vm.Items);
        provider.Fail = true;
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.True(vm.HasError);
        Assert.Equal("Не удалось загрузить каталог", vm.EmptyStateTitle);
        Assert.Empty(vm.Items);
        provider.Fail = false;
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.False(vm.HasError);
        Assert.Single(vm.Items);
    }

    private sealed class Registry(IContentProvider provider) : IContentProviderRegistry
    {
        public IReadOnlyList<IContentProvider> Providers => [provider];
        public IContentProvider? Get(string id) => id == provider.Id ? provider : null;
        public IContentProvider Primary => provider;
    }
    private sealed class FakeProvider : IContentProvider
    {
        public bool Fail { get; set; }
        public ContentSearchQuery? LastQuery { get; private set; }
        public string Id => "test";
        public string DisplayName => "Test";
        public bool IsAvailable => true;
        public string? UnavailableReason => null;
        public ContentType[] SupportedTypes => [ContentType.Mod];
        public Task<ContentSearchPage> SearchAsync(ContentSearchQuery query, CancellationToken ct = default)
        {
            LastQuery = query;
            if (Fail) throw new HttpRequestException("offline");
            ContentProject item = new() { ProviderId = Id, Id = "test", Slug = "test", Title = "Test", Description = "test", Type = query.Type };
            return Task.FromResult(new ContentSearchPage([item], 1, query.Offset, query.Limit));
        }
        public Task<ContentProject?> GetProjectAsync(string idOrSlug, CancellationToken ct = default) => Task.FromResult<ContentProject?>(null);
        public Task<IReadOnlyList<ContentVersion>> GetVersionsAsync(string projectId, string? minecraftVersion = null, LoaderKind? loader = null, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ContentVersion>>([]);
        public Task<ContentVersion?> GetVersionAsync(string versionId, CancellationToken ct = default) => Task.FromResult<ContentVersion?>(null);
    }
}
