using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using WebGis.Host.Common;
using WebGis.Host.Data;

namespace WebGis.Host.Modules.Basemap;

public static class BasemapFixtureImage
{
    private static readonly int[][] Digits =
    [
        [1,1,1,1,1,1,0], [0,1,1,0,0,0,0], [1,1,0,1,1,0,1], [1,1,1,1,0,0,1], [0,1,1,0,0,1,1],
        [1,0,1,1,0,1,1], [1,0,1,1,1,1,1], [1,1,1,0,0,0,0], [1,1,1,1,1,1,1], [1,1,1,1,0,1,1]
    ];

    public static byte[] CreateTile(int width, int height, int z, long x, long y, string format = "image/png")
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = false };
        canvas.Clear(new SKColor(0xF8, 0xFA, 0xFC));
        var halfW = width / 2;
        var halfH = height / 2;
        paint.Color = new SKColor(0xDC, 0x26, 0x26); canvas.DrawRect(new SKRect(0, 0, halfW, halfH), paint);
        paint.Color = new SKColor(0x16, 0xA3, 0x4A); canvas.DrawRect(new SKRect(halfW, 0, width, halfH), paint);
        paint.Color = new SKColor(0x25, 0x63, 0xEB); canvas.DrawRect(new SKRect(0, halfH, halfW, height), paint);
        paint.Color = new SKColor(0xD9, 0x77, 0x06); canvas.DrawRect(new SKRect(halfW, halfH, width, height), paint);
        paint.Color = new SKColor(0x11, 0x18, 0x27, 0xB0);
        canvas.DrawRect(new SKRect(0, 0, width, Math.Max(2, height / 90)), paint);
        canvas.DrawRect(new SKRect(0, height - Math.Max(2, height / 90), width, height), paint);
        canvas.DrawRect(new SKRect(0, 0, Math.Max(2, width / 90), height), paint);
        canvas.DrawRect(new SKRect(width - Math.Max(2, width / 90), 0, width, height), paint);
        DrawNumber(canvas, x, 10, 10, Math.Max(6, width / 34), Math.Max(10, height / 18), new SKColor(0x11, 0x18, 0x27, 0xE0));
        DrawNumber(canvas, y, 10, halfH + 12, Math.Max(6, width / 34), Math.Max(10, height / 18), new SKColor(0x11, 0x18, 0x27, 0xE0));
        DrawNumber(canvas, z, halfW + 10, 10, Math.Max(6, width / 34), Math.Max(10, height / 18), new SKColor(0x11, 0x18, 0x27, 0xE0));
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format == "image/jpeg" ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    private static void DrawNumber(SKCanvas canvas, long value, float startX, float startY, float digitW, float digitH, SKColor color)
    {
        var text = Math.Abs(value).ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (text.Length > 6) text = text[^6..];
        var thickness = Math.Max(2f, digitW / 5f);
        var gap = Math.Max(3f, digitW / 2f);
        using var paint = new SKPaint { Style = SKPaintStyle.Fill, Color = color, IsAntialias = false };
        var x = startX;
        foreach (var ch in text)
        {
            var segments = Digits[ch - '0'];
            float L = x, T = startY, R = x + digitW, B = startY + digitH, M = startY + digitH / 2;
            if (segments[0] == 1) canvas.DrawRect(new SKRect(L, T, R, T + thickness), paint);
            if (segments[1] == 1) canvas.DrawRect(new SKRect(R - thickness, T, R, M + thickness / 2), paint);
            if (segments[2] == 1) canvas.DrawRect(new SKRect(R - thickness, M - thickness / 2, R, B), paint);
            if (segments[3] == 1) canvas.DrawRect(new SKRect(L, B - thickness, R, B), paint);
            if (segments[4] == 1) canvas.DrawRect(new SKRect(L, M - thickness / 2, L + thickness, B), paint);
            if (segments[5] == 1) canvas.DrawRect(new SKRect(L, T, L + thickness, M + thickness / 2), paint);
            if (segments[6] == 1) canvas.DrawRect(new SKRect(L, M - thickness / 2, R, M + thickness / 2), paint);
            x += digitW + gap;
        }
    }
}

public static class BasemapFixtureSeeder
{
    public static readonly Guid FixtureSourceId = Guid.Parse("9dcadf9f-023b-4f73-8e54-cb64a31d97de");
    private static readonly Guid ActorId = Guid.Parse("00000000-0000-0000-0000-0000000000f1");

    public static async Task EnsureAsync(WebGisDbContext db, IServiceProvider services, CancellationToken ct = default)
    {
        var environment = services.GetRequiredService<IHostEnvironment>();
        var configuration = services.GetRequiredService<IConfiguration>();
        if (!environment.IsDevelopment()) return;
        var registry = services.GetRequiredService<BasemapRegistry>();
        if (configuration.GetValue<bool>("Basemap:SeedLocalFixture"))
            await EnsureLocalFixtureAsync(db, services, registry, ct);
        await EnsureConfiguredDevelopmentSourcesAsync(db, services, registry, ct);
    }

    private static async Task EnsureLocalFixtureAsync(WebGisDbContext db, IServiceProvider services, BasemapRegistry registry, CancellationToken ct)
    {
        if (await db.BasemapSources.AnyAsync(s => s.Id == FixtureSourceId, ct)) return;
        var connection = registry.FindConnection("local-fixture");
        if (connection is null || connection.Protocol != "xyz") return;
        var patternKey = connection.Config.Xyz.Patterns.ContainsKey("png") ? "png" : connection.Config.Xyz.Patterns.Keys.FirstOrDefault();
        var gridKey = connection.Config.Xyz.Grids.ContainsKey("webmercator") ? "webmercator" : connection.Config.Xyz.Grids.Keys.FirstOrDefault();
        var pattern = patternKey is not null ? new KeyValuePair<string, BasemapXyzPatternOptions>(patternKey, connection.Config.Xyz.Patterns[patternKey]) : default;
        var grid = gridKey is not null ? new KeyValuePair<string, BasemapXyzGridOptions>(gridKey, connection.Config.Xyz.Grids[gridKey]) : default;
        var policy = registry.FindPolicy("standard") ?? registry.Policies.FirstOrDefault();
        if (pattern.Key is null || grid.Key is null || policy is null) return;
        var request = new BasemapWriteRequest
        {
            Title = "پس‌زمینه آزمایشی", SortOrder = 10, Protocol = "xyz", ConnectionKey = connection.Key,
            Attribution = "داده مصنوعی تست — فقط محیط توسعه", PolicyKey = policy.Key, AllowCache = true, AllowPrint = true,
            Extent = grid.Value.WorldExtent.ToArray(),
            Options = JsonSerializer.SerializeToElement(new
            {
                patternKey = pattern.Key, gridKey = grid.Key, minZoom = grid.Value.MinZoom, maxZoom = grid.Value.MaxZoom, tileSize = grid.Value.TileSizes[0]
            }, BasemapDomain.StorageJson)
        };
        var builder = services.GetRequiredService<BasemapSettingsBuilder>();
        var revision = await builder.BuildRevisionAsync(FixtureSourceId, 1, request, ActorId, ct);
        await InsertActiveSeedAsync(db, FixtureSourceId, revision, "seed", "منبع مصنوعی محلی فقط برای محیط توسعه", "seed-local-fixture", ct);
    }

    private static async Task EnsureConfiguredDevelopmentSourcesAsync(WebGisDbContext db, IServiceProvider services, BasemapRegistry registry, CancellationToken ct)
    {
        if (!registry.Options.SeedDevelopmentSources) return;
        var builder = services.GetRequiredService<BasemapSettingsBuilder>();
        foreach (var (idText, configured) in registry.Options.DevelopmentSources)
        {
            if (!Guid.TryParse(idText, out var sourceId) || sourceId == Guid.Empty) continue;
            if (await db.BasemapSources.AnyAsync(s => s.Id == sourceId, ct)) continue;
            var connection = registry.FindConnection(configured.ConnectionKey);
            if (connection is null || connection.Protocol != "xyz") continue;
            if (!connection.Config.Xyz.Patterns.ContainsKey(configured.PatternKey) || !connection.Config.Xyz.Grids.TryGetValue(configured.GridKey, out var grid)) continue;
            var policy = registry.FindPolicy(string.IsNullOrWhiteSpace(configured.PolicyKey) ? "standard" : configured.PolicyKey);
            if (policy is null) continue;
            var minZoom = Math.Clamp(configured.MinZoom, grid.MinZoom, grid.MaxZoom);
            var maxZoom = Math.Clamp(configured.MaxZoom, minZoom, grid.MaxZoom);
            var request = new BasemapWriteRequest
            {
                Title = configured.Title, SortOrder = configured.SortOrder, Protocol = "xyz", ConnectionKey = connection.Key,
                Attribution = configured.Attribution, PolicyKey = policy.Key, AllowCache = configured.AllowCache, AllowPrint = configured.AllowPrint,
                Extent = configured.Extent is { Length: 4 } ? configured.Extent.ToArray() : grid.WorldExtent.ToArray(),
                Options = JsonSerializer.SerializeToElement(new
                {
                    patternKey = configured.PatternKey, gridKey = configured.GridKey, minZoom, maxZoom, tileSize = grid.TileSizes[0]
                }, BasemapDomain.StorageJson)
            };
            var revision = await builder.BuildRevisionAsync(sourceId, 1, request, ActorId, ct);
            await InsertActiveSeedAsync(db, sourceId, revision, "seed_development", "منبع پیکربندی‌شده محیط توسعه", "seed-development-source", ct);
        }
    }

    private static async Task InsertActiveSeedAsync(WebGisDbContext db, Guid sourceId, BasemapRevision revision, string operation, string detail, string correlationId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var source = new BasemapSource { Id = sourceId, State = "draft", RowVersion = 1, CreatedAtUtc = now, CreatedBy = ActorId, UpdatedAtUtc = now, UpdatedBy = ActorId };
        db.BasemapSources.Add(source);
        await db.SaveChangesAsync(ct);
        db.BasemapRevisions.Add(revision);
        db.BasemapDrafts.Add(new BasemapDraft { SourceId = sourceId, ProposedRevision = null });
        await db.SaveChangesAsync(ct);
        source.State = "active";
        source.PublishedRevision = 1;
        source.UpdatedAtUtc = now;
        db.BasemapAudits.Add(new BasemapAudit
        {
            ActorId = ActorId, SourceId = sourceId, Revision = 1, Operation = operation, Result = "success",
            Detail = detail, CorrelationId = correlationId
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}

public static class BasemapFixtureEndpoints
{
    public static IEndpointRouteBuilder MapBasemapFixtureEndpoints(this IEndpointRouteBuilder app, BasemapRegistry registry)
    {
        var path = registry.Options.LocalFixture.Path.TrimEnd('/') + "/tiles/{z}/{x}/{y}.png";
        app.MapGet(path, (string z, string x, string y, HttpContext ctx) =>
        {
            if (!registry.Environment.IsDevelopment() || !registry.Options.LocalFixture.Enabled)
                return Results.NotFound();
            var connection = registry.FindConnection("local-fixture");
            var expectedHeader = connection?.Config.Auth.HeaderName ?? "";
            var expectedToken = connection?.Config.Auth.Token ?? registry.Options.LocalFixture.UpstreamKey;
            var provided = expectedHeader.Length > 0 ? ctx.Request.Headers[expectedHeader].ToString() : "";
            if (string.IsNullOrEmpty(expectedToken) || string.IsNullOrEmpty(provided) || !Crypto.FixedEquals(provided, expectedToken))
                return Results.NotFound();
            if (!int.TryParse(z, out var zi) || !BasemapDomain.TryParseStrictLong(x, out var xi) || !BasemapDomain.TryParseStrictLong(y, out var yi))
                return Results.BadRequest();
            if (zi < 0 || zi > 30) return Results.BadRequest();
            var limit = 1L << zi;
            if (xi < 0 || xi >= limit || yi < 0 || yi >= limit) return Results.BadRequest();
            const int size = 256;
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Bytes(BasemapFixtureImage.CreateTile(size, size, zi, xi, yi, "image/png"), "image/png");
        }).AllowAnonymous();
        return app;
    }
}
