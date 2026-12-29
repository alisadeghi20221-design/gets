using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using WebGis.Host.Common;
using WebGis.Host.Data;
using WebGis.Host.Gateway;

namespace WebGis.Host.Modules;

public sealed record ExecuteReportRequest(JsonElement? Parameters);
public sealed record DeviceWriteRequest(string? Name, string? Username, string? HardwareId, string? CredentialToken, string? Password = null);
public sealed record DashboardCategoryWrite(string Key, string Title, int SortOrder = 0, bool IsActive = true);
public sealed record DashboardWrite(Guid CategoryId, string Key, string Title, string? Description, string BiDashboardId, int SortOrder = 0, bool IsActive = true, bool ShowTitle = false, bool ShowBorder = false, bool ShowNativeDateFilter = false, bool ShowManualDateFilter = false, int? RefreshSeconds = null);
public sealed record DashboardDisplayLinkRequest(string? DateFrom = null, string? DateTo = null);

public static partial class OperationsModule
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{0,99}$")]
    private static partial Regex KeyRegex();
    [GeneratedRegex(@"^[1-9][0-9]*$")]
    private static partial Regex PositiveIntRegex();

    public static IEndpointRouteBuilder MapOperationsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/reports", ListReports).RequireAuthorization();
        app.MapPost("/api/v1/reports/{code}/execute", ExecuteReport).RequireAuthorization();
        app.MapGet("/api/v1/dashboards", ListDashboards).RequireAuthorization();
        app.MapPost("/api/v1/dashboards/{key}/display-link", CreateDisplayLink).RequireAuthorization();
        app.MapGet("/api/v1/dashboards/embed", EmbedDashboard).AllowAnonymous();
        app.MapGet("/api/v1/devices", ListDevices).RequireAuthorization();
        app.MapPost("/api/v1/devices", CreateDevice).RequireAuthorization();
        app.MapPut("/api/v1/devices/{id:guid}", UpdateDevice).RequireAuthorization();
        app.MapDelete("/api/v1/devices/{id:guid}", DeleteDevice).RequireAuthorization();
        app.MapGet("/api/v1/devices/by-hardware/{hardwareId}", FindDeviceByHardware).RequireAuthorization();
        MapAdminDashboards(app);
        return app;
    }

    // ---------------------------------------------------------------- reports
    private static async Task<IResult> ListReports(HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Reports.Run", ct);
        var items = await db.ReportDefinitions.AsNoTracking().Where(r => r.Enabled).OrderBy(r => r.SortOrder)
            .Select(r => new { r.Code, r.Title, r.Description }).ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> ExecuteReport(string code, ExecuteReportRequest? request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Reports.Run", ct);
        var normalized = code.Trim().ToLowerInvariant();
        var definition = await db.ReportDefinitions.AsNoTracking().FirstOrDefaultAsync(r => r.Code == normalized && r.Enabled, ct)
                         ?? throw DomainException.NotFound("گزارش مورد نظر یافت نشد");
        var parameters = request?.Parameters is { ValueKind: JsonValueKind.Object } p ? p : JsonDocument.Parse("{}").RootElement;
        var generated = DateTime.UtcNow;
        var accessibleAreas = await AreasModule.AccessibleAreaIdsAsync(db, authz, ct);
        if (normalized == "overall") return Results.Ok(await ExecuteOverallAsync(db, parameters, generated, accessibleAreas, ct));
        if (normalized == "layer") return Results.Ok(await ExecuteLayerAsync(db, parameters, generated, accessibleAreas, ct));
        throw DomainException.NotFound("موتور این گزارش در نسخه فعلی پیاده‌سازی نشده است");
    }

    private static async Task<object> ExecuteOverallAsync(WebGisDbContext db, JsonElement parameters, DateTime generated, HashSet<Guid> accessibleAreas, CancellationToken ct)
    {
        var types = await db.EntityTypes.AsNoTracking().ToListAsync(ct);
        if (parameters.TryGetProperty("entityTypeCodes", out var codesEl) && codesEl.ValueKind == JsonValueKind.Array)
        {
            var selected = codesEl.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (selected.Count > 0) types = types.Where(t => selected.Contains(t.Code)).ToList();
        }
        var rows = new List<Dictionary<string, object?>>();
        foreach (var type in types.OrderBy(t => t.Title))
        {
            var heads = await db.FeatureHeads.AsNoTracking().Where(h => h.TypeId == type.Id && h.State == "Active" && h.AreaId != null && accessibleAreas.Contains(h.AreaId.Value)).ToListAsync(ct);
            if (heads.Count == 0) continue;
            rows.Add(new() { ["layerName"] = type.Title, ["operator"] = "تعداد تجهیزات", ["fieldName"] = "رکورد فعال", ["unit"] = "—", ["value"] = heads.Count });
            var schema = type.CurrentSchemaId;
            List<CatalogField> fields = schema is null ? [] : await db.Fields.AsNoTracking().Where(f => f.SchemaId == schema && (f.DataType == "integer" || f.DataType == "decimal")).OrderBy(f => f.SortOrder).ToListAsync(ct);
            foreach (var field in fields)
            {
                var values = new List<decimal>();
                foreach (var head in heads)
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(head.AttrsJson);
                        if (doc.RootElement.TryGetProperty(field.StableKey, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number)) values.Add(number);
                    }
                    catch { /* invalid legacy json is skipped */ }
                }
                if (values.Count == 0) continue;
                rows.Add(new() { ["layerName"] = type.Title, ["operator"] = "جمع", ["fieldName"] = field.Title, ["unit"] = field.Unit ?? "—", ["value"] = Math.Round(values.Sum(), 3) });
                rows.Add(new() { ["layerName"] = type.Title, ["operator"] = "میانگین", ["fieldName"] = field.Title, ["unit"] = field.Unit ?? "—", ["value"] = Math.Round(values.Average(), 3) });
                rows.Add(new() { ["layerName"] = type.Title, ["operator"] = "کمینه", ["fieldName"] = field.Title, ["unit"] = field.Unit ?? "—", ["value"] = Math.Round(values.Min(), 3) });
                rows.Add(new() { ["layerName"] = type.Title, ["operator"] = "بیشینه", ["fieldName"] = field.Title, ["unit"] = field.Unit ?? "—", ["value"] = Math.Round(values.Max(), 3) });
            }
        }
        return new
        {
            title = "گزارش کلی",
            columns = new[] { new { key = "layerName", title = "لایه" }, new { key = "operator", title = "عملگر" }, new { key = "fieldName", title = "فیلد/شاخص" }, new { key = "unit", title = "واحد" }, new { key = "value", title = "مقدار" } },
            rows, generatedAtUtc = generated
        };
    }

    private static async Task<object> ExecuteLayerAsync(WebGisDbContext db, JsonElement parameters, DateTime generated, HashSet<Guid> accessibleAreas, CancellationToken ct)
    {
        string? typeCode = null, fieldKey = null;
        if (parameters.TryGetProperty("entityTypeCode", out var tc) && tc.ValueKind == JsonValueKind.String) typeCode = tc.GetString();
        if (parameters.TryGetProperty("fieldKey", out var fk) && fk.ValueKind == JsonValueKind.String) fieldKey = fk.GetString();
        if (string.IsNullOrWhiteSpace(typeCode) || string.IsNullOrWhiteSpace(fieldKey)) throw DomainException.BadRequest("انتخاب لایه و فیلد برای گزارش لایه اجباری است");
        var type = await db.EntityTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Code == typeCode, ct) ?? throw DomainException.NotFound("لایه/نوع موجودیت یافت نشد");
        var schemaId = type.CurrentSchemaId ?? throw DomainException.Domain("نوع موجودیت طرح‌واره ندارد");
        var field = await db.Fields.AsNoTracking().FirstOrDefaultAsync(f => f.SchemaId == schemaId && f.StableKey == fieldKey, ct) ?? throw DomainException.NotFound("فیلد انتخاب‌شده در طرح‌واره فعلی این لایه وجود ندارد");
        List<string>? selected = null;
        if (parameters.TryGetProperty("values", out var valuesEl) && valuesEl.ValueKind == JsonValueKind.Array)
        {
            selected = valuesEl.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!).ToList();
            if (selected.Count == 0) selected = null;
        }
        var heads = await db.FeatureHeads.AsNoTracking().Where(h => h.TypeId == type.Id && h.State == "Active" && h.AreaId != null && accessibleAreas.Contains(h.AreaId.Value)).ToListAsync(ct);
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var head in heads)
        {
            try
            {
                using var doc = JsonDocument.Parse(head.AttrsJson);
                if (!doc.RootElement.TryGetProperty(fieldKey, out var v)) continue;
                var text = v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.GetRawText();
                if (selected is not null && !selected.Contains(text, StringComparer.OrdinalIgnoreCase)) continue;
                counts[text] = counts.GetValueOrDefault(text) + 1;
            }
            catch { /* skip invalid legacy json */ }
        }
        var rows = counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key)
            .Select(kv => new Dictionary<string, object?> { ["value"] = kv.Key, ["count"] = kv.Value }).ToList();
        return new
        {
            title = $"گزارش لایه {type.Title} بر اساس فیلد {field.Title}",
            columns = new[] { new { key = "value", title = "مقدار فیلد" }, new { key = "count", title = "تعداد" } },
            rows, generatedAtUtc = generated
        };
    }

    // ---------------------------------------------------------------- dashboards
    private static object DashboardDto(DashboardItem d) => new
    {
        d.Id, d.Key, d.Title, d.Description, d.ShowTitle, d.ShowBorder, d.ShowNativeDateFilter, d.ShowManualDateFilter, d.RefreshSeconds, d.IsActive
    };

    private static async Task<IResult> ListDashboards(HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Dashboards.View", ct);
        var categories = await db.DashboardCategories.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.SortOrder).ThenBy(c => c.Title).ToListAsync(ct);
        var dashboards = await db.Dashboards.AsNoTracking().Where(d => d.IsActive).OrderBy(d => d.SortOrder).ThenBy(d => d.Title).ToListAsync(ct);
        var result = categories.Select(c => new { c.Id, c.Key, c.Title, c.SortOrder, dashboards = dashboards.Where(d => d.CategoryId == c.Id).Select(DashboardDto) })
            .Where(c => c.dashboards.Any()).ToList();
        return Results.Ok(new { categories = result });
    }

    private static async Task<IResult> CreateDisplayLink(string key, DashboardDisplayLinkRequest? request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, IConfiguration configuration, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Dashboards.View", ct);
        var dashboard = await db.Dashboards.AsNoTracking().FirstOrDefaultAsync(d => d.Key == key && d.IsActive, ct) ?? throw DomainException.NotFound("داشبوردی با این کلید یافت نشد");
        var category = await db.DashboardCategories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == dashboard.CategoryId && c.IsActive, ct) ?? throw DomainException.NotFound("دسته داشبورد فعال نیست");
        var ttl = Math.Clamp(configuration.GetValue("Dashboard:LinkTtlMinutes", 10), 1, 60);
        var expires = DateTime.UtcNow.AddMinutes(ttl);
        static string? NormalizeDate(string? value) => DateTime.TryParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed) ? parsed.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null;
        var dateFrom = NormalizeDate(request?.DateFrom);
        var dateTo = NormalizeDate(request?.DateTo);
        var payload = JsonSerializer.Serialize(new { key = dashboard.Key, bi = dashboard.BiDashboardId, exp = expires, nonce = Guid.NewGuid().ToString("N"), from = dateFrom, to = dateTo }, ApiJson.Options);
        var encoded = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(payload));
        var secret = configuration["Dashboard:LinkSigningKey"] ?? "webgis-dashboard-dev-link-key";
        var token = encoded + "." + Crypto.Hmac(encoded, secret);
        var baseUrl = configuration["Dashboard:BiBaseUrl"];
        var dateQuery = !string.IsNullOrWhiteSpace(baseUrl) && (dateFrom is not null || dateTo is not null)
            ? $"{(dateFrom is not null ? $"&date_from={Uri.EscapeDataString(dateFrom)}" : "")}{(dateTo is not null ? $"&date_to={Uri.EscapeDataString(dateTo)}" : "")}"
            : "";
        var url = !string.IsNullOrWhiteSpace(baseUrl)
            ? $"{baseUrl.TrimEnd('/')}/embed/{Uri.EscapeDataString(dashboard.Key)}?access_token={Uri.EscapeDataString(token)}{dateQuery}"
            : "/api/v1/dashboards/embed?token=" + Uri.EscapeDataString(token);
        return Results.Ok(new { key = dashboard.Key, url, showManualDateFilter = dashboard.ShowManualDateFilter, expiresAtUtc = expires, dateFrom, dateTo });
    }

    private static async Task<IResult> EmbedDashboard(string? token, WebGisDbContext db, IConfiguration configuration, HttpContext ctx, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token)) throw DomainException.BadRequest("پیوند نمایش داشبورد معتبر نیست");
        var parts = token.Split('.');
        if (parts.Length != 2 || !Crypto.FixedEquals(Crypto.Hmac(parts[0], configuration["Dashboard:LinkSigningKey"] ?? "webgis-dashboard-dev-link-key"), parts[1]))
            throw DomainException.Forbidden("پیوند نمایش داشبورد معتبر نیست");
        string key; DateTime exp; string? dateFrom; string? dateTo;
        try
        {
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(parts[0])));
            key = doc.RootElement.GetProperty("key").GetString() ?? "";
            exp = doc.RootElement.GetProperty("exp").GetDateTime();
            dateFrom = doc.RootElement.TryGetProperty("from", out var fromNode) ? fromNode.GetString() : null;
            dateTo = doc.RootElement.TryGetProperty("to", out var toNode) ? toNode.GetString() : null;
        }
        catch { throw DomainException.Forbidden("پیوند نمایش داشبورد معتبر نیست"); }
        if (exp <= DateTime.UtcNow) throw DomainException.Forbidden("مهلت پیوند نمایش داشبورد به پایان رسیده است");
        var dashboard = await db.Dashboards.AsNoTracking().FirstOrDefaultAsync(d => d.Key == key && d.IsActive, ct);
        if (dashboard is null) throw DomainException.NotFound("داشبورد فعال یافت نشد");
        var category = await db.DashboardCategories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == dashboard.CategoryId && c.IsActive, ct);
        if (category is null) throw DomainException.NotFound("دسته داشبورد فعال نیست");
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.Headers.Pragma = "no-cache";
        var html = $$"""
            <!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8"><title>{{System.Net.WebUtility.HtmlEncode(dashboard.Title)}}</title>
            <style>body{font-family:Tahoma,sans-serif;background:#f2f6f7;color:#17343b;padding:32px}.card{max-width:760px;margin:auto;background:#fff;border-radius:16px;padding:28px;box-shadow:0 12px 32px rgba(0,0,0,.08)}h1{font-size:20px}.meta{color:#6c8388;line-height:2}</style></head>
            <body><div class="card"><h1>{{System.Net.WebUtility.HtmlEncode(dashboard.Title)}}</h1><p class="meta">{{System.Net.WebUtility.HtmlEncode(dashboard.Description)}}</p>
            <p>دسته: {{System.Net.WebUtility.HtmlEncode(category.Title)}}</p>
            <p class="meta">این صفحه پیش‌نمایش امن پیوند موقت داشبورد است. سرویس تحلیل خارجی (BI) در این استقرار پیکربندی نشده است؛ برای اتصال واقعی مقدار <code>Dashboard:BiBaseUrl</code> تنظیم شود.</p>
            <p class="meta">فیلتر تاریخ (میلادی): {{System.Net.WebUtility.HtmlEncode(dateFrom ?? "—")}} تا {{System.Net.WebUtility.HtmlEncode(dateTo ?? "—")}}</p>
            <p class="meta">شناسه داشبورد تحلیلی: {{System.Net.WebUtility.HtmlEncode(dashboard.BiDashboardId)}} · اعتبار پیوند تا {{exp:O}}</p></div></body></html>
            """;
        return Results.Content(html, "text/html; charset=utf-8");
    }

    private static void MapAdminDashboards(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/admin").RequireAuthorization();
        g.MapGet("/dashboard-categories", async (HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, bool? includeInactive, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Dashboards.Manage", ct);
            var q = db.DashboardCategories.AsNoTracking();
            if (includeInactive != true) q = q.Where(c => c.IsActive);
            return Results.Ok(new { items = await q.OrderBy(c => c.SortOrder).ThenBy(c => c.Title).ToListAsync(ct) });
        });
        g.MapPost("/dashboard-categories", async (DashboardCategoryWrite request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Dashboards.Manage", ct);
            var key = ValidateDashboardKey(request.Key);
            var title = (request.Title ?? "").Trim();
            if (title.Length == 0) throw DomainException.BadRequest("عنوان دسته اجباری است");
            if (await db.DashboardCategories.AnyAsync(c => c.Key == key, ct)) throw DomainException.Conflict("دسته‌بندی تکراری است.", "duplicate_category");
            var c = new DashboardCategory { Key = key, Title = title, SortOrder = request.SortOrder, IsActive = request.IsActive };
            db.DashboardCategories.Add(c);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/admin/dashboard-categories/{c.Id}", c);
        });
        g.MapPut("/dashboard-categories/{id:guid}", async (Guid id, DashboardCategoryWrite request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Dashboards.Manage", ct);
            var c = await db.DashboardCategories.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("دسته‌بندی مورد نظر یافت نشد.");
            var key = ValidateDashboardKey(request.Key);
            if (await db.DashboardCategories.AnyAsync(x => x.Key == key && x.Id != id, ct)) throw DomainException.Conflict("دسته‌بندی تکراری است.", "duplicate_category");
            var title = (request.Title ?? "").Trim();
            if (title.Length == 0) throw DomainException.BadRequest("عنوان دسته اجباری است");
            c.Key = key; c.Title = title; c.SortOrder = request.SortOrder; c.IsActive = request.IsActive; c.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.Ok(c);
        });
        g.MapGet("/dashboards", async (HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, bool? includeInactive, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Dashboards.Manage", ct);
            var q = db.Dashboards.AsNoTracking();
            if (includeInactive != true) q = q.Where(d => d.IsActive);
            return Results.Ok(new { items = await q.OrderBy(d => d.SortOrder).ThenBy(d => d.Title).ToListAsync(ct) });
        });
        g.MapPost("/dashboards", async (DashboardWrite request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Dashboards.Manage", ct);
            await ValidateDashboardWriteAsync(db, request, null, ct);
            var d = new DashboardItem();
            ApplyDashboardWrite(d, request);
            db.Dashboards.Add(d);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/admin/dashboards/{d.Id}", d);
        });
        g.MapPut("/dashboards/{id:guid}", async (Guid id, DashboardWrite request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Dashboards.Manage", ct);
            var d = await db.Dashboards.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("گزارش مورد نظر یافت نشد.");
            await ValidateDashboardWriteAsync(db, request, id, ct);
            ApplyDashboardWrite(d, request);
            d.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.Ok(d);
        });
        g.MapDelete("/dashboards/{id:guid}", async (Guid id, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Dashboards.Manage", ct);
            var d = await db.Dashboards.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("گزارش مورد نظر یافت نشد.");
            d.IsActive = false; d.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }

    private static string ValidateDashboardKey(string? input)
    {
        var key = (input ?? "").Trim().ToLowerInvariant();
        if (!KeyRegex().IsMatch(key)) throw DomainException.BadRequest("کلید گزارش معتبر نیست.", "invalid_key");
        return key;
    }

    private static async Task ValidateDashboardWriteAsync(WebGisDbContext db, DashboardWrite r, Guid? id, CancellationToken ct)
    {
        var key = ValidateDashboardKey(r.Key);
        if (!await db.DashboardCategories.AnyAsync(c => c.Id == r.CategoryId, ct)) throw DomainException.BadRequest("دسته‌بندی مورد نظر یافت نشد.");
        if (string.IsNullOrWhiteSpace(r.Title)) throw DomainException.BadRequest("عنوان داشبورد اجباری است.");
        if (!PositiveIntRegex().IsMatch(r.BiDashboardId ?? "")) throw DomainException.BadRequest("شناسه داشبورد تحلیلی باید عدد صحیح مثبت باشد.");
        if (r.RefreshSeconds is not null && r.RefreshSeconds < 30) throw DomainException.BadRequest("فاصله تازه‌سازی خودکار باید دست‌کم ۳۰ ثانیه باشد.");
        if (await db.Dashboards.AnyAsync(d => d.Id != id && d.Key == key, ct) || await db.DashboardCategories.AnyAsync(c => c.Id != id && c.Key == key, ct))
            throw DomainException.Conflict("گزارش تکراری است.", "duplicate_dashboard");
        if (await db.Dashboards.AnyAsync(d => d.Id != id && d.BiDashboardId == r.BiDashboardId, ct)) throw DomainException.Conflict("داشبورد تحلیلی با این شناسه از قبل ثبت شده است.", "duplicate_bi_id");
    }

    private static void ApplyDashboardWrite(DashboardItem d, DashboardWrite r)
    {
        d.CategoryId = r.CategoryId; d.Key = ValidateDashboardKey(r.Key); d.Title = (r.Title ?? "").Trim(); d.Description = (r.Description ?? "").Trim();
        d.BiDashboardId = r.BiDashboardId; d.SortOrder = r.SortOrder; d.IsActive = r.IsActive; d.ShowTitle = r.ShowTitle; d.ShowBorder = r.ShowBorder;
        d.ShowNativeDateFilter = r.ShowNativeDateFilter; d.ShowManualDateFilter = r.ShowManualDateFilter; d.RefreshSeconds = r.RefreshSeconds;
    }

    // ---------------------------------------------------------------- devices
    private static object DeviceDto(DeviceRecord d) => new { d.Id, d.Name, d.Username, d.HardwareId, d.CreatedAtUtc, d.UpdatedAtUtc };

    private static async Task<IResult> ListDevices(HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Devices.Manage", ct);
        var items = await db.Devices.AsNoTracking().OrderByDescending(d => d.CreatedAtUtc).Select(d => new { d.Id, d.Name, d.Username, d.HardwareId, d.CreatedAtUtc, d.UpdatedAtUtc }).ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> CreateDevice(DeviceWriteRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Devices.Manage", ct);
        var name = (request.Name ?? "").Trim(); var username = (request.Username ?? "").Trim(); var hardwareId = (request.HardwareId ?? "").Trim();
        if (name.Length == 0) throw DomainException.BadRequest("نام دستگاه اجباری است");
        if (username.Length == 0) throw DomainException.BadRequest("نام کاربری دستگاه اجباری است");
        if (hardwareId.Length == 0) throw DomainException.BadRequest("شناسه سخت‌افزاری دستگاه اجباری است");
        if (await db.Devices.AnyAsync(d => d.HardwareId == hardwareId, ct)) throw DomainException.Conflict("دستگاه با این شناسه سخت‌افزاری از قبل ثبت شده است", "duplicate_hardware");
        var rawCredential = !string.IsNullOrWhiteSpace(request.CredentialToken) ? request.CredentialToken : !string.IsNullOrWhiteSpace(request.Password) ? request.Password : Crypto.NewToken(24);
        var device = new DeviceRecord { Name = name, Username = username, HardwareId = hardwareId, CredentialHash = HashDeviceCredential(rawCredential) };
        db.Devices.Add(device);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/devices/{device.Id}", new { device = DeviceDto(device), credentialToken = rawCredential });
    }

    private static async Task<IResult> UpdateDevice(Guid id, DeviceWriteRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Devices.Manage", ct);
        var device = await db.Devices.FirstOrDefaultAsync(d => d.Id == id, ct) ?? throw DomainException.NotFound("یافت نشد");
        if (!string.IsNullOrWhiteSpace(request.Name)) device.Name = request.Name.Trim();
        if (!string.IsNullOrWhiteSpace(request.Username)) device.Username = request.Username.Trim();
        if (!string.IsNullOrWhiteSpace(request.HardwareId))
        {
            var hw = request.HardwareId.Trim();
            if (await db.Devices.AnyAsync(d => d.Id != id && d.HardwareId == hw, ct)) throw DomainException.Conflict("دستگاه با این شناسه سخت‌افزاری از قبل ثبت شده است", "duplicate_hardware");
            device.HardwareId = hw;
        }
        string? rotated = null;
        var secret = !string.IsNullOrWhiteSpace(request.CredentialToken) ? request.CredentialToken : request.Password;
        if (!string.IsNullOrWhiteSpace(secret)) { rotated = secret; device.CredentialHash = HashDeviceCredential(secret); }
        device.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { device = DeviceDto(device), credentialToken = rotated });
    }

    private static async Task<IResult> DeleteDevice(Guid id, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Devices.Manage", ct);
        var device = await db.Devices.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (device is not null) { db.Devices.Remove(device); await db.SaveChangesAsync(ct); }
        return Results.NoContent();
    }

    private static async Task<IResult> FindDeviceByHardware(string hardwareId, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Devices.Manage", ct);
        var d = await db.Devices.AsNoTracking().FirstOrDefaultAsync(x => x.HardwareId == hardwareId, ct) ?? throw DomainException.NotFound("یافت نشد", "device_not_found");
        return Results.Ok(new { device = DeviceDto(d), credentialReference = "stored-hash-only" });
    }

    private static string HashDeviceCredential(string secret) => Crypto.Sha256("device:" + secret);
}
