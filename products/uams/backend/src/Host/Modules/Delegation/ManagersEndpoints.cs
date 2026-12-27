using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Audit;
using Uams.Host.Modules.Authorization;

namespace Uams.Host.Modules.Delegation;

public sealed record ManagerAssignRequest(Guid UserId);

public static class ManagersEndpoints
{
    public static IEndpointRouteBuilder MapManagersEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/managers").WithTags("Managers");
        g.MapGet("/subsystems", ListSubsystems).RequireAuthorization();
        g.MapGet("/export", Export).RequireAuthorization();
        g.MapGet("/{subsystemId:guid}/managers", ListManagers).RequireAuthorization();
        g.MapPost("/{subsystemId:guid}/managers", Assign).RequireAuthorization();
        g.MapDelete("/{subsystemId:guid}/managers/{userId:guid}", Remove).RequireAuthorization();
        g.MapGet("/{subsystemId:guid}/users", ListUsers).RequireAuthorization();
        g.MapGet("/{subsystemId:guid}/groups", ListGroups).RequireAuthorization();
        return app;
    }

    private static async Task<IResult> ListSubsystems(HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Managers", ct);
        var actorId = ctx.User.UserId();
        var managed = await authz.GetManagedSubsystemIdsAsync(actorId, ct);
        var subsystems = await db.Subsystems.AsNoTracking().OrderBy(x => x.Title).ToListAsync(ct);
        var counts = await db.SubsystemManagers.AsNoTracking().GroupBy(x => x.SubsystemId).Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return Results.Ok(new { subsystems = subsystems.Select(s => new { s.Id, s.Code, s.Title, s.RequiresEditor, managerCount = counts.GetValueOrDefault(s.Id), canManage = managed.Contains(s.Id) }) });
    }

    private static async Task<IResult> Export(HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Managers", ct);
        var rows = await (from m in db.SubsystemManagers.AsNoTracking()
                          join u in db.Users.AsNoTracking() on m.UserId equals u.Id
                          join s in db.Subsystems.AsNoTracking() on m.SubsystemId equals s.Id
                          orderby s.Title, u.DisplayName
                          select new { Subsystem = s.Title, Username = u.UserName, DisplayName = u.DisplayName, m.AppointedAtUtc }).ToListAsync(ct);
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("مدیران"); ws.RightToLeft = true;
        var headers = new[] { "زیرسامانه", "نام کاربری", "نام نمایشی", "تاریخ انتصاب (UTC)" };
        for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
        ws.Row(1).Style.Font.Bold = true;
        var r = 2;
        foreach (var row in rows) { ws.Cell(r, 1).Value = row.Subsystem; ws.Cell(r, 2).Value = row.Username ?? ""; ws.Cell(r, 3).Value = row.DisplayName; ws.Cell(r, 4).Value = row.AppointedAtUtc.ToString("yyyy-MM-dd HH:mm"); r++; }
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return Results.File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "managers.xlsx");
    }

    private static async Task<IResult> ListManagers(Guid subsystemId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Managers", ct);
        if (!await db.Subsystems.AnyAsync(x => x.Id == subsystemId, ct)) throw DomainException.NotFound("زیرسامانه یافت نشد");
        var actorId = ctx.User.UserId();
        var canManage = await authz.CanManageSubsystemAsync(actorId, subsystemId, ct);
        var rows = await (from m in db.SubsystemManagers.AsNoTracking()
                          join u in db.Users.AsNoTracking() on m.UserId equals u.Id
                          where m.SubsystemId == subsystemId
                          orderby u.DisplayName
                          select new { u.Id, username = u.UserName, u.DisplayName, u.IsActive, m.AppointedAtUtc }).ToListAsync(ct);
        return Results.Ok(new { managers = rows, canManage, canRemove = await authz.IsSuperAdminAsync(actorId, ct) });
    }

    private static async Task<IResult> Assign(Guid subsystemId, ManagerAssignRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Managers", ct);
        var actorId = ctx.User.UserId();
        var actorIsSuper = await authz.IsSuperAdminAsync(actorId, ct);
        var subsystem = await db.Subsystems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == subsystemId, ct) ?? throw DomainException.NotFound("زیرسامانه یافت نشد");
        if (!actorIsSuper && !await authz.IsManagerAsync(actorId, subsystemId, ct))
            throw DomainException.Forbidden("فقط مدیر ارشد یا مدیر فعلی زیرسامانه می‌تواند برای همان زیرسامانه مدیر تعیین کند");
        var target = await db.Users.FirstOrDefaultAsync(x => x.Id == request.UserId, ct) ?? throw DomainException.NotFound("کاربر یافت نشد");
        if (target.IsSuperAdmin || target.IsSystemAccount) throw DomainException.Domain("حساب‌های ویژه سازمان قابل انتصاب به عنوان مدیر زیرسامانه نیستند");
        if (target.SubsystemId != subsystemId) throw DomainException.Domain("مدیر جدید باید از کاربران همان زیرسامانه باشد");
        if (!target.IsActive || (target.ExpiresAtUtc is not null && target.ExpiresAtUtc <= DateTime.UtcNow))
            throw DomainException.Domain("کاربر غیرفعال یا منقضی‌شده قابل انتصاب به عنوان مدیر نیست");
        if (await db.SubsystemManagers.AnyAsync(x => x.SubsystemId == subsystemId && x.UserId == target.Id, ct))
            return Results.Ok(new { message = "کاربر از قبل مدیر این زیرسامانه است" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.SubsystemManagers.Add(new SubsystemManager { SubsystemId = subsystemId, UserId = target.Id, AppointedAtUtc = DateTime.UtcNow, AppointedByUserId = actorId });
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "ManagerAssigned", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "user", SubjectId = target.Id.ToString(), SubjectTitle = target.UserName ?? "",
            Description = $"کاربر «{target.UserName}» به عنوان مدیر زیرسامانه «{subsystem.Title}» تعیین شد.",
            DetailsJson = JsonSerializer.Serialize(new { subsystemId, userId = target.Id })
        }, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
    }

    private static async Task<IResult> Remove(Guid subsystemId, Guid userId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Managers", ct);
        if (!await authz.IsSuperAdminAsync(ctx.User.UserId(), ct)) throw DomainException.Forbidden("فقط مدیر ارشد می‌تواند سمت مدیریتی را از یک فرد بگیرد");
        var assignment = await db.SubsystemManagers.FirstOrDefaultAsync(x => x.SubsystemId == subsystemId && x.UserId == userId, ct);
        if (assignment is null) return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
        var subsystem = await db.Subsystems.AsNoTracking().FirstAsync(x => x.Id == subsystemId, ct);
        var target = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.SubsystemManagers.Remove(assignment);
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "ManagerRemoved", ActorUserId = ctx.User.UserId(), ActorUsername = ctx.User.UserName(),
            SubjectType = "user", SubjectId = userId.ToString(), SubjectTitle = target?.UserName ?? "",
            Description = $"سمت مدیریتی کاربر «{target?.UserName}» در زیرسامانه «{subsystem.Title}» لغو شد؛ حساب کاربری و سایر دسترسی‌ها حذف نشدند.",
            DetailsJson = JsonSerializer.Serialize(new { subsystemId, userId })
        }, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
    }

    private static async Task<IResult> ListUsers(Guid subsystemId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Managers", ct);
        var users = await db.Users.AsNoTracking().Where(x => x.SubsystemId == subsystemId && !x.IsSystemAccount)
            .OrderBy(x => x.DisplayName).Select(x => new { x.Id, username = x.UserName, x.DisplayName, x.IsActive, x.IsEditor, x.ExpiresAtUtc }).ToListAsync(ct);
        return Results.Ok(new { users });
    }

    private static async Task<IResult> ListGroups(Guid subsystemId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Managers", ct);
        var groups = await db.Groups.AsNoTracking().Where(x => x.SubsystemId == subsystemId).OrderBy(x => x.NameFa)
            .Select(x => new { x.Id, x.NameFa, x.NameEn }).ToListAsync(ct);
        return Results.Ok(new { groups });
    }
}
