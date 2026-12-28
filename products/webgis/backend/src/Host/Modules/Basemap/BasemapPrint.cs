using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using WebGis.Host.Common;
using WebGis.Host.Data;
using WebGis.Host.Gateway;

namespace WebGis.Host.Modules.Basemap;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class BasemapPrintPlanRequest
{
    public Guid? BasemapId { get; set; }
    public long? BasemapRevision { get; set; }
    public double[]? Extent { get; set; }
    public string? Crs { get; set; }
    public bool ConfirmWithoutBasemap { get; set; }
}

public sealed class BasemapPrintService(BasemapRegistry registry, WebGisDbContext db, WebGisAuthz authz)
{
    public async Task<object> BuildPlanAsync(BasemapPrintPlanRequest request, CancellationToken ct)
    {
        var extentError = BasemapDomain.ValidateExtent(request.Extent, out var extentMessage);
        if (extentError is not null)
            throw DomainException.Domain(extentMessage, "print_invalid_extent", new Dictionary<string, string[]> { ["extent"] = [extentMessage] });
        if (BasemapDomain.NormalizeCrs(request.Crs) != registry.ViewCrs)
            throw DomainException.Domain("CRS چاپ با CRS نمای مصوب سازگار نیست", "print_invalid_crs", new Dictionary<string, string[]> { ["crs"] = ["CRS نامعتبر است"] });

        var printDecision = await authz.DecideAsync(["WebGIS.Map.Print"], ct);
        if (!printDecision.TryGetValue("WebGIS.Map.Print", out var canPrint) || !canPrint)
            throw DomainException.Forbidden("خطا در دسترسی: شما مجوز چاپ نقشه را ندارید");

        BasemapRevision? printable = null;
        string? warning = null;
        if (request.BasemapId is Guid basemapId)
        {
            if (request.BasemapRevision is > 0 and var requestedRevision)
            {
                var source = await db.BasemapSources.AsNoTracking().FirstOrDefaultAsync(s => s.Id == basemapId, ct);
                if (source is { State: "active", PublishedRevision: not null } && source.PublishedRevision == requestedRevision)
                {
                    var revision = await db.BasemapRevisions.AsNoTracking()
                        .FirstOrDefaultAsync(r => r.SourceId == basemapId && r.Revision == requestedRevision, ct);
                    var policy = revision is null ? null : registry.FindPolicy(revision.PolicyKey);
                    if (revision is { AllowPrint: true } && policy is not null)
                    {
                        var activities = policy.RequiredActivities.Append("WebGIS.Map.Print").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                        var decisions = await authz.DecideAsync(activities, ct);
                        if (!decisions.TryGetValue("WebGIS.Map.Print", out var stillCanPrint) || !stillCanPrint)
                            throw DomainException.Forbidden("خطا در دسترسی: شما مجوز چاپ نقشه را ندارید");
                        if (policy.RequiredActivities.All(a => decisions.TryGetValue(a, out var allowed) && allowed))
                            printable = revision;
                    }
                }
            }
            if (printable is null)
                warning = "نقشه پایه انتخاب‌شده برای چاپ در دسترس نیست، غیرقابل چاپ است یا تغییر کرده است.";
        }
        else
        {
            warning = "چاپ بدون پس‌زمینه انتخاب شده است.";
        }

        if (printable is null && !request.ConfirmWithoutBasemap)
        {
            var code = request.BasemapId is null ? "print_without_basemap_requires_confirmation" : "print_confirmation_required";
            throw DomainException.Conflict("نقشه پایه انتخاب‌شده قابل چاپ نیست یا تغییر کرده است؛ ادامه چاپ بدون نقشه پایه نیازمند تأیید صریح شماست.", code);
        }

        return new
        {
            basemap = printable is null ? null : new { id = printable.SourceId, revision = printable.Revision, attribution = printable.Attribution },
            basemapOmitted = printable is null,
            warning = printable is null ? warning : null,
            extent = request.Extent,
            crs = registry.ViewCrs,
            generatedAtUtc = DateTime.UtcNow
        };
    }
}
