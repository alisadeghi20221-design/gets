using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Audit;

namespace Uams.Host.Modules.Authorization;

public sealed record GroupWriteRequest(Guid? SubsystemId, string NameFa, string NameEn);
public sealed record GroupMemberRequest(Guid UserId);
public sealed record GroupRoleRequest(Guid RoleId);

public static class GroupsEndpoints
{
    public static IEndpointRouteBuilder MapGroupsEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/groups").WithTags("Groups");
        g.MapGet("", List).RequireAuthorization();
        g.MapGet("/export", Export).RequireAuthorization();
        g.MapPost("", Create).RequireAuthorization();
        g.MapGet("/{id:guid}", GetDetail).RequireAuthorization();
        g.MapPut("/{id:guid}", Update).RequireAuthorization();
        g.MapDelete("/{id:guid}", Delete).RequireAuthorization();
        g.MapGet("/{id:guid}/eligible-users", EligibleUsers).RequireAuthorization();
        g.MapPost("/{id:guid}/members", AddMember).RequireAuthorization();
        g.MapDelete("/{id:guid}/members/{userId:guid}", RemoveMember).RequireAuthorization();
        g.MapPost("/{id:guid}/roles", AddRole).RequireAuthorization();
        g.MapDelete("/{id:guid}/roles/{roleId:guid}", RemoveRole).RequireAuthorization();
        return app;
    }

    private sealed record GroupListQuery(string? Search, Guid? SubsystemId, int Page = 1, int PageSize = 20, string? SortBy = "nameFa", string? SortDir = "asc");

    private static async Task<IResult> List([AsParameters] GroupListQuery q, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Groups", ct);
        var managed = await authz.GetManagedSubsystemIdsAsync(ctx.User.UserId(), ct);
        var page = Math.Max(1, q.Page); var size = Math.Clamp(q.PageSize, 1, 100);
        var query = db.Groups.AsNoTracking().Where(x => managed.Contains(x.SubsystemId));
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
        var groups = await query.Skip((page - 1) * size).Take(size).ToListAsync(ct);
        var ids = groups.Select(x => x.Id).ToList();
        var counts = await db.UserGroups.AsNoTracking().Where(x => ids.Contains(x.GroupId)).GroupBy(x => x.GroupId).Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var roleCounts = await db.GroupRoles.AsNoTracking().Where(x => ids.Contains(x.GroupId)).GroupBy(x => x.GroupId).Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var subsystems = await db.Subsystems.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Title, ct);
        return Results.Ok(new
        {
            items = groups.Select(x => new { x.Id, x.NameFa, x.NameEn, x.SubsystemId, subsystemTitle = subsystems.GetValueOrDefault(x.SubsystemId, ""), memberCount = counts.GetValueOrDefault(x.Id), roleCount = roleCounts.GetValueOrDefault(x.Id) }),
            total, page, pageSize = size
        });
    }

    private static async Task<IResult> Export([AsParameters] GroupListQuery q, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Groups", ct);
        var managed = await authz.GetManagedSubsystemIdsAsync(ctx.User.UserId(), ct);
        var groups = await db.Groups.AsNoTracking().Where(x => managed.Contains(x.SubsystemId)).OrderBy(x => x.NameFa).Take(5000).ToListAsync(ct);
        var subsystems = await db.Subsystems.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Title, ct);
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("گروه‌ها"); ws.RightToLeft = true;
        var headers = new[] { "نام فارسی", "نام انگلیسی", "زیرسامانه" };
        for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
        ws.Row(1).Style.Font.Bold = true;
        var r = 2;
        foreach (var group in groups)
        {
            ws.Cell(r, 1).Value = group.NameFa; ws.Cell(r, 2).Value = group.NameEn; ws.Cell(r, 3).Value = subsystems.GetValueOrDefault(group.SubsystemId, ""); r++;
        }
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return Results.File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "groups.xlsx");
    }

    private static (string Fa, string En, string NormFa, string NormEn) ValidateNames(string? nameFa, string? nameEn)
    {
        var fa = (nameFa ?? "").Trim(); var en = (nameEn ?? "").Trim();
        var errors = new Dictionary<string, string[]>();
        if (fa.Length == 0) errors["nameFa"] = ["نام فارسی گروه اجباری است"];
        else if (fa.Length > 50) errors["nameFa"] = ["نام فارسی گروه حداکثر ۵۰ نویسه است"];
        if (en.Length == 0) errors["nameEn"] = ["نام انگلیسی گروه اجباری است"];
        else if (en.Length > 50) errors["nameEn"] = ["نام انگلیسی گروه حداکثر ۵۰ نویسه است"];
        if (errors.Count > 0) throw DomainException.BadRequest("پارامتر های ارسالی معتبر نیستند", errors: errors);
        return (fa, en, PersianText.NormalizeName(fa), en.ToLowerInvariant());
    }

    private static async Task<IResult> Create(GroupWriteRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Groups", ct);
        if (request.SubsystemId is null) throw DomainException.BadRequest("زیرسامانه گروه اجباری است");
        var subsystem = await db.Subsystems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == request.SubsystemId, ct) ?? throw DomainException.NotFound("زیرسامانه یافت نشد");
        var actorId = ctx.User.UserId();
        if (!await authz.CanManageSubsystemAsync(actorId, subsystem.Id, ct)) throw DomainException.Forbidden("ایجاد گروه در این زیرسامانه در حوزه مسئولیت شما نیست");
        var (fa, en, normFa, normEn) = ValidateNames(request.NameFa, request.NameEn);
        if (await db.Groups.AnyAsync(x => x.NormalizedNameFa == normFa || x.NormalizedNameEn == normEn, ct))
            throw DomainException.Conflict("گروهی با این نام فارسی یا انگلیسی از قبل وجود دارد", "duplicate_group");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var group = new Group { Id = Guid.NewGuid(), SubsystemId = subsystem.Id, NameFa = fa, NameEn = en, NormalizedNameFa = normFa, NormalizedNameEn = normEn, CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow };
        db.Groups.Add(group);
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "GroupCreated", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "group", SubjectId = group.Id.ToString(), SubjectTitle = fa,
            Description = $"گروه «{fa}» ({en}) در زیرسامانه «{subsystem.Title}» ایجاد شد.", DetailsJson = JsonSerializer.Serialize(new { groupId = group.Id, subsystemId = subsystem.Id, fa, en })
        }, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Created($"/api/v1/groups/{group.Id}", new { group.Id, group.NameFa, group.NameEn, group.SubsystemId });
    }

    private static async Task<IResult> Update(Guid id, GroupWriteRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Groups", ct);
        var group = await db.Groups.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("گروه یافت نشد");
        if (!await authz.CanManageSubsystemAsync(ctx.User.UserId(), group.SubsystemId, ct)) throw DomainException.Forbidden("ویرایش این گروه در حوزه مسئولیت شما نیست");
        var (fa, en, normFa, normEn) = ValidateNames(request.NameFa, request.NameEn);
        if (await db.Groups.AnyAsync(x => x.Id != id && (x.NormalizedNameFa == normFa || x.NormalizedNameEn == normEn), ct))
            throw DomainException.Conflict("گروهی با این نام فارسی یا انگلیسی از قبل وجود دارد", "duplicate_group");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var oldFa = group.NameFa; var oldEn = group.NameEn;
        group.NameFa = fa; group.NameEn = en; group.NormalizedNameFa = normFa; group.NormalizedNameEn = normEn; group.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "GroupUpdated", ActorUserId = ctx.User.UserId(), ActorUsername = ctx.User.UserName(),
            SubjectType = "group", SubjectId = group.Id.ToString(), SubjectTitle = fa,
            Description = $"گروه «{oldFa}» ویرایش شد؛ نام فارسی «{fa}» و نام انگلیسی «{en}».",
            DetailsJson = JsonSerializer.Serialize(new { groupId = group.Id, before = new { nameFa = oldFa, nameEn = oldEn }, after = new { nameFa = fa, nameEn = en } })
        }, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد", group.Id, group.NameFa, group.NameEn });
    }

    private static async Task<IResult> Delete(Guid id, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Groups", ct);
        var group = await db.Groups.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("گروه یافت نشد");
        if (!await authz.CanManageSubsystemAsync(ctx.User.UserId(), group.SubsystemId, ct)) throw DomainException.Forbidden("حذف این گروه در حوزه مسئولیت شما نیست");
        var members = await authz.GetGroupMemberIdsAsync([group.Id], ct);
        var roleIds = await db.GroupRoles.Where(x => x.GroupId == group.Id).Select(x => x.RoleId).ToListAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Groups.Remove(group);
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "GroupDeleted", ActorUserId = ctx.User.UserId(), ActorUsername = ctx.User.UserName(),
            SubjectType = "group", SubjectId = group.Id.ToString(), SubjectTitle = group.NameFa,
            Description = $"گروه «{group.NameFa}» ({group.NameEn}) حذف شد و همه عضویت‌ها و تخصیص‌های وابسته از بین رفتند.",
            DetailsJson = JsonSerializer.Serialize(new { groupId = group.Id, subsystemId = group.SubsystemId, memberIds = members, roleIds })
        }, ct);
        await authz.MarkDirtyAsync(members, group.SubsystemId, "GroupDeleted", true, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetDetail(Guid id, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Groups", ct);
        var group = await db.Groups.AsNoTracking().Include(x => x.Subsystem).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("گروه یافت نشد");
        if (!await authz.CanManageSubsystemAsync(ctx.User.UserId(), group.SubsystemId, ct)) throw DomainException.Forbidden("مشاهده این گروه در حوزه مسئولیت شما نیست");
        var members = await (from ug in db.UserGroups.AsNoTracking()
                             join u in db.Users.AsNoTracking() on ug.UserId equals u.Id
                             where ug.GroupId == id
                             orderby u.DisplayName
                             select new { u.Id, username = u.UserName, u.DisplayName, u.SubsystemId, u.IsActive, u.IsEditor }).ToListAsync(ct);
        var roles = await (from gr in db.GroupRoles.AsNoTracking()
                           join r in db.Roles.AsNoTracking() on gr.RoleId equals r.Id
                           where gr.GroupId == id
                           select new { r.Id, r.NameFa, r.NameEn, r.SubsystemId }).ToListAsync(ct);
        return Results.Ok(new { group.Id, group.NameFa, group.NameEn, group.SubsystemId, subsystemTitle = group.Subsystem?.Title, members, roles });
    }

    private static async Task<IResult> EligibleUsers(Guid id, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Groups", ct);
        var group = await db.Groups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("گروه یافت نشد");
        var actorId = ctx.User.UserId();
        if (!await authz.CanManageSubsystemAsync(actorId, group.SubsystemId, ct)) throw DomainException.Forbidden("این گروه در حوزه مسئولیت شما نیست");
        var managed = await authz.GetManagedSubsystemIdsAsync(actorId, ct);
        var existing = await db.UserGroups.AsNoTracking().Where(x => x.GroupId == id).Select(x => x.UserId).ToListAsync(ct);
        var now = DateTime.UtcNow;
        var users = await db.Users.AsNoTracking()
            .Where(u => managed.Contains(u.SubsystemId) && u.IsActive && !u.IsSystemAccount && !u.IsSuperAdmin && !existing.Contains(u.Id) && (u.ExpiresAtUtc == null || u.ExpiresAtUtc > now))
            .OrderBy(u => u.DisplayName).Select(u => new { u.Id, username = u.UserName, u.DisplayName, u.SubsystemId }).ToListAsync(ct);
        return Results.Ok(new { users });
    }

    private static async Task<IResult> AddMember(Guid id, GroupMemberRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Groups", ct);
        var group = await db.Groups.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("گروه یافت نشد");
        var user = await db.Users.FirstOrDefaultAsync(x => x.Id == request.UserId, ct) ?? throw DomainException.NotFound("کاربر یافت نشد");
        if (user.IsSystemAccount || user.IsSuperAdmin) throw DomainException.Domain("حساب‌های ویژه سازمان قابل عضویت در گروه نیستند");
        var actorId = ctx.User.UserId();
        if (!await authz.CanManageSubsystemAsync(actorId, user.SubsystemId, ct) || !await authz.CanManageSubsystemAsync(actorId, group.SubsystemId, ct))
            throw DomainException.Forbidden("برای عضویت در گروه، مدیر باید بر زیرسامانه کاربر و زیرسامانه گروه اختیار داشته باشد");
        if (await db.UserGroups.AnyAsync(x => x.GroupId == id && x.UserId == user.Id, ct)) return Results.Ok(new { message = "کاربر از قبل عضو این گروه است" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.UserGroups.Add(new UserGroup { UserId = user.Id, GroupId = group.Id, CreatedAtUtc = DateTime.UtcNow, CreatedByUserId = actorId });
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "GroupMembershipAdded", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "group", SubjectId = group.Id.ToString(), SubjectTitle = group.NameFa,
            Description = $"کاربر «{user.UserName}» به گروه «{group.NameFa}» افزوده شد.", DetailsJson = JsonSerializer.Serialize(new { groupId = group.Id, userId = user.Id })
        }, ct);
        await authz.MarkDirtyAsync([user.Id], group.SubsystemId, "GroupMembershipAdded", false, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
    }

    private static async Task<IResult> RemoveMember(Guid id, Guid userId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Groups", ct);
        var group = await db.Groups.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("گروه یافت نشد");
        var user = await db.Users.FirstOrDefaultAsync(x => x.Id == userId, ct) ?? throw DomainException.NotFound("کاربر یافت نشد");
        var actorId = ctx.User.UserId();
        if (!await authz.CanManageSubsystemAsync(actorId, user.SubsystemId, ct) || !await authz.CanManageSubsystemAsync(actorId, group.SubsystemId, ct))
            throw DomainException.Forbidden("برای حذف عضویت گروهی، مدیر باید بر زیرسامانه کاربر و زیرسامانه گروه اختیار داشته باشد");
        var membership = await db.UserGroups.FirstOrDefaultAsync(x => x.GroupId == id && x.UserId == userId, ct);
        if (membership is null) return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.UserGroups.Remove(membership);
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "GroupMembershipRemoved", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "group", SubjectId = group.Id.ToString(), SubjectTitle = group.NameFa,
            Description = $"کاربر «{user.UserName}» از گروه «{group.NameFa}» حذف شد.", DetailsJson = JsonSerializer.Serialize(new { groupId = group.Id, userId = user.Id })
        }, ct);
        await authz.MarkDirtyAsync([user.Id], group.SubsystemId, "GroupMembershipRemoved", true, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
    }

    private static async Task<IResult> AddRole(Guid id, GroupRoleRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Groups", ct);
        var group = await db.Groups.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("گروه یافت نشد");
        var role = await db.Roles.FirstOrDefaultAsync(x => x.Id == request.RoleId, ct) ?? throw DomainException.NotFound("نقش یافت نشد");
        var actorId = ctx.User.UserId();
        if (!await authz.CanManageSubsystemAsync(actorId, group.SubsystemId, ct) || !await authz.CanManageSubsystemAsync(actorId, role.SubsystemId, ct))
            throw DomainException.Forbidden("تغییر نقش‌های گروه نیازمند اختیار مدیریت بر زیرسامانه گروه و نقش است");
        if (await db.GroupRoles.AnyAsync(x => x.GroupId == id && x.RoleId == role.Id, ct)) return Results.Ok(new { message = "نقش از قبل به گروه واگذار شده است" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.GroupRoles.Add(new GroupRole { GroupId = group.Id, RoleId = role.Id, CreatedAtUtc = DateTime.UtcNow, CreatedByUserId = actorId });
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "GroupRoleAssigned", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "group", SubjectId = group.Id.ToString(), SubjectTitle = group.NameFa,
            Description = $"نقش «{role.NameFa}» به گروه «{group.NameFa}» واگذار شد.", DetailsJson = JsonSerializer.Serialize(new { groupId = group.Id, roleId = role.Id })
        }, ct);
        var members = await authz.GetGroupMemberIdsAsync([group.Id], ct);
        await authz.MarkDirtyAsync(members, role.SubsystemId, "GroupRoleAssigned", false, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
    }

    private static async Task<IResult> RemoveRole(Guid id, Guid roleId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Groups", ct);
        var group = await db.Groups.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw DomainException.NotFound("گروه یافت نشد");
        var role = await db.Roles.FirstOrDefaultAsync(x => x.Id == roleId, ct) ?? throw DomainException.NotFound("نقش یافت نشد");
        var actorId = ctx.User.UserId();
        if (!await authz.CanManageSubsystemAsync(actorId, group.SubsystemId, ct) || !await authz.CanManageSubsystemAsync(actorId, role.SubsystemId, ct))
            throw DomainException.Forbidden("تغییر نقش‌های گروه نیازمند اختیار مدیریت بر زیرسامانه گروه و نقش است");
        var assignment = await db.GroupRoles.FirstOrDefaultAsync(x => x.GroupId == id && x.RoleId == roleId, ct);
        if (assignment is null) return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
        var members = await authz.GetGroupMemberIdsAsync([group.Id], ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.GroupRoles.Remove(assignment);
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "GroupRoleRemoved", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "group", SubjectId = group.Id.ToString(), SubjectTitle = group.NameFa,
            Description = $"نقش «{role.NameFa}» از گروه «{group.NameFa}» پس گرفته شد.", DetailsJson = JsonSerializer.Serialize(new { groupId = group.Id, roleId = role.Id })
        }, ct);
        await authz.MarkDirtyAsync(members, role.SubsystemId, "GroupRoleRemoved", true, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
    }
}
