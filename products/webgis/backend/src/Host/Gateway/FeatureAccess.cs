using WebGis.Host.Common;
using WebGis.Host.Data;

namespace WebGis.Host.Gateway;

/// <summary>
/// Area + layer + action permissions. UAMS activity codes follow the tree:
/// WebGIS.Areas.&lt;AreaCode&gt;.Layers.&lt;LayerCode&gt;.&lt;View|Create|Update|Delete&gt;
/// </summary>
public static class WebGisFeatureAccess
{
    public static readonly string[] Actions = ["View", "Create", "Update", "Delete"];

    public static string Code(CatalogArea area, CatalogLayer layer, string action) =>
        $"{area.ActivityCode}.Layers.{layer.Code}.{action}";

    public static async Task<Dictionary<string, bool>> DecideGranularAsync(
        WebGisAuthz authz, IEnumerable<CatalogArea> areas, IEnumerable<CatalogLayer> layers, IEnumerable<string> actions, CancellationToken ct = default)
    {
        var codes = new List<string>();
        var layerList = layers.ToList();
        foreach (var area in areas)
            foreach (var layer in layerList)
                foreach (var action in actions)
                    codes.Add(Code(area, layer, action));
        return codes.Count == 0 ? new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase) : await authz.DecideAsync(codes, ct);
    }

    public static async Task<bool> IsAllowedAsync(
        WebGisAuthz authz, CatalogArea? area, CatalogLayer? layer, string action, CancellationToken ct = default)
    {
        if (area is null || layer is null) return false;
        var code = Code(area, layer, action);
        var decisions = await authz.DecideAsync([code], ct);
        return decisions.TryGetValue(code, out var allowed) && allowed;
    }

    public static async Task<HashSet<Guid>> AccessibleAreaIdsAsync(
        WebGisAuthz authz, IReadOnlyList<CatalogArea> areas, IReadOnlyList<CatalogLayer> layers, CancellationToken ct = default)
    {
        var decisions = await DecideGranularAsync(authz, areas, layers, Actions, ct);
        return areas
            .Where(area => layers.Any(layer => Actions.Any(action => decisions.GetValueOrDefault(Code(area, layer, action)))))
            .Select(area => area.Id)
            .ToHashSet();
    }

    public static async Task RequireAsync(
        WebGisAuthz authz, CatalogArea? area, CatalogLayer? layer, string action, CancellationToken ct = default)
    {
        if (!await IsAllowedAsync(authz, area, layer, action, ct))
            throw DomainException.Forbidden($"دسترسی «{ActionTitle(action)}» برای این امور و لایه به شما داده نشده است", "layer_area_forbidden");
    }

    public static string ActionTitle(string action) => action switch
    {
        "View" => "مشاهده",
        "Create" => "درج",
        "Update" => "ویرایش",
        "Delete" => "حذف",
        _ => action
    };
}
