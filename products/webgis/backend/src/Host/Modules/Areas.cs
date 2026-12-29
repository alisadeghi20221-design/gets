using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using WebGis.Host.Common;
using WebGis.Host.Data;
using WebGis.Host.Gateway;

namespace WebGis.Host.Modules;

public sealed record AreaWriteRequest(string? Code, string? Title, string? ActivityCode, Guid? ParentAreaId = null, string? Description = null, bool IsActive = true, int SortOrder = 0);

public static partial class AreasModule
{
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]{1,59}$")]
    private static partial Regex CodeRegex();

    public static IEndpointRouteBuilder MapAreasEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/areas", ListAccessible).RequireAuthorization();
        var admin = app.MapGroup("/api/v1/admin/areas").RequireAuthorization();
        admin.MapGet("", ListAll);
        admin.MapPost("", Create);
        admin.MapPut("/{id:guid}", Update);
        admin.MapDelete("/{id:guid}", Delete);
        return app;
    }

    public static Task<List<CatalogArea>> LoadActiveAreasAsync(WebGisDbContext db, CancellationToken ct = default) =>
        db.Areas.AsNoTracking().Where(a => a.IsActive).OrderBy(a => a.SortOrder).ThenBy(a => a.Title).ToListAsync(ct);

    public static async Task<HashSet<Guid>> AccessibleAreaIdsAsync(WebGisDbContext db, WebGisAuthz authz, CancellationToken ct = default)
    {
        var areas = await LoadActiveAreasAsync(db, ct);
        var layers = await db.Layers.AsNoTracking().OrderBy(l => l.SortOrder).ToListAsync(ct);
        return await WebGisFeatureAccess.AccessibleAreaIdsAsync(authz, areas, layers, ct);
    }

    private static object Dto(CatalogArea area) => new
    {
        area.Id, area.Code, area.Title, area.ActivityCode, area.ParentAreaId, area.Description, area.IsActive, area.SortOrder
    };

    private static async Task<IResult> ListAccessible(WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Map.View", ct);
        var areas = await LoadActiveAreasAsync(db, ct);
        var accessible = await authz.AccessibleAreaIdsAsync(areas, ct);
        return Results.Ok(new { items = areas.Where(a => accessible.Contains(a.Id)).Select(Dto) });
    }

    private static async Task<IResult> ListAll(WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Administration.Settings", ct);
        var areas = await db.Areas.AsNoTracking().OrderBy(a => a.SortOrder).ThenBy(a => a.Title).ToListAsync(ct);
        return Results.Ok(new { items = areas.Select(Dto) });
    }

    private static async Task<IResult> Create(AreaWriteRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Administration.Settings", ct);
        var (code, title, activityCode) = Validate(request);
        if (await db.Areas.AnyAsync(a => a.Code == code, ct)) throw DomainException.Conflict("امور با این کد از قبل وجود دارد", "duplicate_area");
        if (await db.Areas.AnyAsync(a => a.ActivityCode == activityCode, ct)) throw DomainException.Conflict("این کد فعالیت UAMS قبلاً به امور دیگری متصل شده است", "duplicate_area_activity");
        await ValidateParentAsync(db, request.ParentAreaId, null, ct);
        var now = DateTime.UtcNow;
        var area = new CatalogArea
        {
            Code = code, Title = title, ActivityCode = activityCode, ParentAreaId = request.ParentAreaId, Description = (request.Description ?? "").Trim(),
            IsActive = request.IsActive, SortOrder = request.SortOrder, CreatedAtUtc = now, UpdatedAtUtc = now
        };
        db.Areas.Add(area);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/areas/{area.Id}", Dto(area));
    }

    private static async Task<IResult> Update(Guid id, AreaWriteRequest request, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Administration.Settings", ct);
        var area = await db.Areas.FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw DomainException.NotFound("امور یافت نشد");
        var (code, title, activityCode) = Validate(request);
        if (await db.Areas.AnyAsync(a => a.Id != id && a.Code == code, ct)) throw DomainException.Conflict("امور با این کد از قبل وجود دارد", "duplicate_area");
        if (await db.Areas.AnyAsync(a => a.Id != id && a.ActivityCode == activityCode, ct)) throw DomainException.Conflict("این کد فعالیت UAMS قبلاً به امور دیگری متصل شده است", "duplicate_area_activity");
        await ValidateParentAsync(db, request.ParentAreaId, id, ct);
        area.Code = code; area.Title = title; area.ActivityCode = activityCode; area.ParentAreaId = request.ParentAreaId;
        area.Description = (request.Description ?? "").Trim(); area.IsActive = request.IsActive; area.SortOrder = request.SortOrder; area.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.Ok(Dto(area));
    }

    private static async Task<IResult> Delete(Guid id, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Administration.Settings", ct);
        var area = await db.Areas.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (area is null) return Results.NoContent();
        if (await db.FeatureHeads.AnyAsync(f => f.AreaId == id, ct)) throw DomainException.Conflict("امور دارای تجهیزات است و حذف نمی‌شود؛ آن را غیرفعال کنید", "area_in_use");
        if (await db.Areas.AnyAsync(a => a.ParentAreaId == id, ct)) throw DomainException.Conflict("امور دارای زیرمجموعه است و حذف نمی‌شود؛ ابتدا زیرمجموعه‌ها را جابه‌جا یا حذف کنید", "area_in_use");
        db.Areas.Remove(area);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static (string Code, string Title, string ActivityCode) Validate(AreaWriteRequest request)
    {
        var code = (request.Code ?? "").Trim();
        var title = (request.Title ?? "").Trim();
        var activity = (request.ActivityCode ?? "").Trim();
        if (!CodeRegex().IsMatch(code)) throw DomainException.BadRequest("کد امور معتبر نیست");
        if (title.Length == 0) throw DomainException.BadRequest("عنوان امور اجباری است");
        if (activity.Length == 0 || activity.Length > 160) throw DomainException.BadRequest("کد فعالیت UAMS مربوط به امور اجباری است");
        return (code, title, activity);
    }

    private static async Task ValidateParentAsync(WebGisDbContext db, Guid? parentId, Guid? selfId, CancellationToken ct)
    {
        if (parentId is null) return;
        if (parentId == selfId) throw DomainException.Domain("امور نمی‌تواند والد خودش باشد");
        var parent = await db.Areas.AsNoTracking().FirstOrDefaultAsync(a => a.Id == parentId.Value, ct) ?? throw DomainException.BadRequest("امور والد یافت نشد");
        // Walk up the existing tree to reject cycles.
        var cursor = parent;
        var guard = 0;
        while (cursor.ParentAreaId is not null && guard++ < 100)
        {
            if (cursor.ParentAreaId == selfId) throw DomainException.Domain("سلسله‌مراتب امور نمی‌تواند چرخه داشته باشد");
            cursor = await db.Areas.AsNoTracking().FirstOrDefaultAsync(a => a.Id == cursor.ParentAreaId.Value, ct);
            if (cursor is null) break;
        }
    }
}
