using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Applications;
using Uams.Host.Modules.Configuration;
using Uams.Host.Modules.Delegation;
using Uams.Host.Modules.Identity;

namespace Uams.Host.Modules.Authorization;

public sealed record AccessDecision(string Activity, string Title, bool HasPermission, bool IsActivityEnabled, bool IsMenuVisible, bool CanExecute, bool IsDenied);
public sealed record AccessCheckResult(long AccessVersion, List<AccessDecision> Decisions);
public sealed record SubjectTreeItem(
    Guid Id, Guid? ParentId, Guid SubsystemId, string SubsystemTitle, string Code, string Title,
    int SortOrder, bool IsEnabled, bool IsActivityEnabled, bool IsDenied, bool HasPermission, bool InViewerScope, string Color);

public sealed class AuthorizationService(
    UamsDbContext db,
    SettingsService settings,
    ILogger<AuthorizationService> logger)
{
    public async Task<bool> IsManagerAsync(Guid userId, Guid subsystemId, CancellationToken ct = default) =>
        await db.SubsystemManagers.AnyAsync(x => x.UserId == userId && x.SubsystemId == subsystemId, ct);

    public async Task<bool> IsSuperAdminAsync(Guid userId, CancellationToken ct = default) =>
        await db.Users.AnyAsync(x => x.Id == userId && x.IsSuperAdmin, ct);

    public async Task<bool> CanManageSubsystemAsync(Guid userId, Guid subsystemId, CancellationToken ct = default)
    {
        if (await IsSuperAdminAsync(userId, ct)) return true;
        return await IsManagerAsync(userId, subsystemId, ct);
    }

    public async Task<HashSet<Guid>> GetManagedSubsystemIdsAsync(Guid userId, CancellationToken ct = default)
    {
        if (await IsSuperAdminAsync(userId, ct))
            return (await db.Subsystems.Select(x => x.Id).ToListAsync(ct)).ToHashSet();
        return (await db.SubsystemManagers.Where(x => x.UserId == userId).Select(x => x.SubsystemId).ToListAsync(ct)).ToHashSet();
    }

    private async Task EnsureUserManagementScopeAsync(Guid actorId, User target, CancellationToken ct)
    {
        if (await IsSuperAdminAsync(actorId, ct)) return;
        if (!await CanManageSubsystemAsync(actorId, target.SubsystemId, ct))
            throw DomainException.Forbidden("شما به این کاربر در این زیرسامانه دسترسی مدیریتی ندارید");
    }

    public async Task<EffectiveAccess> EnsureAccessAsync(Guid userId, Guid subsystemId, bool force = false, CancellationToken ct = default)
    {
        var currentSettings = await settings.GetAsync(ct);
        var exists = await db.EffectiveAccess.AnyAsync(x => x.UserId == userId && x.SubsystemId == subsystemId, ct);
        var dirty = exists && await db.AccessDirty.AnyAsync(x => x.UserId == userId && x.SubsystemId == subsystemId, ct);
        if (force || !exists || (dirty && !currentSettings.ManualAccessUpdate))
            return await RebuildAsync(userId, subsystemId, ct);
        return await db.EffectiveAccess.AsNoTracking().FirstAsync(x => x.UserId == userId && x.SubsystemId == subsystemId, ct);
    }

    public async Task<EffectiveAccess> RebuildAsync(Guid userId, Guid subsystemId, CancellationToken ct = default)
    {
        var ownTransaction = db.Database.CurrentTransaction is null;
        await using var tx = ownTransaction ? await db.Database.BeginTransactionAsync(ct) : null;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({($"access:{userId}:{subsystemId}")}))", ct);

        var currentSettings = await settings.GetAsync(ct);
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId, ct)
                   ?? throw DomainException.NotFound("کاربر یافت نشد");
        var activities = await db.Activities.AsNoTracking().Where(a => a.SubsystemId == subsystemId).ToListAsync(ct);
        var activityById = activities.ToDictionary(a => a.Id);
        var pathById = activities.ToDictionary(a => a.Id, a => a.Path.ToString());

        var direct = await db.UserPermissions.AsNoTracking().Where(p => p.UserId == userId).ToListAsync(ct);
        var groupIds = await db.UserGroups.AsNoTracking().Where(ug => ug.UserId == userId).Select(ug => ug.GroupId).ToListAsync(ct);
        var groupPerms = await db.GroupPermissions.AsNoTracking().Where(p => groupIds.Contains(p.GroupId)).ToListAsync(ct);
        var directRoleIds = await db.UserRoles.AsNoTracking().Where(ur => ur.UserId == userId).Select(ur => ur.RoleId).ToListAsync(ct);
        var groupRoleIds = await db.GroupRoles.AsNoTracking().Where(gr => groupIds.Contains(gr.GroupId)).Select(gr => gr.RoleId).ToListAsync(ct);
        var roleIds = directRoleIds.Concat(groupRoleIds).Distinct().ToList();
        var rolePerms = await db.RolePermissions.AsNoTracking().Where(p => roleIds.Contains(p.RoleId)).ToListAsync(ct);

        bool Covers(Guid permActivityId, bool includeDescendants, Activity target)
        {
            if (permActivityId == target.Id) return true;
            if (!includeDescendants || !pathById.TryGetValue(permActivityId, out var prefix)) return false;
            var targetPath = target.Path.ToString();
            return targetPath.StartsWith(prefix + ".", StringComparison.Ordinal);
        }

        bool EnabledChain(Activity target)
        {
            var current = target;
            var guard = 0;
            while (guard++ < 100)
            {
                if (!current.IsEnabled) return false;
                if (current.ParentId is null) return true;
                if (!activityById.TryGetValue(current.ParentId.Value, out current!)) return true;
            }
            return false;
        }

        var existing = await db.EffectiveAccess.FirstOrDefaultAsync(x => x.UserId == userId && x.SubsystemId == subsystemId, ct);
        long version;
        if (existing is null)
        {
            version = 1;
            existing = new EffectiveAccess { UserId = userId, SubsystemId = subsystemId, AccessVersion = version };
            db.EffectiveAccess.Add(existing);
        }
        else
        {
            version = existing.AccessVersion + 1;
            existing.AccessVersion = version;
        }
        existing.ComputedAtUtc = DateTime.UtcNow;
        existing.ComputedMode = currentSettings.ManualAccessUpdate ? "Manual" : "Auto";

        var rows = new List<EffectivePermission>(activities.Count);
        foreach (var activity in activities)
        {
            var grant = user.IsSuperAdmin ||
                        direct.Any(p => p.Effect == PermissionEffect.Grant && Covers(p.ActivityId, p.IncludeDescendants, activity)) ||
                        groupPerms.Any(p => p.Effect == PermissionEffect.Grant && Covers(p.ActivityId, p.IncludeDescendants, activity)) ||
                        rolePerms.Any(p => Covers(p.ActivityId, true, activity));
            var denied = !user.IsSuperAdmin &&
                         (direct.Any(p => p.Effect == PermissionEffect.Deny && Covers(p.ActivityId, true, activity)) ||
                          groupPerms.Any(p => p.Effect == PermissionEffect.Deny && Covers(p.ActivityId, true, activity)));
            var enabled = EnabledChain(activity);
            var has = grant && !denied;
            rows.Add(new EffectivePermission
            {
                UserId = userId,
                SubsystemId = subsystemId,
                ActivityId = activity.Id,
                Version = version,
                IsDenied = denied,
                HasPermission = has,
                IsActivityEnabled = enabled,
                IsMenuVisible = has && enabled,
                CanExecute = has && enabled
            });
        }

        await db.EffectivePermissions.Where(x => x.UserId == userId && x.SubsystemId == subsystemId).ExecuteDeleteAsync(ct);
        db.EffectivePermissions.AddRange(rows);
        await db.AccessDirty.Where(x => x.UserId == userId && x.SubsystemId == subsystemId).ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct);
        if (ownTransaction) await tx!.CommitAsync(ct);
        return existing;
    }

    public async Task MarkDirtyAsync(IEnumerable<Guid> userIds, Guid subsystemId, string reason, bool securityCritical, CancellationToken ct = default)
    {
        var ids = userIds.Distinct().ToList();
        if (ids.Count == 0) return;
        var currentSettings = await settings.GetAsync(ct);
        foreach (var userId in ids)
        {
            if (securityCritical)
            {
                await RebuildAsync(userId, subsystemId, ct);
                continue;
            }
            var dirty = await db.AccessDirty.FirstOrDefaultAsync(x => x.UserId == userId && x.SubsystemId == subsystemId, ct);
            if (dirty is null)
            {
                db.AccessDirty.Add(new AccessDirty { UserId = userId, SubsystemId = subsystemId, Reason = reason, MarkedAtUtc = DateTime.UtcNow });
            }
            else
            {
                dirty.Reason = reason;
                dirty.MarkedAtUtc = DateTime.UtcNow;
            }
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<Guid>> GetAllUserIdsAsync(CancellationToken ct = default) =>
        await db.Users.AsNoTracking().Select(x => x.Id).ToListAsync(ct);

    public async Task<List<Guid>> GetGroupMemberIdsAsync(IEnumerable<Guid> groupIds, CancellationToken ct = default)
    {
        var ids = groupIds.Distinct().ToList();
        return await db.UserGroups.AsNoTracking().Where(x => ids.Contains(x.GroupId)).Select(x => x.UserId).Distinct().ToListAsync(ct);
    }

    public async Task<List<Guid>> GetRoleAffectedUserIdsAsync(IEnumerable<Guid> roleIds, CancellationToken ct = default)
    {
        var ids = roleIds.Distinct().ToList();
        var direct = await db.UserRoles.AsNoTracking().Where(x => ids.Contains(x.RoleId)).Select(x => x.UserId).ToListAsync(ct);
        var viaGroups = await (from gr in db.GroupRoles.AsNoTracking()
                               join ug in db.UserGroups.AsNoTracking() on gr.GroupId equals ug.GroupId
                               where ids.Contains(gr.RoleId)
                               select ug.UserId).ToListAsync(ct);
        return direct.Concat(viaGroups).Distinct().ToList();
    }

    public async Task RefreshDirtyForSubsystemAsync(Guid subsystemId, CancellationToken ct = default)
    {
        var currentSettings = await settings.GetAsync(ct);
        if (currentSettings.ManualAccessUpdate) return;
        var dirty = await db.AccessDirty.AsNoTracking().Where(x => x.SubsystemId == subsystemId).Select(x => x.UserId).ToListAsync(ct);
        foreach (var userId in dirty) await RebuildAsync(userId, subsystemId, ct);
    }

    public async Task<int> RefreshAllAsync(IEnumerable<Guid> subsystemIds, CancellationToken ct = default)
    {
        var subs = subsystemIds.Distinct().ToList();
        var userIds = await db.Users.AsNoTracking().Where(u => u.IsActive).Select(u => u.Id).ToListAsync(ct);
        var count = 0;
        foreach (var sub in subs)
        {
            foreach (var userId in userIds)
            {
                await RebuildAsync(userId, sub, ct);
                count++;
            }
        }
        return count;
    }

    public async Task<List<AccessDecision>> GetMenuRowsAsync(Guid userId, Guid subsystemId, CancellationToken ct = default)
    {
        await EnsureAccessAsync(userId, subsystemId, ct: ct);
        return await (from ep in db.EffectivePermissions.AsNoTracking()
                      join a in db.Activities.AsNoTracking() on ep.ActivityId equals a.Id
                      where ep.UserId == userId && ep.SubsystemId == subsystemId && ep.IsMenuVisible
                      orderby a.Path
                      select new AccessDecision(a.Code, a.Title, ep.HasPermission, ep.IsActivityEnabled, ep.IsMenuVisible, ep.CanExecute, ep.IsDenied))
            .ToListAsync(ct);
    }

    public async Task<AccessCheckResult> CheckBatchAsync(Guid userId, Guid subsystemId, IEnumerable<string> activityCodes, CancellationToken ct = default)
    {
        var codes = activityCodes.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim().ToLowerInvariant()).Distinct().ToList();
        var access = await EnsureAccessAsync(userId, subsystemId, ct: ct);
        var result = new List<AccessDecision>();
        foreach (var code in codes)
        {
            var activity = await db.Activities.AsNoTracking()
                .Where(a => a.SubsystemId == subsystemId && a.NormalizedCode == code)
                .OrderBy(a => a.Path).FirstOrDefaultAsync(ct);
            if (activity is null)
            {
                result.Add(new AccessDecision(code, code, false, false, false, false, false));
                continue;
            }
            var ep = await db.EffectivePermissions.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId && x.SubsystemId == subsystemId && x.ActivityId == activity.Id, ct);
            result.Add(new AccessDecision(activity.Code, activity.Title, ep?.HasPermission ?? false, ep?.IsActivityEnabled ?? false, ep?.IsMenuVisible ?? false, ep?.CanExecute ?? false, ep?.IsDenied ?? false));
        }
        return new AccessCheckResult(access.AccessVersion, result);
    }

    public async Task<bool> CanAsync(Guid userId, Guid subsystemId, string activityCode, CancellationToken ct = default)
    {
        var decision = (await CheckBatchAsync(userId, subsystemId, [activityCode], ct)).Decisions[0];
        return decision.CanExecute;
    }

    public async Task RequireAsync(Guid userId, Guid subsystemId, string activityCode, CancellationToken ct = default)
    {
        if (!await CanAsync(userId, subsystemId, activityCode, ct))
            throw DomainException.Forbidden("خطا در دسترسی: شما مجوز لازم برای این عملیات را ندارید");
    }

    public async Task<List<EffectivePermission>> GetEffectiveRowsAsync(Guid userId, Guid subsystemId, CancellationToken ct = default)
    {
        await EnsureAccessAsync(userId, subsystemId, ct: ct);
        return await db.EffectivePermissions.AsNoTracking().Where(x => x.UserId == userId && x.SubsystemId == subsystemId).ToListAsync(ct);
    }

    public async Task<List<SubjectTreeItem>> GetSubjectTreeAsync(string subjectType, Guid subjectId, Guid viewerId, CancellationToken ct = default)
    {
        var viewerIsSuper = await IsSuperAdminAsync(viewerId, ct);
        var managed = await GetManagedSubsystemIdsAsync(viewerId, ct);

        Guid? targetUserSubsystem = null;
        Guid? targetOwnerSubsystem = null;
        Guid? targetRoleSubsystem = null;
        switch (subjectType)
        {
            case "user":
                var targetUser = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == subjectId, ct) ?? throw DomainException.NotFound("کاربر یافت نشد");
                targetUserSubsystem = targetUser.SubsystemId;
                if (!viewerIsSuper && !managed.Contains(targetUser.SubsystemId)) throw DomainException.Forbidden("مشاهده درخت دسترسی این کاربر مجاز نیست");
                break;
            case "group":
                var group = await db.Groups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == subjectId, ct) ?? throw DomainException.NotFound("گروه یافت نشد");
                targetOwnerSubsystem = group.SubsystemId;
                if (!viewerIsSuper && !managed.Contains(group.SubsystemId)) throw DomainException.Forbidden("مشاهده درخت دسترسی این گروه مجاز نیست");
                break;
            case "role":
                var role = await db.Roles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == subjectId, ct) ?? throw DomainException.NotFound("نقش یافت نشد");
                targetRoleSubsystem = role.SubsystemId;
                if (!viewerIsSuper && !managed.Contains(role.SubsystemId)) throw DomainException.Forbidden("مشاهده درخت دسترسی این نقش مجاز نیست");
                break;
            default: throw DomainException.BadRequest("نوع موضوع دسترسی معتبر نیست");
        }

        var activities = await db.Activities.AsNoTracking().OrderBy(a => a.SortOrder).ThenBy(a => a.Title).ToListAsync(ct);
        var subsystems = await db.Subsystems.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Title, ct);
        var activityById = activities.ToDictionary(x => x.Id);
        var pathById = activities.ToDictionary(x => x.Id, x => x.Path.ToString());

        List<UserPermission> direct = [];
        List<GroupPermission> groupPerms = [];
        List<RolePermission> rolePerms = [];
        if (subjectType == "user")
        {
            var target = await db.Users.AsNoTracking().FirstAsync(x => x.Id == subjectId, ct);
            direct = await db.UserPermissions.AsNoTracking().Where(x => x.UserId == subjectId).ToListAsync(ct);
            var groupIds = await db.UserGroups.AsNoTracking().Where(x => x.UserId == subjectId).Select(x => x.GroupId).ToListAsync(ct);
            groupPerms = await db.GroupPermissions.AsNoTracking().Where(x => groupIds.Contains(x.GroupId)).ToListAsync(ct);
            var roleIds = (await db.UserRoles.AsNoTracking().Where(x => x.UserId == subjectId).Select(x => x.RoleId).ToListAsync(ct))
                .Concat(await db.GroupRoles.AsNoTracking().Where(x => groupIds.Contains(x.GroupId)).Select(x => x.RoleId).ToListAsync(ct)).Distinct().ToList();
            rolePerms = await db.RolePermissions.AsNoTracking().Where(x => roleIds.Contains(x.RoleId)).ToListAsync(ct);
            if (target.IsSuperAdmin) direct = [new UserPermission { ActivityId = Guid.Empty, Effect = PermissionEffect.Grant, IncludeDescendants = true }];
        }
        else if (subjectType == "group")
        {
            groupPerms = await db.GroupPermissions.AsNoTracking().Where(x => x.GroupId == subjectId).ToListAsync(ct);
            var roleIds = await db.GroupRoles.AsNoTracking().Where(x => x.GroupId == subjectId).Select(x => x.RoleId).ToListAsync(ct);
            rolePerms = await db.RolePermissions.AsNoTracking().Where(x => roleIds.Contains(x.RoleId)).ToListAsync(ct);
        }
        else
        {
            rolePerms = await db.RolePermissions.AsNoTracking().Where(x => x.RoleId == subjectId).ToListAsync(ct);
        }

        bool Covers(Guid permActivityId, bool includeDesc, Activity target)
        {
            if (subjectType == "user" && permActivityId == Guid.Empty) return true;
            if (permActivityId == target.Id) return true;
            if (!includeDesc || !pathById.TryGetValue(permActivityId, out var prefix)) return false;
            return target.Path.ToString().StartsWith(prefix + ".", StringComparison.Ordinal);
        }
        bool Enabled(Activity a)
        {
            var cur = a; var guard = 0;
            while (guard++ < 100)
            {
                if (!cur.IsEnabled) return false;
                if (cur.ParentId is null) return true;
                if (!activityById.TryGetValue(cur.ParentId.Value, out cur!)) return true;
            }
            return false;
        }
        bool ScopeVisible(Guid subsystemId)
        {
            if (viewerIsSuper) return true;
            if (subjectType == "user") return managed.Contains(subsystemId) && (subsystemId == targetUserSubsystem || managed.Contains(subsystemId));
            if (subjectType == "group") return targetOwnerSubsystem == subsystemId;
            return targetRoleSubsystem == subsystemId;
        }

        var result = new List<SubjectTreeItem>();
        foreach (var a in activities)
        {
            var inScope = ScopeVisible(a.SubsystemId);
            var grant = direct.Any(p => p.Effect == PermissionEffect.Grant && Covers(p.ActivityId, p.IncludeDescendants, a)) ||
                        groupPerms.Any(p => p.Effect == PermissionEffect.Grant && Covers(p.ActivityId, p.IncludeDescendants, a)) ||
                        rolePerms.Any(p => Covers(p.ActivityId, true, a));
            var deny = direct.Any(p => p.Effect == PermissionEffect.Deny && Covers(p.ActivityId, true, a)) ||
                       groupPerms.Any(p => p.Effect == PermissionEffect.Deny && Covers(p.ActivityId, true, a));
            var has = grant && !deny;
            var color = !inScope ? "gray" : deny ? "red" : has ? "green" : "none";
            result.Add(new SubjectTreeItem(a.Id, a.ParentId, a.SubsystemId, subsystems.GetValueOrDefault(a.SubsystemId, ""), a.Code, a.Title, a.SortOrder, a.IsEnabled, Enabled(a), deny, has, inScope, color));
        }
        return result;
    }
}
