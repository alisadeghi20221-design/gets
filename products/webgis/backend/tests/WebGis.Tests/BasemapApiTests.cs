using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebGis.Host.Data;
using WebGis.Host.Gateway;
using WebGis.Host.Modules.Basemap;
using Xunit;

namespace WebGis.Tests;

public sealed partial class WebGisApiTests
{
    private static readonly double[] WorldExtent = [-20037508.342789244, -20037508.342789244, 20037508.342789244, 20037508.342789244];
    private static readonly double[] WmtsExtent = [-300000, 0, 300000, 300000];

    private sealed record DraftCtx(Guid Id, long Revision, string ETag, BasemapAdminDetail Detail);

    private static async Task<T> JsonAsync<T>(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(text, JsonOptions)!;
    }

    private static string ETagOf(HttpResponseMessage response) =>
        response.Headers.TryGetValues("ETag", out var values) && values.FirstOrDefault() is { Length: > 0 } etag
            ? etag
            : throw new Xunit.Sdk.XunitException($"ETag header missing on {(int)response.StatusCode} {response.RequestMessage?.RequestUri}");

    private static bool IsImage(HttpResponseMessage response) =>
        response.Content.Headers.ContentType?.MediaType is "image/png" or "image/jpeg";

    private static IDictionary<string, string> IfMatch(string etag) => new Dictionary<string, string> { ["If-Match"] = etag };

    private static object XyzBody(
        string patternKey,
        string connectionKey = "local-fixture",
        string gridKey = "webmercator",
        string policyKey = "standard",
        string title = "نقشه آزمایشی Basemap",
        string attribution = "انتساب آزمایشی داده مصنوعی",
        bool allowCache = true,
        bool allowPrint = true,
        double[]? extent = null,
        int minZoom = 0,
        int maxZoom = 2)
    {
        return new
        {
            title, sortOrder = 10, protocol = "xyz", connectionKey, attribution, policyKey, allowCache, allowPrint,
            extent = extent ?? WorldExtent,
            options = new { patternKey, gridKey, minZoom, maxZoom, tileSize = new[] { 256, 256 } }
        };
    }

    private static object WmtsBody(
        string title = "نقشه WMTS آزمایشی",
        string attribution = "انتساب WMTS آزمایشی",
        bool allowCache = true,
        bool allowPrint = true,
        string layer = "layer-imagery-org",
        string style = "default",
        string format = "image/png",
        string matrixSet = "Grid3857",
        string connectionKey = "wmts-org")
    {
        return new
        {
            title, sortOrder = 20, protocol = "wmts", connectionKey, attribution, policyKey = "standard", allowCache, allowPrint,
            extent = WmtsExtent,
            options = new { layer, style, format, matrixSet }
        };
    }

    private static async Task<DraftCtx> CreateDraftAsync(TestSession admin, object body)
    {
        var response = await admin.SendRawAsync(HttpMethod.Post, "/api/webgis/v1/admin/basemaps", body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var detail = await JsonAsync<BasemapAdminDetail>(response);
        return new DraftCtx(detail.Id, detail.Draft!.ProposedRevision, ETagOf(response), detail);
    }

    private static async Task<DraftCtx> EditDraftAsync(TestSession admin, Guid id, string etag, object body)
    {
        var response = await admin.SendRawAsync(HttpMethod.Put, $"/api/webgis/v1/admin/basemaps/{id}/draft", body, headers: IfMatch(etag));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await JsonAsync<BasemapAdminDetail>(response);
        return new DraftCtx(id, detail.Draft!.ProposedRevision, ETagOf(response), detail);
    }

    private static async Task<BasemapAdminDetail> GetDetailAsync(TestSession admin, Guid id)
    {
        var response = await admin.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/admin/basemaps/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await JsonAsync<BasemapAdminDetail>(response);
    }

    private static async Task<(BasemapAdminDetail Detail, string ETag)> PublishDraftAsync(
        TestSession admin, Guid id, long revision, string etag, int previewLevel, long previewX, long previewY)
    {
        var test = await admin.SendRawAsync(HttpMethod.Post, $"/api/webgis/v1/admin/basemaps/{id}/test", new { revision }, headers: IfMatch(etag));
        Assert.Equal(HttpStatusCode.OK, test.StatusCode);
        var result = await JsonAsync<BasemapTestResult>(test);
        Assert.True(result.Passed, $"Test failed: {result.Code} - {result.Detail}");
        etag = ETagOf(test);
        var preview = await admin.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/admin/basemaps/{id}/preview/{revision}/{previewLevel}/{previewX}/{previewY}");
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.True(IsImage(preview));
        var receipt = preview.Headers.GetValues("X-Basemap-Preview-Receipt").Single();
        var confirm = await admin.SendRawAsync(HttpMethod.Post, $"/api/webgis/v1/admin/basemaps/{id}/confirm-preview",
            new { revision, previewReceipt = receipt }, headers: IfMatch(etag));
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        etag = ETagOf(confirm);
        var publish = await admin.SendRawAsync(HttpMethod.Post, $"/api/webgis/v1/admin/basemaps/{id}/publish", new { revision }, headers: IfMatch(etag));
        Assert.Equal(HttpStatusCode.OK, publish.StatusCode);
        var detail = await JsonAsync<BasemapAdminDetail>(publish);
        return (detail, ETagOf(publish));
    }

    private static async Task<BasemapAdminDetail> CreateAndPublishAsync(
        TestSession admin, object body, int previewLevel = 1, long previewX = 1, long previewY = 0)
    {
        var draft = await CreateDraftAsync(admin, body);
        var (detail, _) = await PublishDraftAsync(admin, draft.Id, draft.Revision, draft.ETag, previewLevel, previewX, previewY);
        return detail;
    }

    private async Task RevokeSessionAsync(Guid sid)
    {
        using var client = fixture.Factory.CreateClient();
        var eventId = Guid.NewGuid();
        var envelope = JsonSerializer.Serialize(new
        {
            eventId, type = "SessionRevoked", occurredAtUtc = DateTime.UtcNow,
            payload = new { sessionId = sid, reason = "AdminTerminated", occurredAtUtc = DateTime.UtcNow }
        }, JsonOptions);
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(WebGisApiFixture.OutboxSecret));
        var signature = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(envelope)));
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/integration/events") { Content = new StringContent(envelope, Encoding.UTF8, "application/json") };
        request.Headers.Add("X-Uams-Signature", signature);
        var accepted = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
    }

    [Fact]
    public async Task Basemap_T01_Catalog_IsAuthorizedSortedAndFreeOfUpstreamSecrets()
    {
        fixture.Upstream.ResetLog();
        var anonymous = fixture.Factory.CreateClient();
        var unauthorized = await anonymous.GetAsync("/api/webgis/v1/basemaps");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        var viewer = fixture.NewSession(TestUsers.Viewer);
        var response = await viewer.SendRawAsync(HttpMethod.Get, "/api/webgis/v1/basemaps");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? "");
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(fixture.Upstream.BaseUrl, raw);
        Assert.DoesNotContain("local-fixture", raw);
        Assert.DoesNotContain(BasemapSyntheticUpstream.FixtureToken, raw);
        // The EOX attribution includes its public attribution URL; no upstream tile URL may leak.
        var catalogWithoutAttributionLinks = raw.Replace("https://cloudless.eox.at", "", StringComparison.Ordinal);
        Assert.DoesNotContain("http", catalogWithoutAttributionLinks, StringComparison.OrdinalIgnoreCase);
        using var doc = JsonDocument.Parse(raw);
        var items = doc.RootElement.GetProperty("items").EnumerateArray().ToList();
        Assert.NotEmpty(items);
        Assert.Contains(items, item => item.GetProperty("id").GetGuid() == BasemapFixtureSeeder.FixtureSourceId);
        var ordered = items.Select(item => (Sort: item.GetProperty("sortOrder").GetInt32(), Id: item.GetProperty("id").GetGuid())).ToList();
        Assert.Equal(ordered.OrderBy(x => x.Sort).ThenBy(x => x.Id), ordered);
        foreach (var item in items)
        {
            Assert.False(item.TryGetProperty("url", out _));
            Assert.False(item.TryGetProperty("connectionKey", out _));
            Assert.False(item.TryGetProperty("options", out _));
            Assert.True(item.GetProperty("levels").GetArrayLength() > 0);
        }
        Assert.Equal(0, fixture.Upstream.Requests.Count);

        var admin = fixture.NewSession(TestUsers.Admin);
        var connections = await admin.SendRawAsync(HttpMethod.Get, "/api/webgis/v1/admin/basemaps/connections");
        Assert.Equal(HttpStatusCode.OK, connections.StatusCode);
        var connectionsRaw = await connections.Content.ReadAsStringAsync();
        Assert.Contains("wmts-org", connectionsRaw);
        Assert.DoesNotContain(fixture.Upstream.BaseUrl, connectionsRaw);
        Assert.DoesNotContain(BasemapSyntheticUpstream.FixtureToken, connectionsRaw);
        Assert.DoesNotContain("basemap-test-secret", connectionsRaw);
        Assert.DoesNotContain("X-Basemap-Fixture-Key", connectionsRaw);

        var forbidden = await viewer.SendRawAsync(HttpMethod.Get, "/api/webgis/v1/admin/basemaps");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task Basemap_DevelopmentSeedSources_AreAvailableWithoutExposingPublicUpstreamMetadata()
    {
        var viewer = fixture.NewSession(TestUsers.Viewer);
        var response = await viewer.SendRawAsync(HttpMethod.Get, "/api/webgis/v1/basemaps");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        foreach (var host in new[]
                 {
                     "tile.openstreetmap.org", "a.tile.openstreetmap.fr", "a.tile-cyclosm.openstreetmap.fr",
                     "a.tile.opentopomap.org", "tile.openstreetmap.de", "tiles.maps.eox.at",
                 })
            Assert.DoesNotContain(host, raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("{z}", raw, StringComparison.Ordinal);
        using var doc = JsonDocument.Parse(raw);
        var items = doc.RootElement.GetProperty("items").EnumerateArray().ToList();
        var expected = new (string Id, string Title, int Levels, string AttributionFragment)[]
        {
            ("9dcadf9f-023b-4f73-8e54-cb64a31d98de", "OpenStreetMap", 20, "© OpenStreetMap contributors"),
            ("9dcadf9f-023b-4f73-8e54-cb64a31d9901", "ماهواره Sentinel-2 — ۲۰۱۶ (آزاد تجاری)", 15, "EOX IT Services GmbH"),
            ("9dcadf9f-023b-4f73-8e54-cb64a31d9902", "ماهواره Sentinel-2 — ۲۰۲۵ (فقط غیرتجاری)", 15, "CC BY-NC-SA 4.0"),
            ("9dcadf9f-023b-4f73-8e54-cb64a31d9903", "نقشه امدادی OSM (Humanitarian)", 21, "Humanitarian OSM Team"),
            ("9dcadf9f-023b-4f73-8e54-cb64a31d9904", "نقشه دوچرخه‌سواری CyclOSM", 21, "CyclOSM"),
            ("9dcadf9f-023b-4f73-8e54-cb64a31d9905", "نقشه توپوگرافی OpenTopoMap", 18, "OpenTopoMap"),
            ("9dcadf9f-023b-4f73-8e54-cb64a31d9906", "OpenStreetMap فرانسه", 21, "OpenStreetMap France"),
            ("9dcadf9f-023b-4f73-8e54-cb64a31d9907", "OpenStreetMap آلمان", 19, "OpenStreetMap Deutschland"),
        };
        foreach (var (id, title, levels, attributionFragment) in expected)
        {
            var item = Assert.Single(items, candidate => candidate.GetProperty("id").GetGuid() == Guid.Parse(id));
            Assert.Equal(title, item.GetProperty("title").GetString());
            Assert.Equal(levels, item.GetProperty("levels").GetArrayLength());
            Assert.Contains(attributionFragment, item.GetProperty("attribution").GetString());
            Assert.Equal("xyz", item.GetProperty("protocol").GetString());
            Assert.True(item.GetProperty("allowPrint").GetBoolean());
        }
    }

    [Fact]
    public async Task Basemap_RestrictedPolicy_AdminIsNotAutomaticallyAuthorized_AndDeniedDataIsNotDelivered()
    {
        var admin = fixture.NewSession(TestUsers.Admin);
        var restrictedManager = fixture.NewSession(TestUsers.RestrictedManager);
        var restrictedHolder = fixture.NewSession(TestUsers.BasemapRestricted);
        var viewer = fixture.NewSession(TestUsers.Viewer);
        var draft = await CreateDraftAsync(admin, XyzBody("png", connectionKey: "restricted-fixture", title: "BM Restricted", policyKey: "restricted", allowCache: false));

        var adminTest = await admin.SendRawAsync(HttpMethod.Post, $"/api/webgis/v1/admin/basemaps/{draft.Id}/test", new { revision = draft.Revision }, headers: IfMatch(draft.ETag));
        Assert.Equal(HttpStatusCode.Forbidden, adminTest.StatusCode);
        var adminPreview = await admin.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/admin/basemaps/{draft.Id}/preview/{draft.Revision}/1/1/0");
        Assert.Equal(HttpStatusCode.Forbidden, adminPreview.StatusCode);
        Assert.False(IsImage(adminPreview));

        var (active, _) = await PublishDraftAsync(restrictedManager, draft.Id, draft.Revision, draft.ETag, 1, 1, 0);
        var rev = active.PublishedRevision!.Value;
        var managerCatalog = await restrictedManager.GetJsonAsync("/api/webgis/v1/basemaps");
        Assert.Contains(managerCatalog.Json.GetProperty("items").EnumerateArray(), item => item.GetProperty("id").GetGuid() == draft.Id);
        foreach (var session in new[] { admin, viewer })
        {
            var catalog = await session.GetJsonAsync("/api/webgis/v1/basemaps");
            Assert.DoesNotContain(catalog.Json.GetProperty("items").EnumerateArray(), item => item.GetProperty("id").GetGuid() == draft.Id);
            var deniedTile = await session.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{draft.Id}/r/{rev}/tiles/1/1/0");
            Assert.Equal(HttpStatusCode.Forbidden, deniedTile.StatusCode);
            Assert.False(IsImage(deniedTile));
        }
        var allowedTile = await restrictedHolder.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{draft.Id}/r/{rev}/tiles/1/1/0");
        Assert.Equal(HttpStatusCode.OK, allowedTile.StatusCode);
        Assert.True(IsImage(allowedTile));
    }

    [Fact]
    public async Task Basemap_T02_Xyz_UsesLocalLevelMapping_AndRejectsOutsideMatrixWithoutUpstreamCall()
    {
        fixture.Upstream.ResetLog();
        var viewer = fixture.NewSession(TestUsers.Viewer);
        var url = $"/api/webgis/v1/basemaps/{BasemapFixtureSeeder.FixtureSourceId}/r/1/tiles/1/1/0";
        var valid = await viewer.SendRawAsync(HttpMethod.Get, url);
        Assert.True(valid.StatusCode == HttpStatusCode.OK, $"T02 tile failed: {(int)valid.StatusCode} {await valid.Content.ReadAsStringAsync()}");
        Assert.True(IsImage(valid));
        Assert.Equal("image/png", valid.Content.Headers.ContentType?.MediaType);
        Assert.Contains("no-store", valid.Headers.CacheControl?.ToString() ?? "");
        Assert.True((await valid.Content.ReadAsByteArrayAsync()).Take(8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }));
        var request = Assert.Single(fixture.Upstream.Requests);
        Assert.Equal("/xyz/tiles/1/1/0.png", request.Path);
        Assert.Equal(BasemapSyntheticUpstream.FixtureToken, request.FixtureKey);
        Assert.Equal("", request.Cookie);
        Assert.Equal("", request.Authorization);
        Assert.StartsWith("WebGIS-BasemapGateway/", request.UserAgent);

        var before = fixture.Upstream.Requests.Count;
        foreach (var invalid in new[]
        {
            $"/api/webgis/v1/basemaps/{BasemapFixtureSeeder.FixtureSourceId}/r/1/tiles/1/2/0",
            $"/api/webgis/v1/basemaps/{BasemapFixtureSeeder.FixtureSourceId}/r/1/tiles/1/-1/0",
            $"/api/webgis/v1/basemaps/{BasemapFixtureSeeder.FixtureSourceId}/r/1/tiles/1/1.5/0",
            $"/api/webgis/v1/basemaps/{BasemapFixtureSeeder.FixtureSourceId}/r/1/tiles/99/0/0",
            $"/api/webgis/v1/basemaps/{BasemapFixtureSeeder.FixtureSourceId}/r/1/tiles/1/999999999999999999999999999/0",
        })
        {
            var rejected = await viewer.SendRawAsync(HttpMethod.Get, invalid);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.False(IsImage(rejected));
            using var problem = JsonDocument.Parse(await rejected.Content.ReadAsStringAsync());
            Assert.Contains(problem.RootElement.GetProperty("code").GetString(), new[] { "tile_out_of_range", "tile_coordinates_invalid", "tile_level_invalid" });
            Assert.False(string.IsNullOrWhiteSpace(problem.RootElement.GetProperty("correlationId").GetString()));
        }
        Assert.Equal(before, fixture.Upstream.Requests.Count);
    }

    [Fact]
    public async Task Basemap_T03_Wmts_DiscoveryPreservesMatrixIds_AxisOrderAndLimits()
    {
        fixture.Upstream.ResetLog();
        var admin = fixture.NewSession(TestUsers.Admin);
        var discovery = await admin.SendRawAsync(HttpMethod.Post, "/api/webgis/v1/admin/basemaps/discover", new { connectionKey = "wmts-org" });
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        var discoveryRaw = await discovery.Content.ReadAsStringAsync();
        Assert.DoesNotContain(fixture.Upstream.BaseUrl, discoveryRaw);
        Assert.DoesNotContain("<Capabilities", discoveryRaw);
        Assert.DoesNotContain("http", discoveryRaw, StringComparison.OrdinalIgnoreCase);
        using var discoveryDoc = JsonDocument.Parse(discoveryRaw);
        var layer = Assert.Single(discoveryDoc.RootElement.GetProperty("layers").EnumerateArray());
        Assert.Equal("layer-imagery-org", layer.GetProperty("identifier").GetString());
        Assert.Equal(2, layer.GetProperty("styles").GetArrayLength());
        Assert.Contains(layer.GetProperty("styles").EnumerateArray(), style => style.GetProperty("identifier").GetString() == "default" && style.GetProperty("isDefault").GetBoolean());
        var matrixSet = Assert.Single(layer.GetProperty("matrixSets").EnumerateArray());
        Assert.Equal("Grid3857", matrixSet.GetProperty("identifier").GetString());
        Assert.Equal("EPSG:3857", matrixSet.GetProperty("crs").GetString());
        var levels = matrixSet.GetProperty("levels").EnumerateArray().ToList();
        Assert.Equal(3, levels.Count);
        Assert.Equal(1000, levels[0].GetProperty("resolution").GetDouble(), 6);
        Assert.Equal(3, levels[0].GetProperty("matrixSize")[0].GetInt32());
        Assert.Equal(2, levels[0].GetProperty("matrixSize")[1].GetInt32());
        Assert.Equal(new long[] { 1, 0, 2, 0 }, levels[0].GetProperty("limits").EnumerateArray().Select(v => v.GetInt64()).ToArray());
        Assert.Equal(new long[] { 2, 0, 5, 0 }, levels[1].GetProperty("limits").EnumerateArray().Select(v => v.GetInt64()).ToArray());

        var active = await CreateAndPublishAsync(admin, WmtsBody(title: "WMTS محدوده‌دار Basemap"), previewLevel: 0, previewX: 1, previewY: 0);
        var viewer = fixture.NewSession(TestUsers.Viewer);
        fixture.Upstream.ResetLog();
        var tile = await viewer.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{active.Id}/r/{active.PublishedRevision}/tiles/1/2/0");
        Assert.Equal(HttpStatusCode.OK, tile.StatusCode);
        Assert.True(IsImage(tile));
        var upstream = Assert.Single(fixture.Upstream.Requests, r => r.Path == "/wmts");
        Assert.Contains("REQUEST=GetTile", upstream.Query);
        Assert.Contains("TILEMATRIX=mtx-b", upstream.Query);
        Assert.Contains("TILECOL=2", upstream.Query);
        Assert.Contains("TILEROW=0", upstream.Query);

        var before = fixture.Upstream.Requests.Count;
        var outsideRow = await viewer.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{active.Id}/r/{active.PublishedRevision}/tiles/1/2/1");
        var outsideCol = await viewer.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{active.Id}/r/{active.PublishedRevision}/tiles/1/0/0");
        Assert.Equal(HttpStatusCode.BadRequest, outsideRow.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, outsideCol.StatusCode);
        Assert.Equal(before, fixture.Upstream.Requests.Count);

        var coarse = await viewer.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{active.Id}/r/{active.PublishedRevision}/tiles/0/2/0");
        Assert.Equal(HttpStatusCode.OK, coarse.StatusCode);
        var coarseRequest = fixture.Upstream.Requests.Last();
        Assert.Contains("TILEMATRIX=mtx-a", coarseRequest.Query);
        Assert.Contains("TILECOL=2", coarseRequest.Query);
        Assert.Contains("TILEROW=0", coarseRequest.Query);
    }

    [Fact]
    public async Task Basemap_T05_PublishRequiresFreshTestAndPreview_AndOldLiveRevisionStaysServing()
    {
        var admin = fixture.NewSession(TestUsers.Admin);
        var viewer = fixture.NewSession(TestUsers.Viewer);
        var active = await CreateAndPublishAsync(admin, XyzBody("png", title: "BM-T05 Live", allowCache: false));
        var liveRev = active.PublishedRevision!.Value;
        var liveTile = await viewer.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{active.Id}/r/{liveRev}/tiles/1/1/0");
        Assert.Equal(HttpStatusCode.OK, liveTile.StatusCode);

        var failedDraft = await EditDraftAsync(admin, active.Id, active.ETag, XyzBody("html", title: "BM-T05 Failed", allowCache: false));
        var failedTest = await admin.SendRawAsync(HttpMethod.Post, $"/api/webgis/v1/admin/basemaps/{active.Id}/test", new { revision = failedDraft.Revision }, headers: IfMatch(failedDraft.ETag));
        Assert.Equal(HttpStatusCode.OK, failedTest.StatusCode);
        var failedResult = await JsonAsync<BasemapTestResult>(failedTest);
        Assert.False(failedResult.Passed);
        Assert.Equal("upstream_invalid_content_type", failedResult.Code);
        var failedEtag = ETagOf(failedTest);
        var rejectedPublish = await admin.SendRawAsync(HttpMethod.Post, $"/api/webgis/v1/admin/basemaps/{active.Id}/publish", new { revision = failedDraft.Revision }, headers: IfMatch(failedEtag));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rejectedPublish.StatusCode);
        using (var problem = JsonDocument.Parse(await rejectedPublish.Content.ReadAsStringAsync()))
            Assert.Equal("basemap_test_failed", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, (await viewer.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{active.Id}/r/{liveRev}/tiles/1/1/0")).StatusCode);

        var goodDraft = await EditDraftAsync(admin, active.Id, failedEtag, XyzBody("png", title: "BM-T05 Candidate", allowCache: false));
        var goodTest = await admin.SendRawAsync(HttpMethod.Post, $"/api/webgis/v1/admin/basemaps/{active.Id}/test", new { revision = goodDraft.Revision }, headers: IfMatch(goodDraft.ETag));
        var goodResult = await JsonAsync<BasemapTestResult>(goodTest);
        Assert.True(goodResult.Passed, $"{goodResult.Code}: {goodResult.Detail}");
        var testedEtag = ETagOf(goodTest);
        var noPreview = await admin.SendRawAsync(HttpMethod.Post, $"/api/webgis/v1/admin/basemaps/{active.Id}/publish", new { revision = goodDraft.Revision }, headers: IfMatch(testedEtag));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noPreview.StatusCode);
        using (var problem = JsonDocument.Parse(await noPreview.Content.ReadAsStringAsync()))
            Assert.Equal("basemap_preview_not_confirmed", problem.RootElement.GetProperty("code").GetString());

        var preview = await admin.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/admin/basemaps/{active.Id}/preview/{goodDraft.Revision}/1/1/0");
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var receipt = preview.Headers.GetValues("X-Basemap-Preview-Receipt").Single();
        var otherManager = fixture.NewSession(TestUsers.Manager2);
        var wrongManagerConfirm = await otherManager.SendRawAsync(HttpMethod.Post, $"/api/webgis/v1/admin/basemaps/{active.Id}/confirm-preview",
            new { revision = goodDraft.Revision, previewReceipt = receipt }, headers: IfMatch(testedEtag));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrongManagerConfirm.StatusCode);
        var tamperedConfirm = await admin.SendRawAsync(HttpMethod.Post, $"/api/webgis/v1/admin/basemaps/{active.Id}/confirm-preview",
            new { revision = goodDraft.Revision, previewReceipt = receipt + "x" }, headers: IfMatch(testedEtag));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tamperedConfirm.StatusCode);
        var confirm = await admin.SendRawAsync(HttpMethod.Post, $"/api/webgis/v1/admin/basemaps/{active.Id}/confirm-preview",
            new { revision = goodDraft.Revision, previewReceipt = receipt }, headers: IfMatch(testedEtag));
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        var confirmedEtag = ETagOf(confirm);

        var changed = await EditDraftAsync(admin, active.Id, confirmedEtag, XyzBody("png", title: "BM-T05 Changed After Confirm", allowCache: false));
        var resetPublish = await admin.SendRawAsync(HttpMethod.Post, $"/api/webgis/v1/admin/basemaps/{active.Id}/publish", new { revision = changed.Revision }, headers: IfMatch(changed.ETag));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resetPublish.StatusCode);
        using (var problem = JsonDocument.Parse(await resetPublish.Content.ReadAsStringAsync()))
            Assert.Equal("basemap_test_required", problem.RootElement.GetProperty("code").GetString());
        var stillLive = await GetDetailAsync(admin, active.Id);
        Assert.Equal("active", stillLive.State);
        Assert.Equal(liveRev, stillLive.PublishedRevision);
        Assert.Equal(HttpStatusCode.OK, (await viewer.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{active.Id}/r/{liveRev}/tiles/1/1/0")).StatusCode);

        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WebGisDbContext>();
        var audits = await db.BasemapAudits.AsNoTracking().Where(a => a.SourceId == active.Id).ToListAsync();
        Assert.Contains(audits, a => a.Operation == "publish" && a.Result == "success" && a.Revision == liveRev);
        Assert.Contains(audits, a => a.Operation == "publish" && a.Result == "failure");
        Assert.Contains(audits, a => a.Operation == "test" && a.Result == "success");
        Assert.All(audits, a => Assert.False(string.IsNullOrWhiteSpace(a.CorrelationId)));
        Assert.DoesNotContain(audits, a => (a.Detail ?? "").Contains("test-basemap-preview-signing-key"));
    }

    [Fact]
    public async Task Basemap_T06_IfMatch_PreventsConcurrentAdminOverwrite_AndOnlyOneLiveRevisionExists()
    {
        var admin = fixture.NewSession(TestUsers.Admin);
        var manager2 = fixture.NewSession(TestUsers.Manager2);
        var draft = await CreateDraftAsync(admin, XyzBody("png", title: "BM-T06 Base", allowCache: false));
        var firstAdmin = await admin.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/admin/basemaps/{draft.Id}");
        var secondAdmin = await manager2.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/admin/basemaps/{draft.Id}");
        Assert.Equal(ETagOf(firstAdmin), ETagOf(secondAdmin));

        var updated = await EditDraftAsync(admin, draft.Id, ETagOf(firstAdmin), XyzBody("png", title: "BM-T06 Admin One", allowCache: false));
        var conflict = await manager2.SendRawAsync(HttpMethod.Put, $"/api/webgis/v1/admin/basemaps/{draft.Id}/draft",
            XyzBody("png", title: "BM-T06 Admin Two", allowCache: false), headers: IfMatch(ETagOf(secondAdmin)));
        Assert.Equal(HttpStatusCode.PreconditionFailed, conflict.StatusCode);
        using (var problem = JsonDocument.Parse(await conflict.Content.ReadAsStringAsync()))
            Assert.Equal("etag_mismatch", problem.RootElement.GetProperty("code").GetString());

        var (published, publishEtag) = await PublishDraftAsync(admin, draft.Id, updated.Revision, updated.ETag, 1, 1, 0);
        var stalePublish = await manager2.SendRawAsync(HttpMethod.Post, $"/api/webgis/v1/admin/basemaps/{draft.Id}/publish",
            new { revision = updated.Revision }, headers: IfMatch(ETagOf(secondAdmin)));
        Assert.Equal(HttpStatusCode.PreconditionFailed, stalePublish.StatusCode);
        var detail = await GetDetailAsync(admin, draft.Id);
        Assert.Equal("active", detail.State);
        Assert.Equal(updated.Revision, detail.PublishedRevision);
        Assert.Equal(publishEtag, detail.ETag);
        Assert.Null(detail.Draft);
        var viewer = fixture.NewSession(TestUsers.Viewer);
        Assert.Equal(HttpStatusCode.OK, (await viewer.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{draft.Id}/r/{detail.PublishedRevision}/tiles/1/1/0")).StatusCode);
    }

    [Fact]
    public async Task Basemap_T07_CacheHit_NeverBypassesSessionPermissionOrDisable()
    {
        var admin = fixture.NewSession(TestUsers.Admin);
        var active = await CreateAndPublishAsync(admin, XyzBody("png", title: "BM-T07 Cache", allowCache: true));
        var rev = active.PublishedRevision!.Value;
        var url = $"/api/webgis/v1/basemaps/{active.Id}/r/{rev}/tiles/1/1/0";
        fixture.Upstream.ResetLog();

        var sessionUser = fixture.NewSession(TestUsers.BasemapSession);
        Assert.Equal(HttpStatusCode.OK, (await sessionUser.SendRawAsync(HttpMethod.Get, url)).StatusCode);
        Assert.Equal(1, fixture.Upstream.Count("/xyz/tiles/1/1/0.png"));
        var cached = await sessionUser.SendRawAsync(HttpMethod.Get, url);
        Assert.Equal(HttpStatusCode.OK, cached.StatusCode);
        Assert.Equal(1, fixture.Upstream.Count("/xyz/tiles/1/1/0.png"));

        await RevokeSessionAsync(TestUsers.BasemapSession.Sid);
        var deniedSession = await sessionUser.SendRawAsync(HttpMethod.Get, url);
        Assert.Equal(HttpStatusCode.Unauthorized, deniedSession.StatusCode);
        Assert.False(IsImage(deniedSession));
        Assert.Equal(1, fixture.Upstream.Count("/xyz/tiles/1/1/0.png"));

        var permissionUser = fixture.NewSession(TestUsers.BasemapPerm);
        Assert.Equal(HttpStatusCode.OK, (await permissionUser.SendRawAsync(HttpMethod.Get, url)).StatusCode);
        FakeUamsGatewayClient.Deny("basemap-perm-token", "WebGIS.Map.View");
        try
        {
            var forbidden = await permissionUser.SendRawAsync(HttpMethod.Get, url);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            Assert.False(IsImage(forbidden));
        }
        finally { FakeUamsGatewayClient.Allow("basemap-perm-token", "WebGIS.Map.View"); }
        Assert.Equal(HttpStatusCode.OK, (await permissionUser.SendRawAsync(HttpMethod.Get, url)).StatusCode);
        Assert.Equal(1, fixture.Upstream.Count("/xyz/tiles/1/1/0.png"));

        var viewer = fixture.NewSession(TestUsers.Viewer);
        Assert.Equal(HttpStatusCode.OK, (await viewer.SendRawAsync(HttpMethod.Get, url)).StatusCode);
        var fresh = await GetDetailAsync(admin, active.Id);
        var disable = await admin.SendRawAsync(HttpMethod.Post, $"/api/webgis/v1/admin/basemaps/{active.Id}/disable", headers: IfMatch(fresh.ETag));
        Assert.Equal(HttpStatusCode.OK, disable.StatusCode);
        var afterDisable = await viewer.SendRawAsync(HttpMethod.Get, url);
        Assert.Equal(HttpStatusCode.NotFound, afterDisable.StatusCode);
        Assert.False(IsImage(afterDisable));
        Assert.Equal(1, fixture.Upstream.Count("/xyz/tiles/1/1/0.png"));
        var catalog = await viewer.GetJsonAsync("/api/webgis/v1/basemaps");
        Assert.DoesNotContain(catalog.Json.GetProperty("items").EnumerateArray(), item => item.GetProperty("id").GetGuid() == active.Id);

        var metrics = await admin.GetJsonAsync("/api/webgis/v1/admin/basemaps/metrics");
        Assert.Equal(HttpStatusCode.OK, metrics.StatusCode);
        Assert.True(metrics.Json.GetProperty("totalRequests").GetInt64() > 0);
        Assert.True(metrics.Json.GetProperty("hits").GetInt64() > 0);
        Assert.True(metrics.Json.GetProperty("hitRatio").GetDouble() > 0);
        Assert.True(metrics.Json.TryGetProperty("p95ColdMs", out _));
        Assert.True(metrics.Json.TryGetProperty("p95WarmMs", out _));
        Assert.True(metrics.Json.TryGetProperty("sourceErrors", out _));
        Assert.True(metrics.Json.TryGetProperty("queueRejected", out _));
    }

    [Fact]
    public async Task Basemap_T08_SourceHtmlAndTimeoutAreNonBlocking_AndRecoverWithoutRestart()
    {
        var admin = fixture.NewSession(TestUsers.Admin);
        var viewer = fixture.NewSession(TestUsers.Viewer);
        var active = await CreateAndPublishAsync(admin, XyzBody("toggle", title: "BM-T08 Runtime", allowCache: false));
        var rev = active.PublishedRevision!.Value;
        fixture.Upstream.ResetLog();
        Assert.Equal(HttpStatusCode.OK, (await viewer.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{active.Id}/r/{rev}/tiles/1/1/0")).StatusCode);

        fixture.Upstream.ToggleMode = "html";
        var html = await viewer.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{active.Id}/r/{rev}/tiles/1/0/0");
        Assert.Equal(HttpStatusCode.BadGateway, html.StatusCode);
        Assert.False(IsImage(html));
        using (var problem = JsonDocument.Parse(await html.Content.ReadAsStringAsync()))
            Assert.Equal("upstream_invalid_content_type", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, (await viewer.SendRawAsync(HttpMethod.Get, "/api/v1/features")).StatusCode);
        using (var rawClient = fixture.Factory.CreateClient())
            Assert.Equal(HttpStatusCode.OK, (await rawClient.GetAsync("/health/live")).StatusCode);

        fixture.Upstream.ToggleMode = "slow";
        var timedOut = await viewer.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{active.Id}/r/{rev}/tiles/1/1/1");
        Assert.Equal(HttpStatusCode.GatewayTimeout, timedOut.StatusCode);
        Assert.False(IsImage(timedOut));
        using (var problem = JsonDocument.Parse(await timedOut.Content.ReadAsStringAsync()))
            Assert.Equal("upstream_timeout", problem.RootElement.GetProperty("code").GetString());

        fixture.Upstream.ToggleMode = "ok";
        var recovered = await viewer.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{active.Id}/r/{rev}/tiles/1/1/1");
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
        Assert.True(IsImage(recovered));
        Assert.Equal(HttpStatusCode.OK, (await viewer.SendRawAsync(HttpMethod.Get, "/api/v1/features")).StatusCode);
    }

    [Fact]
    public async Task Basemap_T09_Profiles_PreserveBasemapIdAndOtherKeys_OnSaveCopyAndReopen()
    {
        var user = fixture.NewSession(TestUsers.BasemapPerm);
        var mark = Guid.NewGuid().ToString("N");
        var created = await user.PostJsonAsync("/api/v1/profiles", new { name = $"BM-T09 {mark}", description = "آزمون پروفایل نقشه پایه" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var profileId = created.Json.GetProperty("id").GetGuid();

        var content = new
        {
            version = 1, center = new[] { 51.4, 35.7 }, zoom = 8, basemapId = BasemapFixtureSeeder.FixtureSourceId,
            customKey = new { keep = "بله" }, labels = new Dictionary<string, bool> { ["towers"] = true }, layerIds = Array.Empty<Guid>()
        };
        var saved = await user.PutJsonAsync($"/api/v1/profiles/{profileId}/content", new { content });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(BasemapFixtureSeeder.FixtureSourceId, saved.Json.GetProperty("content").GetProperty("basemapId").GetGuid());
        Assert.Equal("بله", saved.Json.GetProperty("content").GetProperty("customKey").GetProperty("keep").GetString());

        var copy = await user.PostJsonAsync($"/api/v1/profiles/{profileId}/copy", new { name = $"BM-T09 Copy {mark}" });
        Assert.Equal(HttpStatusCode.Created, copy.StatusCode);
        var copyContent = copy.Json.GetProperty("content");
        Assert.Equal(BasemapFixtureSeeder.FixtureSourceId, copyContent.GetProperty("basemapId").GetGuid());
        Assert.Equal("بله", copyContent.GetProperty("customKey").GetProperty("keep").GetString());
        Assert.True(copyContent.GetProperty("labels").GetProperty("towers").GetBoolean());
        var copyId = copy.Json.GetProperty("id").GetGuid();
        var reopened = await user.GetJsonAsync($"/api/v1/profiles/{copyId}");
        Assert.Equal(BasemapFixtureSeeder.FixtureSourceId, reopened.Json.GetProperty("content").GetProperty("basemapId").GetGuid());
        Assert.Equal("بله", reopened.Json.GetProperty("content").GetProperty("customKey").GetProperty("keep").GetString());

        var explicitNull = await user.PutJsonAsync($"/api/v1/profiles/{profileId}/content", new { content = new { version = 1, basemapId = (string?)null, customKey = new { keep = "null" } } });
        Assert.Equal(HttpStatusCode.OK, explicitNull.StatusCode);
        Assert.Equal(JsonValueKind.Null, explicitNull.Json.GetProperty("content").GetProperty("basemapId").ValueKind);
        Assert.Equal(JsonValueKind.Null, (await user.GetJsonAsync($"/api/v1/profiles/{profileId}")).Json.GetProperty("content").GetProperty("basemapId").ValueKind);
        var nullCopy = await user.PostJsonAsync($"/api/v1/profiles/{profileId}/copy", new { name = $"BM-T09 NullCopy {mark}" });
        Assert.Equal(JsonValueKind.Null, nullCopy.Json.GetProperty("content").GetProperty("basemapId").ValueKind);

        var missing = await user.PutJsonAsync($"/api/v1/profiles/{profileId}/content", new { content = new { version = 1, center = new[] { 51.0, 35.0 } } });
        Assert.Equal(HttpStatusCode.OK, missing.StatusCode);
        Assert.False(missing.Json.GetProperty("content").TryGetProperty("basemapId", out _));
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PutJsonAsync($"/api/v1/profiles/{profileId}/content", new { content = new { basemapId = 123 } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PutJsonAsync($"/api/v1/profiles/{profileId}/content", new { content = new { basemapId = "not-a-uuid" } })).StatusCode);

        var system = (await user.GetJsonAsync("/api/v1/profiles")).Json.GetProperty("items").EnumerateArray().First(p => p.GetProperty("isSystem").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PutJsonAsync($"/api/v1/profiles/{system.GetProperty("id").GetGuid()}/content", new { content = new { hacked = true } })).StatusCode);
    }

    [Fact]
    public async Task Basemap_T10_RedirectInvalidXmlAndOversizedImageAreRejected_WithoutSecretLeak()
    {
        var admin = fixture.NewSession(TestUsers.Admin);
        var badCapabilities = await admin.SendRawAsync(HttpMethod.Post, "/api/webgis/v1/admin/basemaps/discover", new { connectionKey = "bad-wmts" });
        Assert.Equal(HttpStatusCode.BadGateway, badCapabilities.StatusCode);
        var badCapabilitiesRaw = await badCapabilities.Content.ReadAsStringAsync();
        using (var problem = JsonDocument.Parse(badCapabilitiesRaw))
            Assert.Equal("capabilities_invalid", problem.RootElement.GetProperty("code").GetString());
        Assert.DoesNotContain("<Capabilities", badCapabilitiesRaw);
        Assert.DoesNotContain(fixture.Upstream.BaseUrl, badCapabilitiesRaw);

        var redirectDraft = await CreateDraftAsync(admin, XyzBody("redirect", title: "BM-T10 Redirect", allowCache: false));
        var redirectTest = await admin.SendRawAsync(HttpMethod.Post, $"/api/webgis/v1/admin/basemaps/{redirectDraft.Id}/test", new { revision = redirectDraft.Revision }, headers: IfMatch(redirectDraft.ETag));
        Assert.Equal(HttpStatusCode.OK, redirectTest.StatusCode);
        var redirectResult = await JsonAsync<BasemapTestResult>(redirectTest);
        Assert.False(redirectResult.Passed);
        Assert.Equal("upstream_invalid_status", redirectResult.Code);
        Assert.Equal(0, fixture.Upstream.RedirectTargetHits);

        var oversizedDraft = await CreateDraftAsync(admin, XyzBody("oversized", title: "BM-T10 Oversized", allowCache: false));
        var oversizedTest = await admin.SendRawAsync(HttpMethod.Post, $"/api/webgis/v1/admin/basemaps/{oversizedDraft.Id}/test", new { revision = oversizedDraft.Revision }, headers: IfMatch(oversizedDraft.ETag));
        Assert.Equal(HttpStatusCode.OK, oversizedTest.StatusCode);
        var oversizedResult = await JsonAsync<BasemapTestResult>(oversizedTest);
        Assert.False(oversizedResult.Passed);
        Assert.Equal("upstream_too_large", oversizedResult.Code);
        var raw = await oversizedTest.Content.ReadAsStringAsync();
        Assert.DoesNotContain(BasemapSyntheticUpstream.FixtureToken, raw);
        Assert.DoesNotContain(fixture.Upstream.BaseUrl, raw);
        Assert.DoesNotContain("test-basemap-preview-signing-key", raw);
    }

    [Fact]
    public async Task Basemap_T11_OutOfExtentTileIsRejectedBeforeUpstream()
    {
        var admin = fixture.NewSession(TestUsers.Admin);
        var extent = new[] { 0d, 0d, 20000000d, 20000000d };
        var active = await CreateAndPublishAsync(admin, XyzBody("png", title: "BM-T11 Extent", allowCache: false, extent: extent), previewLevel: 2, previewX: 2, previewY: 0);
        var rev = active.PublishedRevision!.Value;
        fixture.Upstream.ResetLog();
        var viewer = fixture.NewSession(TestUsers.Viewer);
        var outside = await viewer.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{active.Id}/r/{rev}/tiles/2/0/0");
        Assert.Equal(HttpStatusCode.BadRequest, outside.StatusCode);
        Assert.Equal(0, fixture.Upstream.Requests.Count);
        using (var problem = JsonDocument.Parse(await outside.Content.ReadAsStringAsync()))
            Assert.Equal("tile_out_of_range", problem.RootElement.GetProperty("code").GetString());
        var inside = await viewer.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{active.Id}/r/{rev}/tiles/2/2/0");
        Assert.Equal(HttpStatusCode.OK, inside.StatusCode);
        Assert.Equal(1, fixture.Upstream.Requests.Count);
    }

    [Fact]
    public async Task Basemap_T12_PrintPlan_UsesServerAttribution_AndRequiresExplicitConfirmationOnChangeOrNoPrint()
    {
        var admin = fixture.NewSession(TestUsers.Admin);
        var viewer = fixture.NewSession(TestUsers.Viewer);
        const string attribution = "انتساب چاپ معتبر BM-T12";
        var active = await CreateAndPublishAsync(admin, XyzBody("png", title: "BM-T12 Print", attribution: attribution, allowCache: false, allowPrint: true));
        var rev1 = active.PublishedRevision!.Value;
        var plan = await viewer.SendRawAsync(HttpMethod.Post, "/api/webgis/v1/print/plan",
            new { basemapId = active.Id, basemapRevision = rev1, extent = WorldExtent, crs = "EPSG:3857" });
        Assert.True(plan.StatusCode == HttpStatusCode.OK, $"T12 plan failed: {(int)plan.StatusCode} {await plan.Content.ReadAsStringAsync()}");
        var planRaw = await plan.Content.ReadAsStringAsync();
        Assert.DoesNotContain(fixture.Upstream.BaseUrl, planRaw);
        using (var doc = JsonDocument.Parse(planRaw))
        {
            Assert.Equal(attribution, doc.RootElement.GetProperty("basemap").GetProperty("attribution").GetString());
            Assert.False(doc.RootElement.GetProperty("basemapOmitted").GetBoolean());
        }

        var draft2 = await EditDraftAsync(admin, active.Id, active.ETag, XyzBody("png", title: "BM-T12 Print NoPrint", attribution: "انتساب جدید نباید چاپ شود", allowCache: false, allowPrint: false));
        var (published2, _) = await PublishDraftAsync(admin, active.Id, draft2.Revision, draft2.ETag, 1, 1, 0);
        var rev2 = published2.PublishedRevision!.Value;

        var oldRevision = await viewer.SendRawAsync(HttpMethod.Post, "/api/webgis/v1/print/plan",
            new { basemapId = active.Id, basemapRevision = rev1, extent = WorldExtent, crs = "EPSG:3857" });
        Assert.Equal(HttpStatusCode.Conflict, oldRevision.StatusCode);
        using (var problem = JsonDocument.Parse(await oldRevision.Content.ReadAsStringAsync()))
        {
            Assert.Equal("print_confirmation_required", problem.RootElement.GetProperty("code").GetString());
            Assert.DoesNotContain(attribution, problem.RootElement.GetProperty("detail").GetString() ?? "");
        }
        var oldConfirmed = await viewer.SendRawAsync(HttpMethod.Post, "/api/webgis/v1/print/plan",
            new { basemapId = active.Id, basemapRevision = rev1, extent = WorldExtent, crs = "EPSG:3857", confirmWithoutBasemap = true });
        Assert.Equal(HttpStatusCode.OK, oldConfirmed.StatusCode);
        using (var doc = JsonDocument.Parse(await oldConfirmed.Content.ReadAsStringAsync()))
        {
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("basemap").ValueKind);
            Assert.True(doc.RootElement.GetProperty("basemapOmitted").GetBoolean());
            Assert.DoesNotContain(attribution, doc.RootElement.GetRawText());
        }

        var notPrintable = await viewer.SendRawAsync(HttpMethod.Post, "/api/webgis/v1/print/plan",
            new { basemapId = active.Id, basemapRevision = rev2, extent = WorldExtent, crs = "EPSG:3857" });
        Assert.Equal(HttpStatusCode.Conflict, notPrintable.StatusCode);
        var noBasemap = await viewer.SendRawAsync(HttpMethod.Post, "/api/webgis/v1/print/plan",
            new { basemapId = (Guid?)null, basemapRevision = (long?)null, extent = WorldExtent, crs = "EPSG:3857" });
        Assert.Equal(HttpStatusCode.Conflict, noBasemap.StatusCode);
        using (var problem = JsonDocument.Parse(await noBasemap.Content.ReadAsStringAsync()))
            Assert.Equal("print_without_basemap_requires_confirmation", problem.RootElement.GetProperty("code").GetString());
        var explicitNoBasemap = await viewer.SendRawAsync(HttpMethod.Post, "/api/webgis/v1/print/plan",
            new { basemapId = (Guid?)null, basemapRevision = (long?)null, extent = WorldExtent, crs = "EPSG:3857", confirmWithoutBasemap = true });
        Assert.Equal(HttpStatusCode.OK, explicitNoBasemap.StatusCode);

        FakeUamsGatewayClient.Deny("basemap-perm-token", "WebGIS.Map.Print");
        try
        {
            var noPrintUser = fixture.NewSession(TestUsers.BasemapPerm);
            var forbidden = await noPrintUser.SendRawAsync(HttpMethod.Post, "/api/webgis/v1/print/plan",
                new { basemapId = (Guid?)null, basemapRevision = (long?)null, extent = WorldExtent, crs = "EPSG:3857", confirmWithoutBasemap = true });
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }
        finally { FakeUamsGatewayClient.Allow("basemap-perm-token", "WebGIS.Map.Print"); }
    }

    [Fact]
    public async Task Basemap_T13_OperationalCredential_RefreshesOnce_ForConcurrentRequests_WithoutExtendingUserSession()
    {
        var admin = fixture.NewSession(TestUsers.Admin);
        var viewer = fixture.NewSession(TestUsers.Viewer);
        var active = await CreateAndPublishAsync(admin, XyzBody("png", connectionKey: "operational-fixture", gridKey: "webmercator", title: "BM-T13 Operational", allowCache: false));
        var rev = active.PublishedRevision!.Value;
        await Task.Delay(1250);
        fixture.Upstream.ResetLog();
        await viewer.SendRawAsync(HttpMethod.Get, "/api/v1/me");
        var store = fixture.Factory.Services.GetRequiredService<BffTokenStore>();
        Assert.True(store.TryGet(viewer.User.Sid, out var beforeSession));
        var tokenCallsBefore = fixture.Upstream.TokenCalls;

        var tiles = new[] { (1, 0, 0), (1, 1, 0), (1, 0, 1), (1, 1, 1) };
        var responses = await Task.WhenAll(tiles.Select(async tile =>
        {
            var response = await viewer.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{active.Id}/r/{rev}/tiles/{tile.Item1}/{tile.Item2}/{tile.Item3}");
            var bytes = await response.Content.ReadAsByteArrayAsync();
            return (response, bytes);
        }));
        Assert.Equal(1, fixture.Upstream.TokenCalls - tokenCallsBefore);
        foreach (var (response, bytes) in responses)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(IsImage(response));
            Assert.NotEmpty(bytes);
            Assert.DoesNotContain("tok-", Encoding.UTF8.GetString(bytes));
            Assert.DoesNotContain("tok-", response.Headers.ToString());
            Assert.DoesNotContain("basemap-test-secret", response.Headers.ToString());
        }
        var upstreamTiles = fixture.Upstream.Requests.Where(r => r.Path.StartsWith("/xyz/operational/", StringComparison.Ordinal)).ToList();
        Assert.Equal(4, upstreamTiles.Count);
        Assert.All(upstreamTiles, r => Assert.StartsWith("Bearer tok-", r.Authorization));
        Assert.Single(upstreamTiles.Select(r => r.Authorization).Distinct());
        Assert.True(store.TryGet(viewer.User.Sid, out var afterSession));
        Assert.Equal(beforeSession.AccessToken, afterSession.AccessToken);
        Assert.Equal(beforeSession.ExpiresAtUtc, afterSession.ExpiresAtUtc);
        Assert.Equal(HttpStatusCode.OK, (await viewer.SendRawAsync(HttpMethod.Get, "/api/v1/me")).StatusCode);
        var detail = await GetDetailAsync(admin, active.Id);
        Assert.Equal("operational", detail.LiveRevision!.ServiceKind);
        Assert.DoesNotContain(fixture.Upstream.BaseUrl, (await admin.GetJsonAsync($"/api/webgis/v1/admin/basemaps/{active.Id}")).Json.GetRawText());
    }

    [Fact]
    public async Task Basemap_T14_NewPublishChangesCacheKey_AndOldRevisionReturnsConflictWithoutImage()
    {
        var admin = fixture.NewSession(TestUsers.Admin);
        var viewer = fixture.NewSession(TestUsers.Viewer);
        var active = await CreateAndPublishAsync(admin, XyzBody("png", title: "BM-T14 Revision One", attribution: "انتساب یک", allowCache: true));
        var rev1 = active.PublishedRevision!.Value;
        Assert.Equal(HttpStatusCode.OK, (await viewer.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{active.Id}/r/{rev1}/tiles/1/1/0")).StatusCode);

        var next = await EditDraftAsync(admin, active.Id, active.ETag, XyzBody("png", title: "BM-T14 Revision Two", attribution: "انتساب دو", allowCache: true));
        var (published2, _) = await PublishDraftAsync(admin, active.Id, next.Revision, next.ETag, 1, 1, 0);
        var rev2 = published2.PublishedRevision!.Value;
        Assert.NotEqual(rev1, rev2);

        fixture.Upstream.ResetLog();
        var old = await viewer.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{active.Id}/r/{rev1}/tiles/1/1/0");
        Assert.Equal(HttpStatusCode.Conflict, old.StatusCode);
        Assert.False(IsImage(old));
        using (var problem = JsonDocument.Parse(await old.Content.ReadAsStringAsync()))
            Assert.Equal("basemap_revision_expired", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(0, fixture.Upstream.Requests.Count);

        var fresh = await viewer.SendRawAsync(HttpMethod.Get, $"/api/webgis/v1/basemaps/{active.Id}/r/{rev2}/tiles/1/1/0");
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
        Assert.True(IsImage(fresh));
        Assert.Equal(1, fixture.Upstream.Count("/xyz/tiles/1/1/0.png"));

        var catalog = await viewer.GetJsonAsync("/api/webgis/v1/basemaps");
        var listed = catalog.Json.GetProperty("items").EnumerateArray().Where(item => item.GetProperty("id").GetGuid() == active.Id).ToList();
        Assert.Single(listed);
        Assert.Equal(rev2, listed[0].GetProperty("revision").GetInt64());
        Assert.Equal("انتساب دو", listed[0].GetProperty("attribution").GetString());
    }
}
