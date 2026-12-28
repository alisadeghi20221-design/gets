using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using WebGis.Host.Common;

namespace WebGis.Host.Modules.Basemap;

public sealed class BasemapOptions
{
    public string ViewCrs { get; set; } = "EPSG:3857";
    public int TileTimeoutMs { get; set; } = 5000;
    public int CapabilitiesTimeoutMs { get; set; } = 10000;
    public long MaxImageBytes { get; set; } = 5 * 1024 * 1024;
    public long MaxXmlBytes { get; set; } = 2 * 1024 * 1024;
    public int MaxConcurrentUpstream { get; set; } = 8;
    public int MaxQueuedUpstream { get; set; } = 32;
    public int RetryBaseDelayMs { get; set; } = 60;
    public bool AllowPublicConnectionsInDevelopment { get; set; }
    public bool SeedLocalFixture { get; set; }
    public bool SeedDevelopmentSources { get; set; }
    public string PreviewSigningKey { get; set; } = "";
    public int PreviewReceiptMinutes { get; set; } = 10;
    public BasemapCacheOptions Cache { get; set; } = new();
    public BasemapOperationalTokensOptions OperationalTokens { get; set; } = new();
    public BasemapLocalFixtureOptions LocalFixture { get; set; } = new();
    public Dictionary<string, BasemapPolicyOptions> Policies { get; set; } = new();
    public Dictionary<string, BasemapConnectionOptions> Connections { get; set; } = new();
    public Dictionary<string, BasemapDevelopmentSourceOptions> DevelopmentSources { get; set; } = new();
}

public sealed class BasemapDevelopmentSourceOptions
{
    public string Title { get; set; } = "";
    public string ConnectionKey { get; set; } = "";
    public string PatternKey { get; set; } = "";
    public string GridKey { get; set; } = "";
    public string PolicyKey { get; set; } = "standard";
    public string Attribution { get; set; } = "";
    public int SortOrder { get; set; } = 20;
    public int MinZoom { get; set; }
    public int MaxZoom { get; set; } = 19;
    public bool AllowCache { get; set; } = true;
    public bool AllowPrint { get; set; } = true;
    public double[] Extent { get; set; } = [];
}

public sealed class BasemapCacheOptions
{
    public int TtlSeconds { get; set; } = 300;
    public long MaxBytes { get; set; } = 64L * 1024 * 1024;
}

public sealed class BasemapOperationalTokensOptions
{
    public double RefreshSkewSeconds { get; set; } = 60;
    public int MaxLifetimeHours { get; set; } = 24;
    public int TimeoutMs { get; set; } = 10000;
}

public sealed class BasemapLocalFixtureOptions
{
    public bool Enabled { get; set; }
    public string Path { get; set; } = "/__basemap-fixture";
    public string UpstreamKey { get; set; } = "";
}

public sealed class BasemapPolicyOptions
{
    public string Title { get; set; } = "";
    public string[] RequiredActivities { get; set; } = [];
    public bool AllowSharedCache { get; set; } = true;
}

public sealed class BasemapConnectionOptions
{
    public string Label { get; set; } = "";
    public string Protocol { get; set; } = "xyz";
    public string ServiceKind { get; set; } = "organization";
    public string Version { get; set; } = "1";
    public string BaseUrl { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public bool PublicNetwork { get; set; }
    public string UserAgent { get; set; } = "WebGIS-BasemapGateway/1.0";
    public BasemapXyzOptions Xyz { get; set; } = new();
    public BasemapWmtsOptions Wmts { get; set; } = new();
    public BasemapUpstreamAuthOptions Auth { get; set; } = new();
}

public sealed class BasemapXyzOptions
{
    public Dictionary<string, BasemapXyzPatternOptions> Patterns { get; set; } = new();
    public Dictionary<string, BasemapXyzGridOptions> Grids { get; set; } = new();
}

public sealed class BasemapXyzPatternOptions
{
    public string Title { get; set; } = "";
    public string Template { get; set; } = "";
    public string Format { get; set; } = "image/png";
}

public sealed class BasemapXyzGridOptions
{
    public string Title { get; set; } = "";
    public string Crs { get; set; } = "EPSG:3857";
    public double[] Origin { get; set; } = [];
    public double[] WorldExtent { get; set; } = [];
    public double BaseResolution { get; set; } = 156543.03392804097;
    public int MinZoom { get; set; }
    public int MaxZoom { get; set; } = 10;
    public bool Tms { get; set; }
    public int[][] TileSizes { get; set; } = [];
}

public sealed class BasemapWmtsOptions
{
    public string CapabilitiesPath { get; set; } = "";
    public string Mode { get; set; } = "KVP";
    public string KvpPath { get; set; } = "";
    public string RestPattern { get; set; } = "";
}

public sealed class BasemapUpstreamAuthOptions
{
    public string Mode { get; set; } = "None"; // None | Header | Bearer | Basic | OAuthClientCredentials
    public string HeaderName { get; set; } = "";
    public string Scheme { get; set; } = "";
    public string Token { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string TokenPath { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public string Scope { get; set; } = "";
}

public sealed record BasemapConnection(
    string Key,
    string Label,
    string Protocol,
    string ServiceKind,
    string Version,
    Uri BaseUri,
    string Fingerprint,
    BasemapConnectionOptions Config);

public sealed record BasemapPolicy(string Key, string Title, string[] RequiredActivities, bool AllowSharedCache);

public sealed class BasemapRegistry
{
    private static readonly Regex PlaceholderRegex = new(@"\{([^{}]+)\}", RegexOptions.Compiled);
    private readonly Dictionary<string, BasemapConnection> _connections;
    private readonly Dictionary<string, BasemapPolicy> _policies;
    public BasemapOptions Options { get; }
    public IHostEnvironment Environment { get; }
    public string ViewCrs { get; }

    public BasemapRegistry(IOptions<BasemapOptions> options, IHostEnvironment environment)
    {
        Options = options.Value ?? new BasemapOptions();
        Environment = environment;
        ViewCrs = BasemapDomain.NormalizeCrs(Options.ViewCrs);
        ValidateGlobalOptions();
        _policies = BuildPolicies(Options.Policies);
        _connections = BuildConnections(Options.Connections);
    }

    private void ValidateGlobalOptions()
    {
        if (ViewCrs != "EPSG:3857")
            throw new InvalidOperationException("Basemap:ViewCrs در نسخه اول فقط EPSG:3857 را پشتیبانی می‌کند؛ تبدیل CRS تأییدشده در این نسخه فعال نیست.");
        if (Options.TileTimeoutMs is < 50 or > 120000 || Options.CapabilitiesTimeoutMs is < 50 or > 120000)
            throw new InvalidOperationException("Basemap timeout values are out of range.");
        if (Options.MaxImageBytes is < 1024 or > 50 * 1024 * 1024 || Options.MaxXmlBytes is < 1024 or > 20 * 1024 * 1024)
            throw new InvalidOperationException("Basemap response size limits are out of range.");
        if (Options.MaxConcurrentUpstream is < 1 or > 256 || Options.MaxQueuedUpstream is < 0 or > 4096)
            throw new InvalidOperationException("Basemap upstream concurrency limits are out of range.");
        if (Options.Cache.TtlSeconds is < 0 or > 86400 || Options.Cache.MaxBytes < 0)
            throw new InvalidOperationException("Basemap cache configuration is invalid.");
        if (Options.PreviewReceiptMinutes is < 1 or > 120)
            throw new InvalidOperationException("Basemap preview receipt lifetime is out of range.");
        if (string.IsNullOrWhiteSpace(Options.PreviewSigningKey))
            throw new InvalidOperationException("Basemap:PreviewSigningKey must be supplied by server configuration.");
        if (Options.SeedLocalFixture && !Environment.IsDevelopment())
            throw new InvalidOperationException("Basemap local fixture can only be seeded in Development.");
        if (Options.SeedDevelopmentSources && !Environment.IsDevelopment())
            throw new InvalidOperationException("Basemap development sources can only be seeded in Development.");
        if (Options.DevelopmentSources.Count > 0 && !Environment.IsDevelopment())
            throw new InvalidOperationException("Basemap development sources configuration is not allowed outside Development.");
        if (Options.LocalFixture.Enabled && !Environment.IsDevelopment())
            throw new InvalidOperationException("Basemap local fixture endpoint is only available in Development.");
        if (Options.LocalFixture.Enabled && !IsSafePath(Options.LocalFixture.Path, allowQuery: false))
            throw new InvalidOperationException("Basemap local fixture path is invalid.");
    }

    private Dictionary<string, BasemapPolicy> BuildPolicies(Dictionary<string, BasemapPolicyOptions> configured)
    {
        var result = new Dictionary<string, BasemapPolicy>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, policy) in configured ?? [])
        {
            if (string.IsNullOrWhiteSpace(key) || key.Length > 100) throw new InvalidOperationException("Basemap policy key is invalid.");
            var activities = (policy.RequiredActivities ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (activities.Length == 0) throw new InvalidOperationException($"Basemap policy '{key}' has no required activities.");
            result[key] = new BasemapPolicy(key, string.IsNullOrWhiteSpace(policy.Title) ? key : policy.Title, activities, policy.AllowSharedCache);
        }
        return result;
    }

    private Dictionary<string, BasemapConnection> BuildConnections(Dictionary<string, BasemapConnectionOptions> configured)
    {
        var result = new Dictionary<string, BasemapConnection>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, connection) in configured ?? [])
        {
            if (!connection.Enabled) continue;
            foreach (var grid in connection.Xyz.Grids.Values)
            {
                if (grid.Origin.Length == 0) grid.Origin = [-20037508.342789244, 20037508.342789244];
                if (grid.WorldExtent.Length == 0) grid.WorldExtent = [-20037508.342789244, -20037508.342789244, 20037508.342789244, 20037508.342789244];
                if (grid.TileSizes.Length == 0) grid.TileSizes = [[256, 256]];
            }
            var errors = ValidateConnection(key, connection, out var baseUri);
            if (errors.Count > 0)
                throw new InvalidOperationException($"Basemap connection '{key}' is invalid: {string.Join("; ", errors)}");
            var normalized = new BasemapConnection(key, connection.Label, connection.Protocol.Trim().ToLowerInvariant(),
                connection.ServiceKind.Trim().ToLowerInvariant(), connection.Version.Trim(), baseUri!, ConnectionFingerprint(key, connection, baseUri!), connection);
            result[key] = normalized;
        }
        return result;
    }

    private List<string> ValidateConnection(string key, BasemapConnectionOptions c, out Uri? baseUri)
    {
        baseUri = null;
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(key) || key.Length > 100) errors.Add("alias نامعتبر است");
        if (string.IsNullOrWhiteSpace(c.Label)) errors.Add("label اجباری است");
        if (string.IsNullOrWhiteSpace(c.UserAgent) || c.UserAgent.Length > 240 || c.UserAgent.Any(ch => char.IsControl(ch)))
            errors.Add("User-Agent اتصال نامعتبر است");
        if (string.IsNullOrWhiteSpace(c.Version) || c.Version.Length > 80) errors.Add("version نامعتبر است");
        var protocol = (c.Protocol ?? "").Trim().ToLowerInvariant();
        if (protocol is not ("xyz" or "wmts")) errors.Add("protocol باید xyz یا wmts باشد");
        var serviceKind = (c.ServiceKind ?? "").Trim().ToLowerInvariant();
        if (serviceKind is not ("organization" or "operational")) errors.Add("serviceKind باید organization یا operational باشد");
        if (!Uri.TryCreate(c.BaseUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            errors.Add("baseUrl باید یک نشانی مطلق http/https باشد");
        else
        {
            if (!string.IsNullOrEmpty(uri.UserInfo)) errors.Add("baseUrl نباید credential داشته باشد");
            if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) errors.Add("baseUrl نباید query یا fragment داشته باشد");
            if (uri.AbsolutePath is not ("" or "/")) errors.Add("baseUrl باید فقط مبدأ معتبر باشد؛ مسیرها در الگوهای سرور تعریف می‌شوند");
            if (!Environment.IsDevelopment() && uri.Scheme != "https") errors.Add("در محیط غیرتوسعه TLS/HTTPS الزامی است");
            if (c.PublicNetwork && (!Environment.IsDevelopment() || !Options.AllowPublicConnectionsInDevelopment))
                errors.Add("منبع عمومی در این محیط مجاز نیست");
            if (IPAddress.TryParse(uri.Host, out var literal) && !IsInternalAddress(literal))
            {
                if (!(Environment.IsDevelopment() && Options.AllowPublicConnectionsInDevelopment && c.PublicNetwork))
                    errors.Add("مقصد عمومی بدون فعال‌سازی صریح توسعه و علامت PublicNetwork مجاز نیست");
            }
            baseUri = uri;
        }
        var authMode = (c.Auth.Mode ?? "None").Trim();
        if (authMode is not ("None" or "Header" or "Bearer" or "Basic" or "OAuthClientCredentials")) errors.Add("mode احراز هویت بالادست پشتیبانی نمی‌شود");
        if (serviceKind == "operational" && authMode != "OAuthClientCredentials") errors.Add("مسیر عملیاتی نیازمند حساب سرویس OAuthClientCredentials سمت سرور است");
        if (authMode == "Header" && (string.IsNullOrWhiteSpace(c.Auth.HeaderName) || string.IsNullOrEmpty(c.Auth.Token))) errors.Add("Header auth requires headerName and a server-side token");
        if (authMode == "Bearer" && string.IsNullOrEmpty(c.Auth.Token)) errors.Add("Bearer auth requires a server-side token");
        if (authMode == "Basic" && (string.IsNullOrEmpty(c.Auth.Username) || string.IsNullOrEmpty(c.Auth.Password))) errors.Add("Basic auth requires server-side username/password");
        if (authMode == "OAuthClientCredentials")
        {
            if (!IsSafePath(c.Auth.TokenPath, allowQuery: false)) errors.Add("tokenPath نامعتبر است");
            if (string.IsNullOrWhiteSpace(c.Auth.ClientId) || string.IsNullOrEmpty(c.Auth.ClientSecret)) errors.Add("OAuth client credentials must be configured server-side (no values are logged)");
        }
        if (protocol == "xyz")
        {
            if (c.Xyz.Patterns.Count == 0) errors.Add("حداقل یک الگوی نام‌گذاری XYZ لازم است");
            if (c.Xyz.Grids.Count == 0) errors.Add("حداقل یک grid نام‌گذاری‌شده XYZ لازم است");
            foreach (var (patternKey, pattern) in c.Xyz.Patterns)
            {
                if (string.IsNullOrWhiteSpace(patternKey)) errors.Add("کلید الگوی XYZ نامعتبر است");
                if (!BasemapDomain.AllowedImageFormats.Contains(pattern.Format)) errors.Add($"فرمت الگوی {patternKey} باید image/png یا image/jpeg باشد");
                if (!IsSafePath(pattern.Template, allowQuery: false)) errors.Add($"الگوی {patternKey} مسیر نسبی معتبر نیست");
                var placeholders = PlaceholderRegex.Matches(pattern.Template).Select(m => m.Groups[1].Value).ToList();
                if (placeholders.Count != 3 || !placeholders.ToHashSet().SetEquals(["z", "x", "y"]))
                    errors.Add($"الگوی {patternKey} باید فقط شامل {{z}}، {{x}} و {{y}} باشد");
                if (pattern.Template.Replace("{z}", "").Replace("{x}", "").Replace("{y}", "").IndexOfAny(['{', '}']) >= 0)
                    errors.Add($"الگوی {patternKey} placeholder پشتیبانی‌نشده دارد");
            }
            foreach (var (gridKey, grid) in c.Xyz.Grids)
            {
                if (string.IsNullOrWhiteSpace(gridKey)) errors.Add("کلید grid نامعتبر است");
                if (BasemapDomain.NormalizeCrs(grid.Crs) != ViewCrs) errors.Add($"CRS grid {gridKey} با CRS نمای مصوب سازگار نیست");
                if (!double.IsFinite(grid.BaseResolution) || grid.BaseResolution <= 0) errors.Add($"BaseResolution grid {gridKey} نامعتبر است");
                if (grid.Origin is not { Length: 2 } || grid.Origin.Any(v => !double.IsFinite(v))) errors.Add($"Origin grid {gridKey} نامعتبر است");
                if (grid.WorldExtent is not { Length: 4 } || grid.WorldExtent.Any(v => !double.IsFinite(v)) || grid.WorldExtent[0] >= grid.WorldExtent[2] || grid.WorldExtent[1] >= grid.WorldExtent[3])
                    errors.Add($"WorldExtent grid {gridKey} نامعتبر است");
                if (grid.Origin is { Length: 2 } && grid.WorldExtent is { Length: 4 } &&
                    (Math.Abs(grid.Origin[0] - grid.WorldExtent[0]) > 1e-6 || Math.Abs(grid.Origin[1] - grid.WorldExtent[3]) > 1e-6))
                    errors.Add($"Origin grid {gridKey} باید گوشه بالا-چپ WorldExtent باشد");
                if (grid.MinZoom < 0 || grid.MaxZoom < grid.MinZoom || grid.MaxZoom > 30) errors.Add($"بازه zoom grid {gridKey} نامعتبر است");
                if (grid.TileSizes.Length == 0 || grid.TileSizes.Any(s => s is not { Length: 2 } || s.Any(v => v <= 0 || v > 4096)))
                    errors.Add($"اندازه‌های کاشی grid {gridKey} نامعتبر است");
            }
        }
        if (protocol == "wmts")
        {
            if (!IsSafePath(c.Wmts.CapabilitiesPath, allowQuery: true)) errors.Add("capabilitiesPath نامعتبر است");
            var mode = (c.Wmts.Mode ?? "KVP").Trim().ToUpperInvariant();
            if (mode is not ("KVP" or "REST")) errors.Add("حالت درخواست WMTS باید KVP یا REST باشد");
            if (mode == "KVP" && !IsSafePath(c.Wmts.KvpPath, allowQuery: false)) errors.Add("kvpPath نامعتبر است");
            if (mode == "REST")
            {
                if (!IsSafePath(c.Wmts.RestPattern, allowQuery: false)) errors.Add("restPattern نامعتبر است");
                var allowed = new HashSet<string>(["layer", "style", "matrixSet", "matrix", "row", "col", "format", "ext"]);
                var placeholders = PlaceholderRegex.Matches(c.Wmts.RestPattern).Select(m => m.Groups[1].Value).ToList();
                if (placeholders.Any(p => !allowed.Contains(p)) || placeholders.Any(p => placeholders.Count(x => x == p) > 1) ||
                    !placeholders.Contains("matrix") || !placeholders.Contains("row") || !placeholders.Contains("col"))
                    errors.Add("restPattern باید فقط placeholderهای مجاز و یک‌بار matrix/row/col را داشته باشد");
                if (PlaceholderRegex.Replace(c.Wmts.RestPattern, "").IndexOfAny(['{', '}']) >= 0)
                    errors.Add("restPattern نامعتبر است");
            }
        }
        return errors;
    }

    private static string ConnectionFingerprint(string key, BasemapConnectionOptions c, Uri baseUri)
    {
        var safe = new
        {
            key,
            version = c.Version.Trim(),
            protocol = c.Protocol.Trim().ToLowerInvariant(),
            serviceKind = c.ServiceKind.Trim().ToLowerInvariant(),
            baseUrl = baseUri.GetLeftPart(UriPartial.Authority),
            userAgent = c.UserAgent.Trim(),
            xyz = c.Xyz,
            wmts = c.Wmts,
            auth = new
            {
                mode = c.Auth.Mode,
                headerName = c.Auth.HeaderName,
                scheme = c.Auth.Scheme,
                tokenPath = c.Auth.TokenPath,
                clientId = c.Auth.ClientId,
                scope = c.Auth.Scope,
                username = c.Auth.Username
            }
        };
        return BasemapDomain.Sha256(BasemapDomain.CanonicalJson(safe));
    }

    public BasemapConnection? FindConnection(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        return _connections.TryGetValue(key, out var connection) ? connection : null;
    }

    public IEnumerable<BasemapConnection> Connections => _connections.Values.OrderBy(c => c.Label, StringComparer.Ordinal).ThenBy(c => c.Key, StringComparer.Ordinal);

    public BasemapPolicy? FindPolicy(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        return _policies.TryGetValue(key, out var policy) ? policy : null;
    }

    public IEnumerable<BasemapPolicy> Policies => _policies.Values.OrderBy(p => p.Title, StringComparer.Ordinal).ThenBy(p => p.Key, StringComparer.Ordinal);

    public void ValidateResolvedAddresses(BasemapConnection connection, IPAddress[] addresses)
    {
        if (addresses.Length == 0) throw new BasemapUpstreamException(503, "upstream_unresolvable", "نشانی سرویس بالادست قابل تشخیص نیست");
        foreach (var address in addresses)
        {
            if (IsInternalAddress(address)) continue;
            if (Environment.IsDevelopment() && Options.AllowPublicConnectionsInDevelopment && connection.Config.PublicNetwork) continue;
            throw new BasemapUpstreamException(503, "upstream_destination_denied", "مقصد شبکه بالادست مجاز نیست");
        }
    }

    public static bool IsInternalAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            if (bytes[0] == 10) return true;
            if (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) return true;
            if (bytes[0] == 192 && bytes[1] == 168) return true;
            if (bytes[0] == 169 && bytes[1] == 254) return true;
            if (bytes[0] == 100 && bytes[1] is >= 64 and <= 127) return true;
            return false;
        }
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal) return true;
            if (bytes[0] == 0xfe && (bytes[1] & 0xc0) == 0x80) return true;
            if (bytes[0] == 0xfc || bytes[0] == 0xfd) return true;
        }
        return false;
    }

    public static bool IsSafePath(string? value, bool allowQuery)
    {
        if (string.IsNullOrWhiteSpace(value) || !value.StartsWith('/') || value.StartsWith("//")) return false;
        if (value.Contains('\\', StringComparison.Ordinal) || value.Contains("..", StringComparison.Ordinal) || value.Contains('#', StringComparison.Ordinal)) return false;
        if (!allowQuery && value.Contains('?', StringComparison.Ordinal)) return false;
        if (value.Any(ch => char.IsControl(ch) || char.IsWhiteSpace(ch))) return false;
        return true;
    }

    public static string NormalizeFormat(string? value) => (value ?? "").Trim().ToLowerInvariant();
}
