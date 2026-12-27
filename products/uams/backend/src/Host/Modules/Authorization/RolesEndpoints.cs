using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Audit;

namespace Uams.Host.Modules.Authorization;

public sealed record RoleWriteRequest(Guid? SubsystemId, string NameFa, string NameEn);
public sealed record RoleUserRequest(Guid UserId);
public sealed record RoleGroupRequest(Guid GroupId);

public static class RolesEndpoints
{
    public static IEndpointRouteBuilder MapRolesEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/roles").WithTags("Roles");
        g.MapGet("", List).RequireAuthorization();
        g.MapGet("/export", Export).RequireAuthorization();
        g.MapPost("", Create).RequireAuthorization();
        g.MapGet("/{id:guid}", GetDetail).RequireAuthorization();
        g.MapPut("/{id:guid}", Update).RequireAuthorization();
        g.MapDelete("/{id:guid}", Delete).RequireAuthorization();
        g.MapPost("/{id:guid}/users", AddUser).RequireAuthorization();
        g.MapDelete("/{id:guid}/users/{userId:guid}", RemoveUser).RequireAuthorization();
        g.MapPost("/{id:guid}/groups", AddGroup).RequireAuthorization();
        g.MapDelete("/{id:guid}/groups/{groupId:guid}", RemoveGroup).RequireAuthorization();
        return app;
    }

    private sealed record RoleListQuery(string? Search, Guid? SubsystemId, int Page = 1, int PageSize = 20, string? SortBy = "nameFa", string? SortDir = "asc");

    private static async Task<IResult> List([AsParameters] RoleListQuery q, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Roles", ct);
        var managed = await authz.GetManagedSubsystemIdsAsync(ctx.User.UserId(), ct);
        var page = Math.Max(1, q.Page); var size = Math.Clamp(q.PageSize, 1, 100);
        var query = db.Roles.AsNoTracking().Where(x => managed.Contains(x.SubsystemId));
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var t = q.Search.Trim();
            query = query.Where(x => x.NameFa.Contains(t) || x.NameEn.Contains(t));
        }
        if (q.SubsystemId is not null) query = query.Where(x => x.SubsystemId == q.SubsystemId);
        var desc = string.Equals(q.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        query = (q.SortBy?.ToLowerInvariant()) switch
        {
            "nameen" => desc ? query.OrderByDescending(x => x.NameEn) : query.OrderBy(x => x.NameEn),
            "subsystem" => desc ? query.OrderByDescending(x => x.SubsystemId) : query.OrderBy(x => x.SubsystemId),
            _ => desc ? query.OrderByDescending(x => x.NameFa) : query.OrderBy(x => x.NameFa)
        };
        var total = await query.CountAsync(ct);
        var roles = await query.Skip((page - 1) * size).Take(size).ToListAsync(ct);
        var ids = roles.Select(x => x.Id).ToList();
        var userCounts = await db.UserRoles.AsNoTracking().Where(x => ids.Contains(x.RoleId)).GroupBy(x => x.RoleId).Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var groupCounts = await db.GroupRoles.AsNoTracking().Where(x => ids.Contains(x.RoleId)).GroupBy(x => x.RoleId).Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var activityCounts = await db.RolePermissions.AsNoTracking().Where(x => ids.Contains(x.RoleId)).GroupBy(x => x.RoleId).Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var subsystems = await db.Subsystems.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Title, ct);
        return Results.Ok(new
        {
            items = roles.Select(x => new { x.Id, x.NameFa, x.NameEn, x.SubsystemId, subsystemTitle = subsystems.GetValueOrDefault(x.SubsystemId, ""), userCount = userCounts.GetValueOrDefault(x.Id), groupCount = groupCounts.GetValueOrDefault(x.Id), activityCount = activityCounts.GetValueOrDefault(x.Id) }),
            total, page, pageSize = size
        });
    }

    private static async Task<IResult> Export([AsParameters] RoleListQuery q, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Roles", ct);
        var managed = await authz.GetManagedSubsystemIdsAsync(ctx.User.UserId(), ct);
        var roles = await db.Roles.AsNoTracking().Where(x => managed.Contains(x.SubsystemId)).OrderBy(x => x.NameFa).Take(5000).ToListAsync(ct);
        var subsystems = await db.Subsystems.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Title, ct);
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("نقش‌ها"); ws.RightToLeft = true;
        var headers = new[] { "نام فارسی", "نام انگلیسی", "زیرسامانه" };
        for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
        ws.Row(1).Style.Font.Bold = true;
        var r = 2;
        foreach (var role in roles) { ws.Cell(r, 1).Value = role.NameFa; ws.Cell(r, 2).Value = role.NameEn; ws.Cell(r, 3).Value = subsystems.GetValueOrDefault(role.SubsystemId, ""); r++; }
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return Results.File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "roles.xlsx");
    }

    private static (string Fa, string En, string NormFa, string NormEn) ValidateNames(string? nameFa, string? nameEn)
    {
        var fa = (nameFa ?? "").Trim(); var en = (nameEn ?? "").Trim();
        var errors = new Dictionary<string, string[]>();
        if (fa.Length == 0) errors["nameFa"] = ["نام فارسی نقش اجباری است"];
        else if (fa.Length > 50) errors["nameFa"] = ["نام فارسی نقش حداکثر ۵۰ نویسه است"];
        if (en.Length == 0) errors["nameEn"] = ["نام انگلیسی نقش اجباری است"];
        else if (en.Length > 50) errors["nameEn"] = ["نام انگلیسی نقش حداکثر ۵۰ نویسه است"];
        if (errors.Count > 0) throw DomainException.BadRequest("پارامتر های ارسالی معتبر نیستند", errors: errors);
        return (fa, en, PersianText.NormalizeName(fa), en.ToLowerInvariant());
    }

    private static async Task<IResult> Create(RoleWriteRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Roles", ct);
        if (request.SubsystemId is null) throw DomainException.BadRequest("زیرسامانه نقش اجباری است");
        var subsystem = await db.Subsystems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == request.SubsystemId, ct) ?? throw DomainException.NotFound("زیرسامانه یافت نشد");
        var actorId = ctx.User.UserId();
        if (!await authz.CanManageSubsystemAsync(actorId, subsystem.Id, ct)) throw DomainException.Forbidden("ایجاد نقش در این زیرسامانه در حوزه مسئولیت شما نیست");
        var (fa, en, normFa, normEn) = ValidateNames(request.NameFa, request.NameEn);
        if (await db.Roles.AnyAsync(x => x.NormalizedNameFa == normFa || x.NormalizedNameEn == normEn, ct))
            throw DomainException.Conflict("نقشی با این نام فارسی یا انگلیسی از قبل وجود دارد", "duplicate_role");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var role = new Role { Id = Guid.NewGuid(), SubsystemId = subsystem.Id, NameFa = fa, NameEn = en, NormalizedNameFa = normFa, NormalizedNameEn = normEn, CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow };
        db.Roles.Add(role);
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "RoleCreated", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "role", SubjectId = role.Id.ToString(), SubjectTitle = fa,
            Description = $"نقش «{fa}» ({en}) در زیرسامانه «{subsystem.Title}» ایجاد شد.", DetailsJson = JsonSerializer.Serialize(new { roleId = role.Id, subsystemId = subsystem.Id, fa, en })
        }, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Created($"/api/v1/roles/{role.Id}", new { role.Id, role.NameFa, role.NameEn, role.SubsystemId });
    }

    private static async Task<IResult> Update(Guid id, RoleWriteRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Roles", ct);
        var role = await db.Roles.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("نقش یافت نشد");
        if (!await authz.CanManageSubsystemAsync(ctx.User.UserId(), role.SubsystemId, ct)) throw DomainException.Forbidden("ویرایش این نقش در حوزه مسئولیت شما نیست");
        var (fa, en, normFa, normEn) = ValidateNames(request.NameFa, request.NameEn);
        if (await db.Roles.AnyAsync(x => x.Id != id && (x.NormalizedNameFa == normFa || x.NormalizedNameEn == normEn), ct))
            throw DomainException.Conflict("نقشی با این نام فارسی یا انگلیسی از قبل وجود دارد", "duplicate_role");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var oldFa = role.NameFa; var oldEn = role.NameEn;
        role.NameFa = fa; role.NameEn = en; role.NormalizedNameFa = normFa; role.NormalizedNameEn = normEn; role.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "RoleUpdated", ActorUserId = ctx.User.UserId(), ActorUsername = ctx.User.UserName(),
            SubjectType = "role", SubjectId = role.Id.ToString(), SubjectTitle = fa,
            Description = $"نقش «{oldFa}» ویرایش شد؛ نام فارسی «{fa}» و نام انگلیسی «{en}».",
            DetailsJson = JsonSerializer.Serialize(new { roleId = role.Id, before = new { nameFa = oldFa, nameEn = oldEn }, after = new { nameFa = fa, nameEn = en } })
        }, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد", role.Id, role.NameFa, role.NameEn });
    }

    private static async Task<IResult> Delete(Guid id, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Roles", ct);
        var role = await db.Roles.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("نقش یافت نشد");
        if (!await authz.CanManageSubsystemAsync(ctx.User.UserId(), role.SubsystemId, ct)) throw DomainException.Forbidden("حذف این نقش در حوزه مسئولیت شما نیست");
        var affectedUsers = await authz.GetRoleAffectedUserIdsAsync([role.Id], ct);
        var groupIds = await db.GroupRoles.Where(x => x.RoleId == role.Id).Select(x => x.GroupId).ToListAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Roles.Remove(role);
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "RoleDeleted", ActorUserId = ctx.User.UserId(), ActorUsername = ctx.User.UserName(),
            SubjectType = "role", SubjectId = role.Id.ToString(), SubjectTitle = role.NameFa,
            Description = $"نقش «{role.NameFa}» ({role.NameEn}) حذف شد و همه واگذاری‌های کاربر، گروه و مجوزهای وابسته از بین رفتند.",
            DetailsJson = JsonSerializer.Serialize(new { roleId = role.Id, subsystemId = role.SubsystemId, affectedUserIds = affectedUsers, groupIds })
        }, ct);
        await authz.MarkDirtyAsync(affectedUsers, role.SubsystemId, "RoleDeleted", true, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetDetail(Guid id, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Roles", ct);
        var role = await db.Roles.AsNoTracking().Include(x => x.Subsystem).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("نقش یافت نشد");
        if (!await authz.CanManageSubsystemAsync(ctx.User.UserId(), role.SubsystemId, ct)) throw DomainException.Forbidden("مشاهده این نقش در حوزه مسئولیت شما نیست");
        var users = await (from ur in db.UserRoles.AsNoTracking()
                           join u in db.Users.AsNoTracking() on ur.UserId equals u.Id
                           where ur.RoleId == id
                           orderby u.DisplayName
                           select new { u.Id, username = u.UserName, u.DisplayName, u.SubsystemId, u.IsActive }).ToListAsync(ct);
        var groups = await (from gr in db.GroupRoles.AsNoTracking()
                            join g in db.Groups.AsNoTracking() on gr.GroupId equals g.Id
                            where gr.RoleId == id
                            select new { g.Id, g.NameFa, g.NameEn, g.SubsystemId }).ToListAsync(ct);
        return Results.Ok(new { role.Id, role.NameFa, role.NameEn, role.SubsystemId, subsystemTitle = role.Subsystem?.Title, users, groups });
    }

    private static async Task<IResult> AddUser(Guid id, RoleUserRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Roles", ct);
        var role = await db.Roles.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("نقش یافت نشد");
        var user = await db.Users.FirstOrDefaultAsync(x => x.Id == request.UserId, ct) ?? throw DomainException.NotFound("کاربر یافت نشد");
        var actorId = ctx.User.UserId();
        if (!await authz.CanManageSubsystemAsync(actorId, role.SubsystemId, ct)) throw DomainException.Forbidden("مدیریت کاربران این نقش در اختیار مدیر زیرسامانه همان نقش است");
        if (user.IsSystemAccount || user.IsSuperAdmin) throw DomainException.Domain("حساب‌های ویژه سازمان قابل واگذاری در این فهرست نیستند");
        if (await db.UserRoles.AnyAsync(x => x.UserId == user.Id && x.RoleId == role.Id, ct)) return Results.Ok(new { message = "نقش از قبل به کاربر واگذار شده است" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = role.Id, CreatedAtUtc = DateTime.UtcNow, CreatedByUserId = actorId });
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "RoleAssigned", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "role", SubjectId = role.Id.ToString(), SubjectTitle = role.NameFa,
            Description = $"نقش «{role.NameFa}» به کاربر «{user.UserName}» واگذار شد.", DetailsJson = JsonSerializer.Serialize(new { roleId = role.Id, userId = user.Id })
        }, ct);
        await authz.MarkDirtyAsync([user.Id], role.SubsystemId, "RoleAssigned", false, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
    }

    private static async Task<IResult> RemoveUser(Guid id, Guid userId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Roles", ct);
        var role = await db.Roles.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("نقش یافت نشد");
        var user = await db.Users.FirstOrDefaultAsync(x => x.Id == userId, ct) ?? throw DomainException.NotFound("کاربر یافت نشد");
        if (!await authz.CanManageSubsystemAsync(ctx.User.UserId(), role.SubsystemId, ct)) throw DomainException.Forbidden("مدیریت کاربران این نقش در اختیار مدیر زیرسامانه همان نقش است");
        var assignment = await db.UserRoles.FirstOrDefaultAsync(x => x.UserId == userId && x.RoleId == role.Id, ct);
        if (assignment is null) return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.UserRoles.Remove(assignment);
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "RoleUnassigned", ActorUserId = ctx.User.UserId(), ActorUsername = ctx.User.UserName(),
            SubjectType = "role", SubjectId = role.Id.ToString(), SubjectTitle = role.NameFa,
            Description = $"نقش «{role.NameFa}» از کاربر «{user.UserName}» پس گرفته شد.", DetailsJson = JsonSerializer.Serialize(new { roleId = role.Id, userId = user.Id })
        }, ct);
        await authz.MarkDirtyAsync([user.Id], role.SubsystemId, "RoleUnassigned", true, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
    }

    private static async Task<IResult> AddGroup(Guid id, RoleGroupRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Roles", ct);
        var role = await db.Roles.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("نقش یافت نشد");
        var group = await db.Groups.FirstOrDefaultAsync(x => x.Id == request.GroupId, ct) ?? throw DomainException.NotFound("گروه یافت نشد");
        var actorId = ctx.User.UserId();
        if (!await authz.CanManageSubsystemAsync(actorId, role.SubsystemId, ct) || !await authz.CanManageSubsystemAsync(actorId, group.SubsystemId, ct))
            throw DomainException.Forbidden("این عملیات نیازمند اختیار مدیریت بر زیرسامانه نقش و گروه است");
        if (await db.GroupRoles.AnyAsync(x => x.GroupId == group.Id && x.RoleId == role.Id, ct)) return Results.Ok(new { message = "نقش از قبل به گروه واگذار شده است" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.GroupRoles.Add(new GroupRole { GroupId = group.Id, RoleId = role.Id, CreatedAtUtc = DateTime.UtcNow, CreatedByUserId = actorId });
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "GroupRoleAssigned", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "role", SubjectId = role.Id.ToString(), SubjectTitle = role.NameFa,
            Description = $"نقش «{role.NameFa}» به گروه «{group.NameFa}» واگذار شد.", DetailsJson = JsonSerializer.Serialize(new { roleId = role.Id, groupId = group.Id })
        }, ct);
        var members = await authz.GetGroupMemberIdsAsync([group.Id], ct);
        await authz.MarkDirtyAsync(members, role.SubsystemId, "GroupRoleAssigned", false, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
    }

    private static async Task<IResult> RemoveGroup(Guid id, Guid groupId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Roles", ct);
        var role = await db.Roles.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("نقش یافت نشد");
        var group = await db.Groups.FirstOrDefaultAsync(x => x.Id == groupId, ct) ?? throw DomainException.NotFound("گروه یافت نشد");
        var actorId = ctx.User.UserId();
        if (!await authz.CanManageSubsystemAsync(actorId, role.SubsystemId, ct) || !await authz.CanManageSubsystemAsync(actorId, group.SubsystemId, ct))
            throw DomainException.Forbidden("این عملیات نیازمند اختیار مدیریت بر زیرسامانه نقش و گروه است");
        var assignment = await db.GroupRoles.FirstOrDefaultAsync(x => x.GroupId == groupId && x.RoleId == role.Id, ct);
        if (assignment is null) return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
        var members = await authz.GetGroupMemberIdsAsync([group.Id], ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.GroupRoles.Remove(assignment);
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "GroupRoleRemoved", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "role", SubjectId = role.Id.ToString(), SubjectTitle = role.NameFa,
            Description = $"نقش «{role.NameFa}» از گروه «{group.NameFa}» پس گرفته شد.", DetailsJson = JsonSerializer.Serialize(new { roleId = role.Id, groupId = group.Id })
        }, ct);
        await authz.MarkDirtyAsync(members, role.SubsystemId, "GroupRoleRemoved", true, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
    }
}
