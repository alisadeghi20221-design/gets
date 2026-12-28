using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WebGis.Host.Modules.Basemap;

namespace WebGis.Tests;

public sealed record UpstreamRequest(string Method, string Path, string Query, string Authorization, string FixtureKey, string Cookie, string UserAgent);

/// <summary>
/// Fully local synthetic tile service for WMTS/XYZ/credential tests. No external network is used.
/// </summary>
public sealed class BasemapSyntheticUpstream : IAsyncDisposable
{
    private WebApplication? _app;
    private int _tokenCalls;
    private int _redirectTargetHits;
    public string BaseUrl { get; private set; } = "";
    public ConcurrentQueue<UpstreamRequest> Requests { get; } = new();
    public string ToggleMode { get; set; } = "ok";
    public int TokenCalls => Volatile.Read(ref _tokenCalls);
    public int RedirectTargetHits => Volatile.Read(ref _redirectTargetHits);
    public const string FixtureHeaderName = "X-Basemap-Fixture-Key";
    public const string FixtureToken = "test-basemap-fixture-token";

    public int Count(string pathPrefix, string? queryContains = null, string? method = null) =>
        Requests.Count(r => r.Path.StartsWith(pathPrefix, StringComparison.Ordinal) &&
                            (queryContains is null || r.Query.Contains(queryContains, StringComparison.Ordinal)) &&
                            (method is null || r.Method.Equals(method, StringComparison.OrdinalIgnoreCase)));

    public void ResetLog()
    {
        while (Requests.TryDequeue(out _)) { }
        Interlocked.Exchange(ref _redirectTargetHits, 0);
        ToggleMode = "ok";
    }

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        _app = app;

        void Record(HttpContext ctx)
        {
            Requests.Enqueue(new UpstreamRequest(
                ctx.Request.Method, ctx.Request.Path.Value ?? "", ctx.Request.QueryString.Value ?? "",
                ctx.Request.Headers.Authorization.ToString(), ctx.Request.Headers[FixtureHeaderName].ToString(), ctx.Request.Headers.Cookie.ToString(),
                ctx.Request.Headers.UserAgent.ToString()));
        }

        IResult Png(int z, int x, int y) => Results.Bytes(BasemapFixtureImage.CreateTile(256, 256, z, x, y, "image/png"), "image/png");
        IResult Jpeg(int z, int x, int y) => Results.Bytes(BasemapFixtureImage.CreateTile(256, 256, z, x, y, "image/jpeg"), "image/jpeg");

        app.MapGet("/xyz/tiles/{z:int}/{x:int}/{y:int}.png", (int z, int x, int y, HttpContext ctx) =>
        {
            Record(ctx);
            if (!string.Equals(ctx.Request.Headers[FixtureHeaderName], FixtureToken, StringComparison.Ordinal))
                return Results.StatusCode(401);
            return Png(z, x, y);
        });
        app.MapGet("/xyz/toggle/{z:int}/{x:int}/{y:int}.png", async (int z, int x, int y, HttpContext ctx) =>
        {
            Record(ctx);
            if (!string.Equals(ctx.Request.Headers[FixtureHeaderName], FixtureToken, StringComparison.Ordinal))
                return Results.StatusCode(401);
            if (ToggleMode == "html") return Results.Content("<html><body>Upstream maintenance page, not an image</body></html>", "text/html", statusCode: 200);
            if (ToggleMode == "slow")
            {
                try { await Task.Delay(2500, ctx.RequestAborted); }
                catch (OperationCanceledException) { return Results.Empty; }
            }
            return Png(z, x, y);
        });
        app.MapGet("/xyz-jpeg/{z:int}/{x:int}/{y:int}.jpg", (int z, int x, int y) => Jpeg(z, x, y));
        app.MapGet("/xyz-tms/{z:int}/{x:int}/{y:int}.png", (int z, int x, int y) => Png(z, x, y));
        app.MapGet("/xyz/restricted/{z:int}/{x:int}/{y:int}.png", (int z, int x, int y) => Png(z, x, y));
        app.MapGet("/xyz/operational/{z:int}/{x:int}/{y:int}.png", (int z, int x, int y, HttpContext ctx) =>
        {
            Record(ctx);
            if (!ctx.Request.Headers.Authorization.ToString().StartsWith("Bearer tok-", StringComparison.Ordinal))
                return Results.StatusCode(401);
            return Png(z, x, y);
        });
        app.MapGet("/bad/html/{z:int}/{x:int}/{y:int}.png", (int z, int x, int y, HttpContext ctx) =>
        {
            Record(ctx);
            return Results.Content("<html><body>This is not a tile</body></html>", "text/html", statusCode: 200);
        });
        app.MapGet("/bad/oversized/{z:int}/{x:int}/{y:int}.png", (int z, int x, int y, HttpContext ctx) =>
        {
            Record(ctx);
            return Results.Bytes(new byte[6 * 1024 * 1024], "image/png");
        });
        app.MapGet("/bad/slow/{z:int}/{x:int}/{y:int}.png", async (int z, int x, int y, HttpContext ctx) =>
        {
            Record(ctx);
            try { await Task.Delay(2500, ctx.RequestAborted); }
            catch (OperationCanceledException) { return Results.Empty; }
            return Png(z, x, y);
        });
        app.MapGet("/bad/redirect/{z:int}/{x:int}/{y:int}.png", (int z, int x, int y, HttpContext ctx) =>
        {
            Record(ctx);
            return Results.Redirect("/redirect-target", permanent: false);
        });
        app.MapGet("/redirect-target", (HttpContext ctx) =>
        {
            Interlocked.Increment(ref _redirectTargetHits);
            return Results.Content("should never be followed", "text/plain");
        });
        app.MapPost("/oauth/token", async (HttpContext ctx) =>
        {
            var call = Interlocked.Increment(ref _tokenCalls);
            try { await Task.Delay(180, ctx.RequestAborted); }
            catch (OperationCanceledException) { return Results.Empty; }
            var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
            if (form["grant_type"] != "client_credentials" || form["client_id"] != "basemap-test-client" || form["client_secret"] != "basemap-test-secret")
                return Results.StatusCode(401);
            return Results.Json(new { access_token = $"tok-{call}", token_type = "Bearer", expires_in = 1 });
        });
        app.MapGet("/wmts", (HttpContext ctx) =>
        {
            var query = ctx.Request.Query;
            if (!string.Equals(query["SERVICE"], "WMTS", StringComparison.Ordinal) ||
                !string.Equals(query["VERSION"], "1.0.0", StringComparison.Ordinal))
                return Results.StatusCode(400);
            Record(ctx);
            if (string.Equals(query["REQUEST"], "GetCapabilities", StringComparison.Ordinal))
                return Results.Content(CapabilitiesXml, "application/xml");
            if (!string.Equals(query["REQUEST"], "GetTile", StringComparison.Ordinal))
                return Results.StatusCode(400);
            if (query["LAYER"].ToString() != "layer-imagery-org" || string.IsNullOrEmpty(query["TILEMATRIX"].ToString()) ||
                !int.TryParse(query["TILEROW"].ToString(), out var row) || !int.TryParse(query["TILECOL"].ToString(), out var col))
                return Results.StatusCode(400);
            var requestedFormat = query["FORMAT"].ToString();
            if (requestedFormat is not ("image/png" or "image/jpeg")) return Results.StatusCode(400);
            var format = requestedFormat == "image/jpeg" ? "image/jpeg" : "image/png";
            return Results.Bytes(BasemapFixtureImage.CreateTile(256, 256, 0, col, row, format), format);
        });
        app.MapGet("/bad/wmts-capabilities", () => Results.Content(
            "<Capabilities xmlns=\"http://www.opengis.net/wmts/1.0\" version=\"1.0.0\"><Contents><Layer>", "text/xml"));

        await app.StartAsync();
        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        BaseUrl = addresses.First().TrimEnd('/');
    }

    public async Task StopAsync()
    {
        if (_app is not null) await _app.StopAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is null) return;
        await _app.StopAsync();
        await _app.DisposeAsync();
        _app = null;
    }

    public const string CapabilitiesXml = """
<?xml version="1.0" encoding="UTF-8"?>
<Capabilities xmlns="http://www.opengis.net/wmts/1.0" xmlns:ows="http://www.opengis.net/ows/1.1" version="1.0.0">
  <ows:ServiceIdentification>
    <ows:Title>Synthetic WMTS Fixture</ows:Title>
    <ows:ServiceType>OGC WMTS</ows:ServiceType>
    <ows:ServiceTypeVersion>1.0.0</ows:ServiceTypeVersion>
  </ows:ServiceIdentification>
  <Contents>
    <Layer>
      <ows:Title>Fixture Imagery</ows:Title>
      <ows:Identifier>layer-imagery-org</ows:Identifier>
      <Style isDefault="true"><ows:Identifier>default</ows:Identifier><ows:Title>Default</ows:Title><ows:IsDefault>true</ows:IsDefault></Style>
      <Style><ows:Identifier>night</ows:Identifier><ows:Title>Night</ows:Title></Style>
      <Format>image/png</Format>
      <Format>image/jpeg</Format>
      <TileMatrixSetLink>
        <TileMatrixSet>Grid3857</TileMatrixSet>
        <TileMatrixSetLimits>
          <TileMatrixLimits><TileMatrix>mtx-a</TileMatrix><MinTileRow>0</MinTileRow><MaxTileRow>0</MaxTileRow><MinTileCol>1</MinTileCol><MaxTileCol>2</MaxTileCol></TileMatrixLimits>
          <TileMatrixLimits><TileMatrix>mtx-b</TileMatrix><MinTileRow>0</MinTileRow><MaxTileRow>0</MaxTileRow><MinTileCol>2</MinTileCol><MaxTileCol>5</MaxTileCol></TileMatrixLimits>
        </TileMatrixSetLimits>
      </TileMatrixSetLink>
    </Layer>
    <Layer>
      <ows:Title>Unsupported CRS Layer</ows:Title>
      <ows:Identifier>layer-other-crs</ows:Identifier>
      <Style isDefault="true"><ows:Identifier>default</ows:Identifier></Style>
      <Format>image/png</Format>
      <TileMatrixSetLink><TileMatrixSet>Grid4326</TileMatrixSet></TileMatrixSetLink>
    </Layer>
    <TileMatrixSet>
      <ows:Identifier>Grid3857</ows:Identifier>
      <ows:SupportedCRS>urn:ogc:def:crs:EPSG::3857</ows:SupportedCRS>
      <TileMatrix>
        <ows:Identifier>mtx-a</ows:Identifier>
        <ScaleDenominator>3571428.571428571</ScaleDenominator>
        <TopLeftCorner>-300000 300000</TopLeftCorner>
        <TileWidth>256</TileWidth><TileHeight>256</TileHeight><MatrixWidth>3</MatrixWidth><MatrixHeight>2</MatrixHeight>
      </TileMatrix>
      <TileMatrix>
        <ows:Identifier>mtx-b</ows:Identifier>
        <ScaleDenominator>1785714.2857142857</ScaleDenominator>
        <TopLeftCorner>-300000 300000</TopLeftCorner>
        <TileWidth>256</TileWidth><TileHeight>256</TileHeight><MatrixWidth>6</MatrixWidth><MatrixHeight>4</MatrixHeight>
      </TileMatrix>
      <TileMatrix>
        <ows:Identifier>mtx-c</ows:Identifier>
        <ScaleDenominator>892857.1428571428</ScaleDenominator>
        <TopLeftCorner>-300000 300000</TopLeftCorner>
        <TileWidth>256</TileWidth><TileHeight>256</TileHeight><MatrixWidth>12</MatrixWidth><MatrixHeight>8</MatrixHeight>
      </TileMatrix>
    </TileMatrixSet>
    <TileMatrixSet>
      <ows:Identifier>Grid4326</ows:Identifier>
      <ows:SupportedCRS>urn:ogc:def:crs:EPSG::4326</ows:SupportedCRS>
    </TileMatrixSet>
  </Contents>
</Capabilities>
""";
}
