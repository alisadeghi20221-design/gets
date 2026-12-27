using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Applications;
using Uams.Host.Modules.Audit;
using Uams.Host.Modules.Authorization;

namespace Uams.Host.Modules.Activities;

public sealed record GrantUsersRequest(Guid[] UserIds, bool IncludeDescendants = false);
public sealed record RevokeUsersRequest(Guid[] UserIds);
public sealed record GroupGrantRequest(Guid GroupId, bool IncludeDescendants = false);
public sealed record GroupRevokeRequest(Guid GroupId);
public sealed record RoleGrantRequest(Guid RoleId);

public static class ActivityGrantEndpoints
{
    public static IEndpointRouteBuilder MapActivityGrantEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/activities/{activityId:guid}").WithTags("ActivityPermissions");
        g.MapGet("/users", GetUsers).RequireAuthorization();
        g.MapGet("/eligible-users", GetEligibleUsers).RequireAuthorization();
        g.MapPost("/users/grant", GrantUsers).RequireAuthorization();
        g.MapPost("/users/revoke", RevokeUsers).RequireAuthorization();
        g.MapGet("/groups", GetGroups).RequireAuthorization();
        g.MapPost("/groups/grant", GrantGroup).RequireAuthorization();
        g.MapPost("/groups/revoke", RevokeGroup).RequireAuthorization();
        g.MapGet("/roles", GetRoles).RequireAuthorization();
        g.MapPost("/roles", GrantRole).RequireAuthorization();
        g.MapDelete("/roles/{roleId:guid}", RemoveRole).RequireAuthorization();
        g.MapGet("/history", GetHistory).RequireAuthorization();
        return app;
    }

    private static async Task<(Activity Activity, Guid ActorId)> RequireManagerAsync(Guid activityId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Activities", ct);
        var actorId = ctx.User.UserId();
        var activity = await db.Activities.AsNoTracking().Include(a => a.Subsystem).FirstOrDefaultAsync(a => a.Id == activityId, ct)
                       ?? throw DomainException.NotFound("فعالیت یافت نشد");
        if (!await authz.CanManageSubsystemAsync(actorId, activity.SubsystemId, ct))
            throw DomainException.Forbidden("این فعالیت در حوزه مدیریت شما نیست");
        return (activity, actorId);
    }

    private static async Task<IResult> GetUsers(Guid activityId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        var (activity, _) = await RequireManagerAsync(activityId, ctx, db, authz, ct);
        await authz.RefreshDirtyForSubsystemAsync(activity.SubsystemId, ct);
        var now = DateTime.UtcNow;
        var rows = await (from ep in db.EffectivePermissions.AsNoTracking()
                          join u in db.Users.AsNoTracking() on ep.UserId equals u.Id
                          where ep.ActivityId == activityId && ep.SubsystemId == activity.SubsystemId && ep.HasPermission && u.IsActive && !u.IsSystemAccount &&
                                (u.ExpiresAtUtc == null || u.ExpiresAtUtc > now)
                          orderby u.DisplayName
                          select new
                          {
                              userId = u.Id, username = u.UserName, displayName = u.DisplayName, u.IsEditor,
                              u.AccountType, expiresAtUtc = u.ExpiresAtUtc,
                              isManager = db.SubsystemManagers.Any(m => m.SubsystemId == activity.SubsystemId && m.UserId == u.Id)
                          }).ToListAsync(ct);
        return Results.Ok(new { users = rows });
    }

    private static async Task<IResult> GetEligibleUsers(Guid activityId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        var (activity, actorId) = await RequireManagerAsync(activityId, ctx, db, authz, ct);
        var managed = await authz.GetManagedSubsystemIdsAsync(actorId, ct);
        var now = DateTime.UtcNow;
        var candidates = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && !u.IsSystemAccount && !u.IsSuperAdmin && managed.Contains(u.SubsystemId) && (u.ExpiresAtUtc == null || u.ExpiresAtUtc > now))
            .OrderBy(u => u.DisplayName).ToListAsync(ct);
        var eligible = new List<object>();
        foreach (var user in candidates)
        {
            await authz.EnsureAccessAsync(user.Id, activity.SubsystemId, ct: ct);
            var has = await db.EffectivePermissions.AsNoTracking().AnyAsync(x => x.UserId == user.Id && x.SubsystemId == activity.SubsystemId && x.ActivityId == activityId && x.HasPermission, ct);
            if (has) continue;
            eligible.Add(new { userId = user.Id, username = user.UserName, displayName = user.DisplayName, subsystemId = user.SubsystemId, isEditor = user.IsEditor });
        }
        return Results.Ok(new { users = eligible });
    }

    private static async Task<IResult> GrantUsers(Guid activityId, GrantUsersRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        var (activity, actorId) = await RequireManagerAsync(activityId, ctx, db, authz, ct);
        var ids = (request.UserIds ?? []).Distinct().ToList();
        if (ids.Count == 0) throw DomainException.BadRequest("حداقل یک کاربر برای اعطای دسترسی انتخاب کنید");
        var now = DateTime.UtcNow;
        var actorIsSuper = await authz.IsSuperAdminAsync(actorId, ct);
        var users = await db.Users.Where(u => ids.Contains(u.Id)).ToListAsync(ct);
        if (users.Count != ids.Count) throw DomainException.NotFound("یکی از کاربران انتخاب‌شده یافت نشد");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var user in users)
        {
            if (user.IsSystemAccount || user.IsSuperAdmin) throw DomainException.Domain("حساب‌های ویژه سازمان قابل تخصیص در این فهرست نیستند");
            if (!actorIsSuper && !await authz.CanManageSubsystemAsync(actorId, user.SubsystemId, ct))
                throw DomainException.Forbidden("مدیریت کاربر انتخاب‌شده در حوزه مسئولیت شما نیست");
            if (!user.IsActive || (user.ExpiresAtUtc is not null && user.ExpiresAtUtc <= now))
                throw DomainException.Domain($"کاربر «{user.UserName}» فعال یا منقضی‌نشده نیست");
            await authz.EnsureAccessAsync(user.Id, activity.SubsystemId, ct: ct);
            var currentlyHas = await db.EffectivePermissions.AsNoTracking().AnyAsync(x => x.UserId == user.Id && x.SubsystemId == activity.SubsystemId && x.ActivityId == activityId && x.HasPermission, ct);
            if (currentlyHas) throw DomainException.Domain($"کاربر «{user.UserName}» در حال حاضر به فعالیت «{activity.Title}» دسترسی دارد");
            var permission = await db.UserPermissions.FirstOrDefaultAsync(x => x.UserId == user.Id && x.ActivityId == activityId, ct);
            if (permission is null)
            {
                db.UserPermissions.Add(new UserPermission { UserId = user.Id, ActivityId = activityId, Effect = PermissionEffect.Grant, IncludeDescendants = request.IncludeDescendants, UpdatedAtUtc = now, UpdatedByUserId = actorId });
            }
            else
            {
                permission.Effect = PermissionEffect.Grant;
                permission.IncludeDescendants = request.IncludeDescendants;
                permission.UpdatedAtUtc = now;
                permission.UpdatedByUserId = actorId;
            }
        }
        await db.SaveChangesAsync(ct);
        foreach (var user in users)
        {
            await audit.AppendChangeAsync(new ChangeLog
            {
                ChangeType = "PermissionGranted", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
                SubjectType = "user", SubjectId = user.Id.ToString(), SubjectTitle = user.UserName ?? "",
                Description = $"اعطای دسترسی فعالیت «{activity.Title}» در زیرسامانه «{activity.Subsystem!.Title}» به کاربر «{user.UserName}»" +
                              (request.IncludeDescendants ? " همراه با زیرمجموعه‌ها." : " بدون زیرمجموعه‌ها."),
                DetailsJson = JsonSerializer.Serialize(new { activityId, activityTitle = activity.Title, userId = user.Id, includeDescendants = request.IncludeDescendants })
            }, ct);
        }
        await authz.MarkDirtyAsync(users.Select(u => u.Id), activity.SubsystemId, "PermissionGranted", false, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد", count = users.Count });
    }

    private static async Task<IResult> RevokeUsers(Guid activityId, RevokeUsersRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        var (activity, actorId) = await RequireManagerAsync(activityId, ctx, db, authz, ct);
        var ids = (request.UserIds ?? []).Distinct().ToList();
        if (ids.Count == 0) throw DomainException.BadRequest("حداقل یک کاربر برای لغو دسترسی انتخاب کنید");
        var actorIsSuper = await authz.IsSuperAdminAsync(actorId, ct);
        var users = await db.Users.Where(u => ids.Contains(u.Id)).ToListAsync(ct);
        if (users.Count != ids.Count) throw DomainException.NotFound("یکی از کاربران انتخاب‌شده یافت نشد");
        if (!actorIsSuper)
        {
            var managerIds = await db.SubsystemManagers.Where(x => x.SubsystemId == activity.SubsystemId && ids.Contains(x.UserId)).Select(x => x.UserId).ToListAsync(ct);
            if (managerIds.Count > 0)
                throw DomainException.Forbidden("در انتخاب گروهی، لغو دسترسی مدیران فقط توسط مدیر ارشد مجاز است");
        }
        var now = DateTime.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var user in users)
        {
            if (user.IsSystemAccount || user.IsSuperAdmin) throw DomainException.Domain("حساب‌های ویژه سازمان قابل تغییر از این فهرست نیستند");
            if (!actorIsSuper && !await authz.CanManageSubsystemAsync(actorId, user.SubsystemId, ct))
                throw DomainException.Forbidden("مدیریت کاربر انتخاب‌شده در حوزه مسئولیت شما نیست");
            var permission = await db.UserPermissions.FirstOrDefaultAsync(x => x.UserId == user.Id && x.ActivityId == activityId, ct);
            if (permission is null)
                db.UserPermissions.Add(new UserPermission { UserId = user.Id, ActivityId = activityId, Effect = PermissionEffect.Deny, IncludeDescendants = true, UpdatedAtUtc = now, UpdatedByUserId = actorId });
            else
            {
                permission.Effect = PermissionEffect.Deny;
                permission.IncludeDescendants = true;
                permission.UpdatedAtUtc = now;
                permission.UpdatedByUserId = actorId;
            }
        }
        await db.SaveChangesAsync(ct);
        foreach (var user in users)
        {
            await audit.AppendChangeAsync(new ChangeLog
            {
                ChangeType = "PermissionRevoked", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
                SubjectType = "user", SubjectId = user.Id.ToString(), SubjectTitle = user.UserName ?? "",
                Description = $"لغو دسترسی فعالیت «{activity.Title}» در زیرسامانه «{activity.Subsystem!.Title}» از کاربر «{user.UserName}» برای این فعالیت و زیرمجموعه‌هایش.",
                DetailsJson = JsonSerializer.Serialize(new { activityId, activityTitle = activity.Title, userId = user.Id, includeDescendants = true })
            }, ct);
        }
        await authz.MarkDirtyAsync(users.Select(u => u.Id), activity.SubsystemId, "PermissionRevoked", true, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد", count = users.Count });
    }

    private static async Task<IResult> GetGroups(Guid activityId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        var (activity, _) = await RequireManagerAsync(activityId, ctx, db, authz, ct);
        var groups = await db.Groups.AsNoTracking().Where(g => g.SubsystemId == activity.SubsystemId).OrderBy(g => g.NameFa).ToListAsync(ct);
        var permissions = await db.GroupPermissions.AsNoTracking().Where(p => p.ActivityId == activityId).ToDictionaryAsync(p => p.GroupId, ct);
        var groupIds = groups.Select(g => g.Id).ToList();
        var memberCounts = await db.UserGroups.AsNoTracking().Where(ug => groupIds.Contains(ug.GroupId))
            .GroupBy(x => x.GroupId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var rows = groups.Select(g =>
        {
            permissions.TryGetValue(g.Id, out var p);
            return new
            {
                groupId = g.Id, g.NameFa, g.NameEn, memberCount = memberCounts.GetValueOrDefault(g.Id),
                effect = p?.Effect.ToString(), includeDescendants = p?.IncludeDescendants ?? false
            };
        });
        return Results.Ok(new { groups = rows });
    }

    private static async Task<IResult> GrantGroup(Guid activityId, GroupGrantRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        var (activity, actorId) = await RequireManagerAsync(activityId, ctx, db, authz, ct);
        var group = await db.Groups.FirstOrDefaultAsync(g => g.Id == request.GroupId && g.SubsystemId == activity.SubsystemId, ct)
                    ?? throw DomainException.NotFound("گروه یافت نشد");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var permission = await db.GroupPermissions.FirstOrDefaultAsync(x => x.GroupId == group.Id && x.ActivityId == activityId, ct);
        if (permission is null)
            db.GroupPermissions.Add(new GroupPermission { GroupId = group.Id, ActivityId = activityId, Effect = PermissionEffect.Grant, IncludeDescendants = request.IncludeDescendants, UpdatedAtUtc = DateTime.UtcNow, UpdatedByUserId = actorId });
        else
        {
            permission.Effect = PermissionEffect.Grant;
            permission.IncludeDescendants = request.IncludeDescendants;
            permission.UpdatedAtUtc = DateTime.UtcNow;
            permission.UpdatedByUserId = actorId;
        }
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "GroupPermissionGranted", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "group", SubjectId = group.Id.ToString(), SubjectTitle = group.NameFa,
            Description = $"اعطای دسترسی فعالیت «{activity.Title}» به گروه «{group.NameFa}»" + (request.IncludeDescendants ? " همراه با زیرمجموعه‌ها." : " بدون زیرمجموعه‌ها."),
            DetailsJson = JsonSerializer.Serialize(new { activityId, groupId = group.Id, includeDescendants = request.IncludeDescendants })
        }, ct);
        var members = await authz.GetGroupMemberIdsAsync([group.Id], ct);
        await authz.MarkDirtyAsync(members, activity.SubsystemId, "GroupPermissionGranted", false, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
    }

    private static async Task<IResult> RevokeGroup(Guid activityId, GroupRevokeRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        var (activity, actorId) = await RequireManagerAsync(activityId, ctx, db, authz, ct);
        var group = await db.Groups.FirstOrDefaultAsync(g => g.Id == request.GroupId && g.SubsystemId == activity.SubsystemId, ct)
                    ?? throw DomainException.NotFound("گروه یافت نشد");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var permission = await db.GroupPermissions.FirstOrDefaultAsync(x => x.GroupId == group.Id && x.ActivityId == activityId, ct);
        if (permission is null)
            db.GroupPermissions.Add(new GroupPermission { GroupId = group.Id, ActivityId = activityId, Effect = PermissionEffect.Deny, IncludeDescendants = true, UpdatedAtUtc = DateTime.UtcNow, UpdatedByUserId = actorId });
        else
        {
            permission.Effect = PermissionEffect.Deny;
            permission.IncludeDescendants = true;
            permission.UpdatedAtUtc = DateTime.UtcNow;
            permission.UpdatedByUserId = actorId;
        }
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "GroupPermissionRevoked", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "group", SubjectId = group.Id.ToString(), SubjectTitle = group.NameFa,
            Description = $"لغو دسترسی فعالیت «{activity.Title}» از گروه «{group.NameFa}» برای این فعالیت و زیرمجموعه‌هایش.",
            DetailsJson = JsonSerializer.Serialize(new { activityId, groupId = group.Id, includeDescendants = true })
        }, ct);
        var members = await authz.GetGroupMemberIdsAsync([group.Id], ct);
        await authz.MarkDirtyAsync(members, activity.SubsystemId, "GroupPermissionRevoked", true, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
    }

    private static async Task<IResult> GetRoles(Guid activityId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        var (activity, _) = await RequireManagerAsync(activityId, ctx, db, authz, ct);
        var roles = await db.Roles.AsNoTracking().Where(r => r.SubsystemId == activity.SubsystemId).OrderBy(r => r.NameFa).ToListAsync(ct);
        var allPermissions = await db.RolePermissions.AsNoTracking().Where(p => roles.Select(r => r.Id).Contains(p.RoleId)).ToListAsync(ct);
        var activities = await db.Activities.AsNoTracking().Where(a => a.SubsystemId == activity.SubsystemId).ToDictionaryAsync(a => a.Id, a => a.Path.ToString(), ct);
        var targetPath = activities[activityId];
        var rows = roles.Select(r =>
        {
            var direct = allPermissions.Any(p => p.RoleId == r.Id && p.ActivityId == activityId);
            var inherited = allPermissions.Any(p => p.RoleId == r.Id && p.ActivityId != activityId && activities.TryGetValue(p.ActivityId, out var pPath) && targetPath.StartsWith(pPath + ".", StringComparison.Ordinal));
            return new { roleId = r.Id, r.NameFa, r.NameEn, directlyAssigned = direct, effectivelyCovers = direct || inherited };
        });
        return Results.Ok(new { roles = rows });
    }

    private static async Task<IResult> GrantRole(Guid activityId, RoleGrantRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        var (activity, actorId) = await RequireManagerAsync(activityId, ctx, db, authz, ct);
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == request.RoleId && r.SubsystemId == activity.SubsystemId, ct)
                   ?? throw DomainException.NotFound("نقش یافت نشد");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var existing = await db.RolePermissions.FirstOrDefaultAsync(x => x.RoleId == role.Id && x.ActivityId == activityId, ct);
        if (existing is null)
        {
            db.RolePermissions.Add(new RolePermission { RoleId = role.Id, ActivityId = activityId, GrantedAtUtc = DateTime.UtcNow, GrantedByUserId = actorId });
            await db.SaveChangesAsync(ct);
            await audit.AppendChangeAsync(new ChangeLog
            {
                ChangeType = "RolePermissionGranted", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
                SubjectType = "role", SubjectId = role.Id.ToString(), SubjectTitle = role.NameFa,
                Description = $"افزودن نقش «{role.NameFa}» به فعالیت «{activity.Title}» همراه با همه زیرمجموعه‌ها.",
                DetailsJson = JsonSerializer.Serialize(new { activityId, roleId = role.Id })
            }, ct);
        }
        var affected = await authz.GetRoleAffectedUserIdsAsync([role.Id], ct);
        await authz.MarkDirtyAsync(affected, activity.SubsystemId, "RolePermissionGranted", false, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد", alreadyAssigned = existing is not null });
    }

    private static async Task<IResult> RemoveRole(Guid activityId, Guid roleId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        var (activity, actorId) = await RequireManagerAsync(activityId, ctx, db, authz, ct);
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == roleId && r.SubsystemId == activity.SubsystemId, ct)
                   ?? throw DomainException.NotFound("نقش یافت نشد");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var existing = await db.RolePermissions.FirstOrDefaultAsync(x => x.RoleId == role.Id && x.ActivityId == activityId, ct);
        if (existing is not null)
        {
            db.RolePermissions.Remove(existing);
            await db.SaveChangesAsync(ct);
            await audit.AppendChangeAsync(new ChangeLog
            {
                ChangeType = "RolePermissionRemoved", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
                SubjectType = "role", SubjectId = role.Id.ToString(), SubjectTitle = role.NameFa,
                Description = $"جدا کردن نقش «{role.NameFa}» از فعالیت «{activity.Title}»؛ سایر مجوزهای ناشی از نقش یا راه‌های دیگر حفظ می‌شود.",
                DetailsJson = JsonSerializer.Serialize(new { activityId, roleId = role.Id })
            }, ct);
            var affected = await authz.GetRoleAffectedUserIdsAsync([role.Id], ct);
            await authz.MarkDirtyAsync(affected, activity.SubsystemId, "RolePermissionRemoved", true, ct);
        }
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        return Results.Ok(new { message = "عملیات با موفقیت انجام شد" });
    }

    private static async Task<IResult> GetHistory(Guid activityId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        var (activity, _) = await RequireManagerAsync(activityId, ctx, db, authz, ct);
        var key = activity.Id.ToString();
        var logs = await db.ChangeLogs.AsNoTracking()
            .Where(x => (x.ChangeType.StartsWith("Permission") || x.ChangeType.StartsWith("GroupPermission") || x.ChangeType.StartsWith("RolePermission")) &&
                        x.DetailsJson != null && EF.Functions.Like(x.DetailsJson, "%" + key + "%"))
            .OrderByDescending(x => x.Id).Take(50).ToListAsync(ct);
        return Results.Ok(new { history = logs.Select(x => new { x.Id, x.OccurredAtUtc, x.ChangeType, x.ActorUsername, x.SubjectTitle, x.Description }) });
    }

}
