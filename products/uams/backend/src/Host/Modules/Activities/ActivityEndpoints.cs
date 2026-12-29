using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Uams.Host.Common;
using Uams.Host.Data;
using Uams.Host.Modules.Applications;
using Uams.Host.Modules.Audit;
using Uams.Host.Modules.Authorization;
using Uams.Host.Modules.Configuration;

namespace Uams.Host.Modules.Activities;

public sealed record CreateActivityRequest(Guid? ParentId, string Code, string Title, string? Category, bool IsEnabled = true, bool RequiresEditor = false);
public sealed record UpdateActivityRequest(string Title, string? Category, bool IsEnabled, bool RequiresEditor, bool IsRegional = false, string? MetadataJson = null);
public sealed record ActivityExportRequest(Guid? ActivityId, bool IncludeDescendants = true);
public sealed record ImportedActivityItem(string[] Path, string Code, string Title, string? Category, bool IsEnabled, bool RequiresEditor, bool IsLoginActivity, int SortOrder, bool IsRegional, string? MetadataJson);
public sealed record ImportActivitiesRequest(int SchemaVersion, List<ImportedActivityItem> Activities);

public static partial class ActivityEndpoints
{
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.-]*$")]
    private static partial Regex CodeRegex();

    public static IEndpointRouteBuilder MapActivityEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/activities").WithTags("Activities");
        group.MapGet("/tree", GetTree).RequireAuthorization();
        group.MapPost("", Create).RequireAuthorization();
        group.MapPut("/{id:guid}", Update).RequireAuthorization();
        group.MapDelete("/{id:guid}", Delete).RequireAuthorization();
        group.MapPost("/export", Export).RequireAuthorization();
        group.MapPost("/import", Import).RequireAuthorization();
        return app;
    }

    public static (string Code, string Normalized) NormalizeCode(string? input)
    {
        var code = (input ?? "").Trim();
        return (code, code.ToLowerInvariant());
    }

    private static void ValidateFields(string code, string title, string? category)
    {
        var errors = new Dictionary<string, string[]>();
        if (code.Length is 0 or > 100 || !CodeRegex().IsMatch(code)) errors["code"] = ["نام انگلیسی فعالیت معتبر نیست؛ فقط حروف لاتین، رقم، نقطه، خط تیره و زیرخط بدون فاصله مجاز است"];
        if (string.IsNullOrWhiteSpace(title)) errors["title"] = ["عنوان فارسی فعالیت اجباری است"];
        else if (title.Trim().Length > 250) errors["title"] = ["عنوان فارسی حداکثر ۲۵۰ نویسه است"];
        if (category is not null && category.Trim().Length > 150) errors["category"] = ["دسته حداکثر ۱۵۰ نویسه است"];
        if (errors.Count > 0) throw DomainException.BadRequest("پارامتر های ارسالی معتبر نیستند", errors: errors);
    }

    private static async Task<IResult> GetTree(bool? lazy, Guid? parentId, HttpContext ctx, UamsDbContext db, AuthorizationService authz, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Activities", ct);
        var actorId = ctx.User.UserId();
        var managed = await authz.GetManagedSubsystemIdsAsync(actorId, ct);
        var lazyMode = lazy == true;
        var query = db.Activities.AsNoTracking().Where(a => managed.Contains(a.SubsystemId));
        if (lazyMode) query = query.Where(a => a.ParentId == parentId);
        var activities = await query.OrderBy(a => a.SortOrder).ThenBy(a => a.Title).ToListAsync(ct);
        var ids = activities.Select(a => a.Id).ToList();
        var childParents = lazyMode && ids.Count > 0
            ? await db.Activities.AsNoTracking().Where(a => a.ParentId != null && ids.Contains(a.ParentId.Value)).Select(a => a.ParentId!.Value).Distinct().ToListAsync(ct)
            : await db.Activities.AsNoTracking().Where(a => managed.Contains(a.SubsystemId) && a.ParentId != null).Select(a => a.ParentId!.Value).Distinct().ToListAsync(ct);
        var childIds = childParents.ToHashSet();
        var subsystemIds = activities.Select(a => a.SubsystemId).Distinct().ToList();
        var subsystems = await db.Subsystems.AsNoTracking().Where(s => subsystemIds.Contains(s.Id)).ToDictionaryAsync(x => x.Id, ct);
        var isSuper = await authz.IsSuperAdminAsync(actorId, ct);
        var rows = activities.Select(a =>
        {
            var sub = subsystems[a.SubsystemId];
            return new
            {
                a.Id, a.ParentId, a.SubsystemId, subsystemCode = sub.Code, subsystemTitle = sub.Title,
                a.Code, a.Title, a.Category, a.IsEnabled, a.IsLoginActivity, a.SortOrder, a.IsRegional,
                requiresEditor = a.ParentId is null && sub.RequiresEditor,
                hasChildren = childIds.Contains(a.Id),
                canEdit = isSuper,
                canGrant = true
            };
        }).ToList();
        return Results.Ok(new { activities = rows, canManageStructure = isSuper });
    }

    private static async Task<IResult> Create(CreateActivityRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Activities", ct);
        if (!await PortalGuard.IsSuperAdminAsync(ctx, db, ct)) throw DomainException.Forbidden("فقط مدیر ارشد می‌تواند ساختار درخت فعالیت‌ها را تغییر دهد");
        var (code, normalized) = NormalizeCode(request.Code);
        var title = (request.Title ?? "").Trim();
        var category = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim();
        ValidateFields(code, title, category);
        var actorId = ctx.User.UserId();
        var now = DateTime.UtcNow;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        Activity created;
        Guid subsystemId;
        if (request.ParentId is null)
        {
            if (await db.Subsystems.AnyAsync(x => x.NormalizedCode == normalized, ct))
                throw DomainException.Conflict("فعالیتی با این نام انگلیسی در این شاخه وجود دارد", "duplicate_code");
            var subsystem = new Subsystem { Id = Guid.NewGuid(), Code = code, NormalizedCode = normalized, Title = title, RequiresEditor = request.RequiresEditor, CreatedAtUtc = now, UpdatedAtUtc = now };
            db.Subsystems.Add(subsystem);
            created = new Activity
            {
                Id = Guid.NewGuid(), SubsystemId = subsystem.Id, ParentId = null, Code = code, NormalizedCode = normalized,
                Title = title, Category = category, IsEnabled = request.IsEnabled, IsLoginActivity = false, SortOrder = 0,
                Path = new LTree(DbSeeder.Label(Guid.NewGuid())), CreatedAtUtc = now, UpdatedAtUtc = now
            };
            created.Path = new LTree(DbSeeder.Label(created.Id));
            subsystem.RootActivityId = created.Id;
            db.Activities.Add(created);
            var login = new Activity
            {
                Id = Guid.NewGuid(), SubsystemId = subsystem.Id, ParentId = created.Id, Code = "Login", NormalizedCode = "login",
                Title = "ورود به زیرسامانه", Category = "عمومی", IsEnabled = true, IsLoginActivity = true, SortOrder = 0,
                Path = new LTree(created.Path.ToString() + "." + DbSeeder.Label(Guid.NewGuid())), CreatedAtUtc = now, UpdatedAtUtc = now
            };
            login.Path = new LTree(created.Path.ToString() + "." + DbSeeder.Label(login.Id));
            db.Activities.Add(login);
            subsystemId = subsystem.Id;
            await db.SaveChangesAsync(ct);
        }
        else
        {
            var parent = await db.Activities.FirstOrDefaultAsync(a => a.Id == request.ParentId.Value, ct)
                         ?? throw DomainException.NotFound("فعالیت والد یافت نشد");
            if (await db.Activities.AnyAsync(a => a.ParentId == parent.Id && a.NormalizedCode == normalized, ct))
                throw DomainException.Conflict("دو فعالیت با نام انگلیسی یکسان در یک شاخه پذیرفته نمی‌شوند", "duplicate_code");
            var maxOrder = await db.Activities.Where(a => a.ParentId == parent.Id).MaxAsync(a => (int?)a.SortOrder, ct) ?? 0;
            created = new Activity
            {
                Id = Guid.NewGuid(), SubsystemId = parent.SubsystemId, ParentId = parent.Id, Code = code, NormalizedCode = normalized,
                Title = title, Category = category, IsEnabled = request.IsEnabled, SortOrder = maxOrder + 1,
                Path = new LTree(parent.Path.ToString() + "." + DbSeeder.Label(Guid.NewGuid())), CreatedAtUtc = now, UpdatedAtUtc = now
            };
            created.Path = new LTree(parent.Path.ToString() + "." + DbSeeder.Label(created.Id));
            db.Activities.Add(created);
            subsystemId = parent.SubsystemId;
            await db.SaveChangesAsync(ct);
        }
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = request.ParentId is null ? "SubsystemCreated" : "ActivityCreated", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "activity", SubjectId = created.Id.ToString(), SubjectTitle = title,
            Description = request.ParentId is null ? $"زیرسامانه و شاخه سطح اول «{title}» ایجاد شد." : $"فعالیت «{title}» با نام انگلیسی {code} ایجاد شد.",
            DetailsJson = JsonSerializer.Serialize(new { created.Id, created.ParentId, created.Code, created.Title, created.IsEnabled, created.IsLoginActivity })
        }, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        var allUsers = await authz.GetAllUserIdsAsync(ct);
        await authz.MarkDirtyAsync(allUsers, subsystemId, "ActivityCreated", false, ct);
        return Results.Created($"/api/v1/activities/{created.Id}", new { created.Id, created.ParentId, created.SubsystemId, created.Code, created.Title, created.IsEnabled });
    }

    private static async Task<IResult> Update(Guid id, UpdateActivityRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Activities", ct);
        if (!await PortalGuard.IsSuperAdminAsync(ctx, db, ct)) throw DomainException.Forbidden("فقط مدیر ارشد می‌تواند ساختار درخت فعالیت‌ها را تغییر دهد");
        var title = (request.Title ?? "").Trim();
        var category = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim();
        ValidateFields("valid", title, category);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var activity = await db.Activities.FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw DomainException.NotFound("فعالیت یافت نشد");
        var oldEnabled = activity.IsEnabled;
        var oldTitle = activity.Title;
        var oldCategory = activity.Category;
        activity.Title = title;
        activity.Category = category;
        activity.IsEnabled = request.IsEnabled;
        activity.IsRegional = request.IsRegional;
        activity.MetadataJson = string.IsNullOrWhiteSpace(request.MetadataJson) ? null : request.MetadataJson;
        activity.UpdatedAtUtc = DateTime.UtcNow;
        if (activity.ParentId is null)
        {
            var subsystem = await db.Subsystems.FirstAsync(x => x.Id == activity.SubsystemId, ct);
            subsystem.Title = title;
            subsystem.RequiresEditor = request.RequiresEditor;
            subsystem.UpdatedAtUtc = DateTime.UtcNow;
        }
        await db.SaveChangesAsync(ct);
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "ActivityUpdated", ActorUserId = ctx.User.UserId(), ActorUsername = ctx.User.UserName(),
            SubjectType = "activity", SubjectId = activity.Id.ToString(), SubjectTitle = title,
            Description = $"فعالیت «{oldTitle}» ویرایش شد. عنوان: «{title}»، وضعیت: {(request.IsEnabled ? "فعال" : "غیرفعال")}.",
            DetailsJson = JsonSerializer.Serialize(new
            {
                before = new { title = oldTitle, category = oldCategory, isEnabled = oldEnabled },
                after = new { title, category, isEnabled = request.IsEnabled, request.RequiresEditor, request.IsRegional }
            })
        }, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        if (oldEnabled != request.IsEnabled)
        {
            var allUsers = await authz.GetAllUserIdsAsync(ct);
            await authz.MarkDirtyAsync(allUsers, activity.SubsystemId, request.IsEnabled ? "ActivityEnabled" : "ActivityDisabled", !request.IsEnabled, ct);
        }
        return Results.Ok(new { activity.Id, activity.Title, activity.Category, activity.IsEnabled, activity.IsRegional });
    }

    private static async Task<IResult> Delete(Guid id, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Activities", ct);
        if (!await PortalGuard.IsSuperAdminAsync(ctx, db, ct)) throw DomainException.Forbidden("فقط مدیر ارشد می‌تواند ساختار درخت فعالیت‌ها را تغییر دهد");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var activity = await db.Activities.Include(a => a.Subsystem).FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw DomainException.NotFound("فعالیت یافت نشد");
        var subsystemId = activity.SubsystemId;
        var affectedSubsystem = activity.ParentId is null;
        if (affectedSubsystem)
        {
            var hasNonLoginChildren = await db.Activities.AnyAsync(a => a.ParentId == activity.Id && !a.IsLoginActivity, ct);
            if (hasNonLoginChildren) throw DomainException.Conflict("فعالیتی که زیرمجموعه دارد قابل حذف نیست", "has_children");
            var hasDependents = await db.Users.AnyAsync(u => u.SubsystemId == subsystemId, ct) ||
                                await db.Groups.AnyAsync(g => g.SubsystemId == subsystemId, ct) ||
                                await db.Roles.AnyAsync(r => r.SubsystemId == subsystemId, ct) ||
                                await db.SubsystemManagers.AnyAsync(m => m.SubsystemId == subsystemId, ct) ||
                                await db.Sessions.AnyAsync(s => s.SubsystemId == subsystemId, ct);
            if (hasDependents) throw DomainException.Conflict("این زیرسامانه دارای کاربران، گروه‌ها، نقش‌ها، مدیران یا نشست‌های وابسته است و قابل حذف نیست", "subsystem_has_dependents");
            var loginChildren = await db.Activities.Where(a => a.ParentId == activity.Id && a.IsLoginActivity).ToListAsync(ct);
            await db.EffectivePermissions.Where(x => x.SubsystemId == subsystemId).ExecuteDeleteAsync(ct);
            await db.EffectiveAccess.Where(x => x.SubsystemId == subsystemId).ExecuteDeleteAsync(ct);
            await db.AccessDirty.Where(x => x.SubsystemId == subsystemId).ExecuteDeleteAsync(ct);
            db.Activities.RemoveRange(loginChildren);
            db.Activities.Remove(activity);
            db.Subsystems.Remove(activity.Subsystem!);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            if (activity.IsLoginActivity) throw DomainException.Conflict("فعالیت ورود به زیرسامانه قابل حذف نیست", "login_activity_protected");
            if (await db.Activities.AnyAsync(a => a.ParentId == activity.Id, ct))
                throw DomainException.Conflict("فعالیتی که زیرمجموعه دارد قابل حذف نیست", "has_children");
            db.Activities.Remove(activity);
            await db.SaveChangesAsync(ct);
        }
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = affectedSubsystem ? "SubsystemDeleted" : "ActivityDeleted", ActorUserId = ctx.User.UserId(), ActorUsername = ctx.User.UserName(),
            SubjectType = affectedSubsystem ? "subsystem" : "activity", SubjectId = activity.Id.ToString(), SubjectTitle = activity.Title,
            Description = affectedSubsystem ? $"زیرسامانه «{activity.Title}» و شاخه سطح اول آن حذف شد." : $"فعالیت «{activity.Title}» با نام انگلیسی {activity.Code} حذف شد."
        }, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        if (!affectedSubsystem)
        {
            var allUsers = await authz.GetAllUserIdsAsync(ct);
            await authz.MarkDirtyAsync(allUsers, subsystemId, "ActivityDeleted", true, ct);
        }
        return Results.NoContent();
    }

    private static async Task<IResult> Export(ActivityExportRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, SettingsService settings, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Activities", ct);
        if (!await PortalGuard.IsSuperAdminAsync(ctx, db, ct)) throw DomainException.Forbidden("فقط مدیر ارشد می‌تواند از ساختار فعالیت‌ها خروجی بگیرد");
        var currentSettings = await settings.GetAsync(ct);
        if (!currentSettings.EnableActivityStructureTransfer) throw DomainException.Forbidden("انتقال ساختار فعالیت‌ها برای این سازمان غیرفعال است");
        var all = await db.Activities.AsNoTracking().Include(a => a.Subsystem).OrderBy(a => a.Path).ToListAsync(ct);
        var byId = all.ToDictionary(a => a.Id);
        var parentById = all.Where(a => a.ParentId is not null).GroupBy(a => a.ParentId!.Value).ToDictionary(g => g.Key, g => g.ToList());
        var selected = new List<Activity>();
        if (request.ActivityId is null)
        {
            selected = all.Where(a => a.ParentId is null).ToList();
        }
        else
        {
            var target = all.FirstOrDefault(a => a.Id == request.ActivityId) ?? throw DomainException.NotFound("فعالیت یافت نشد");
            selected.Add(target);
            if (request.IncludeDescendants)
            {
                var queue = new Queue<Activity>(); queue.Enqueue(target);
                while (queue.Count > 0)
                {
                    var cur = queue.Dequeue();
                    if (parentById.TryGetValue(cur.Id, out var children))
                        foreach (var child in children) { selected.Add(child); queue.Enqueue(child); }
                }
            }
        }
        var items = new List<ImportedActivityItem>();
        foreach (var activity in selected.DistinctBy(a => a.Id))
        {
            var path = new List<string>();
            var cur = activity;
            while (cur is not null) { path.Insert(0, cur.Code); cur = cur.ParentId is null ? null : byId.GetValueOrDefault(cur.ParentId.Value); }
            items.Add(new ImportedActivityItem(path.ToArray(), activity.Code, activity.Title, activity.Category, activity.IsEnabled,
                activity.ParentId is null && activity.Subsystem?.RequiresEditor == true, activity.IsLoginActivity, activity.SortOrder, activity.IsRegional, activity.MetadataJson));
        }
        var payload = new
        {
            schemaVersion = 1, exportedAtUtc = DateTime.UtcNow,
            activities = items.OrderBy(i => i.Path.Length).ThenBy(i => i.SortOrder)
        };
        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
        return Results.File(System.Text.Encoding.UTF8.GetBytes(json), "application/json; charset=utf-8", "uams-activities.json");
    }

    private static async Task<IResult> Import(ImportActivitiesRequest request, HttpContext ctx, UamsDbContext db, AuthorizationService authz, AuditLedgerService audit, SettingsService settings, CancellationToken ct)
    {
        await PortalGuard.RequireAsync(ctx, db, authz, "Activities", ct);
        if (!await PortalGuard.IsSuperAdminAsync(ctx, db, ct)) throw DomainException.Forbidden("فقط مدیر ارشد می‌تواند ساختار فعالیت‌ها را وارد کند");
        var currentSettings = await settings.GetAsync(ct);
        if (!currentSettings.EnableActivityStructureTransfer) throw DomainException.Forbidden("انتقال ساختار فعالیت‌ها برای این سازمان غیرفعال است");
        if (request.SchemaVersion != 1 || request.Activities is null || request.Activities.Count == 0)
            throw DomainException.BadRequest("ساختار فایل واردشده معتبر نیست");

        var actorId = ctx.User.UserId();
        var now = DateTime.UtcNow;
        int createdCount = 0, updatedCount = 0;
        var affectedSubsystems = new HashSet<Guid>();
        var securityCritical = false;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var ordered = request.Activities.OrderBy(a => a.Path?.Length ?? 0).ToList();
        foreach (var item in ordered)
        {
            if (item.Path is null || item.Path.Length == 0 || item.Path.Any(string.IsNullOrWhiteSpace) || item.Path.Length > 32)
                throw DomainException.BadRequest("ساختار فایل واردشده معتبر نیست: مسیر فعالیت نامعتبر است");
            var (code, normalized) = NormalizeCode(item.Code);
            ValidateFields(code, item.Title ?? "", item.Category);
            if (!string.Equals(item.Path[^1], code, StringComparison.OrdinalIgnoreCase))
                throw DomainException.BadRequest("ساختار فایل واردشده معتبر نیست: کد انتهای مسیر با نام انگلیسی فعالیت یکسان نیست");

            var rootCode = item.Path[0].ToLowerInvariant();
            var subsystem = await db.Subsystems.FirstOrDefaultAsync(x => x.NormalizedCode == rootCode, ct);
            if (item.Path.Length == 1)
            {
                if (subsystem is null)
                {
                    subsystem = new Subsystem { Id = Guid.NewGuid(), Code = item.Path[0], NormalizedCode = rootCode, Title = item.Title!.Trim(), RequiresEditor = item.RequiresEditor, CreatedAtUtc = now, UpdatedAtUtc = now };
                    db.Subsystems.Add(subsystem);
                    var root = new Activity
                    {
                        Id = Guid.NewGuid(), SubsystemId = subsystem.Id, Code = item.Path[0], NormalizedCode = rootCode, Title = item.Title!.Trim(),
                        Category = string.IsNullOrWhiteSpace(item.Category) ? null : item.Category.Trim(), IsEnabled = item.IsEnabled, IsRegional = item.IsRegional,
                        MetadataJson = item.MetadataJson, SortOrder = 0, Path = new LTree(DbSeeder.Label(Guid.NewGuid())), CreatedAtUtc = now, UpdatedAtUtc = now
                    };
                    root.Path = new LTree(DbSeeder.Label(root.Id));
                    subsystem.RootActivityId = root.Id;
                    db.Activities.Add(root);
                    var login = new Activity
                    {
                        Id = Guid.NewGuid(), SubsystemId = subsystem.Id, ParentId = root.Id, Code = "Login", NormalizedCode = "login",
                        Title = "ورود به زیرسامانه", Category = "عمومی", IsEnabled = true, IsLoginActivity = true, SortOrder = 0,
                        Path = new LTree(root.Path.ToString() + "." + DbSeeder.Label(Guid.NewGuid())), CreatedAtUtc = now, UpdatedAtUtc = now
                    };
                    login.Path = new LTree(root.Path.ToString() + "." + DbSeeder.Label(login.Id));
                    db.Activities.Add(login);
                    createdCount++;
                    affectedSubsystems.Add(subsystem.Id);
                    await db.SaveChangesAsync(ct);
                    continue;
                }
                var existingRoot = await db.Activities.FirstAsync(a => a.SubsystemId == subsystem.Id && a.ParentId == null, ct);
                updatedCount++;
                if (existingRoot.Title != item.Title!.Trim() || existingRoot.Category != (string.IsNullOrWhiteSpace(item.Category) ? null : item.Category.Trim())) updatedCount += 0;
                ApplyImportFields(existingRoot, item);
                subsystem.Title = item.Title!.Trim();
                subsystem.RequiresEditor = item.RequiresEditor;
                subsystem.UpdatedAtUtc = now;
                affectedSubsystems.Add(subsystem.Id);
                await db.SaveChangesAsync(ct);
                continue;
            }

            if (subsystem is null) throw DomainException.BadRequest("ساختار فایل واردشده معتبر نیست: زیرسامانه والد در سند وجود ندارد");
            // Resolve parent by full path prefix to support repeated codes in different branches.
            var parent = await ResolveParentAsync(db, subsystem.Id, item.Path[..^1], ct)
                         ?? throw DomainException.BadRequest("ساختار فایل واردشده معتبر نیست: والد فعالیت یافت نشد");
            var existing = await db.Activities.FirstOrDefaultAsync(a => a.ParentId == parent.Id && a.NormalizedCode == normalized, ct);
            if (existing is null)
            {
                if (item.IsLoginActivity) throw DomainException.BadRequest("ساختار فایل واردشده معتبر نیست: فعالیت ورود فقط باید زیر ریشه ایجاد شود");
                var activity = new Activity
                {
                    Id = Guid.NewGuid(), SubsystemId = subsystem.Id, ParentId = parent.Id, Parent = parent, Code = code, NormalizedCode = normalized,
                    Title = item.Title!.Trim(), Category = string.IsNullOrWhiteSpace(item.Category) ? null : item.Category.Trim(),
                    IsEnabled = item.IsEnabled, IsRegional = item.IsRegional, MetadataJson = item.MetadataJson, SortOrder = item.SortOrder,
                    Path = new LTree(parent.Path.ToString() + "." + DbSeeder.Label(Guid.NewGuid())), CreatedAtUtc = now, UpdatedAtUtc = now
                };
                activity.Path = new LTree(parent.Path.ToString() + "." + DbSeeder.Label(activity.Id));
                db.Activities.Add(activity);
                createdCount++;
            }
            else
            {
                if (existing.IsEnabled && !item.IsEnabled) securityCritical = true;
                ApplyImportFields(existing, item);
                updatedCount++;
            }
            affectedSubsystems.Add(subsystem.Id);
            await db.SaveChangesAsync(ct);
        }
        await audit.AppendChangeAsync(new ChangeLog
        {
            ChangeType = "ActivitiesImported", ActorUserId = actorId, ActorUsername = ctx.User.UserName(),
            SubjectType = "activity_tree", SubjectTitle = "ساختار فعالیت‌ها",
            Description = $"ورود ساختار فعالیت‌ها انجام شد: {createdCount} فعالیت جدید و {updatedCount} فعالیت به‌روزرسانی‌شده.",
            DetailsJson = JsonSerializer.Serialize(new { createdCount, updatedCount })
        }, ct);
        await tx.CommitAsync(ct);
        await audit.FlushCheckpointsAsync(ct);
        var users = await authz.GetAllUserIdsAsync(ct);
        foreach (var subId in affectedSubsystems)
            await authz.MarkDirtyAsync(users, subId, "ActivitiesImported", securityCritical, ct);
        return Results.Ok(new { created = createdCount, updated = updatedCount, message = "عملیات با موفقیت انجام شد" });
    }

    private static void ApplyImportFields(Activity activity, ImportedActivityItem item)
    {
        activity.Title = item.Title!.Trim();
        activity.Category = string.IsNullOrWhiteSpace(item.Category) ? null : item.Category.Trim();
        activity.IsEnabled = item.IsEnabled;
        activity.IsRegional = item.IsRegional;
        activity.MetadataJson = item.MetadataJson;
        activity.SortOrder = item.SortOrder;
        activity.UpdatedAtUtc = DateTime.UtcNow;
    }

    private static async Task<Activity?> ResolveParentAsync(UamsDbContext db, Guid subsystemId, string[] path, CancellationToken ct)
    {
        var all = await db.Activities.Where(a => a.SubsystemId == subsystemId).ToListAsync(ct);
        var byParent = all.GroupBy(a => a.ParentId).ToDictionary(g => g.Key, g => g.ToList());
        var current = all.FirstOrDefault(a => a.ParentId is null);
        if (current is null) return null;
        for (var i = 1; i < path.Length; i++)
        {
            var nextCode = path[i].ToLowerInvariant();
            current = byParent.TryGetValue(current.Id, out var children) ? children.FirstOrDefault(c => c.NormalizedCode == nextCode) : null;
            if (current is null) return null;
        }
        return current;
    }
}
