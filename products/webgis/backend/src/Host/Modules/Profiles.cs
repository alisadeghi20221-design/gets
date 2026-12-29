using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WebGis.Host.Common;
using WebGis.Host.Data;
using WebGis.Host.Gateway;

namespace WebGis.Host.Modules;

public sealed record ProfileCreateRequest(string Name, string? Description, JsonElement? Content = null, bool IsDefault = false);
public sealed record ProfileUpdateRequest(string Name, string? Description, bool IsDefault = false);
public sealed record ProfileContentRequest(JsonElement Content);
public sealed record ProfileCopyRequest(string? Name, bool? MakeDefault = null);
public sealed record ProfilesDeleteRequest(Guid[] Ids);

public static class ProfilesModule
{
    public static IEndpointRouteBuilder MapProfilesEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/profiles").RequireAuthorization();
        g.MapGet("", List);
        g.MapGet("/{id:guid}", Get);
        g.MapPost("", Create);
        g.MapPut("/{id:guid}", UpdateMetadata);
        g.MapPut("/{id:guid}/content", UpdateContent);
        g.MapPost("/{id:guid}/copy", Copy);
        g.MapPost("/copy-system", CopySystem);
        g.MapDelete("", DeleteMany);
        return app;
    }

    private static object Dto(MapProfile p, Guid userId) => new
    {
        p.Id, p.Name, p.Description, p.OwnerId, p.IsSystem, p.IsDefault, isOwner = p.OwnerId == userId,
        p.Version, p.CreatedAtUtc, p.UpdatedAtUtc, content = ParseContent(p.ContentJson)
    };

    private static JsonElement ParseContent(string json)
    {
        try { return JsonDocument.Parse(json).RootElement.Clone(); }
        catch { return JsonDocument.Parse("{}").RootElement.Clone(); }
    }

    private static async Task<IResult> List(HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Map.Profiles", ct);
        var userId = ctx.User.UserId();
        var rows = await db.Profiles.AsNoTracking().Where(p => p.IsSystem || p.OwnerId == userId)
            .OrderByDescending(p => p.IsSystem).ThenByDescending(p => p.IsDefault).ThenBy(p => p.Name).ToListAsync(ct);
        return Results.Ok(new { items = rows.Select(p => Dto(p, userId)) });
    }

    private static async Task<IResult> Get(Guid id, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Map.Profiles", ct);
        var userId = ctx.User.UserId();
        var p = await db.Profiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && (x.IsSystem || x.OwnerId == userId), ct)
                ?? throw DomainException.NotFound("پروفایل یافت نشد");
        return Results.Ok(Dto(p, userId));
    }

    private static string ValidateName(string? name)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0) throw DomainException.BadRequest("نام فارسی پروفایل اجباری است");
        if (trimmed.Length > 200) throw DomainException.BadRequest("نام پروفایل حداکثر ۲۰۰ نویسه است");
        return trimmed;
    }

    /// <summary>Validates profile content shared by create and update. Personal maps store basemap + symbology overrides here.</summary>
    private static void ValidateContent(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Object) throw DomainException.BadRequest("محتوای پروفایل باید یک شیء JSON باشد");
        if (content.TryGetProperty("basemapId", out var basemapIdValue))
        {
            if (basemapIdValue.ValueKind == JsonValueKind.String)
            {
                if (!Guid.TryParse(basemapIdValue.GetString(), out _))
                    throw DomainException.BadRequest("شناسه نقشه پایه در پروفایل باید UUID معتبر یا null باشد");
            }
            else if (basemapIdValue.ValueKind != JsonValueKind.Null)
            {
                throw DomainException.BadRequest("شناسه نقشه پایه در پروفایل باید UUID معتبر یا null باشد");
            }
        }
        if (content.TryGetProperty("style", out var styleValue) && styleValue.ValueKind is not (JsonValueKind.Object or JsonValueKind.Null))
            throw DomainException.BadRequest("سیمبولوژی پروفایل باید یک شیء JSON باشد");
        if (content.GetRawText().Length > 2 * 1024 * 1024) throw DomainException.BadRequest("حجم محتوای پروفایل بیش از حد مجاز است");
    }

    private static async Task<IResult> Create(ProfileCreateRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Map.Profiles", ct);
        var userId = ctx.User.UserId();
        var name = ValidateName(request.Name);
        if (request.Content is { } content) ValidateContent(content);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (request.IsDefault)
        {
            var others = await db.Profiles.Where(x => x.OwnerId == userId && !x.IsSystem && x.IsDefault).ToListAsync(ct);
            foreach (var other in others) other.IsDefault = false;
            await db.SaveChangesAsync(ct);
        }
        var p = new MapProfile
        {
            OwnerId = userId, Name = name, Description = (request.Description ?? "").Trim(), IsSystem = false, IsDefault = request.IsDefault,
            ContentJson = request.Content is { } c ? c.GetRawText() : "{}", CreatedByUserId = userId, UpdatedByUserId = userId
        };
        db.Profiles.Add(p);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/v1/profiles/{p.Id}", Dto(p, userId));
    }

    private static async Task<IResult> UpdateMetadata(Guid id, ProfileUpdateRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Map.Profiles", ct);
        var userId = ctx.User.UserId();
        var p = await db.Profiles.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("پروفایل یافت نشد");
        if (p.OwnerId != userId)
        {
            if (!p.IsSystem) throw DomainException.Forbidden("ویرایش پروفایل دیگران مجاز نیست");
            await authz.RequireAsync("WebGIS.Administration.SystemProfile", ct);
        }
        var name = ValidateName(request.Name);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (request.IsDefault && !p.IsSystem && p.OwnerId == userId)
        {
            var others = await db.Profiles.Where(x => x.OwnerId == userId && !x.IsSystem && x.IsDefault && x.Id != id).ToListAsync(ct);
            foreach (var other in others) other.IsDefault = false;
            // The partial unique index is checked per statement; clear the previous default before promoting this profile.
            await db.SaveChangesAsync(ct);
        }
        p.Name = name;
        p.Description = (request.Description ?? "").Trim();
        if (!p.IsSystem) p.IsDefault = request.IsDefault;
        p.UpdatedAtUtc = DateTime.UtcNow;
        p.UpdatedByUserId = userId;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(Dto(p, userId));
    }

    private static async Task<IResult> UpdateContent(Guid id, ProfileContentRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Map.Profiles", ct);
        var userId = ctx.User.UserId();
        var p = await db.Profiles.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("پروفایل یافت نشد");
        if (p.OwnerId != userId)
        {
            if (!p.IsSystem) throw DomainException.Forbidden("ویرایش محتوای پروفایل دیگران مجاز نیست");
            await authz.RequireAsync("WebGIS.Administration.SystemProfile", ct);
        }
        ValidateContent(request.Content);
        var json = request.Content.GetRawText();
        p.ContentJson = json;
        p.Version++;
        p.UpdatedAtUtc = DateTime.UtcNow;
        p.UpdatedByUserId = userId;
        await db.SaveChangesAsync(ct);
        return Results.Ok(Dto(p, userId));
    }

    private static async Task<IResult> Copy(Guid id, ProfileCopyRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Map.Profiles", ct);
        var userId = ctx.User.UserId();
        var source = await db.Profiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && (x.IsSystem || x.OwnerId == userId), ct)
                     ?? throw DomainException.NotFound("پروفایل مبدأ یافت نشد");
        return await CopyCoreAsync(db, source, userId, request.Name, request.MakeDefault == true, ct);
    }

    private static async Task<IResult> CopySystem(ProfileCopyRequest request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Map.Profiles", ct);
        var userId = ctx.User.UserId();
        var source = await db.Profiles.AsNoTracking().FirstOrDefaultAsync(x => x.IsSystem, ct) ?? throw DomainException.NotFound("پروفایل پیش‌فرض سیستم یافت نشد");
        return await CopyCoreAsync(db, source, userId, request.Name ?? "ذخیره شده از پروفایل سیستم", request.MakeDefault == true, ct);
    }

    private static async Task<IResult> CopyCoreAsync(WebGisDbContext db, MapProfile source, Guid userId, string? requestedName, bool makeDefault, CancellationToken ct)
    {
        var name = ValidateName(string.IsNullOrWhiteSpace(requestedName) ? "کپی از " + source.Name : requestedName);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (makeDefault)
        {
            var others = await db.Profiles.Where(x => x.OwnerId == userId && !x.IsSystem && x.IsDefault).ToListAsync(ct);
            foreach (var other in others) other.IsDefault = false;
            await db.SaveChangesAsync(ct);
        }
        var copy = new MapProfile
        {
            OwnerId = userId, Name = name, Description = source.Description, IsSystem = false, IsDefault = makeDefault,
            ContentJson = source.ContentJson, Version = 1, CreatedByUserId = userId, UpdatedByUserId = userId
        };
        db.Profiles.Add(copy);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/v1/profiles/{copy.Id}", Dto(copy, userId));
    }

    private static async Task<IResult> DeleteMany([FromBody] ProfilesDeleteRequest? request, HttpContext ctx, WebGisAuthz authz, WebGisDbContext db, CancellationToken ct)
    {
        await authz.RequireAsync("WebGIS.Map.Profiles", ct);
        var userId = ctx.User.UserId();
        if (request?.Ids is null) throw DomainException.BadRequest("فهرست شناسه پروفایل‌ها برای حذف ارسال نشده است");
        var ids = request.Ids.Distinct().ToList();
        if (ids.Count == 0) return Results.NoContent();
        var rows = await db.Profiles.Where(p => ids.Contains(p.Id)).ToListAsync(ct);
        if (rows.Any(p => p.IsSystem)) throw DomainException.Domain("حذف پروفایل پیش‌فرض سیستم مجاز نیست");
        if (rows.Any(p => p.OwnerId != userId)) throw DomainException.Forbidden("حذف پروفایل کاربر دیگر مجاز نیست");
        db.Profiles.RemoveRange(rows);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
}
