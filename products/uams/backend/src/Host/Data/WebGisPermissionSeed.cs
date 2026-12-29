using Microsoft.EntityFrameworkCore;
using Uams.Host.Modules.Applications;

namespace Uams.Host.Data;

/// <summary>
/// Idempotently seeds the WEBGIS subsystem activity tree used by the WebGIS client:
/// general permissions + Area -> Layer -> View/Create/Update/Delete nodes.
/// Existing node ids and user/role grants are preserved across restarts.
/// </summary>
public static class WebGisPermissionSeed
{
    private const string SubsystemTitle = "سامانه عملیات مکانی شبکه انتقال برق (WebGIS)";

    private static readonly (string Code, string Title)[] General =
    [
        ("WebGIS.Login", "ورود به WebGIS"), ("Login", "ورود"),
        ("WebGIS.Map.View", "مشاهده نقشه"), ("WebGIS.Map.Profiles", "مدیریت پروفایل‌های نقشه"),
        ("WebGIS.Map.Basemaps", "انتخاب نقشه پایه"), ("WebGIS.Map.Print", "چاپ نقشه"),
        ("WebGIS.Versioning.EditPrivate", "ویرایش در نسخه خصوصی"), ("WebGIS.Versioning.Reconcile", "همگام‌سازی نسخه خصوصی"),
        ("WebGIS.Versioning.Post", "ثبت و انتشار نسخه"), ("WebGIS.Templates.Execute", "استفاده از قالب درج"),
        ("WebGIS.Templates.Manage", "مدیریت قالب‌های درج"), ("WebGIS.Reports.Run", "اجرای گزارش‌ها"),
        ("WebGIS.Reports.Manage", "مدیریت گزارش‌ها"), ("WebGIS.Dashboards.View", "مشاهده داشبوردها"),
        ("WebGIS.Dashboards.Manage", "مدیریت داشبوردها"), ("WebGIS.Administration.Layers", "مدیریت لایه‌ها و نقشه پایه"),
        ("WebGIS.Administration.SystemProfile", "مدیریت پروفایل سیستمی"), ("WebGIS.Administration.Settings", "تنظیمات WebGIS"),
        ("WebGIS.Devices.Manage", "مدیریت دستگاه‌های سیار"), ("WebGIS.Overlays.Manage", "مدیریت هم‌پوشانی‌ها"),
        ("WebGIS.Field.Review", "بررسی داده‌های میدانی"), ("WebGIS.Field.Import", "ورود داده‌های میدانی")
    ];

    private static readonly (string Code, string Title)[] Areas =
    [
        ("WebGIS.Areas.AM-01", "امور مرکزی تهران"),
        ("WebGIS.Areas.AM-02", "امور شرق تهران"),
        ("WebGIS.Areas.AM-03", "امور غرب تهران")
    ];

    private static readonly (string Code, string Title)[] Layers =
    [
        ("towers", "دکل‌های انتقال"),
        ("lines", "خطوط انتقال هوایی"),
        ("substations", "پست‌های انتقال"),
        ("transformers", "ترانسفورماتورهای قدرت")
    ];

    private static readonly (string Code, string Title)[] Actions =
    [
        ("View", "مشاهده"), ("Create", "درج"), ("Update", "ویرایش"), ("Delete", "حذف")
    ];

    private static readonly string[] DeprecatedCodes =
    [
        "webgis.equipment.view", "webgis.equipment.create", "webgis.equipment.update", "webgis.equipment.delete", "webgis.areas"
    ];

    public static async Task SeedAsync(UamsDbContext db, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var subsystem = await db.Subsystems.FirstOrDefaultAsync(x => x.NormalizedCode == "webgis", ct);
        if (subsystem is null)
        {
            subsystem = new Subsystem { Id = Guid.NewGuid(), Code = "WEBGIS", NormalizedCode = "webgis", Title = SubsystemTitle, RequiresEditor = true, CreatedAtUtc = now, UpdatedAtUtc = now };
            db.Subsystems.Add(subsystem);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            var changed = false;
            if (subsystem.Title != SubsystemTitle) { subsystem.Title = SubsystemTitle; changed = true; }
            if (!subsystem.RequiresEditor) { subsystem.RequiresEditor = true; changed = true; }
            if (changed) { subsystem.UpdatedAtUtc = now; await db.SaveChangesAsync(ct); }
        }

        var existing = await db.Activities.Where(a => a.SubsystemId == subsystem.Id).ToListAsync(ct);
        var root = existing.FirstOrDefault(a => a.ParentId is null);
        if (root is null)
        {
            root = new Activity
            {
                Id = Guid.NewGuid(), SubsystemId = subsystem.Id, Code = "WEBGIS", NormalizedCode = "webgis",
                Title = SubsystemTitle, Category = "WebGIS", IsEnabled = true, SortOrder = 0,
                Path = new LTree(DbSeeder.Label(Guid.NewGuid())), CreatedAtUtc = now, UpdatedAtUtc = now
            };
            root.Path = new LTree(DbSeeder.Label(root.Id));
            db.Activities.Add(root);
            existing.Add(root);
            await db.SaveChangesAsync(ct);
        }
        if (subsystem.RootActivityId != root.Id) subsystem.RootActivityId = root.Id;
        if (root.Title != SubsystemTitle) { root.Title = SubsystemTitle; root.UpdatedAtUtc = now; }
        if (root.Code != "WEBGIS") { root.Code = "WEBGIS"; root.NormalizedCode = "webgis"; }
        await db.SaveChangesAsync(ct);

        var byCode = existing.GroupBy(a => a.NormalizedCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        // General (subsystem-wide) permissions under the root.
        for (var i = 0; i < General.Length; i++)
        {
            var (code, title) = General[i];
            if (byCode.TryGetValue(code.ToLowerInvariant(), out var activity))
            {
                if (activity.Title != title || activity.Category != "WebGIS" || !activity.IsEnabled || activity.IsLoginActivity != (code == "Login") || activity.SortOrder != i)
                {
                    activity.Title = title; activity.Category = "WebGIS"; activity.IsEnabled = true;
                    activity.IsLoginActivity = code == "Login"; activity.SortOrder = i; activity.UpdatedAtUtc = now;
                }
            }
            else
            {
                var created = NewChild(subsystem.Id, root, code, title, i, login: code == "Login", now);
                db.Activities.Add(created);
                byCode[created.NormalizedCode] = created;
            }
        }
        await db.SaveChangesAsync(ct);

        // Areas stay directly under the root; nested layer/action nodes are added below them.
        var areaNodes = new List<Activity>();
        for (var a = 0; a < Areas.Length; a++)
        {
            var (code, title) = Areas[a];
            if (!byCode.TryGetValue(code.ToLowerInvariant(), out var areaNode))
            {
                areaNode = NewChild(subsystem.Id, root, code, title, 100 + a, login: false, now);
                db.Activities.Add(areaNode);
                byCode[areaNode.NormalizedCode] = areaNode;
                await db.SaveChangesAsync(ct);
            }
            else if (areaNode.Title != title || areaNode.Category != "WebGIS" || !areaNode.IsEnabled || areaNode.IsLoginActivity || areaNode.SortOrder != 100 + a)
            {
                areaNode.Title = title; areaNode.Category = "WebGIS"; areaNode.IsEnabled = true;
                areaNode.IsLoginActivity = false; areaNode.SortOrder = 100 + a; areaNode.UpdatedAtUtc = now;
            }
            areaNodes.Add(areaNode);
        }
        await db.SaveChangesAsync(ct);

        for (var a = 0; a < Areas.Length; a++)
        {
            var areaNode = areaNodes[a];
            for (var l = 0; l < Layers.Length; l++)
            {
                var layerCode = $"{Areas[a].Code}.Layers.{Layers[l].Code}";
                if (!byCode.TryGetValue(layerCode.ToLowerInvariant(), out var layerNode))
                {
                    layerNode = NewChild(subsystem.Id, areaNode, layerCode, Layers[l].Title, l + 1, login: false, now);
                    db.Activities.Add(layerNode);
                    byCode[layerNode.NormalizedCode] = layerNode;
                    await db.SaveChangesAsync(ct);
                }
                else if (layerNode.Title != Layers[l].Title || layerNode.Category != "WebGIS" || !layerNode.IsEnabled || layerNode.IsLoginActivity || layerNode.SortOrder != l + 1)
                {
                    layerNode.Title = Layers[l].Title; layerNode.Category = "WebGIS"; layerNode.IsEnabled = true;
                    layerNode.IsLoginActivity = false; layerNode.SortOrder = l + 1; layerNode.UpdatedAtUtc = now;
                }

                for (var i = 0; i < Actions.Length; i++)
                {
                    var actionCode = $"{layerCode}.{Actions[i].Code}";
                    if (!byCode.TryGetValue(actionCode.ToLowerInvariant(), out var actionNode))
                    {
                        actionNode = NewChild(subsystem.Id, layerNode, actionCode, Actions[i].Title, i + 1, login: false, now);
                        db.Activities.Add(actionNode);
                        byCode[actionNode.NormalizedCode] = actionNode;
                    }
                    else if (actionNode.Title != Actions[i].Title || actionNode.Category != "WebGIS" || !actionNode.IsEnabled || actionNode.IsLoginActivity || actionNode.SortOrder != i + 1)
                    {
                        actionNode.Title = Actions[i].Title; actionNode.Category = "WebGIS"; actionNode.IsEnabled = true;
                        actionNode.IsLoginActivity = false; actionNode.SortOrder = i + 1; actionNode.UpdatedAtUtc = now;
                    }
                }
                await db.SaveChangesAsync(ct);
            }
        }
        await db.SaveChangesAsync(ct);

        // Remove deprecated flat WebGIS.* nodes if they have no children.
        foreach (var code in DeprecatedCodes)
        {
            if (byCode.TryGetValue(code, out var deprecated) && !existing.Any(x => x.ParentId == deprecated.Id))
            {
                db.Activities.Remove(deprecated);
            }
        }
        await db.SaveChangesAsync(ct);

        // Recompute effective permissions for every user on the next UAMS request.
        await db.EffectiveAccess.Where(x => x.SubsystemId == subsystem.Id).ExecuteDeleteAsync(ct);
    }

    private static Activity NewChild(Guid subsystemId, Activity parent, string code, string title, int sortOrder, bool login, DateTime now) => new()
    {
        Id = Guid.NewGuid(), SubsystemId = subsystemId, ParentId = parent.Id, Parent = parent,
        Code = code, NormalizedCode = code.ToLowerInvariant(), Title = title, Category = "WebGIS",
        IsEnabled = true, IsLoginActivity = login, SortOrder = sortOrder,
        Path = new LTree(parent.Path.ToString() + "." + DbSeeder.Label(Guid.NewGuid())), CreatedAtUtc = now, UpdatedAtUtc = now
    };
}
