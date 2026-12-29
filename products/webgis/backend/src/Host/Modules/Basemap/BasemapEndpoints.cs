using System.Text.Json.Serialization;
using WebGis.Host.Common;
using WebGis.Host.Gateway;

namespace WebGis.Host.Modules.Basemap;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class BasemapDiscoverRequest
{
    public string? ConnectionKey { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class BasemapRevisionRequest
{
    public long Revision { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class BasemapConfirmPreviewRequest
{
    public long Revision { get; set; }
    public string? PreviewReceipt { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class BasemapCacheSettingsRequest
{
    public int? TtlSeconds { get; set; }
    public long? MaxBytes { get; set; }
}

public static class BasemapEndpoints
{
    public static IEndpointRouteBuilder MapBasemapEndpoints(this IEndpointRouteBuilder app)
    {
        var publicGroup = app.MapGroup("/api/webgis/v1").RequireAuthorization();

        publicGroup.MapGet("/basemaps", async (HttpContext ctx, BasemapCatalogService catalog, CancellationToken ct) =>
        {
            var items = await catalog.GetAuthorizedAsync(ctx.RequestServices.GetRequiredService<WebGisAuthz>(), ct);
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(new { items });
        });

        publicGroup.MapGet("/basemaps/{id:guid}/r/{revision}/tiles/{level}/{x}/{y}", async (
            Guid id, string revision, string level, string x, string y, HttpContext ctx,
            BasemapTileGateway gateway, WebGisAuthz authz, CancellationToken ct) =>
        {
            var result = await gateway.GetTileAsync(id, revision, level, x, y, authz, ctx.User.UserId(), ct);
            ctx.Response.Headers.CacheControl = "private, no-store";
            ctx.Response.Headers.Pragma = "no-cache";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            if (result.NoContent)
            {
                ctx.Response.StatusCode = 204;
                return Results.Empty;
            }
            return Results.Bytes(result.Bytes, result.ContentType);
        });

        publicGroup.MapPost("/print/plan", async (BasemapPrintPlanRequest request, BasemapPrintService print, CancellationToken ct) =>
            Results.Ok(await print.BuildPlanAsync(request, ct)));

        var admin = app.MapGroup("/api/webgis/v1/admin/basemaps").RequireAuthorization();

        admin.MapGet("", async (HttpContext ctx, WebGisAuthz authz, BasemapControlService control, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Administration.Layers", ct);
            var items = await control.ListAsync(ct);
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(new { items });
        });

        admin.MapGet("/connections", async (HttpContext ctx, WebGisAuthz authz, BasemapControlService control, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Administration.Layers", ct);
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(await control.GetConnectionsAsync());
        });

        admin.MapGet("/metrics", async (HttpContext ctx, WebGisAuthz authz, BasemapMetrics metrics, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Administration.Layers", ct);
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(metrics.Snapshot());
        });

        admin.MapGet("/cache-settings", async (HttpContext ctx, WebGisAuthz authz, BasemapControlService control, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Administration.Layers", ct);
            var settings = await control.GetCacheSettingsAsync(ct);
            ctx.Response.Headers.ETag = settings.ETag;
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(settings);
        });

        admin.MapPut("/cache-settings", async (BasemapCacheSettingsRequest request, HttpContext ctx, WebGisAuthz authz, BasemapControlService control, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Administration.Layers", ct);
            var expected = BasemapControlService.ParseIfMatch(ctx, allowZero: true);
            var settings = await control.UpdateCacheSettingsAsync(request.TtlSeconds, request.MaxBytes, expected, ct);
            ctx.Response.Headers.ETag = settings.ETag;
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(settings);
        });

        admin.MapPost("/discover", async (BasemapDiscoverRequest request, HttpContext ctx, WebGisAuthz authz, BasemapControlService control, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Administration.Layers", ct);
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(await control.DiscoverAsync(request.ConnectionKey, ct));
        });

        admin.MapPost("", async (BasemapWriteRequest request, HttpContext ctx, WebGisAuthz authz, BasemapControlService control, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Administration.Layers", ct);
            var detail = await control.CreateAsync(request, ct);
            ctx.Response.Headers.ETag = detail.ETag;
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Created($"/api/webgis/v1/admin/basemaps/{detail.Id}", detail);
        });

        admin.MapGet("/{id:guid}", async (Guid id, HttpContext ctx, WebGisAuthz authz, BasemapControlService control, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Administration.Layers", ct);
            var detail = await control.GetAsync(id, ct);
            ctx.Response.Headers.ETag = detail.ETag;
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(detail);
        });

        admin.MapPut("/{id:guid}/draft", async (Guid id, BasemapWriteRequest request, HttpContext ctx, WebGisAuthz authz, BasemapControlService control, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Administration.Layers", ct);
            var expected = BasemapControlService.ParseIfMatch(ctx);
            var detail = await control.UpdateDraftAsync(id, expected, request, ct);
            ctx.Response.Headers.ETag = detail.ETag;
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(detail);
        });

        admin.MapPost("/{id:guid}/test", async (Guid id, BasemapRevisionRequest request, HttpContext ctx, WebGisAuthz authz, BasemapControlService control, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Administration.Layers", ct);
            var expected = BasemapControlService.ParseIfMatch(ctx);
            var result = await control.TestAsync(id, request.Revision, expected, ct);
            var detail = await control.GetAsync(id, ct);
            ctx.Response.Headers.ETag = detail.ETag;
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(result);
        });

        admin.MapGet("/{id:guid}/preview/{revision}/{level}/{x}/{y}", async (
            Guid id, string revision, string level, string x, string y, HttpContext ctx,
            WebGisAuthz authz, BasemapControlService control, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Administration.Layers", ct);
            var preview = await control.PreviewAsync(id, revision, level, x, y, ct);
            ctx.Response.Headers.CacheControl = "private, no-store";
            ctx.Response.Headers.Pragma = "no-cache";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["X-Basemap-Preview-Receipt"] = preview.Receipt;
            return Results.Bytes(preview.Bytes, preview.ContentType);
        });

        admin.MapPost("/{id:guid}/confirm-preview", async (Guid id, BasemapConfirmPreviewRequest request, HttpContext ctx, WebGisAuthz authz, BasemapControlService control, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Administration.Layers", ct);
            var expected = BasemapControlService.ParseIfMatch(ctx);
            var detail = await control.ConfirmPreviewAsync(id, request.Revision, request.PreviewReceipt, expected, ct);
            ctx.Response.Headers.ETag = detail.ETag;
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(detail);
        });

        admin.MapPost("/{id:guid}/publish", async (Guid id, BasemapRevisionRequest request, HttpContext ctx, WebGisAuthz authz, BasemapControlService control, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Administration.Layers", ct);
            var expected = BasemapControlService.ParseIfMatch(ctx);
            var detail = await control.PublishAsync(id, request.Revision, expected, ct);
            ctx.Response.Headers.ETag = detail.ETag;
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(detail);
        });

        admin.MapPost("/{id:guid}/disable", async (Guid id, HttpContext ctx, WebGisAuthz authz, BasemapControlService control, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Administration.Layers", ct);
            var expected = BasemapControlService.ParseIfMatch(ctx);
            var detail = await control.DisableAsync(id, expected, ct);
            ctx.Response.Headers.ETag = detail.ETag;
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(detail);
        });

        admin.MapPost("/{id:guid}/archive", async (Guid id, HttpContext ctx, WebGisAuthz authz, BasemapControlService control, CancellationToken ct) =>
        {
            await authz.RequireAsync("WebGIS.Administration.Layers", ct);
            var expected = BasemapControlService.ParseIfMatch(ctx);
            var detail = await control.ArchiveAsync(id, expected, ct);
            ctx.Response.Headers.ETag = detail.ETag;
            ctx.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(detail);
        });

        return app;
    }
}
