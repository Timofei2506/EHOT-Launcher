using System.Net;
using EHOT.Launcher.Core.Diagnostics;
using EHOT.Launcher.Core.Models;
using EHOT.Launcher.Core.Net;
using EHOT.Launcher.Game.Install;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace EHOT.Launcher.Tests.Game;

/// <summary>
/// Forge берёт список сборок из promotions_slim.json на files.minecraftforge.net.
/// Этот домен должен проходить через общий HTTP-клиент: иначе загрузчик молча
/// превращается в «недоступен» для любой версии Minecraft, включая 1.20.1.
/// </summary>
public sealed class ForgeLoaderTests
{
    private sealed class PromotionsHandler : HttpMessageHandler
    {
        public Uri? RequestedUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestedUri = request.RequestUri;
            const string json = """
                {"homepage":"https://files.minecraftforge.net/","promos":{"1.20.1-recommended":"47.4.28","1.20.1-latest":"47.4.29"}}
                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class StubLog : ILogService
    {
        public IReadOnlyList<LogEntry> Recent => [];
#pragma warning disable CS0067
        public event Action<LogEntry>? EntryAdded;
#pragma warning restore CS0067
        public string CurrentLogFile => string.Empty;
        public void Write(LogLevel2 level, string category, string message, Exception? ex = null) { }
        public void Info(string category, string message) { }
        public void Warn(string category, string message, Exception? ex = null) { }
        public void Error(string category, string message, Exception? ex = null) { }
        public Task FlushAsync() => Task.CompletedTask;
    }

    [Fact]
    public async Task Forge_For1201_PromotionsHostAllowedAndVersionsParsed()
    {
        var handler = new PromotionsHandler();
        using var http = new HttpService(HttpSettings.Default, NullLogger<HttpService>.Instance, handler);
        var installer = new LoaderInstaller(http, null!, null!, null!, null!, new StubLog());

        var result = await installer.GetLoaderVersionsAsync(LoaderKind.Forge, "1.20.1", TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal("files.minecraftforge.net", handler.RequestedUri!.Host);
        Assert.Contains(result.Value!, option => option.Version == "47.4.28" && option.Stable == "recommended");
        Assert.Contains(result.Value!, option => option.Version == "47.4.29" && option.Stable == "latest");
    }
}
