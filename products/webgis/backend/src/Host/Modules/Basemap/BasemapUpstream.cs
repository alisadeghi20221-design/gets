using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SkiaSharp;
using WebGis.Host.Common;
using WebGis.Host.Data;

namespace WebGis.Host.Modules.Basemap;

public sealed class BasemapUpstreamException(int statusCode, string code, string safeMessage, bool transient = false) : Exception(safeMessage)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
    public string SafeMessage { get; } = safeMessage;
    public bool Transient { get; } = transient;
}

public sealed record BasemapRawResponse(HttpStatusCode StatusCode, string? MediaType, byte[] Body);

public sealed class BasemapHttpTransport : IDisposable
{
    private readonly BasemapRegistry _registry;
    private readonly BasemapOptions _options;
    private readonly ConcurrentDictionary<string, HttpClient> _clients = new(StringComparer.Ordinal);

    public BasemapHttpTransport(BasemapRegistry registry, IOptions<BasemapOptions> options)
    {
        _registry = registry;
        _options = options.Value;
    }

    public async Task<BasemapRawResponse> SendAsync(BasemapConnection connection, HttpRequestMessage request, int timeoutMs, long maxBytes, CancellationToken ct)
    {
        var client = GetClient(connection);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeoutMs);
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
            var body = await ReadBodyCappedAsync(response, maxBytes, timeoutCts.Token);
            return new BasemapRawResponse(response.StatusCode, response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant(), body);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw new BasemapUpstreamException(504, "upstream_timeout", "مهلت پاسخ سرویس بالادست نقشه پایه پایان یافت", transient: true);
        }
        catch (BasemapUpstreamException)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            var denied = FindInner<BasemapUpstreamException>(ex);
            if (denied is not null) throw denied;
            if (FindInner<AuthenticationException>(ex) is not null)
                throw new BasemapUpstreamException(503, "upstream_tls_invalid", "اعتبار TLS سرویس بالادست نقشه پایه تأیید نشد");
            throw new BasemapUpstreamException(503, "upstream_unavailable", "سرویس بالادست نقشه پایه در دسترس نیست", transient: true);
        }
        catch (IOException)
        {
            throw new BasemapUpstreamException(503, "upstream_unavailable", "ارتباط با سرویس بالادست نقشه پایه قطع شد", transient: true);
        }
    }

    private HttpClient GetClient(BasemapConnection connection) =>
        _clients.GetOrAdd(connection.Key + ":" + connection.Fingerprint, _ =>
        {
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false,
                AutomaticDecompression = DecompressionMethods.None,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                ConnectTimeout = TimeSpan.FromMilliseconds(Math.Max(1000, Math.Min(_options.TileTimeoutMs, 5000))),
                ConnectCallback = async (context, token) =>
                {
                    IPAddress[] addresses;
                    if (IPAddress.TryParse(context.DnsEndPoint.Host, out var literal)) addresses = [literal];
                    else addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, token);
                    _registry.ValidateResolvedAddresses(connection, addresses);
                    Exception? last = null;
                    foreach (var address in addresses.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1))
                    {
                        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                        try
                        {
                            await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), token);
                            return new NetworkStream(socket, ownsSocket: true);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            socket.Dispose();
                            last = ex;
                        }
                    }
                    throw last ?? new HttpRequestException("No allowed upstream address was reachable.");
                }
            };
            return new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        });

    private static T? FindInner<T>(Exception exception) where T : Exception
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            if (current is T match) return match;
        return null;
    }

    private static async Task<byte[]> ReadBodyCappedAsync(HttpResponseMessage response, long maxBytes, CancellationToken ct)
    {
        var encodings = response.Content.Headers.ContentEncoding
            .Select(e => e.Trim().ToLowerInvariant()).Where(e => e is not ("" or "identity")).Reverse().ToList();
        if (response.Content.Headers.ContentLength is { } length && length > maxBytes)
            throw new BasemapUpstreamException(502, "upstream_too_large", "حجم پاسخ سرویس بالادست بیش از حد مجاز است");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var raw = await ReadLimitedAsync(stream, maxBytes, ct);
        foreach (var encoding in encodings)
        {
            using var input = new MemoryStream(raw, writable: false);
            using Stream decoder = encoding switch
            {
                "gzip" => new GZipStream(input, CompressionMode.Decompress),
                "deflate" => new ZLibStream(input, CompressionMode.Decompress),
                "br" => new BrotliStream(input, CompressionMode.Decompress),
                _ => throw new BasemapUpstreamException(502, "upstream_invalid_encoding", "فشرده‌سازی پاسخ سرویس بالادست پشتیبانی نمی‌شود")
            };
            raw = await ReadLimitedAsync(decoder, maxBytes, ct);
        }
        return raw;
    }

    private static async Task<byte[]> ReadLimitedAsync(Stream stream, long limit, CancellationToken ct)
    {
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        long total = 0;
        while (true)
        {
            var read = await stream.ReadAsync(buffer, ct);
            if (read == 0) break;
            total += read;
            if (total > limit)
                throw new BasemapUpstreamException(502, "upstream_too_large", "حجم پاسخ سرویس بالادست بیش از حد مجاز است");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    public void Dispose()
    {
        foreach (var client in _clients.Values) client.Dispose();
        _clients.Clear();
    }
}

public sealed class OperationalCredentialProvider(
    IOptions<BasemapOptions> options,
    BasemapHttpTransport transport,
    ILogger<OperationalCredentialProvider> logger)
{
    private sealed class TokenState
    {
        public readonly object Sync = new();
        public readonly SemaphoreSlim Gate = new(1, 1);
        public string? Token;
        public DateTime ExpiresAtUtc;
        public string? Fingerprint;
    }

    private readonly BasemapOptions _options = options.Value;
    private readonly ConcurrentDictionary<string, TokenState> _states = new(StringComparer.OrdinalIgnoreCase);

    public async Task<(string HeaderValue, string Token)> GetAuthorizationAsync(BasemapConnection connection, CancellationToken ct)
    {
        if (connection.Config.Auth.Mode != "OAuthClientCredentials")
            throw new BasemapUpstreamException(503, "operational_credential_unavailable", "حساب سرویس سرویس عملیاتی پیکربندی نشده است");
        var state = _states.GetOrAdd(connection.Key, _ => new TokenState());
        if (TryGetValid(state, connection, out var cached)) return ("Bearer " + cached, cached);
        await state.Gate.WaitAsync(ct);
        try
        {
            if (TryGetValid(state, connection, out cached)) return ("Bearer " + cached, cached);
            var tokenUri = CombineUri(connection, connection.Config.Auth.TokenPath);
            using var request = new HttpRequestMessage(HttpMethod.Post, tokenUri)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "client_credentials",
                    ["client_id"] = connection.Config.Auth.ClientId,
                    ["client_secret"] = connection.Config.Auth.ClientSecret,
                    ["scope"] = connection.Config.Auth.Scope
                }.Where(p => p.Value.Length > 0).ToDictionary(p => p.Key, p => p.Value))
            };
            request.Headers.TryAddWithoutValidation("User-Agent", connection.Config.UserAgent);
            BasemapRawResponse raw;
            try
            {
                raw = await transport.SendAsync(connection, request, _options.OperationalTokens.TimeoutMs, 64 * 1024, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (BasemapUpstreamException)
            {
                throw new BasemapUpstreamException(503, "operational_credential_unavailable", "اعتبار سرویس عملیاتی در دسترس نیست");
            }
            if (raw.StatusCode != HttpStatusCode.OK)
                throw new BasemapUpstreamException(503, "operational_credential_unavailable", "دریافت اعتبار سرویس عملیاتی ناموفق بود");
            string token;
            double expiresIn;
            try
            {
                using var doc = JsonDocument.Parse(raw.Body);
                var root = doc.RootElement;
                token = root.GetProperty("access_token").GetString() ?? "";
                expiresIn = root.GetProperty("expires_in").GetDouble();
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
            {
                throw new BasemapUpstreamException(503, "operational_credential_unavailable", "پاسخ اعتبار سرویس عملیاتی معتبر نیست");
            }
            if (string.IsNullOrWhiteSpace(token) || !double.IsFinite(expiresIn) || expiresIn <= 0)
                throw new BasemapUpstreamException(503, "operational_credential_unavailable", "اعتبار سرویس عملیاتی معتبر نیست");
            var lifetime = Math.Min(expiresIn, _options.OperationalTokens.MaxLifetimeHours * 3600.0);
            lock (state.Sync)
            {
                state.Token = token;
                state.ExpiresAtUtc = DateTime.UtcNow.AddSeconds(lifetime);
                state.Fingerprint = connection.Fingerprint;
            }
            logger.LogInformation("Operational basemap credential refreshed for server-side connection {Connection}", connection.Key);
            return ("Bearer " + token, token);
        }
        finally
        {
            state.Gate.Release();
        }
    }

    public void Invalidate(BasemapConnection connection, string? token)
    {
        if (string.IsNullOrEmpty(token) || !_states.TryGetValue(connection.Key, out var state)) return;
        lock (state.Sync)
        {
            if (state.Token == token) state.Token = null;
        }
    }

    private bool TryGetValid(TokenState state, BasemapConnection connection, out string token)
    {
        lock (state.Sync)
        {
            token = state.Token ?? "";
            if (token.Length == 0 || state.Fingerprint != connection.Fingerprint) return false;
            return DateTime.UtcNow < state.ExpiresAtUtc.AddSeconds(-_options.OperationalTokens.RefreshSkewSeconds);
        }
    }

    private static Uri CombineUri(BasemapConnection connection, string path)
    {
        var uri = new Uri(connection.BaseUri, path);
        if (uri.Scheme != connection.BaseUri.Scheme || uri.Host != connection.BaseUri.Host || uri.Port != connection.BaseUri.Port || !string.IsNullOrEmpty(uri.UserInfo))
            throw new BasemapUpstreamException(503, "upstream_destination_denied", "مقصد درخواست با اتصال ثبت‌شده سازگار نیست");
        return uri;
    }
}

public sealed record BasemapFetchedTile(byte[] Bytes, string ContentType, bool NoContent);

public sealed class BasemapUpstreamClient(
    BasemapRegistry registry,
    IOptions<BasemapOptions> options,
    BasemapHttpTransport transport,
    OperationalCredentialProvider credentials)
{
    private readonly BasemapOptions _options = options.Value;

    public async Task<WmtsCapabilitiesDocument> GetWmtsCapabilitiesAsync(BasemapConnection connection, CancellationToken ct)
    {
        if (connection.Protocol != "wmts")
            throw new BasemapUpstreamException(503, "upstream_config_invalid", "اتصال انتخاب‌شده از نوع WMTS نیست");
        var uri = CombineUri(connection, connection.Config.Wmts.CapabilitiesPath);
        var raw = await SendAuthorizedAsync(connection, () => new HttpRequestMessage(HttpMethod.Get, uri), _options.CapabilitiesTimeoutMs, _options.MaxXmlBytes, ct);
        if (raw.StatusCode != HttpStatusCode.OK)
            throw new BasemapUpstreamException(502, "upstream_invalid_status", "پاسخ capabilities از سرویس بالادست معتبر نیست");
        if (raw.MediaType is null || !(raw.MediaType is "application/xml" or "text/xml" || raw.MediaType.EndsWith("+xml", StringComparison.Ordinal)))
            throw new BasemapUpstreamException(502, "upstream_invalid_content_type", "نوع محتوای capabilities معتبر نیست");
        var xml = Encoding.UTF8.GetString(raw.Body).TrimStart('\uFEFF');
        return WmtsCapabilitiesParser.Parse(xml, registry.ViewCrs, (int)Math.Min(_options.MaxXmlBytes, int.MaxValue));
    }

    public async Task<BasemapFetchedTile> FetchTileAsync(BasemapConnection connection, BasemapRevision revision, int levelIndex, long col, long row, CancellationToken ct)
    {
        var grid = JsonSerializer.Deserialize<BasemapGridDocument>(revision.GridJson, BasemapDomain.StorageJson)
                   ?? throw new BasemapUpstreamException(503, "basemap_grid_invalid", "grid منبع منتشرشده معتبر نیست");
        if (levelIndex < 0 || levelIndex >= grid.Levels.Count)
            throw new BasemapUpstreamException(400, "tile_level_invalid", "سطح کاشی درخواستی معتبر نیست");
        var level = grid.Levels[levelIndex];
        if (!BasemapDomain.TryGetAllowedTile(grid, revision.Extent, levelIndex, col, row))
            throw new BasemapUpstreamException(400, "tile_out_of_range", "کاشی درخواستی خارج از محدوده مجاز منبع است");
        var uri = BuildTileUri(connection, revision, grid, level, col, row);
        var expectedFormat = ExpectedFormat(revision, connection);
        var raw = await SendAuthorizedAsync(connection, () => new HttpRequestMessage(HttpMethod.Get, uri), _options.TileTimeoutMs, _options.MaxImageBytes, ct);
        if (raw.StatusCode == HttpStatusCode.NoContent) return new BasemapFetchedTile([], expectedFormat, true);
        if (raw.StatusCode != HttpStatusCode.OK)
            throw new BasemapUpstreamException(502, "upstream_invalid_status", "پاسخ کاشی از سرویس بالادست معتبر نیست");
        if (raw.MediaType != expectedFormat)
            throw new BasemapUpstreamException(502, "upstream_invalid_content_type", "نوع محتوای کاشی با فرمت تأییدشده سازگار نیست");
        ValidateImage(raw.Body, expectedFormat, level.TileSize[0], level.TileSize[1]);
        return new BasemapFetchedTile(raw.Body, expectedFormat, false);
    }

    public static string ExpectedFormat(BasemapRevision revision, BasemapConnection connection)
    {
        if (revision.Protocol == "wmts")
        {
            var wmts = JsonSerializer.Deserialize<WmtsRevisionOptions>(revision.OptionsJson, BasemapDomain.StorageJson);
            return BasemapRegistry.NormalizeFormat(wmts?.Format);
        }
        var xyz = JsonSerializer.Deserialize<XyzRevisionOptions>(revision.OptionsJson, BasemapDomain.StorageJson);
        return BasemapRegistry.NormalizeFormat(xyz?.Format);
    }

    public static Uri BuildTileUri(BasemapConnection connection, BasemapRevision revision, BasemapGridDocument grid, BasemapGridLevel level, long col, long row)
    {
        if (revision.Protocol == "xyz")
        {
            var xyz = JsonSerializer.Deserialize<XyzRevisionOptions>(revision.OptionsJson, BasemapDomain.StorageJson)
                      ?? throw new BasemapUpstreamException(503, "upstream_config_invalid", "تنظیمات XYZ منبع معتبر نیست");
            if (!connection.Config.Xyz.Patterns.TryGetValue(xyz.PatternKey, out var pattern))
                throw new BasemapUpstreamException(503, "upstream_config_invalid", "الگوی نام‌گذاری XYZ در سرویس بالادست موجود نیست");
            if (!connection.Config.Xyz.Grids.TryGetValue(xyz.GridKey, out var gridConfig))
                throw new BasemapUpstreamException(503, "upstream_config_invalid", "grid نام‌گذاری‌شده XYZ در سرویس بالادست موجود نیست");
            var zoom = level.NativeZoom ?? throw new BasemapUpstreamException(503, "upstream_config_invalid", "نگاشت سطح محلی به zoom سرویس معتبر نیست");
            var actualRow = gridConfig.Tms ? level.MatrixSize[1] - 1 - row : row;
            if (actualRow < 0) throw new BasemapUpstreamException(400, "tile_out_of_range", "ردیف کاشی خارج از محدوده مجاز است");
            var path = pattern.Template
                .Replace("{z}", BasemapDomain.FormatLong(zoom))
                .Replace("{x}", BasemapDomain.FormatLong(col))
                .Replace("{y}", BasemapDomain.FormatLong(actualRow));
            return CombineUri(connection, path);
        }
        if (revision.Protocol == "wmts")
        {
            var wmts = JsonSerializer.Deserialize<WmtsRevisionOptions>(revision.OptionsJson, BasemapDomain.StorageJson)
                       ?? throw new BasemapUpstreamException(503, "upstream_config_invalid", "تنظیمات WMTS منبع معتبر نیست");
            if (string.IsNullOrWhiteSpace(level.MatrixId))
                throw new BasemapUpstreamException(503, "upstream_config_invalid", "شناسه TileMatrix ذخیره‌شده معتبر نیست");
            var mode = (connection.Config.Wmts.Mode ?? "KVP").Trim().ToUpperInvariant();
            if (mode == "REST")
            {
                var extension = wmts.Format == "image/jpeg" ? "jpg" : "png";
                var path = connection.Config.Wmts.RestPattern
                    .Replace("{layer}", Uri.EscapeDataString(wmts.Layer))
                    .Replace("{style}", Uri.EscapeDataString(wmts.Style))
                    .Replace("{matrixSet}", Uri.EscapeDataString(wmts.MatrixSet))
                    .Replace("{matrix}", Uri.EscapeDataString(level.MatrixId))
                    .Replace("{row}", BasemapDomain.FormatLong(row))
                    .Replace("{col}", BasemapDomain.FormatLong(col))
                    .Replace("{format}", Uri.EscapeDataString(wmts.Format))
                    .Replace("{ext}", extension);
                return CombineUri(connection, path);
            }
            var query = new Dictionary<string, string>
            {
                ["SERVICE"] = "WMTS", ["REQUEST"] = "GetTile", ["VERSION"] = "1.0.0",
                ["LAYER"] = wmts.Layer, ["STYLE"] = wmts.Style, ["FORMAT"] = wmts.Format,
                ["TILEMATRIXSET"] = wmts.MatrixSet, ["TILEMATRIX"] = level.MatrixId,
                ["TILEROW"] = BasemapDomain.FormatLong(row), ["TILECOL"] = BasemapDomain.FormatLong(col)
            };
            var queryString = string.Join("&", query.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
            return CombineUri(connection, connection.Config.Wmts.KvpPath + "?" + queryString);
        }
        throw new BasemapUpstreamException(503, "upstream_config_invalid", "پروتکل منبع پشتیبانی نمی‌شود");
    }

    private async Task<BasemapRawResponse> SendAuthorizedAsync(BasemapConnection connection, Func<HttpRequestMessage> requestFactory, int timeoutMs, long maxBytes, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        var transientRetries = 0;
        var oauthRetried = false;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var remaining = (int)Math.Floor((deadline - DateTime.UtcNow).TotalMilliseconds);
            if (remaining <= 0) throw new BasemapUpstreamException(504, "upstream_timeout", "مهلت پاسخ سرویس بالادست نقشه پایه پایان یافت", transient: true);
            using var request = requestFactory();
            string? oauthToken = null;
            await AttachAuthAsync(connection, request, token => oauthToken = token, ct);
            BasemapRawResponse raw;
            try
            {
                raw = await transport.SendAsync(connection, request, remaining, maxBytes, ct);
            }
            catch (BasemapUpstreamException ex) when (ex.Transient && transientRetries < 1)
            {
                transientRetries++;
                if (!await RetryDelayAsync(deadline, ct)) throw;
                continue;
            }
            if (raw.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                if (connection.ServiceKind == "operational" && connection.Config.Auth.Mode == "OAuthClientCredentials" &&
                    !oauthRetried && !string.IsNullOrEmpty(oauthToken))
                {
                    credentials.Invalidate(connection, oauthToken);
                    oauthRetried = true;
                    continue;
                }
                throw new BasemapUpstreamException(502, "upstream_auth_failed", "دسترسی به سرویس بالادست نقشه پایه برقرار نشد");
            }
            if ((int)raw.StatusCode >= 500 && transientRetries < 1)
            {
                transientRetries++;
                if (!await RetryDelayAsync(deadline, ct)) return raw;
                continue;
            }
            return raw;
        }
    }

    private async Task AttachAuthAsync(BasemapConnection connection, HttpRequestMessage request, Action<string?> onOAuthToken, CancellationToken ct)
    {
        var auth = connection.Config.Auth;
        request.Headers.TryAddWithoutValidation("User-Agent", connection.Config.UserAgent);
        switch (auth.Mode)
        {
            case "None":
                return;
            case "Header":
                request.Headers.TryAddWithoutValidation(auth.HeaderName, auth.Token);
                return;
            case "Bearer":
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
                return;
            case "Basic":
                request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{auth.Username}:{auth.Password}")));
                return;
            case "OAuthClientCredentials":
                var credential = await credentials.GetAuthorizationAsync(connection, ct);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.Token);
                onOAuthToken(credential.Token);
                return;
            default:
                throw new BasemapUpstreamException(503, "upstream_config_invalid", "روش احراز هویت سرویس بالادست پشتیبانی نمی‌شود");
        }
    }

    private async Task<bool> RetryDelayAsync(DateTime deadline, CancellationToken ct)
    {
        var baseDelay = Math.Max(10, _options.RetryBaseDelayMs);
        var delay = Random.Shared.Next(baseDelay, baseDelay * 2 + 1);
        if ((deadline - DateTime.UtcNow).TotalMilliseconds <= delay + 40) return false;
        await Task.Delay(delay, ct);
        return true;
    }

    private static void ValidateImage(byte[] bytes, string expectedFormat, int expectedWidth, int expectedHeight)
    {
        if (bytes.Length == 0) throw new BasemapUpstreamException(502, "upstream_invalid_image", "کاشی دریافتی تصویر معتبری نیست");
        var png = bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 &&
                  bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A;
        var jpeg = bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
        if (expectedFormat == "image/png" && !png) throw new BasemapUpstreamException(502, "upstream_invalid_image", "محتوای کاشی با فرمت PNG مطابقت ندارد");
        if (expectedFormat == "image/jpeg" && !jpeg) throw new BasemapUpstreamException(502, "upstream_invalid_image", "محتوای کاشی با فرمت JPEG مطابقت ندارد");
        try
        {
            using var bitmap = SKBitmap.Decode(bytes);
            if (bitmap is null || bitmap.Width != expectedWidth || bitmap.Height != expectedHeight)
                throw new BasemapUpstreamException(502, "upstream_invalid_image", "ابعاد تصویر کاشی با grid تأییدشده سازگار نیست");
        }
        catch (BasemapUpstreamException) { throw; }
        catch (Exception)
        {
            throw new BasemapUpstreamException(502, "upstream_invalid_image", "رمزگشایی تصویر کاشی ناموفق بود");
        }
    }

    private static Uri CombineUri(BasemapConnection connection, string path)
    {
        var uri = new Uri(connection.BaseUri, path);
        if (uri.Scheme != connection.BaseUri.Scheme || uri.Host != connection.BaseUri.Host || uri.Port != connection.BaseUri.Port ||
            !string.IsNullOrEmpty(uri.UserInfo))
            throw new BasemapUpstreamException(503, "upstream_destination_denied", "مقصد درخواست با اتصال ثبت‌شده سازگار نیست");
        return uri;
    }
}
