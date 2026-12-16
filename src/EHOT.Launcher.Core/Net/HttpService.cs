using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using EHOT.Launcher.Core.Security;
using Microsoft.Extensions.Logging;

namespace EHOT.Launcher.Core.Net;

public sealed record HttpSettings
{
    /// <summary>
    /// Общий бюджет обычного API-запроса (JSON/текст) вместе со всеми повторами.
    /// Раньше значение было объявлено, но не применялось: клиент жил с
    /// <see cref="LongDownloadTimeout"/> (30 минут), из-за чего зависший ответ
    /// манифеста версий превращался в «бесконечную загрузку» главного экрана.
    /// </summary>
    public TimeSpan DefaultTimeout { get; init; } = TimeSpan.FromSeconds(45);

    /// <summary>Таймаут одной попытки API-запроса: одно зависшее соединение не съедает весь бюджет.</summary>
    public TimeSpan AttemptTimeout { get; init; } = TimeSpan.FromSeconds(15);

    public TimeSpan LongDownloadTimeout { get; init; } = TimeSpan.FromMinutes(30);
    public int MaxRetries { get; init; } = 3;
    public int MaxParallelRequests { get; init; } = 8;
    public string UserAgent { get; init; } = "EHOT-Launcher/0.1.0 (contact: support@ehot.example)";
    public long MaxJsonBytes { get; init; } = 32L * 1024 * 1024;

    /// <summary>Домены, откуда разрешено скачивать исполняемые/игровые файлы.</summary>
    public IReadOnlySet<string> AllowedDownloadHosts { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "piston-data.mojang.com",
        "piston-meta.mojang.com",
        "launchermeta.mojang.com",
        "launchercontent.mojang.com",
        "resources.download.minecraft.net",
        "libraries.minecraft.net",
        "api.mojang.com",
        "sessionserver.mojang.com",
        // Официальные текстуры скинов и их публичный рендер: нужны для пиратского режима
        // (ник → скин официального игрока).
        "textures.minecraft.net",
        "crafatar.com",
        "cdn.modrinth.com",
        "api.modrinth.com",
        "cdn-raw.modrinth.com",
        "api.curseforge.com",
        "edge.forgecdn.net",
        "media.forgecdn.net",
        "maven.minecraftforge.net",
        "files.minecraftforge.net",
        "maven.neoforged.net",
        "meta.fabricmc.net",
        "maven.fabricmc.net",
        "meta.quiltmc.org",
        "maven.quiltmc.org",
        "api.adoptium.net",
        // Зеркала: BMCLAPI для Mojang-зеркал, официальные хосты лоадеров.
        "bmclapi2.bangbang93.com",
        "github.com",
        "objects.githubusercontent.com",
        "launchercontent.mojang.com",
        // Машинный перевод официальных новостей (best-effort, с фолбэком на оригинал).
        "translate.googleapis.com",
        "ehot.example"
    };

    public static HttpSettings Default { get; } = new();
}

public sealed record HttpResponseData(HttpStatusCode StatusCode, string Content, Uri? FinalUri)
{
    public bool IsSuccess => (int)StatusCode is >= 200 and < 300;
}

/// <summary>HTTP-клиент проекта: единый User-Agent, таймауты, retry с Retry-After, ограничение параллелизма, проверка домена.</summary>
public interface IHttpService
{
    Task<HttpResponseData> GetStringAsync(Uri uri, string? bearerToken = null, bool allowAnyHost = false,
        IReadOnlyDictionary<string, string>? headers = null, CancellationToken ct = default);

    Task<TObject?> GetJsonAsync<TObject>(Uri uri, string? bearerToken = null, bool allowAnyHost = false,
        IReadOnlyDictionary<string, string>? headers = null, CancellationToken ct = default)
        where TObject : class;

    Task<HttpResponseData> SendJsonAsync(HttpMethod method, Uri uri, object? body, string? bearerToken = null,
        bool allowAnyHost = false, IReadOnlyDictionary<string, string>? headers = null, CancellationToken ct = default);

    Task<TObject?> SendJsonAsync<TObject>(HttpMethod method, Uri uri, object? body, string? bearerToken = null,
        bool allowAnyHost = false, IReadOnlyDictionary<string, string>? headers = null, CancellationToken ct = default)
        where TObject : class;

    /// <summary>Потоковая загрузка с проверкой домена и поддержкой Range.</summary>
    Task<Stream> OpenReadAsync(Uri uri, long? fromByte = null, CancellationToken ct = default);
}

public sealed class HttpService : IHttpService, IDisposable
{
    private readonly HttpClient _client;
    private readonly SemaphoreSlim _gate;
    private readonly HttpSettings _settings;
    private readonly ILogger<HttpService> _logger;

    public HttpService(HttpSettings settings, ILogger<HttpService> logger)
        : this(settings, logger, handler: null)
    {
    }

    /// <summary>
    /// Конструктор с подменой transport-а: нужен тестам таймаутов (реальный зависший сервер
    /// в тесте не поднять, а именно он и давал «бесконечную загрузку»).
    /// </summary>
    public HttpService(HttpSettings settings, ILogger<HttpService> logger, HttpMessageHandler? handler)
    {
        _settings = settings;
        _logger = logger;
        _gate = new SemaphoreSlim(_settings.MaxParallelRequests);

        if (handler is not null)
        {
            _client = new HttpClient(handler, disposeHandler: true) { Timeout = settings.LongDownloadTimeout };
            _client.DefaultRequestHeaders.UserAgent.ParseAdd(settings.UserAgent);
            _client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            return;
        }

        var socketsHandler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            MaxConnectionsPerServer = _settings.MaxParallelRequests,
            ConnectTimeout = TimeSpan.FromSeconds(20),
            EnableMultipleHttp2Connections = false,
            UseCookies = false
        };

        _client = new HttpClient(socketsHandler, disposeHandler: true)
        {
            // Таймаут клиента нужен только потоковым загрузкам (OpenReadAsync): он живёт всё время чтения файла.
            // Обычные API-запросы ограничены отдельно — общим бюджетом в SendWithRetryAsync, иначе зависший
            // ответ держал бы экран загрузки до получаса.
            Timeout = _settings.LongDownloadTimeout
        };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd(_settings.UserAgent);
        _client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    }

    public async Task<HttpResponseData> GetStringAsync(Uri uri, string? bearerToken = null, bool allowAnyHost = false,
        IReadOnlyDictionary<string, string>? headers = null, CancellationToken ct = default)
    {
        EnsureHostAllowed(uri, allowAnyHost);
        using var response = await SendWithRetryAsync(() => CreateRequest(HttpMethod.Get, uri, bearerToken, null, headers), ct).ConfigureAwait(false);
        var content = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return new HttpResponseData(response.StatusCode, content, response.RequestMessage?.RequestUri);
    }

    public async Task<TObject?> GetJsonAsync<TObject>(Uri uri, string? bearerToken = null, bool allowAnyHost = false,
        IReadOnlyDictionary<string, string>? headers = null, CancellationToken ct = default)
        where TObject : class
    {
        var data = await GetStringAsync(uri, bearerToken, allowAnyHost, headers, ct).ConfigureAwait(false);
        if (!data.IsSuccess)
        {
            _logger.LogDebug("GET {Uri} → {Status}", uri, data.StatusCode);
            return null;
        }

        if (data.Content.Length > _settings.MaxJsonBytes)
        {
            throw new InvalidOperationException($"Ответ {uri} превышает допустимый размер JSON.");
        }

        return System.Text.Json.JsonSerializer.Deserialize<TObject>(data.Content);
    }

    public async Task<HttpResponseData> SendJsonAsync(HttpMethod method, Uri uri, object? body, string? bearerToken = null,
        bool allowAnyHost = false, IReadOnlyDictionary<string, string>? headers = null, CancellationToken ct = default)
    {
        EnsureHostAllowed(uri, allowAnyHost);
        using var response = await SendWithRetryAsync(() => CreateRequest(method, uri, bearerToken, body, headers), ct).ConfigureAwait(false);
        var content = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return new HttpResponseData(response.StatusCode, content, response.RequestMessage?.RequestUri);
    }

    public async Task<TObject?> SendJsonAsync<TObject>(HttpMethod method, Uri uri, object? body, string? bearerToken = null,
        bool allowAnyHost = false, IReadOnlyDictionary<string, string>? headers = null, CancellationToken ct = default)
        where TObject : class
    {
        var data = await SendJsonAsync(method, uri, body, bearerToken, allowAnyHost, headers, ct).ConfigureAwait(false);
        return data.IsSuccess
            ? System.Text.Json.JsonSerializer.Deserialize<TObject>(data.Content)
            : null;
    }

    public async Task<Stream> OpenReadAsync(Uri uri, long? fromByte = null, CancellationToken ct = default)
    {
        EnsureHostAllowed(uri, allowAnyHost: false);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.AcceptEncoding.Clear();
            if (fromByte is > 0)
            {
                request.Headers.Range = new RangeHeaderValue(fromByte.Value, null);
            }

            var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.PartialContent)
            {
                response.Dispose();
                throw new HttpRequestException($"Загрузка {uri} вернула {(int)response.StatusCode}.", null, response.StatusCode);
            }

            var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            // Семафор честен по времени жизни потока: лимит параллельных загрузок держится,
            // пока файл реально читается, а не отпускается сразу после открытия соединения.
            return new GateReleaseStream(stream, response, _gate);
        }
        catch
        {
            _gate.Release();
            throw;
        }
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(Func<HttpRequestMessage> factory, CancellationToken ct)
    {
        // Общий бюджет на запрос вместе со всеми повторами. Без него зависший ответ держал экран
        // в состоянии загрузки до LongDownloadTimeout (30 минут) — так выглядела «бесконечная
        // загрузка списка версий»: оверлей не уходил и список не нажимался.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(_settings.DefaultTimeout);

        Exception? last = null;
        for (var attempt = 0; attempt <= _settings.MaxRetries; attempt++)
        {
            budget.Token.ThrowIfCancellationRequested();
            var sw = Stopwatch.StartNew();
            try
            {
                using var request = factory();
                using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
                attemptCts.CancelAfter(_settings.AttemptTimeout);

                var response = await _client.SendAsync(request, HttpCompletionOption.ResponseContentRead, attemptCts.Token).ConfigureAwait(false);

                if (ShouldRetry(response.StatusCode) && attempt < _settings.MaxRetries)
                {
                    var delay = RetryDelay(response, attempt);
                    response.Dispose();
                    _logger.LogDebug("Повтор HTTP через {Delay} (попытка {Attempt})", delay, attempt + 1);
                    await Task.Delay(delay, budget.Token).ConfigureAwait(false);
                    continue;
                }

                _logger.LogTrace("HTTP {Method} {Uri} → {Status} за {Ms} мс",
                    request.Method, request.RequestUri, (int)response.StatusCode, sw.ElapsedMilliseconds);
                return response;
            }
            catch (HttpRequestException ex) when (attempt < _settings.MaxRetries && !budget.IsCancellationRequested)
            {
                last = ex;
                await BackoffAsync(budget, attempt, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                // Отменили не мы с пользователем, а таймаут: либо попытки, либо общего бюджета.
                if (budget.IsCancellationRequested)
                {
                    _logger.LogWarning("HTTP-запрос не уложился в бюджет {Budget}", _settings.DefaultTimeout);
                    throw new TimeoutException($"Сервер не ответил за {_settings.DefaultTimeout.TotalSeconds:0} с.", ex);
                }

                last = ex;
                if (attempt >= _settings.MaxRetries)
                {
                    throw new TimeoutException($"Сервер не ответил за {_settings.AttemptTimeout.TotalSeconds:0} с.", ex);
                }

                await BackoffAsync(budget, attempt, ct).ConfigureAwait(false);
            }
        }

        throw last ?? new HttpRequestException("HTTP-запрос не удался.");
    }

    /// <summary>Пауза между повторами, ограниченная общим бюджетом: не спим дольше, чем осталось.</summary>
    private async Task BackoffAsync(CancellationTokenSource budget, int attempt, CancellationToken ct)
    {
        var delay = TimeSpan.FromMilliseconds(300 * Math.Pow(2, attempt));
        try
        {
            await Task.Delay(delay, budget.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"Сервер не ответил за {_settings.DefaultTimeout.TotalSeconds:0} с.");
        }
    }

    private static bool ShouldRetry(HttpStatusCode code)
        => code is HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests
            or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;

    private static TimeSpan RetryDelay(HttpResponseMessage response, int attempt)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta)
        {
            return delta > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : delta;
        }

        return TimeSpan.FromMilliseconds(Math.Min(8000, 400 * Math.Pow(2, attempt)));
    }

    private static HttpRequestMessage CreateRequest(
        HttpMethod method,
        Uri uri,
        string? bearerToken,
        object? body,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        var request = new HttpRequestMessage(method, uri);
        if (!string.IsNullOrEmpty(bearerToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }

        // Дополнительные заголовки (например, x-api-key для CurseForge) — только через общий HttpClient,
        // чтобы не терять пул соединений и политики повторов.
        if (headers is not null)
        {
            foreach (var (name, value) in headers)
            {
                request.Headers.TryAddWithoutValidation(name, value);
            }
        }

        if (body is not null)
        {
            request.Content = new StringContent(
                System.Text.Json.JsonSerializer.Serialize(body, JsonDefaults.Options),
                System.Text.Encoding.UTF8,
                "application/json");
        }

        return request;
    }

    private void EnsureHostAllowed(Uri uri, bool allowAnyHost)
    {
        if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
        {
            throw new SecurityException($"Небезопасная схема URL: {uri.Scheme}. Разрешён только HTTPS.");
        }

        if (allowAnyHost)
        {
            return;
        }

        if (!_settings.AllowedDownloadHosts.Contains(uri.Host))
        {
            throw new SecurityException($"Домен '{uri.Host}' не входит в список разрешённых источников.");
        }
    }

    public void Dispose()
    {
        _client.Dispose();
        _gate.Dispose();
    }
}

/// <summary>Поток поверх HTTP-ответа: возвращает слот лимита параллельных загрузок только при Dispose.</summary>
internal sealed class GateReleaseStream : Stream
{
    private readonly Stream _inner;
    private readonly HttpResponseMessage _response;
    private readonly SemaphoreSlim _gate;
    private bool _released;

    public GateReleaseStream(Stream inner, HttpResponseMessage response, SemaphoreSlim gate)
    {
        _inner = inner;
        _response = response;
        _gate = gate;
    }

    public override bool CanRead => _inner.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override void Flush() => _inner.Flush();
    public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
    public override int Read(Span<byte> buffer) => _inner.Read(buffer);
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => _inner.ReadAsync(buffer, ct);
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => _inner.ReadAsync(buffer, offset, count, ct);
    public override int ReadByte() => _inner.ReadByte();
    public override IAsyncResult BeginRead(byte[] buffer, int offset, int count, AsyncCallback? callback, object? state) => _inner.BeginRead(buffer, offset, count, callback, state);
    public override int EndRead(IAsyncResult asyncResult) => _inner.EndRead(asyncResult);
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Release();
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        Release();
        await base.DisposeAsync().ConfigureAwait(false);
    }

    private void Release()
    {
        if (_released)
        {
            return;
        }

        _released = true;
        try { _inner.Dispose(); } catch (Exception) { /* закрытие не должно ронять вызывающий код */ }
        try { _response.Dispose(); } catch (Exception) { }
        _gate.Release();
    }
}

/// <summary>Единые JSON-опции проекта.</summary>
public static class JsonDefaults
{
    public static readonly System.Text.Json.JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
        WriteIndented = false
    };

    /// <summary>Отдельные опции для внешних API (Mojang/Modrinth) — без переименования полей при записи.</summary>
    public static readonly System.Text.Json.JsonSerializerOptions External = new(Options)
    {
        PropertyNamingPolicy = null,
        PropertyNameCaseInsensitive = true
    };
}
