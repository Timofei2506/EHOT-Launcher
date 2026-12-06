using System.Diagnostics;
using System.Net;
using EHOT.Launcher.Core.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace EHOT.Launcher.Tests.Net;

/// <summary>
/// Регрессия «бесконечной загрузки версии»: раньше клиент жил с таймаутом 30 минут на все запросы,
/// поэтому зависший ответ манифеста держал главный экран вечно. Теперь у API-запроса есть общий бюджет.
/// </summary>
public sealed class HttpServiceTimeoutTests
{
    /// <summary>Как и боевые DTO, поле размечено: GetJsonAsync разбирает ответ без смены регистра.</summary>
    private sealed class Stub
    {
        [System.Text.Json.Serialization.JsonPropertyName("latest")]
        public string? Latest { get; set; }
    }

    /// <summary>Сервер, который никогда не отвечает (так и выглядит блокировка Mojang у пользователя).</summary>
    private sealed class HangingHandler : HttpMessageHandler
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    /// <summary>Обычный отвечающий сервер — проверяем, что таймауты не сломали рабочий путь.</summary>
    private sealed class OkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"latest":"1.21.4"}""", System.Text.Encoding.UTF8, "application/json")
            };
            return Task.FromResult(response);
        }
    }

    private static HttpSettings FastSettings => new()
    {
        DefaultTimeout = TimeSpan.FromSeconds(1.2),
        AttemptTimeout = TimeSpan.FromMilliseconds(300),
        MaxRetries = 3
    };

    private static readonly Uri AllowedUri = new("https://piston-meta.mojang.com/mc/game/version_manifest_v2.json");

    [Fact]
    public async Task GetJson_HangingServer_FailsWithinBudgetInsteadOfHanging()
    {
        var handler = new HangingHandler();
        using var http = new HttpService(FastSettings, NullLogger<HttpService>.Instance, handler);

        var sw = Stopwatch.StartNew();
        await Assert.ThrowsAsync<TimeoutException>(
            async () => await http.GetJsonAsync<Stub>(AllowedUri, ct: TestContext.Current.CancellationToken));
        sw.Stop();

        // Бюджет 1.2 с: даже с повторами запрос не должен жить дольше нескольких секунд (раньше — 30 минут).
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"Запрос длился {sw.Elapsed}");
        Assert.True(handler.Calls > 1, "Ожидали повторы внутри бюджета, была одна попытка");
    }

    [Fact]
    public async Task GetJson_ResponsiveServer_StillWorks()
    {
        using var http = new HttpService(FastSettings, NullLogger<HttpService>.Instance, new OkHandler());

        var result = await http.GetJsonAsync<Stub>(AllowedUri, ct: TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Equal("1.21.4", result!.Latest);
    }

    [Fact]
    public async Task GetJson_UserCancellation_IsNotReportedAsTimeout()
    {
        var handler = new HangingHandler();
        using var http = new HttpService(FastSettings, NullLogger<HttpService>.Instance, handler);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromMilliseconds(150));

        // Отмена пользователем — это OperationCanceledException, а не «сервер не ответил».
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await http.GetJsonAsync<Stub>(AllowedUri, ct: cts.Token));
        Assert.True(cts.Token.IsCancellationRequested);
    }
}
