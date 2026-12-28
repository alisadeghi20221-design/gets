using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;
using static WebGis.Tests.TestWebGisHelpers;
using WebGis.Host.Modules.Basemap;

namespace WebGis.Tests;

public sealed partial class WebGisApiTests(WebGisApiFixture fixture) : IClassFixture<WebGisApiFixture>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Catalog_Seed_ViewerSeesMapAndFeatures_ButCannotEditOrAdmin()
    {
        var viewer = fixture.NewSession(TestUsers.Viewer);
        var me = await viewer.GetJsonAsync("/api/v1/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal("testviewer", me.Json.GetProperty("username").GetString());
        Assert.True(me.Json.GetProperty("permissions").GetProperty("WebGIS.Map.View").GetBoolean());
        Assert.True(me.Json.GetProperty("permissions").GetProperty("WebGIS.Reports.Run").GetBoolean());
        Assert.False(me.Json.GetProperty("permissions").GetProperty("WebGIS.Equipment.Create").GetBoolean());
        Assert.False(me.Json.GetProperty("permissions").GetProperty("WebGIS.Administration.Layers").GetBoolean());

        var catalog = await viewer.GetJsonAsync("/api/v1/catalog");
        Assert.Equal(HttpStatusCode.OK, catalog.StatusCode);
        var types = catalog.Json.GetProperty("entityTypes").EnumerateArray().ToList();
        Assert.Equal(4, types.Count);
        var tower = types.First(t => t.GetProperty("code").GetString() == "tower");
        Assert.Equal("Point", tower.GetProperty("geometryKind").GetString());
        var fields = tower.GetProperty("schema").GetProperty("fields").EnumerateArray().ToList();
        var material = fields.First(f => f.GetProperty("key").GetString() == "material");
        Assert.Equal(2, material.GetProperty("enumValues").GetArrayLength());
        Assert.Equal(4, catalog.Json.GetProperty("layers").GetArrayLength());
        var transformer = types.First(t => t.GetProperty("code").GetString() == "transformer");
        Assert.Equal("Point", transformer.GetProperty("geometryKind").GetString());
        Assert.Equal(3, transformer.GetProperty("schema").GetProperty("fields").GetArrayLength());
        Assert.Contains(catalog.Json.GetProperty("basemaps").EnumerateArray(), item => item.GetProperty("id").GetGuid() == BasemapFixtureSeeder.FixtureSourceId);
        Assert.Equal(1, catalog.Json.GetProperty("referenceRevision").GetInt64());

        var features = await viewer.GetJsonAsync("/api/v1/features");
        Assert.Equal(HttpStatusCode.OK, features.StatusCode);
        Assert.True(features.Json.GetProperty("features").GetArrayLength() >= 8);
        var towers = features.Json.GetProperty("features").EnumerateArray().Count(f => f.GetProperty("properties").GetProperty("typeCode").GetString() == "tower");
        Assert.True(towers >= 4);
        var t1 = features.Json.GetProperty("features").EnumerateArray().First(f => f.GetProperty("properties").GetProperty("businessCode").GetString() == "T-001");
        Assert.Equal(45.5m, t1.GetProperty("properties").GetProperty("attrs").GetProperty("height_m").GetDecimal());

        var bbox = await viewer.GetJsonAsync("/api/v1/features?bbox=51.345,35.695,51.375,35.715");
        Assert.True(bbox.Json.GetProperty("features").GetArrayLength() >= 1);
        var bboxCodes = bbox.Json.GetProperty("features").EnumerateArray().Select(f => f.GetProperty("properties").GetProperty("businessCode").GetString()).ToList();
        Assert.Contains("S-001", bboxCodes);
        Assert.Contains("T-001", bboxCodes);
        var invalidBbox = await viewer.GetJsonAsync("/api/v1/features?bbox=1,2,3");
        Assert.Equal(HttpStatusCode.BadRequest, invalidBbox.StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostJsonAsync("/api/v1/versions/branches", new { name = "غیرمجاز" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostJsonAsync("/api/v1/features", new { branchId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetJsonAsync("/api/v1/devices")).StatusCode);
    }

    [Fact]
    public async Task Versioning_ValidatesEdits_IsolatesPrivateBranch_AndPostsRevisionAtomically()
    {
        var editor = fixture.NewSession(TestUsers.Editor);
        var manager = fixture.NewSession(TestUsers.Admin);
        var towerId = await editor.TypeIdAsync("tower");

        var branchId = await editor.CreateBranchAsync("نسخه آزمون");
        var featurePath = $"/api/v1/features?branchId={branchId}";
        var before = await editor.GetJsonAsync(featurePath);
        var initialCount = before.Json.GetProperty("features").GetArrayLength();
        var targetRevision = before.Json.GetProperty("referenceRevision").GetInt64();
        Assert.True(initialCount >= 8);

        // invalid geometry / unknown field / out of domain enum / duplicate business code must be rejected at the write boundary.
        var badGeometry = await editor.PostJsonAsync("/api/v1/features", new { branchId, typeId = towerId, businessCode = "T-900", attrs = new { height_m = 30, material = "steel", voltage_kv = 230 }, geometry = Line((51.3, 35.6), (51.4, 35.7)) });
        Assert.Equal(HttpStatusCode.BadRequest, badGeometry.StatusCode);
        var unknownField = await editor.PostJsonAsync("/api/v1/features", new { branchId, typeId = towerId, businessCode = "T-901", attrs = new { height_m = 30, material = "steel", voltage_kv = 230, hacked = "x" }, geometry = Point(51.3, 35.6) });
        Assert.Equal(HttpStatusCode.BadRequest, unknownField.StatusCode);
        Assert.True(unknownField.Json.GetProperty("errors").TryGetProperty("hacked", out _));
        var badEnum = await editor.PostJsonAsync("/api/v1/features", new { branchId, typeId = towerId, businessCode = "T-902", attrs = new { height_m = 30, material = "wood", voltage_kv = 230 }, geometry = Point(51.3, 35.6) });
        Assert.Equal(HttpStatusCode.BadRequest, badEnum.StatusCode);
        var badRange = await editor.PostJsonAsync("/api/v1/features", new { branchId, typeId = towerId, businessCode = "T-903", attrs = new { height_m = 0, material = "steel", voltage_kv = 230 }, geometry = Point(51.3, 35.6) });
        Assert.Equal(HttpStatusCode.BadRequest, badRange.StatusCode);
        var duplicate = await editor.PostJsonAsync("/api/v1/features", new { branchId, typeId = towerId, businessCode = "T-001", attrs = new { height_m = 30, material = "steel", voltage_kv = 230 }, geometry = Point(51.3, 35.6) });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var created = await editor.PostJsonAsync("/api/v1/features", new { branchId, typeId = towerId, businessCode = "T-005", attrs = new { height_m = 38.25m, material = "concrete", voltage_kv = 230 }, geometry = Point(51.42, 35.67) });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var newId = created.Json.GetProperty("id").GetGuid();
        Assert.True(created.Json.GetProperty("properties").GetProperty("isLocal").GetBoolean());

        var t2Id = before.Json.GetProperty("features").EnumerateArray().First(f => f.GetProperty("properties").GetProperty("businessCode").GetString() == "T-002").GetProperty("id").GetGuid();
        var update = await editor.PutJsonAsync($"/api/v1/features/{t2Id}", new { branchId, businessCode = "T-002", attrs = new { height_m = 50.5m, material = "concrete", voltage_kv = 230 }, geometry = Point(51.401, 35.711) });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var tempCreate = await editor.PostJsonAsync("/api/v1/features", new { branchId, typeId = towerId, businessCode = "T-006", attrs = new { height_m = 33m, material = "steel", voltage_kv = 230 }, geometry = Point(51.41, 35.68) });
        Assert.Equal(HttpStatusCode.Created, tempCreate.StatusCode);
        var tempId = tempCreate.Json.GetProperty("id").GetGuid();
        var delete = await editor.DeleteJsonAsync($"/api/v1/features/{tempId}?branchId={branchId}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        var local = await editor.GetJsonAsync(featurePath);
        Assert.Equal(initialCount + 1, local.Json.GetProperty("features").GetArrayLength());
        Assert.Contains(local.Json.GetProperty("features").EnumerateArray(), f => f.GetProperty("properties").GetProperty("businessCode").GetString() == "T-005");
        Assert.DoesNotContain(local.Json.GetProperty("features").EnumerateArray(), f => f.GetProperty("properties").GetProperty("businessCode").GetString() == "T-006");
        // default map is unchanged until post
        var defaultView = await editor.GetJsonAsync("/api/v1/features");
        Assert.Equal(initialCount, defaultView.Json.GetProperty("features").GetArrayLength());
        Assert.DoesNotContain(defaultView.Json.GetProperty("features").EnumerateArray(), f => f.GetProperty("properties").GetProperty("businessCode").GetString() == "T-005");

        // editor lacks Versioning.Post; cannot publish even their own private branch
        var noPost = await editor.PostJsonAsync($"/api/v1/versions/branches/{branchId}/reconcile", new { });
        Assert.Equal(HttpStatusCode.OK, noPost.StatusCode); // reconcile returns a plan
        var planIdForEditor = noPost.Json.GetProperty("planId").GetGuid();
        var deniedPost = await editor.PostJsonAsync($"/api/v1/versions/branches/{branchId}/post", new { planId = planIdForEditor, targetRevision });
        Assert.Equal(HttpStatusCode.Forbidden, deniedPost.StatusCode);

        // A manager's private branch is owned by the manager; use a complete publish flow there.
        var managerBranch = await manager.CreateBranchAsync("نسخه انتشار مدیر");
        var mBefore = await manager.GetJsonAsync($"/api/v1/features?branchId={managerBranch}");
        var managerInitialCount = mBefore.Json.GetProperty("features").GetArrayLength();
        var mT2 = mBefore.Json.GetProperty("features").EnumerateArray().First(f => f.GetProperty("properties").GetProperty("businessCode").GetString() == "T-002").GetProperty("id").GetGuid();
        var mCreate = await manager.PostJsonAsync("/api/v1/features", new { branchId = managerBranch, typeId = towerId, businessCode = "T-005", attrs = new { height_m = 38.25m, material = "concrete", voltage_kv = 230 }, geometry = Point(51.42, 35.67) });
        Assert.Equal(HttpStatusCode.Created, mCreate.StatusCode);
        var mTempCreate = await manager.PostJsonAsync("/api/v1/features", new { branchId = managerBranch, typeId = towerId, businessCode = "T-006", attrs = new { height_m = 33m, material = "steel", voltage_kv = 230 }, geometry = Point(51.41, 35.68) });
        Assert.Equal(HttpStatusCode.Created, mTempCreate.StatusCode);
        var mTempId = mTempCreate.Json.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await manager.PutJsonAsync($"/api/v1/features/{mT2}", new { branchId = managerBranch, businessCode = "T-002", attrs = new { height_m = 50.5m, material = "concrete", voltage_kv = 230 }, geometry = Point(51.401, 35.711) })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.DeleteJsonAsync($"/api/v1/features/{mTempId}?branchId={managerBranch}")).StatusCode);
        var reconcile = await manager.PostJsonAsync($"/api/v1/versions/branches/{managerBranch}/reconcile", new { });
        Assert.Equal(HttpStatusCode.OK, reconcile.StatusCode);
        Assert.Empty(reconcile.Json.GetProperty("conflicts").EnumerateArray());
        var planId = reconcile.Json.GetProperty("planId").GetGuid();
        var post = await manager.PostJsonAsync($"/api/v1/versions/branches/{managerBranch}/post", new { planId, targetRevision });
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        Assert.Equal(targetRevision + 1, post.Json.GetProperty("revision").GetInt64());
        Assert.Contains("towers", post.Json.GetProperty("affectedLayers").EnumerateArray().Select(x => x.GetString()));
        var after = await manager.GetJsonAsync("/api/v1/features");
        Assert.Equal(targetRevision + 1, after.Json.GetProperty("referenceRevision").GetInt64());
        Assert.Equal(managerInitialCount + 1, after.Json.GetProperty("features").GetArrayLength());
        var t2 = after.Json.GetProperty("features").EnumerateArray().First(f => f.GetProperty("properties").GetProperty("businessCode").GetString() == "T-002");
        Assert.Equal(50.5m, t2.GetProperty("properties").GetProperty("attrs").GetProperty("height_m").GetDecimal());
        Assert.Equal(targetRevision + 1, t2.GetProperty("properties").GetProperty("revision").GetInt64());
        Assert.DoesNotContain(after.Json.GetProperty("features").EnumerateArray(), f => f.GetProperty("properties").GetProperty("businessCode").GetString() == "T-006");
        Assert.Contains(after.Json.GetProperty("features").EnumerateArray(), f => f.GetProperty("properties").GetProperty("businessCode").GetString() == "T-005");
        // old plan cannot be replayed
        var replay = await manager.PostJsonAsync($"/api/v1/versions/branches/{managerBranch}/post", new { planId, targetRevision });
        Assert.Equal(HttpStatusCode.Conflict, replay.StatusCode);
        var reference = await manager.GetJsonAsync("/api/v1/versions/reference");
        Assert.Equal(targetRevision + 1, reference.Json.GetProperty("currentRevision").GetInt64());
        Assert.NotEmpty(reference.Json.GetProperty("recentChanges").EnumerateArray());
    }

    [Fact]
    public async Task Reconcile_DetectsThreeWayConflict_AndRespectsLocalChoice()
    {
        var manager = fixture.NewSession(TestUsers.Admin);
        var towerId = await manager.TypeIdAsync("tower");
        var before = await manager.GetJsonAsync("/api/v1/features");
        var t3Id = before.Json.GetProperty("features").EnumerateArray().First(f => f.GetProperty("properties").GetProperty("businessCode").GetString() == "T-003").GetProperty("id").GetGuid();
        var targetRevision = before.Json.GetProperty("referenceRevision").GetInt64();
        var localBranch = await manager.CreateBranchAsync("تعارض محلی");
        var remoteBranch = await manager.CreateBranchAsync("تغییر همزمان مرجع");
        var attrsLocal = new { height_m = 60m, material = "steel", voltage_kv = 230 };
        var attrsRemote = new { height_m = 70m, material = "steel", voltage_kv = 230 };
        var localEdit = await manager.PutJsonAsync($"/api/v1/features/{t3Id}", new { branchId = localBranch, businessCode = "T-003", attrs = attrsLocal, geometry = Point(51.45, 35.72) });
        Assert.Equal(HttpStatusCode.OK, localEdit.StatusCode);
        var remoteEdit = await manager.PutJsonAsync($"/api/v1/features/{t3Id}", new { branchId = remoteBranch, businessCode = "T-003", attrs = attrsRemote, geometry = Point(51.451, 35.721) });
        Assert.Equal(HttpStatusCode.OK, remoteEdit.StatusCode);
        var remoteReconcile = await manager.PostJsonAsync($"/api/v1/versions/branches/{remoteBranch}/reconcile", new { });
        var remotePost = await manager.PostJsonAsync($"/api/v1/versions/branches/{remoteBranch}/post", new { planId = remoteReconcile.Json.GetProperty("planId").GetGuid(), targetRevision });
        Assert.Equal(HttpStatusCode.OK, remotePost.StatusCode);
        var newRevision = remotePost.Json.GetProperty("revision").GetInt64();

        var reconcile = await manager.PostJsonAsync($"/api/v1/versions/branches/{localBranch}/reconcile", new { });
        Assert.Equal(HttpStatusCode.OK, reconcile.StatusCode);
        Assert.Equal(newRevision, reconcile.Json.GetProperty("targetRevision").GetInt64());
        Assert.Equal(JsonValueKind.Null, reconcile.Json.GetProperty("planId").ValueKind);
        var conflict = Assert.Single(reconcile.Json.GetProperty("conflicts").EnumerateArray());
        Assert.Equal(t3Id.ToString(), conflict.GetProperty("objectId").GetString());
        Assert.Equal(70m, conflict.GetProperty("remote").GetProperty("attrs").GetProperty("height_m").GetDecimal());
        Assert.Equal(60m, conflict.GetProperty("local").GetProperty("attrs").GetProperty("height_m").GetDecimal());

        var resolve = await manager.PostJsonAsync($"/api/v1/versions/branches/{localBranch}/resolve", new
        {
            targetRevision = newRevision,
            resolutions = new[] { new { objectId = t3Id, choice = "local" } }
        });
        Assert.Equal(HttpStatusCode.OK, resolve.StatusCode);
        var planId = resolve.Json.GetProperty("planId").GetGuid();
        var post = await manager.PostJsonAsync($"/api/v1/versions/branches/{localBranch}/post", new { planId, targetRevision = newRevision });
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        var after = await manager.GetJsonAsync("/api/v1/features");
        var t3 = after.Json.GetProperty("features").EnumerateArray().First(f => f.GetProperty("properties").GetProperty("businessCode").GetString() == "T-003");
        Assert.Equal(60m, t3.GetProperty("properties").GetProperty("attrs").GetProperty("height_m").GetDecimal());
    }

    [Fact]
    public async Task Profiles_SystemCopy_DefaultExclusivity_ContentAndOwnership()
    {
        var viewer = fixture.NewSession(TestUsers.Viewer);
        var manager = fixture.NewSession(TestUsers.Admin);
        var list = await viewer.GetJsonAsync("/api/v1/profiles");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var system = Assert.Single(list.Json.GetProperty("items").EnumerateArray(), p => p.GetProperty("isSystem").GetBoolean());
        var systemId = system.GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutJsonAsync($"/api/v1/profiles/{systemId}/content", new { content = new { hacked = true } })).StatusCode);
        var copy = await viewer.PostJsonAsync("/api/v1/profiles/copy-system", new { makeDefault = true });
        Assert.Equal(HttpStatusCode.Created, copy.StatusCode);
        Assert.Equal("ذخیره شده از پروفایل سیستم", copy.Json.GetProperty("name").GetString());
        Assert.True(copy.Json.GetProperty("isDefault").GetBoolean());
        Assert.False(copy.Json.GetProperty("isSystem").GetBoolean());
        var copyId = copy.Json.GetProperty("id").GetGuid();

        var create = await viewer.PostJsonAsync("/api/v1/profiles", new { name = "پروفایل دوم", description = "آزمون" });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var secondId = create.Json.GetProperty("id").GetGuid();
        var makeSecondDefault = await viewer.PutJsonAsync($"/api/v1/profiles/{secondId}", new { name = "پروفایل دوم", description = "آزمون", isDefault = true });
        Assert.Equal(HttpStatusCode.OK, makeSecondDefault.StatusCode);
        var afterDefault = await viewer.GetJsonAsync("/api/v1/profiles");
        Assert.False(afterDefault.Json.GetProperty("items").EnumerateArray().First(p => p.GetProperty("id").GetGuid() == copyId).GetProperty("isDefault").GetBoolean());
        Assert.True(afterDefault.Json.GetProperty("items").EnumerateArray().First(p => p.GetProperty("id").GetGuid() == secondId).GetProperty("isDefault").GetBoolean());

        var content = new { version = 1, extent = new[] { 51.3, 35.6, 51.5, 35.8 }, basemapId = Guid.NewGuid(), layerIds = Array.Empty<Guid>() };
        var updatedContent = await viewer.PutJsonAsync($"/api/v1/profiles/{copyId}/content", new { content });
        Assert.Equal(HttpStatusCode.OK, updatedContent.StatusCode);
        Assert.Equal(2, updatedContent.Json.GetProperty("version").GetInt64());
        var copyForEdit = await viewer.PostJsonAsync($"/api/v1/profiles/{copyId}/copy", new { name = "کپی شخصی دوم" });
        Assert.Equal(HttpStatusCode.Created, copyForEdit.StatusCode);
        Assert.Equal("کپی شخصی دوم", copyForEdit.Json.GetProperty("name").GetString());

    }

    [Fact]
    public async Task Profiles_DeleteOwn_ForbidsSystem_AndPermissionsForSystemContent()
    {
        var viewer = fixture.NewSession(TestUsers.Viewer);
        var manager = fixture.NewSession(TestUsers.Admin);
        var list = await viewer.GetJsonAsync("/api/v1/profiles");
        var systemId = list.Json.GetProperty("items").EnumerateArray().First(p => p.GetProperty("isSystem").GetBoolean()).GetProperty("id").GetGuid();
        var created = await viewer.PostJsonAsync("/api/v1/profiles", new { name = "برای حذف" });
        var ownId = created.Json.GetProperty("id").GetGuid();
        var deleteOwn = await viewer.DeleteJsonAsync("/api/v1/profiles"); // no body -> 400; explicit body below
        Assert.Equal(HttpStatusCode.BadRequest, deleteOwn.StatusCode);
        var deleteOwnBody = await viewer.SendAsync(HttpMethod.Delete, "/api/v1/profiles", new { ids = new[] { ownId } });
        Assert.Equal(HttpStatusCode.NoContent, deleteOwnBody.StatusCode);
        var deleteSystem = await viewer.SendAsync(HttpMethod.Delete, "/api/v1/profiles", new { ids = new[] { systemId } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, deleteSystem.StatusCode);
        var managerContent = await manager.PutJsonAsync($"/api/v1/profiles/{systemId}/content", new { content = new { version = 1, labels = new Dictionary<string, bool>() } });
        Assert.Equal(HttpStatusCode.OK, managerContent.StatusCode);
        Assert.True(managerContent.Json.GetProperty("isSystem").GetBoolean());
    }

    [Fact]
    public async Task Reports_Dashboards_DisplayLink_NoStore_AndAdminCatalog()
    {
        var viewer = fixture.NewSession(TestUsers.Viewer);
        var manager = fixture.NewSession(TestUsers.Admin);
        var reports = await viewer.GetJsonAsync("/api/v1/reports");
        Assert.Equal(HttpStatusCode.OK, reports.StatusCode);
        Assert.Contains(reports.Json.GetProperty("items").EnumerateArray(), r => r.GetProperty("code").GetString() == "overall");
        var overall = await viewer.PostJsonAsync("/api/v1/reports/overall/execute", new { parameters = new { } });
        Assert.Equal(HttpStatusCode.OK, overall.StatusCode);
        Assert.True(overall.Json.GetProperty("rows").EnumerateArray().Any(r => r.GetProperty("operator").GetString() == "تعداد تجهیزات" && r.GetProperty("layerName").GetString() == "دکل انتقال" && r.GetProperty("value").GetInt32() >= 4));
        var layer = await viewer.PostJsonAsync("/api/v1/reports/layer/execute", new { parameters = new { entityTypeCode = "tower", fieldKey = "voltage_kv" } });
        Assert.Equal(HttpStatusCode.OK, layer.StatusCode);
        Assert.Contains(layer.Json.GetProperty("rows").EnumerateArray(), r => r.GetProperty("value").GetString() == "230" && r.GetProperty("count").GetInt32() >= 4);
        Assert.Equal(HttpStatusCode.BadRequest, (await viewer.PostJsonAsync("/api/v1/reports/layer/execute", new { parameters = new { entityTypeCode = "tower" } })).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostJsonAsync("/api/v1/admin/dashboard-categories", new { key = "x", title = "x" })).StatusCode);
        var category = await manager.PostJsonAsync("/api/v1/admin/dashboard-categories", new { key = "overview", title = "مرور کلی", sortOrder = 1, isActive = true });
        Assert.Equal(HttpStatusCode.Created, category.StatusCode);
        var categoryId = category.Json.GetProperty("id").GetGuid();
        var dupCategory = await manager.PostJsonAsync("/api/v1/admin/dashboard-categories", new { key = "overview", title = "تکراری" });
        Assert.Equal(HttpStatusCode.Conflict, dupCategory.StatusCode);
        var dashboard = await manager.PostJsonAsync("/api/v1/admin/dashboards", new
        {
            categoryId, key = "load-overview", title = "نمای بار شبکه", description = "آزمون", biDashboardId = "101", sortOrder = 1, isActive = true,
            showManualDateFilter = true, refreshSeconds = 60
        });
        Assert.Equal(HttpStatusCode.Created, dashboard.StatusCode);
        var catalogs = await viewer.GetJsonAsync("/api/v1/dashboards");
        Assert.Equal(HttpStatusCode.OK, catalogs.StatusCode);
        var cats = catalogs.Json.GetProperty("categories").EnumerateArray().ToList();
        Assert.Contains(cats, c => c.GetProperty("key").GetString() == "overview" && c.GetProperty("dashboards").EnumerateArray().Any(d => d.GetProperty("key").GetString() == "load-overview"));

        var link = await viewer.PostJsonAsync("/api/v1/dashboards/load-overview/display-link", new { });
        Assert.Equal(HttpStatusCode.OK, link.StatusCode);
        var url = link.Json.GetProperty("url").GetString()!;
        Assert.StartsWith("/api/v1/dashboards/embed?token=", url);
        var raw = fixture.Factory.CreateClient();
        var embedResponse = await raw.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, embedResponse.StatusCode);
        Assert.Contains("no-store", embedResponse.Headers.CacheControl?.ToString() ?? "");
        Assert.Contains("نمای بار شبکه", await embedResponse.Content.ReadAsStringAsync());
        var tampered = await raw.GetAsync(url[..^2] + "xx");
        Assert.Equal(HttpStatusCode.Forbidden, tampered.StatusCode);
    }

    [Fact]
    public async Task Devices_CredentialShownOnce_NotInList_UpdatePreservesSecret_AndDelete()
    {
        var viewer = fixture.NewSession(TestUsers.Viewer);
        var manager = fixture.NewSession(TestUsers.Admin);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetJsonAsync("/api/v1/devices")).StatusCode);
        var created = await manager.PostJsonAsync("/api/v1/devices", new { name = "تبلت میدانی ۱", username = "field01", hardwareId = "HW-001" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = created.Json.GetProperty("device").GetProperty("id").GetGuid();
        var token = created.Json.GetProperty("credentialToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(token));
        var duplicate = await manager.PostJsonAsync("/api/v1/devices", new { name = "تکراری", username = "field02", hardwareId = "HW-001" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var list = await manager.GetJsonAsync("/api/v1/devices");
        var item = Assert.Single(list.Json.GetProperty("items").EnumerateArray());
        Assert.Equal("HW-001", item.GetProperty("hardwareId").GetString());
        Assert.False(item.TryGetProperty("credentialToken", out _));
        Assert.False(item.TryGetProperty("credentialHash", out _));
        var lookup = await manager.GetJsonAsync("/api/v1/devices/by-hardware/HW-001");
        Assert.Equal(HttpStatusCode.OK, lookup.StatusCode);
        Assert.Equal("stored-hash-only", lookup.Json.GetProperty("credentialReference").GetString());
        var update = await manager.PutJsonAsync($"/api/v1/devices/{id}", new { name = "تبلت میدانی ۱-الف", hardwareId = "HW-001" });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal("تبلت میدانی ۱-الف", update.Json.GetProperty("device").GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, update.Json.GetProperty("credentialToken").ValueKind);
        var rotate = await manager.PutJsonAsync($"/api/v1/devices/{id}", new { credentialToken = "new-secret-token" });
        Assert.Equal(HttpStatusCode.OK, rotate.StatusCode);
        Assert.Equal("new-secret-token", rotate.Json.GetProperty("credentialToken").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await manager.DeleteJsonAsync($"/api/v1/devices/{id}")).StatusCode);
        Assert.Empty((await manager.GetJsonAsync("/api/v1/devices")).Json.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Network_SetFlow_PropagatesFromSource_AndTraceModesUseActiveMembership()
    {
        var viewer = fixture.NewSession(TestUsers.Viewer);
        var manager = fixture.NewSession(TestUsers.Admin);
        var networks = await viewer.GetJsonAsync("/api/v1/networks");
        Assert.Equal(HttpStatusCode.OK, networks.StatusCode);
        var network = Assert.Single(networks.Json.GetProperty("items").EnumerateArray());
        var networkId = network.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostJsonAsync($"/api/v1/networks/{networkId}/set-flow", new { })).StatusCode);
        var flow = await manager.PostJsonAsync($"/api/v1/networks/{networkId}/set-flow", new { });
        Assert.Equal(HttpStatusCode.OK, flow.StatusCode);
        var directions = flow.Json.GetProperty("directions").EnumerateArray().ToList();
        Assert.Equal(3, directions.Count);
        Assert.All(directions, d => Assert.Equal("WithDigitized", d.GetProperty("direction").GetString()));
        Assert.Empty(flow.Json.GetProperty("diagnostics").EnumerateArray());

        var features = await viewer.GetJsonAsync("/api/v1/features");
        Guid IdOf(string code) => features.Json.GetProperty("features").EnumerateArray().First(f => f.GetProperty("properties").GetProperty("businessCode").GetString() == code).GetProperty("id").GetGuid();
        var connected = await viewer.PostJsonAsync($"/api/v1/networks/{networkId}/trace", new { mode = "Connected", fromFeatureId = IdOf("T-001") });
        Assert.Equal(HttpStatusCode.OK, connected.StatusCode);
        var connectedCodes = connected.Json.GetProperty("elements").EnumerateArray().Select(e => e.GetGuid()).ToHashSet();
        Assert.Contains(IdOf("L-003"), connectedCodes);
        Assert.Contains(IdOf("T-004"), connectedCodes);
        var path = await viewer.PostJsonAsync($"/api/v1/networks/{networkId}/trace", new { mode = "Path", fromFeatureId = IdOf("T-001"), toFeatureId = IdOf("T-003") });
        Assert.Equal(HttpStatusCode.OK, path.StatusCode);
        var pathCodes = path.Json.GetProperty("elements").EnumerateArray().Select(e => e.GetGuid()).ToHashSet();
        Assert.Contains(IdOf("L-002"), pathCodes);
        Assert.DoesNotContain(IdOf("L-003"), pathCodes);
        var downstream = await viewer.PostJsonAsync($"/api/v1/networks/{networkId}/trace", new { mode = "Downstream", fromFeatureId = IdOf("T-002") });
        Assert.Equal(HttpStatusCode.OK, downstream.StatusCode);
        var downstreamIds = downstream.Json.GetProperty("elements").EnumerateArray().Select(e => e.GetGuid()).ToHashSet();
        Assert.True(downstream.Json.GetProperty("flowUsed").GetBoolean());
        Assert.Contains(IdOf("T-004"), downstreamIds);
        Assert.DoesNotContain(IdOf("T-001"), downstreamIds);
        Assert.DoesNotContain(IdOf("L-001"), downstreamIds);
        var upstream = await viewer.PostJsonAsync($"/api/v1/networks/{networkId}/trace", new { mode = "Upstream", fromFeatureId = IdOf("T-003") });
        var upstreamIds = upstream.Json.GetProperty("elements").EnumerateArray().Select(e => e.GetGuid()).ToHashSet();
        Assert.Contains(IdOf("T-001"), upstreamIds);
        Assert.DoesNotContain(IdOf("T-004"), upstreamIds);
        var notMember = await viewer.PostJsonAsync($"/api/v1/networks/{networkId}/trace", new { mode = "Connected", fromFeatureId = IdOf("S-001") });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, notMember.StatusCode);

        // A user-selected source changes the flow direction across the network; the last result is persisted for later display.
        var reversedFlow = await manager.PostJsonAsync($"/api/v1/networks/{networkId}/set-flow", new { sourceFeatureIds = new[] { IdOf("T-004") } });
        Assert.Equal(HttpStatusCode.OK, reversedFlow.StatusCode);
        Assert.All(reversedFlow.Json.GetProperty("directions").EnumerateArray(), d => Assert.Equal("AgainstDigitized", d.GetProperty("direction").GetString()));
        Assert.Contains(IdOf("T-004"), reversedFlow.Json.GetProperty("sourceFeatureIds").EnumerateArray().Select(x => x.GetGuid()));
        var lastFlow = await viewer.GetJsonAsync($"/api/v1/networks/{networkId}/flow");
        Assert.Equal(HttpStatusCode.OK, lastFlow.StatusCode);
        Assert.All(lastFlow.Json.GetProperty("directions").EnumerateArray(), d => Assert.Equal("AgainstDigitized", d.GetProperty("direction").GetString()));
        Assert.Contains(IdOf("T-004"), lastFlow.Json.GetProperty("sourceFeatureIds").EnumerateArray().Select(x => x.GetGuid()));
        Assert.False(lastFlow.Json.GetProperty("stale").GetBoolean());
        var listed = await viewer.GetJsonAsync("/api/v1/networks");
        var listedNetwork = listed.Json.GetProperty("items").EnumerateArray().First();
        Assert.Contains(IdOf("T-004"), listedNetwork.GetProperty("flowSourceIds").EnumerateArray().Select(x => x.GetGuid()));
        var lineAsSource = await manager.PostJsonAsync($"/api/v1/networks/{networkId}/set-flow", new { sourceFeatureIds = new[] { IdOf("L-001") } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, lineAsSource.StatusCode);
        Assert.Equal("source_not_in_network", lineAsSource.Json.GetProperty("code").GetString());
        var restoreFlow = await manager.PostJsonAsync($"/api/v1/networks/{networkId}/set-flow", new { });
        Assert.Equal(HttpStatusCode.OK, restoreFlow.StatusCode);
        Assert.All(restoreFlow.Json.GetProperty("directions").EnumerateArray(), d => Assert.Equal("WithDigitized", d.GetProperty("direction").GetString()));
        Assert.Contains(IdOf("T-001"), restoreFlow.Json.GetProperty("sourceFeatureIds").EnumerateArray().Select(x => x.GetGuid()));
    }

    [Fact]
    public async Task Integration_Webhook_RequiresValidSignature_AndRevokesSession()
    {
        var temp = fixture.NewSession(TestUsers.Temp);
        Assert.Equal(HttpStatusCode.OK, (await temp.GetJsonAsync("/api/v1/me")).StatusCode);
        var client = fixture.Factory.CreateClient();
        var eventId = Guid.NewGuid();
        var envelope = JsonSerializer.Serialize(new
        {
            eventId, type = "SessionRevoked", occurredAtUtc = DateTime.UtcNow,
            payload = new { sessionId = TestUsers.Temp.Sid, reason = "AdminTerminated", occurredAtUtc = DateTime.UtcNow }
        }, JsonOptions);
        using var bad = new HttpRequestMessage(HttpMethod.Post, "/api/v1/integration/events") { Content = new StringContent(envelope, Encoding.UTF8, "application/json") };
        bad.Headers.Add("X-Uams-Signature", "not-a-valid-signature");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(bad)).StatusCode);
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(WebGisApiFixture.OutboxSecret));
        var signature = Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(envelope)));
        using var good = new HttpRequestMessage(HttpMethod.Post, "/api/v1/integration/events") { Content = new StringContent(envelope, Encoding.UTF8, "application/json") };
        good.Headers.Add("X-Uams-Signature", signature);
        var accepted = await client.SendAsync(good);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var denied = await temp.GetJsonAsync("/api/v1/me");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
    }

    [Fact]
    public async Task Templates_And_BatchInsert_ApplyDefaults_ValidateAndRollbackAtomically()
    {
        var editor = fixture.NewSession(TestUsers.Editor);
        var manager = fixture.NewSession(TestUsers.Admin);
        var viewer = fixture.NewSession(TestUsers.Viewer);
        var towerId = await editor.TypeIdAsync("tower");
        var lineId = await editor.TypeIdAsync("line");
        var branchId = await editor.CreateBranchAsync("درج گروهی آزمون");
        var baseline = (await editor.GetJsonAsync($"/api/v1/features?branchId={branchId}")).Json.GetProperty("features").GetArrayLength();

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetJsonAsync($"/api/v1/templates?typeId={towerId}")).StatusCode);
        var templates = await editor.GetJsonAsync($"/api/v1/templates?typeId={towerId}");
        Assert.Equal(HttpStatusCode.OK, templates.StatusCode);
        var towerTemplates = templates.Json.GetProperty("items").EnumerateArray().ToList();
        Assert.True(towerTemplates.Count >= 2);
        var steelTemplate = towerTemplates.First(t => t.GetProperty("name").GetString()!.Contains("فولادی"));
        var steelTemplateId = steelTemplate.GetProperty("id").GetGuid();
        Assert.Equal("steel", steelTemplate.GetProperty("defaults").GetProperty("material").GetString());
        var lineTemplate = (await editor.GetJsonAsync($"/api/v1/templates?typeId={lineId}")).Json.GetProperty("items").EnumerateArray().First();
        var lineTemplateId = lineTemplate.GetProperty("id").GetGuid();

        // Editor may execute templates but cannot manage them.
        var deniedCreate = await editor.PostJsonAsync("/api/v1/templates", new { typeId = towerId, name = "غیرمجاز", defaults = new { material = "steel" } });
        Assert.Equal(HttpStatusCode.Forbidden, deniedCreate.StatusCode);
        var createdTemplate = await manager.PostJsonAsync("/api/v1/templates", new
        {
            typeId = towerId, name = "قالب آزمون بتنی", description = "قالب ایجادشده در آزمون", defaults = new { height_m = 39m, material = "concrete", voltage_kv = 230 }, isActive = true
        });
        Assert.Equal(HttpStatusCode.Created, createdTemplate.StatusCode);
        var createdTemplateId = createdTemplate.Json.GetProperty("id").GetGuid();
        var invalidTemplate = await manager.PostJsonAsync("/api/v1/templates", new { typeId = towerId, name = "نامعتبر", defaults = new { material = "wood" } });
        Assert.Equal(HttpStatusCode.BadRequest, invalidTemplate.StatusCode);

        var batch = await editor.PostJsonAsync("/api/v1/features/batch", new
        {
            branchId, typeId = towerId, templateId = steelTemplateId,
            items = new object[]
            {
                new { businessCode = "B-001", attrs = new { height_m = 55.5m }, geometry = Point(51.365, 35.695) },
                new { businessCode = "B-002", attrs = new { }, geometry = Point(51.37, 35.696) }
            }
        });
        Assert.Equal(HttpStatusCode.Created, batch.StatusCode);
        Assert.Equal(2, batch.Json.GetProperty("count").GetInt32());
        var created = batch.Json.GetProperty("items").EnumerateArray().ToList();
        var b1 = created.First(i => i.GetProperty("properties").GetProperty("businessCode").GetString() == "B-001");
        var b2 = created.First(i => i.GetProperty("properties").GetProperty("businessCode").GetString() == "B-002");
        Assert.Equal(55.5m, b1.GetProperty("properties").GetProperty("attrs").GetProperty("height_m").GetDecimal());
        Assert.Equal("steel", b1.GetProperty("properties").GetProperty("attrs").GetProperty("material").GetString());
        Assert.Equal(230, b1.GetProperty("properties").GetProperty("attrs").GetProperty("voltage_kv").GetInt32());
        Assert.Equal(45m, b2.GetProperty("properties").GetProperty("attrs").GetProperty("height_m").GetDecimal());
        Assert.Equal("steel", b2.GetProperty("properties").GetProperty("attrs").GetProperty("material").GetString());
        var afterBatch = await editor.GetJsonAsync($"/api/v1/features?branchId={branchId}");
        Assert.Equal(baseline + 2, afterBatch.Json.GetProperty("features").GetArrayLength());

        // Explicit item attributes override the template; a custom manager-created template works too.
        var customBatch = await editor.PostJsonAsync("/api/v1/features/batch", new
        {
            branchId, typeId = towerId, templateId = createdTemplateId,
            items = new object[]
            {
                new { businessCode = "B-003", attrs = new { height_m = 41m }, geometry = Point(51.375, 35.697) },
                new { businessCode = "B-004", attrs = new { }, geometry = Point(51.38, 35.698) }
            }
        });
        Assert.Equal(HttpStatusCode.Created, customBatch.StatusCode);
        var b3 = customBatch.Json.GetProperty("items").EnumerateArray().First(i => i.GetProperty("properties").GetProperty("businessCode").GetString() == "B-003");
        var b4 = customBatch.Json.GetProperty("items").EnumerateArray().First(i => i.GetProperty("properties").GetProperty("businessCode").GetString() == "B-004");
        Assert.Equal("concrete", b3.GetProperty("properties").GetProperty("attrs").GetProperty("material").GetString());
        Assert.Equal(41m, b3.GetProperty("properties").GetProperty("attrs").GetProperty("height_m").GetDecimal());
        Assert.Equal(39m, b4.GetProperty("properties").GetProperty("attrs").GetProperty("height_m").GetDecimal());

        var beforeInvalid = (await editor.GetJsonAsync($"/api/v1/features?branchId={branchId}")).Json.GetProperty("features").GetArrayLength();
        // One bad row must roll back the whole batch.
        var badAttrs = await editor.PostJsonAsync("/api/v1/features/batch", new
        {
            branchId, typeId = towerId, templateId = steelTemplateId,
            items = new object[]
            {
                new { businessCode = "B-900", attrs = new { }, geometry = Point(51.39, 35.69) },
                new { businessCode = "B-901", attrs = new { hacked = "x" }, geometry = Point(51.395, 35.69) }
            }
        });
        Assert.Equal(HttpStatusCode.BadRequest, badAttrs.StatusCode);
        Assert.True(badAttrs.Json.GetProperty("errors").TryGetProperty("items[1].hacked", out _));
        var duplicateCodes = await editor.PostJsonAsync("/api/v1/features/batch", new
        {
            branchId, typeId = towerId, templateId = steelTemplateId,
            items = new object[]
            {
                new { businessCode = "B-902", attrs = new { }, geometry = Point(51.39, 35.69) },
                new { businessCode = "B-902", attrs = new { }, geometry = Point(51.395, 35.69) }
            }
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicateCodes.StatusCode);
        var mismatch = await editor.PostJsonAsync("/api/v1/features/batch", new
        {
            branchId, typeId = towerId, templateId = lineTemplateId,
            items = new object[] { new { businessCode = "B-903", attrs = new { }, geometry = Point(51.39, 35.69) } }
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mismatch.StatusCode);
        var afterInvalid = (await editor.GetJsonAsync($"/api/v1/features?branchId={branchId}")).Json.GetProperty("features").GetArrayLength();
        Assert.Equal(beforeInvalid, afterInvalid);

        // Single create through the same template path.
        var single = await editor.PostJsonAsync("/api/v1/features", new
        {
            branchId, typeId = towerId, businessCode = "B-905", templateId = steelTemplateId, attrs = new { voltage_kv = 400 }, geometry = Point(51.40, 35.69)
        });
        Assert.Equal(HttpStatusCode.Created, single.StatusCode);
        Assert.Equal("steel", single.Json.GetProperty("properties").GetProperty("attrs").GetProperty("material").GetString());
        Assert.Equal(400, single.Json.GetProperty("properties").GetProperty("attrs").GetProperty("voltage_kv").GetInt32());
        Assert.Equal(45m, single.Json.GetProperty("properties").GetProperty("attrs").GetProperty("height_m").GetDecimal());
    }

    [Fact]
    public async Task Areas_AreUpstreamOfEquipment_And_HideInaccessibleEquipmentFromEveryReadAndWrite()
    {
        var admin = fixture.NewSession(TestUsers.Admin);
        var limited = fixture.NewSession(TestUsers.Limited);
        var allAreas = (await admin.GetJsonAsync("/api/v1/areas")).Json.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(3, allAreas.Count);
        var areaCentral = allAreas.First(a => a.GetProperty("code").GetString() == "AM-01");
        var areaEast = allAreas.First(a => a.GetProperty("code").GetString() == "AM-02");
        var areaWest = allAreas.First(a => a.GetProperty("code").GetString() == "AM-03");
        var centralId = areaCentral.GetProperty("id").GetGuid();
        var eastId = areaEast.GetProperty("id").GetGuid();
        var westId = areaWest.GetProperty("id").GetGuid();

        var limitedAreas = (await limited.GetJsonAsync("/api/v1/areas")).Json.GetProperty("items").EnumerateArray().ToList();
        var onlyArea = Assert.Single(limitedAreas);
        Assert.Equal("AM-01", onlyArea.GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await limited.GetJsonAsync("/api/v1/admin/areas")).StatusCode);
        Assert.Equal(3, (await admin.GetJsonAsync("/api/v1/admin/areas")).Json.GetProperty("items").GetArrayLength());

        // Admin sees all three areas; the limited editor only sees equipment assigned to AM-01.
        var allFeatures = (await admin.GetJsonAsync("/api/v1/features")).Json.GetProperty("features").EnumerateArray().ToList();
        Assert.Equal(3, allFeatures.Select(f => f.GetProperty("properties").GetProperty("areaCode").GetString()).Distinct().Count());
        var limitedView = await limited.GetJsonAsync("/api/v1/features");
        Assert.Equal(HttpStatusCode.OK, limitedView.StatusCode);
        var visible = limitedView.Json.GetProperty("features").EnumerateArray().ToList();
        var visibleCodes = visible.Select(f => f.GetProperty("properties").GetProperty("businessCode").GetString()).ToHashSet();
        Assert.Contains("T-002", visibleCodes);
        Assert.Contains("T-003", visibleCodes);
        Assert.Contains("L-002", visibleCodes);
        foreach (var hidden in new[] { "T-001", "T-004", "S-001", "L-001", "L-003" })
            Assert.DoesNotContain(hidden, visibleCodes);
        Assert.All(visible, f => Assert.Equal(centralId, f.GetProperty("properties").GetProperty("areaId").GetGuid()));
        Assert.True(visible.Count < allFeatures.Count);

        Guid IdOf(List<JsonElement> features, string code) => features.First(f => f.GetProperty("properties").GetProperty("businessCode").GetString() == code).GetProperty("id").GetGuid();
        var t1 = IdOf(allFeatures, "T-001");
        var t2 = IdOf(allFeatures, "T-002");
        var t3 = IdOf(allFeatures, "T-003");
        var t4 = IdOf(allFeatures, "T-004");
        var l1 = IdOf(allFeatures, "L-001");
        var l2 = IdOf(allFeatures, "L-002");
        var l3 = IdOf(allFeatures, "L-003");
        var s1 = IdOf(allFeatures, "S-001");
        Assert.Equal(HttpStatusCode.NotFound, (await limited.GetJsonAsync($"/api/v1/features/{t1}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await limited.GetJsonAsync($"/api/v1/features/{s1}")).StatusCode);
        var centralFeature = await limited.GetJsonAsync($"/api/v1/features/{t2}");
        Assert.Equal(HttpStatusCode.OK, centralFeature.StatusCode);
        Assert.Equal("AM-01", centralFeature.Json.GetProperty("properties").GetProperty("areaCode").GetString());
        // Bbox filter must not bypass area scoping.
        var bbox = await limited.GetJsonAsync("/api/v1/features?bbox=51.30,35.65,51.55,35.78");
        Assert.DoesNotContain(bbox.Json.GetProperty("features").EnumerateArray(), f => f.GetProperty("properties").GetProperty("businessCode").GetString() is "T-001" or "T-004" or "S-001");

        // Reports must aggregate only accessible areas.
        var adminOverall = await admin.PostJsonAsync("/api/v1/reports/overall/execute", new { parameters = new { } });
        var limitedOverall = await limited.PostJsonAsync("/api/v1/reports/overall/execute", new { parameters = new { } });
        Assert.Equal(HttpStatusCode.OK, limitedOverall.StatusCode);
        var adminRows = adminOverall.Json.GetProperty("rows").EnumerateArray().ToList();
        var limitedRows = limitedOverall.Json.GetProperty("rows").EnumerateArray().ToList();
        int CountLayer(List<JsonElement> rows, string layerName) => rows.First(r => r.GetProperty("layerName").GetString() == layerName && r.GetProperty("operator").GetString() == "تعداد تجهیزات").GetProperty("value").GetInt32();
        Assert.True(CountLayer(limitedRows, "پست انتقال") < CountLayer(adminRows, "پست انتقال"));
        int CountTowers(List<JsonElement> rows) => rows.First(r => r.GetProperty("layerName").GetString() == "دکل انتقال" && r.GetProperty("operator").GetString() == "تعداد تجهیزات").GetProperty("value").GetInt32();
        Assert.True(CountTowers(limitedRows) < CountTowers(adminRows));
        var limitedLayer = await limited.PostJsonAsync("/api/v1/reports/layer/execute", new { parameters = new { entityTypeCode = "tower", fieldKey = "voltage_kv" } });
        var limitedLayerCount = limitedLayer.Json.GetProperty("rows").EnumerateArray().Sum(r => r.GetProperty("count").GetInt32());
        var adminLayer = await admin.PostJsonAsync("/api/v1/reports/layer/execute", new { parameters = new { entityTypeCode = "tower", fieldKey = "voltage_kv" } });
        var adminLayerCount = adminLayer.Json.GetProperty("rows").EnumerateArray().Sum(r => r.GetProperty("count").GetInt32());
        Assert.True(limitedLayerCount < adminLayerCount);

        // Network members, flow response and trace are area-scoped too.
        var limitedNetworks = (await limited.GetJsonAsync("/api/v1/networks")).Json.GetProperty("items").EnumerateArray().ToList();
        var limitedNetwork = Assert.Single(limitedNetworks);
        var visibleMemberIds = limitedNetwork.GetProperty("members").EnumerateArray().Select(m => m.GetProperty("featureId").GetGuid()).ToHashSet();
        Assert.Equal(new HashSet<Guid> { t2, t3, l2 }, visibleMemberIds);
        Assert.Equal(3, limitedNetwork.GetProperty("memberCount").GetInt32());
        var limitedTrace = await limited.PostJsonAsync($"/api/v1/networks/{limitedNetwork.GetProperty("id").GetGuid()}/trace", new { mode = "Connected", fromFeatureId = t2 });
        Assert.Equal(HttpStatusCode.OK, limitedTrace.StatusCode);
        var traceElements = limitedTrace.Json.GetProperty("elements").EnumerateArray().Select(e => e.GetGuid()).ToHashSet();
        Assert.Equal(new HashSet<Guid> { t2, t3, l2 }, traceElements);
        Assert.DoesNotContain(t1, traceElements); Assert.DoesNotContain(t4, traceElements); Assert.DoesNotContain(l1, traceElements); Assert.DoesNotContain(l3, traceElements);
        var hiddenStart = await limited.PostJsonAsync($"/api/v1/networks/{limitedNetwork.GetProperty("id").GetGuid()}/trace", new { mode = "Connected", fromFeatureId = t1 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, hiddenStart.StatusCode);
        var adminNetwork = (await admin.GetJsonAsync("/api/v1/networks")).Json.GetProperty("items").EnumerateArray().First();
        Assert.True(adminNetwork.GetProperty("members").GetArrayLength() >= 7);

        // Writes: the limited editor cannot create/update/delete equipment in a hidden امور, while an accessible area succeeds.
        var branchId = await limited.CreateBranchAsync("محدوده مجاز");
        var forbiddenCreate = await limited.PostJsonAsync("/api/v1/features", new { branchId, typeId = await limited.TypeIdAsync("tower"), areaId = eastId, businessCode = "AR-900", attrs = new { height_m = 30, material = "steel", voltage_kv = 230 }, geometry = Point(51.5, 35.7) });
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenCreate.StatusCode);
        Assert.Equal("area_forbidden", forbiddenCreate.Json.GetProperty("code").GetString());
        var allowedCreate = await limited.PostJsonAsync("/api/v1/features", new { branchId, typeId = await limited.TypeIdAsync("tower"), areaId = centralId, businessCode = "AR-001", attrs = new { height_m = 30, material = "steel", voltage_kv = 230 }, geometry = Point(51.42, 35.72) });
        Assert.Equal(HttpStatusCode.Created, allowedCreate.StatusCode);
        Assert.Equal(centralId, allowedCreate.Json.GetProperty("properties").GetProperty("areaId").GetGuid());
        Assert.Equal("AM-01", allowedCreate.Json.GetProperty("properties").GetProperty("areaCode").GetString());
        var defaultAreaCreate = await limited.PostJsonAsync("/api/v1/features", new { branchId, typeId = await limited.TypeIdAsync("tower"), businessCode = "AR-002", attrs = new { height_m = 31, material = "steel", voltage_kv = 230 }, geometry = Point(51.43, 35.72) });
        Assert.Equal(HttpStatusCode.Created, defaultAreaCreate.StatusCode);
        Assert.Equal(centralId, defaultAreaCreate.Json.GetProperty("properties").GetProperty("areaId").GetGuid());
        var branchView = await limited.GetJsonAsync($"/api/v1/features?branchId={branchId}");
        Assert.All(branchView.Json.GetProperty("features").EnumerateArray(), f => Assert.Equal(centralId, f.GetProperty("properties").GetProperty("areaId").GetGuid()));
        Assert.DoesNotContain(branchView.Json.GetProperty("features").EnumerateArray(), f => f.GetProperty("properties").GetProperty("businessCode").GetString() is "T-001" or "T-004" or "S-001" or "L-001" or "L-003");
        var forbiddenUpdate = await limited.PutJsonAsync($"/api/v1/features/{t1}", new { branchId, businessCode = "T-001", areaId = westId, attrs = new { height_m = 50, material = "steel", voltage_kv = 230 }, geometry = Point(51.35, 35.70) });
        Assert.Equal(HttpStatusCode.NotFound, forbiddenUpdate.StatusCode);
        var forbiddenDelete = await limited.DeleteJsonAsync($"/api/v1/features/{t4}?branchId={branchId}");
        Assert.Equal(HttpStatusCode.NotFound, forbiddenDelete.StatusCode);
        // Moving an accessible feature to another امور also requires access to the target area.
        var t2Update = await limited.PutJsonAsync($"/api/v1/features/{t2}", new { branchId, businessCode = "T-002", areaId = westId, attrs = new { height_m = 42, material = "concrete", voltage_kv = 230 }, geometry = Point(51.40, 35.71) });
        Assert.Equal(HttpStatusCode.Forbidden, t2Update.StatusCode);
    }

    [Fact]
    public async Task LayerGroups_FormATree_AndGuardCyclesAndNonEmptyDeletion()
    {
        var manager = fixture.NewSession(TestUsers.Admin);
        var catalog = (await manager.GetJsonAsync("/api/v1/catalog")).Json;
        var groups = catalog.GetProperty("layerGroups").EnumerateArray().ToList();
        Assert.Equal(2, groups.Count);
        var lineGroup = groups.First(g => g.GetProperty("code").GetString() == "line-equipment");
        var substationGroup = groups.First(g => g.GetProperty("code").GetString() == "substation-equipment");
        Assert.Equal("تجهیزات خط", lineGroup.GetProperty("title").GetString());
        Assert.Equal("تجهیزات پست", substationGroup.GetProperty("title").GetString());
        var lineGroupId = lineGroup.GetProperty("id").GetGuid();
        var substationGroupId = substationGroup.GetProperty("id").GetGuid();
        var layers = catalog.GetProperty("layers").EnumerateArray().ToList();
        var towers = layers.First(l => l.GetProperty("code").GetString() == "towers");
        var lines = layers.First(l => l.GetProperty("code").GetString() == "lines");
        var substations = layers.First(l => l.GetProperty("code").GetString() == "substations");
        Assert.Equal(lineGroupId, towers.GetProperty("groupId").GetGuid());
        Assert.Equal(lineGroupId, lines.GetProperty("groupId").GetGuid());
        Assert.Equal(substationGroupId, substations.GetProperty("groupId").GetGuid());

        var created = await manager.PostJsonAsync("/api/v1/admin/layer-groups", new { code = "tower_equipment", title = "تجهیزات دکل", parentGroupId = lineGroupId, sortOrder = 1 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var nestedId = created.Json.GetProperty("id").GetGuid();
        // Adding a cycle must be rejected.
        var cycle = await manager.PutJsonAsync($"/api/v1/admin/layer-groups/{lineGroupId}", new { code = "line-equipment", title = "تجهیزات خط", parentGroupId = nestedId, sortOrder = 1 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, cycle.StatusCode);
        var nonEmptyDelete = await manager.DeleteJsonAsync($"/api/v1/admin/layer-groups/{lineGroupId}");
        Assert.Equal(HttpStatusCode.Conflict, nonEmptyDelete.StatusCode);

        // Move an existing layer under the nested group and verify the tree data returned by the catalog.
        var towersId = towers.GetProperty("id").GetGuid();
        var move = await manager.PutJsonAsync($"/api/v1/admin/layers/{towersId}/group", new { groupId = nestedId });
        Assert.Equal(HttpStatusCode.OK, move.StatusCode);
        var movedCatalog = (await manager.GetJsonAsync("/api/v1/catalog")).Json;
        Assert.Equal(nestedId, movedCatalog.GetProperty("layers").EnumerateArray().First(l => l.GetProperty("code").GetString() == "towers").GetProperty("groupId").GetGuid());
        var nested = movedCatalog.GetProperty("layerGroups").EnumerateArray().First(g => g.GetProperty("id").GetGuid() == nestedId);
        Assert.Equal(lineGroupId, nested.GetProperty("parentGroupId").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, (await manager.DeleteJsonAsync($"/api/v1/admin/layer-groups/{nestedId}")).StatusCode);

        // Move back and clean up the test group.
        Assert.Equal(HttpStatusCode.OK, (await manager.PutJsonAsync($"/api/v1/admin/layers/{towersId}/group", new { groupId = lineGroupId })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.DeleteJsonAsync($"/api/v1/admin/layer-groups/{nestedId}")).StatusCode);
        var restored = (await manager.GetJsonAsync("/api/v1/catalog")).Json;
        Assert.Equal(lineGroupId, restored.GetProperty("layers").EnumerateArray().First(l => l.GetProperty("code").GetString() == "towers").GetProperty("groupId").GetGuid());
    }

    [Fact]
    public async Task LayerSymbology_IsSeededAndCanBeEditedByLayerAdminsOnly()
    {
        var admin = fixture.NewSession(TestUsers.Admin);
        var viewer = fixture.NewSession(TestUsers.Viewer);
        var catalog = (await admin.GetJsonAsync("/api/v1/catalog")).Json;
        var towers = catalog.GetProperty("layers").EnumerateArray().First(l => l.GetProperty("code").GetString() == "towers");
        var towersId = towers.GetProperty("id").GetGuid();
        var originalStyle = towers.GetProperty("style").Clone();
        Assert.Equal("triangle", originalStyle.GetProperty("markerShape").GetString());
        Assert.Equal("solid", originalStyle.GetProperty("lineDash").GetString());
        Assert.Equal("none", originalStyle.GetProperty("hatchPattern").GetString());
        var lines = catalog.GetProperty("layers").EnumerateArray().First(l => l.GetProperty("code").GetString() == "lines");
        var substations = catalog.GetProperty("layers").EnumerateArray().First(l => l.GetProperty("code").GetString() == "substations");
        Assert.Equal("solid", lines.GetProperty("style").GetProperty("lineDash").GetString());
        Assert.Equal("solid", substations.GetProperty("style").GetProperty("lineDash").GetString());
        Assert.Equal("diagonal", substations.GetProperty("style").GetProperty("hatchPattern").GetString());

        var update = new
        {
            color = "#123456", strokeColor = "#123456", fillColor = "#ffaa00", strokeWidth = 5.0, fillOpacity = 0.7, radius = 11.0,
            markerShape = "star", lineDash = "dashed",
            markerImage = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=",
            hatchPattern = "cross", hatchColor = "#00ff00", hatchOpacity = 0.8, hatchSpacing = 12.0
        };
        var saved = await admin.PutJsonAsync($"/api/v1/admin/layers/{towersId}/style", update);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var after = (await admin.GetJsonAsync("/api/v1/catalog")).Json.GetProperty("layers").EnumerateArray().First(l => l.GetProperty("id").GetGuid() == towersId).GetProperty("style");
        Assert.Equal("star", after.GetProperty("markerShape").GetString());
        Assert.Equal("dashed", after.GetProperty("lineDash").GetString());
        Assert.Equal("#ffaa00", after.GetProperty("fillColor").GetString());
        Assert.Equal(5.0, after.GetProperty("strokeWidth").GetDouble());
        Assert.Equal(0.7, after.GetProperty("fillOpacity").GetDouble());
        Assert.Equal(11.0, after.GetProperty("radius").GetDouble());
        Assert.StartsWith("data:image/png;base64,", after.GetProperty("markerImage").GetString());
        Assert.Equal("cross", after.GetProperty("hatchPattern").GetString());
        Assert.Equal("#00ff00", after.GetProperty("hatchColor").GetString());
        Assert.Equal(0.8, after.GetProperty("hatchOpacity").GetDouble());
        Assert.Equal(12.0, after.GetProperty("hatchSpacing").GetDouble());

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutJsonAsync($"/api/v1/admin/layers/{towersId}/style", update)).StatusCode);
        var invalid = await admin.PutJsonAsync($"/api/v1/admin/layers/{towersId}/style", update with { markerShape = "hexagon" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var invalidColor = await admin.PutJsonAsync($"/api/v1/admin/layers/{towersId}/style", update with { color = "red" });
        Assert.Equal(HttpStatusCode.BadRequest, invalidColor.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutJsonAsync($"/api/v1/admin/layers/{towersId}/style", update with { hatchPattern = "zigzag" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutJsonAsync($"/api/v1/admin/layers/{towersId}/style", update with { hatchSpacing = 100.0 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutJsonAsync($"/api/v1/admin/layers/{towersId}/style", update with { markerImage = "data:image/jpeg;base64,AAAA" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutJsonAsync($"/api/v1/admin/layers/{towersId}/style", update with { markerImage = "data:image/png;base64,AAAA" })).StatusCode);
        var cleared = await admin.PutJsonAsync($"/api/v1/admin/layers/{towersId}/style", update with { markerImage = "", hatchPattern = "none" });
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.False(cleared.Json.GetProperty("style").TryGetProperty("markerImage", out _));
        Assert.Equal("none", cleared.Json.GetProperty("style").GetProperty("hatchPattern").GetString());

        var restore = await admin.PutJsonAsync($"/api/v1/admin/layers/{towersId}/style", new
        {
            color = originalStyle.GetProperty("color").GetString(), strokeColor = originalStyle.GetProperty("strokeColor").GetString(),
            fillColor = originalStyle.GetProperty("fillColor").GetString(), strokeWidth = originalStyle.GetProperty("strokeWidth").GetDouble(),
            fillOpacity = originalStyle.GetProperty("fillOpacity").GetDouble(), radius = originalStyle.GetProperty("radius").GetDouble(),
            markerShape = originalStyle.GetProperty("markerShape").GetString(), lineDash = originalStyle.GetProperty("lineDash").GetString(),
            hatchPattern = originalStyle.GetProperty("hatchPattern").GetString(), hatchColor = originalStyle.GetProperty("hatchColor").GetString(),
            hatchOpacity = originalStyle.GetProperty("hatchOpacity").GetDouble(), hatchSpacing = originalStyle.GetProperty("hatchSpacing").GetDouble()
        });
        Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
    }

    [Fact]
    public async Task DataExchange_GeoJsonExport_IsAreaScoped_And_ImportNeedsFieldImportPermission()
    {
        var admin = fixture.NewSession(TestUsers.Admin);
        var limited = fixture.NewSession(TestUsers.Limited);
        var catalog = (await admin.GetJsonAsync("/api/v1/catalog")).Json;
        var towersId = catalog.GetProperty("layers").EnumerateArray().First(l => l.GetProperty("code").GetString() == "towers").GetProperty("id").GetGuid();

        var limitedExport = await limited.GetJsonAsync($"/api/v1/export/layers/{towersId}?format=geojson");
        Assert.Equal(HttpStatusCode.OK, limitedExport.StatusCode);
        var limitedFeatures = limitedExport.Json.GetProperty("features").EnumerateArray().ToList();
        Assert.NotEmpty(limitedFeatures);
        Assert.All(limitedFeatures, f => Assert.Equal("AM-01", f.GetProperty("properties").GetProperty("area_code").GetString()));
        var limitedCodes = limitedFeatures.Select(f => f.GetProperty("properties").GetProperty("business_code").GetString()).ToHashSet();
        Assert.Contains("T-002", limitedCodes);
        Assert.Contains("T-003", limitedCodes);
        Assert.DoesNotContain("T-001", limitedCodes);
        Assert.DoesNotContain("T-004", limitedCodes);
        var firstTower = limitedFeatures.First(f => f.GetProperty("properties").GetProperty("business_code").GetString() == "T-002");
        Assert.Equal("Point", firstTower.GetProperty("geometry").GetProperty("type").GetString());
        Assert.Equal(2, firstTower.GetProperty("geometry").GetProperty("coordinates").GetArrayLength());
        Assert.True(firstTower.GetProperty("properties").TryGetProperty("height_m", out _));

        var adminExport = await admin.GetJsonAsync($"/api/v1/export/layers/{towersId}?format=geojson");
        Assert.Equal(HttpStatusCode.OK, adminExport.StatusCode);
        var adminCodes = adminExport.Json.GetProperty("features").EnumerateArray().Select(f => f.GetProperty("properties").GetProperty("business_code").GetString()).ToHashSet();
        Assert.Contains("T-001", adminCodes);
        Assert.Contains("T-004", adminCodes);
        Assert.True(adminCodes.Count > limitedCodes.Count);

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetJsonAsync($"/api/v1/export/layers/{towersId}?format=mdb")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await limited.PostJsonAsync("/api/v1/import/layers", new { })).StatusCode);
        var noMultipart = await admin.PostJsonAsync("/api/v1/import/layers", new { });
        Assert.Equal(HttpStatusCode.BadRequest, noMultipart.StatusCode);
        Assert.Equal("invalid_request", noMultipart.Json.GetProperty("code").GetString());
    }

    [Fact]
    public async Task GeometricNetwork_BuildsJunctionsFromSourceEquipment_AndScopesFlow()
    {
        var admin = fixture.NewSession(TestUsers.Admin);
        var limited = fixture.NewSession(TestUsers.Limited);
        var catalog = (await admin.GetJsonAsync("/api/v1/catalog")).Json;
        var types = catalog.GetProperty("entityTypes").EnumerateArray().ToList();
        Guid TypeId(string code) => types.First(t => t.GetProperty("code").GetString() == code).GetProperty("id").GetGuid();
        var substationTypeId = TypeId("substation");
        var towerTypeId = TypeId("tower");
        var lineTypeId = TypeId("line");
        var features = (await admin.GetJsonAsync("/api/v1/features")).Json.GetProperty("features").EnumerateArray().ToList();
        Guid FeatureId(string code) => features.First(f => f.GetProperty("properties").GetProperty("businessCode").GetString() == code).GetProperty("id").GetGuid();
        var networkId = (await admin.GetJsonAsync("/api/v1/networks")).Json.GetProperty("items").EnumerateArray().First().GetProperty("id").GetGuid();

        // Building a shared network definition requires WebGIS.Network.Manage.
        Assert.Equal(HttpStatusCode.Forbidden, (await limited.PostJsonAsync($"/api/v1/networks/{networkId}/build", new { sourceTypeIds = new[] { substationTypeId } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostJsonAsync($"/api/v1/networks/{networkId}/build", new { sourceTypeIds = new[] { lineTypeId } })).StatusCode);

        var built = await admin.PostJsonAsync($"/api/v1/networks/{networkId}/build", new { sourceTypeIds = new[] { substationTypeId }, snapToleranceMeters = 100.0 });
        Assert.Equal(HttpStatusCode.OK, built.StatusCode);
        var towerCount = features.Count(f => f.GetProperty("properties").GetProperty("typeCode").GetString() == "tower");
        var lineCount = features.Count(f => f.GetProperty("properties").GetProperty("typeCode").GetString() == "line");
        var substationCount = features.Count(f => f.GetProperty("properties").GetProperty("typeCode").GetString() == "substation");
        Assert.True(towerCount >= 25, $"expanded seed should contain at least 25 towers, got {towerCount}");
        Assert.True(substationCount >= 6, $"expanded seed should contain at least 6 substations, got {substationCount}");
        Assert.Equal(substationCount, built.Json.GetProperty("sourceCount").GetInt32());
        var junctionList = built.Json.GetProperty("junctions").EnumerateArray().ToList();
        var edgeList = built.Json.GetProperty("edges").EnumerateArray().ToList();
        var sourceList = built.Json.GetProperty("sources").EnumerateArray().ToList();
        Assert.Equal(towerCount, junctionList.Count);
        Assert.Equal(lineCount, edgeList.Count);
        Assert.Equal(substationCount, sourceList.Count);
        var source = sourceList.First(s => s.GetProperty("businessCode").GetString() == "S-001");
        Assert.Equal("Polygon", source.GetProperty("geometryKind").GetString());
        Assert.Equal(substationTypeId, built.Json.GetProperty("sourceTypeIds").EnumerateArray().Single().GetGuid());
        var sourceJunctionId = source.GetProperty("junctionId").GetString();
        var sourceJunction = junctionList.First(j => j.GetProperty("id").GetString() == sourceJunctionId);
        Assert.Equal("T-001", sourceJunction.GetProperty("code").GetString());
        Assert.Equal("equipment", sourceJunction.GetProperty("kind").GetString());
        var junctionCodes = junctionList.Select(j => j.GetProperty("code").GetString()).ToHashSet();
        foreach (var code in new[] { "T-001", "T-002", "T-003", "T-004", "T-101", "T-112", "T-116", "T-121" }) Assert.Contains(code, junctionCodes);
        var sourceCodes = sourceList.Select(j => j.GetProperty("businessCode").GetString()).ToHashSet();
        foreach (var code in new[] { "S-001", "S-002", "S-003", "S-004", "S-005", "S-006" }) Assert.Contains(code, sourceCodes);
        var edgeCodes = edgeList.Select(e => e.GetProperty("businessCode").GetString()).ToHashSet();
        foreach (var code in new[] { "L-001", "L-002", "L-003", "L-113", "L-130", "L-139" }) Assert.Contains(code, edgeCodes);
        Assert.All(sourceList, s => Assert.Equal("Polygon", s.GetProperty("geometryKind").GetString()));
        // Every tower should be a junction attached to at least one edge, and every line maps to a junction pair.
        Assert.All(junctionList, j => Assert.True(j.GetProperty("degree").GetInt32() >= 1, $"junction {j.GetProperty("code").GetString()} should have at least one edge"));
        Assert.All(edgeList, e => Assert.NotEqual(e.GetProperty("fromJunctionId").GetString(), e.GetProperty("toJunctionId").GetString()));
        var edgeL1 = edgeList.First(e => e.GetProperty("businessCode").GetString() == "L-001");
        Assert.Equal(junctionList.First(j => j.GetProperty("code").GetString() == "T-001").GetProperty("id").GetString(), edgeL1.GetProperty("fromJunctionId").GetString());
        Assert.Equal(junctionList.First(j => j.GetProperty("code").GetString() == "T-002").GetProperty("id").GetString(), edgeL1.GetProperty("toJunctionId").GetString());

        var flow = await admin.GetJsonAsync($"/api/v1/networks/{networkId}/flow");
        Assert.Equal(HttpStatusCode.OK, flow.StatusCode);
        Assert.Equal(lineCount, flow.Json.GetProperty("directions").GetArrayLength());
        var flowByEdge = flow.Json.GetProperty("directions").EnumerateArray().ToDictionary(d => d.GetProperty("featureId").GetGuid(), d => d.GetProperty("direction").GetString());
        Assert.Equal("WithDigitized", flowByEdge[FeatureId("L-001")]);
        var directionValues = flowByEdge.Values.Distinct().ToList();
        Assert.Contains("WithDigitized", directionValues);
        Assert.Contains("AgainstDigitized", directionValues);
        Assert.Contains("Indeterminate", directionValues);
        var sourceIdsFromFlow = flow.Json.GetProperty("sourceFeatureIds").EnumerateArray().Select(x => x.GetGuid()).ToHashSet();
        Assert.Equal(substationCount, sourceIdsFromFlow.Count);
        Assert.Contains(FeatureId("S-001"), sourceIdsFromFlow);
        Assert.Contains(FeatureId("S-003"), sourceIdsFromFlow);
        var listed = (await admin.GetJsonAsync("/api/v1/networks")).Json.GetProperty("items").EnumerateArray().First();
        Assert.Equal(lineCount, listed.GetProperty("build").GetProperty("edgeCount").GetInt32());
        Assert.Equal(towerCount, listed.GetProperty("build").GetProperty("junctionCount").GetInt32());
        Assert.False(listed.GetProperty("build").GetProperty("stale").GetBoolean());
        Assert.Contains(FeatureId("S-001"), listed.GetProperty("flowSourceIds").EnumerateArray().Select(x => x.GetGuid()));

        // Area-scoped viewer sees only accessible junctions/edges of the built graph.
        var limitedNetworks = (await limited.GetJsonAsync("/api/v1/networks")).Json.GetProperty("items").EnumerateArray().First();
        var limitedBuild = limitedNetworks.GetProperty("build");
        var limitedJunctionCodes = limitedBuild.GetProperty("junctions").EnumerateArray().Select(j => j.GetProperty("code").GetString()).ToHashSet();
        Assert.Contains("T-002", limitedJunctionCodes);
        Assert.Contains("T-003", limitedJunctionCodes);
        Assert.Contains("T-112", limitedJunctionCodes);
        Assert.DoesNotContain("T-001", limitedJunctionCodes);
        Assert.DoesNotContain("T-004", limitedJunctionCodes);
        Assert.DoesNotContain("T-101", limitedJunctionCodes);
        Assert.DoesNotContain("T-121", limitedJunctionCodes);
        var limitedEdgeCodes = limitedBuild.GetProperty("edges").EnumerateArray().Select(e => e.GetProperty("businessCode").GetString()).ToHashSet();
        Assert.Contains("L-002", limitedEdgeCodes);
        Assert.Contains("L-113", limitedEdgeCodes);
        Assert.DoesNotContain("L-001", limitedEdgeCodes);
        Assert.DoesNotContain("L-003", limitedEdgeCodes);
        var limitedSourceCodes = limitedBuild.GetProperty("sources").EnumerateArray().Select(s => s.GetProperty("businessCode").GetString()).ToHashSet();
        Assert.Equal(new[] { "S-003", "S-004" }, limitedSourceCodes.OrderBy(x => x).ToArray());
        var limitedFlow = await limited.GetJsonAsync($"/api/v1/networks/{networkId}/flow");
        Assert.Equal(HttpStatusCode.OK, limitedFlow.StatusCode);
        var limitedDirectionIds = limitedFlow.Json.GetProperty("directions").EnumerateArray().Select(d => d.GetProperty("featureId").GetGuid()).ToHashSet();
        Assert.Contains(FeatureId("L-002"), limitedDirectionIds);
        Assert.Contains(FeatureId("L-113"), limitedDirectionIds);
        Assert.DoesNotContain(FeatureId("L-001"), limitedDirectionIds);
        Assert.DoesNotContain(FeatureId("L-130"), limitedDirectionIds);
        var limitedFlowSources = limitedFlow.Json.GetProperty("sourceFeatureIds").EnumerateArray().Select(x => x.GetGuid()).ToHashSet();
        Assert.Equal(new[] { FeatureId("S-003"), FeatureId("S-004") }.OrderBy(x => x).ToArray(), limitedFlowSources.OrderBy(x => x).ToArray());

        // Choosing a different source equipment type rebuilds the sources and flow.
        var towerBuilt = await admin.PostJsonAsync($"/api/v1/networks/{networkId}/build", new { sourceTypeIds = new[] { towerTypeId }, snapToleranceMeters = 50.0 });
        Assert.Equal(HttpStatusCode.OK, towerBuilt.StatusCode);
        Assert.Equal(towerCount, towerBuilt.Json.GetProperty("sourceCount").GetInt32());
        var towerFlow = await admin.GetJsonAsync($"/api/v1/networks/{networkId}/flow");
        Assert.All(towerFlow.Json.GetProperty("directions").EnumerateArray(), d => Assert.Equal("Indeterminate", d.GetProperty("direction").GetString()));
        Assert.Equal(towerCount, towerFlow.Json.GetProperty("sourceFeatureIds").GetArrayLength());
        var restored = await admin.PostJsonAsync($"/api/v1/networks/{networkId}/set-flow", new { });
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);

        // Leave the shared test database without a built snapshot so legacy network tests stay independent of test order.
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteJsonAsync($"/api/v1/networks/{networkId}/build")).StatusCode);
        await admin.PostJsonAsync($"/api/v1/networks/{networkId}/set-flow", new { });
    }

    [Fact]
    public async Task CompositeTemplate_IsCapturedFromDrawnModel_AndStampsChildrenWithOffsets()
    {
        var editor = fixture.NewSession(TestUsers.Editor);
        var viewer = fixture.NewSession(TestUsers.Viewer);
        var substationId = await editor.TypeIdAsync("substation");
        var transformerId = await editor.TypeIdAsync("transformer");
        var branchId = await editor.CreateBranchAsync("قالب پست و ترانس آزمون");

        var parentPolygon = Polygon((51.495, 35.655), (51.505, 35.655), (51.505, 35.665), (51.495, 35.665));
        var parent = await editor.PostJsonAsync("/api/v1/features", new
        {
            branchId, typeId = substationId, businessCode = "S-TPL", attrs = new { voltage_kv = 230, capacity_mva = 320, ownership = "regional" }, geometry = parentPolygon
        });
        Assert.Equal(HttpStatusCode.Created, parent.StatusCode);
        var parentId = parent.Json.GetProperty("id").GetGuid();
        var modelLonScale = 111320.0 * Math.Cos(35.66 * Math.PI / 180);
        var tr1 = await editor.PostJsonAsync("/api/v1/features", new
        {
            branchId, typeId = transformerId, businessCode = "TR-TPL1", attrs = new { capacity_mva = 160, voltage_kv = 230, cooling = "onan" }, geometry = Point(51.50 + 25 / modelLonScale, 35.66 + 15 / 111320.0)
        });
        var tr2 = await editor.PostJsonAsync("/api/v1/features", new
        {
            branchId, typeId = transformerId, businessCode = "TR-TPL2", attrs = new { capacity_mva = 160, voltage_kv = 230, cooling = "onaf" }, geometry = Point(51.50 - 25 / modelLonScale, 35.66 - 15 / 111320.0)
        });
        Assert.Equal(HttpStatusCode.Created, tr1.StatusCode);
        Assert.Equal(HttpStatusCode.Created, tr2.StatusCode);

        var capture = await editor.PostJsonAsync("/api/v1/templates/from-branch", new
        {
            branchId, parentFeatureId = parentId, childFeatureIds = new[] { tr1.Json.GetProperty("id").GetGuid(), tr2.Json.GetProperty("id").GetGuid() },
            name = "قالب دو ترانس آزمون", description = "کپچر از مدل ترسیم‌شده"
        });
        Assert.Equal(HttpStatusCode.Created, capture.StatusCode);
        var templateId = capture.Json.GetProperty("id").GetGuid();
        Assert.Equal(substationId, capture.Json.GetProperty("typeId").GetGuid());
        Assert.Equal("regional", capture.Json.GetProperty("defaults").GetProperty("ownership").GetString());
        var components = capture.Json.GetProperty("composite").GetProperty("components").EnumerateArray().ToList();
        Assert.Equal(2, components.Count);
        Assert.All(components, c => Assert.Equal(transformerId, c.GetProperty("typeId").GetGuid()));
        Assert.Equal("Point", components[0].GetProperty("relativeGeometry").GetProperty("type").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostJsonAsync("/api/v1/templates/from-branch", new { branchId, parentFeatureId = parentId, childFeatureIds = new[] { tr1.Json.GetProperty("id").GetGuid() }, name = "غیرمجاز" })).StatusCode);
        var listedTemplates = await editor.GetJsonAsync($"/api/v1/templates?typeId={substationId}");
        Assert.Contains(listedTemplates.Json.GetProperty("items").EnumerateArray(), t => t.GetProperty("name").GetString() == "پست ۲۳۰ کیلوولت با دو ترانسفورماتور قدرت" && t.GetProperty("composite").ValueKind == JsonValueKind.Object);

        // Stamp the template: drawing only the parent polygon creates both transformers at their saved relative offsets.
        var stampedPolygon = Polygon((51.465, 35.655), (51.475, 35.655), (51.475, 35.665), (51.465, 35.665));
        var stamped = await editor.PostJsonAsync("/api/v1/features", new
        {
            branchId, typeId = substationId, templateId, businessCode = "S-TPL2", attrs = new { }, geometry = stampedPolygon
        });
        Assert.Equal(HttpStatusCode.Created, stamped.StatusCode);
        Assert.Equal("S-TPL2", stamped.Json.GetProperty("properties").GetProperty("businessCode").GetString());
        var branchFeatures = (await editor.GetJsonAsync($"/api/v1/features?branchId={branchId}")).Json.GetProperty("features").EnumerateArray().ToList();
        var stampedChildren = branchFeatures.Where(f => f.GetProperty("properties").GetProperty("typeCode").GetString() == "transformer" && f.GetProperty("properties").GetProperty("businessCode").GetString()!.StartsWith("S-TPL2-")).ToList();
        Assert.Equal(2, stampedChildren.Count);
        var childCodes = stampedChildren.Select(f => f.GetProperty("properties").GetProperty("businessCode").GetString()).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { "S-TPL2-1", "S-TPL2-2" }, childCodes);
        var cooling = stampedChildren.Select(f => f.GetProperty("properties").GetProperty("attrs").GetProperty("cooling").GetString()).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { "onaf", "onan" }, cooling);
        var childGeoms = stampedChildren.Select(f => f.GetProperty("geometry").GetProperty("coordinates").EnumerateArray().Select(v => v.GetDouble()).ToArray()).ToList();
        Assert.Contains(childGeoms, c => Math.Abs(c[0] - (51.47 + 25 / (111320.0 * Math.Cos(35.66 * Math.PI / 180)))) < 1e-6 && Math.Abs(c[1] - (35.66 + 15 / 111320.0)) < 1e-6);
        Assert.Contains(childGeoms, c => Math.Abs(c[0] - (51.47 - 25 / (111320.0 * Math.Cos(35.66 * Math.PI / 180)))) < 1e-6 && Math.Abs(c[1] - (35.66 - 15 / 111320.0)) < 1e-6);
        Assert.All(stampedChildren, f => Assert.True(f.GetProperty("properties").GetProperty("isLocal").GetBoolean()));
    }
}
