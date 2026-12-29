using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using WebGis.Host.Common;
using WebGis.Host.Data;
using WebGis.Host.Gateway;

namespace WebGis.Host.Modules.Basemap;

public sealed record BasemapRevisionAdminDto(
    long Revision, string Title, int SortOrder, string Protocol, string ConnectionKey, string ConnectionLabel,
    string ServiceKind, string Crs, double[] Extent, object? Options, BasemapGridDocument Grid,
    string Attribution, string PolicyKey, bool AllowCache, bool AllowPrint, string Fingerprint,
    DateTime CreatedAtUtc, Guid CreatedBy);

public sealed record BasemapTestEvidenceDto(
    bool Passed, string? Code, string? Detail, string Fingerprint, string ConnectionVersion, DateTime TestedAtUtc, Guid? TestedBy);

public sealed record BasemapPreviewEvidenceDto(string Fingerprint, DateTime ConfirmedAtUtc, Guid? ConfirmedBy);

public sealed record BasemapDraftAdminDto(
    long ProposedRevision, BasemapRevisionAdminDto Revision, BasemapTestEvidenceDto? LastTest, BasemapPreviewEvidenceDto? LastPreview);

public sealed record BasemapAdminDetail(
    Guid Id, string State, long? PublishedRevision, long RowVersion, string ETag,
    DateTime CreatedAtUtc, Guid CreatedBy, DateTime UpdatedAtUtc, Guid UpdatedBy,
    BasemapRevisionAdminDto? LiveRevision, BasemapRevisionAdminDto? LatestRevision, BasemapDraftAdminDto? Draft);

public sealed record BasemapAdminListItem(
    Guid Id, string Title, string Protocol, string ConnectionKey, string ConnectionLabel, string Crs, string ServiceKind,
    int SortOrder, long? PublishedRevision, string State, long? DraftRevision, bool? LastTestPassed, string? LastTestCode,
    DateTime? LastTestAtUtc, DateTime UpdatedAtUtc, long RowVersion, string ETag);

public sealed record BasemapTestResult(
    bool Passed, string Code, string Detail, DateTime TestedAtUtc, long Revision, string Fingerprint, string? ConnectionVersion);

public sealed record BasemapPreviewResult(byte[] Bytes, string ContentType, string Receipt, DateTime ExpiresAtUtc);

public sealed record BasemapCacheSettingsDto(
    int TtlSeconds, long MaxBytes, long RowVersion, string ETag, DateTime? UpdatedAtUtc, Guid? UpdatedBy);

public sealed class BasemapControlService(
    BasemapRegistry registry,
    BasemapSettingsBuilder builder,
    BasemapUpstreamClient upstream,
    BasemapTileCache cache,
    BasemapUpstreamGate gate,
    WebGisDbContext db,
    WebGisAuthz authz,
    IHttpContextAccessor accessor,
    IHubContext<SessionHub> hub,
    ILogger<BasemapControlService> logger)
{
    private HttpContext Context => accessor.HttpContext ?? throw DomainException.Unauthorized();
    private Guid Actor => Context.User.UserId();
    private string CorrelationId => Activity.Current?.TraceId.ToString() ?? Context.TraceIdentifier;

    public static long ParseIfMatch(HttpContext ctx, bool allowZero = false)
    {
        var raw = ctx.Request.Headers["If-Match"].ToString().Trim();
        if (string.IsNullOrEmpty(raw))
            throw new DomainException(412, "etag_required", "سربرگ If-Match برای این عملیات الزامی است");
        var first = raw.Split(',')[0].Trim();
        if (first.StartsWith("W/", StringComparison.OrdinalIgnoreCase)) first = first[2..].Trim();
        if (first.Length >= 2 && first[0] == '"' && first[^1] == '"') first = first[1..^1];
        if (!BasemapDomain.TryParseStrictLong(first, out var value) || value < 0 || (!allowZero && value <= 0))
            throw new DomainException(412, "etag_invalid", "سربرگ If-Match معتبر نیست");
        return value;
    }

    public async Task<List<BasemapAdminListItem>> ListAsync(CancellationToken ct)
    {
        var sources = await db.BasemapSources.AsNoTracking().ToListAsync(ct);
        var sourceIds = sources.Select(s => s.Id).ToList();
        var revisions = await db.BasemapRevisions.AsNoTracking().Where(r => sourceIds.Contains(r.SourceId)).ToListAsync(ct);
        var drafts = await db.BasemapDrafts.AsNoTracking().Where(d => sourceIds.Contains(d.SourceId)).ToListAsync(ct);
        var items = new List<BasemapAdminListItem>();
        foreach (var source in sources)
        {
            var sourceRevisions = revisions.Where(r => r.SourceId == source.Id).ToList();
            var draft = drafts.FirstOrDefault(d => d.SourceId == source.Id);
            var live = source.PublishedRevision is { } pr ? sourceRevisions.FirstOrDefault(r => r.Revision == pr) : null;
            var proposed = draft?.ProposedRevision is { } dr ? sourceRevisions.FirstOrDefault(r => r.Revision == dr) : null;
            var effective = live ?? proposed;
            var connection = effective is not null ? registry.FindConnection(effective.ConnectionKey) : null;
            var hasDraft = proposed is not null;
            items.Add(new BasemapAdminListItem(
                source.Id, effective?.Title ?? "", effective?.Protocol ?? "", effective?.ConnectionKey ?? "",
                connection?.Label ?? effective?.ConnectionKey ?? "", effective?.Crs ?? registry.ViewCrs, effective?.ServiceKind ?? "",
                effective?.SortOrder ?? 0, source.PublishedRevision, source.State, proposed?.Revision,
                hasDraft ? draft?.LastTestPassed : null, hasDraft ? draft?.LastTestCode : null,
                hasDraft ? draft?.LastTestAtUtc : null, source.UpdatedAtUtc, source.RowVersion, $"\"{source.RowVersion}\""));
        }
        return items.OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToList();
    }

    public async Task<BasemapAdminDetail> GetAsync(Guid id, CancellationToken ct)
    {
        var detail = await LoadDetailAsync(id, ct);
        return detail ?? throw DomainException.NotFound("منبع نقشه پایه یافت نشد", "basemap_not_found");
    }

    public Task<object> GetConnectionsAsync()
    {
        var result = new
        {
            viewCrs = registry.ViewCrs,
            items = registry.Connections.Select(c => new { key = c.Key, label = c.Label, protocol = c.Protocol, serviceKind = c.ServiceKind, version = c.Version }),
            policies = registry.Policies.Select(p => new { key = p.Key, title = p.Title })
        };
        return Task.FromResult<object>(result);
    }

    public async Task<BasemapCacheSettingsDto> GetCacheSettingsAsync(CancellationToken ct)
    {
        var setting = await db.BasemapSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        if (setting is null)
        {
            var defaults = registry.Options.Cache;
            return new BasemapCacheSettingsDto(defaults.TtlSeconds, defaults.MaxBytes, 0, "\"0\"", null, null);
        }
        return ToCacheSettingsDto(setting);
    }

    public async Task<BasemapCacheSettingsDto> UpdateCacheSettingsAsync(
        int? ttlSeconds, long? maxBytes, long expectedRowVersion, CancellationToken ct)
    {
        if (ttlSeconds is not { } ttl || maxBytes is not { } max || ttl is < 0 or > 86400 || max < 0)
            throw DomainException.BadRequest("مدت کش باید بین ۰ تا ۸۶۴۰۰ ثانیه و سقف حجم کش نامنفی باشد", "basemap_cache_settings_invalid");
        if (expectedRowVersion < 0)
            throw new DomainException(412, "etag_invalid", "سربرگ If-Match معتبر نیست");
        var actor = Actor;
        var correlation = CorrelationId;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE basemap.basemap_setting IN SHARE ROW EXCLUSIVE MODE", ct);
        var setting = await db.BasemapSettings.FirstOrDefaultAsync(ct);
        var currentVersion = setting?.RowVersion ?? 0;
        if (currentVersion != expectedRowVersion)
            throw new DomainException(412, "etag_mismatch", "تنظیمات کش توسط مدیر دیگری تغییر کرده است؛ اطلاعات را تازه‌سازی کنید");
        var now = DateTime.UtcNow;
        if (setting is null)
        {
            setting = new BasemapSetting
            {
                Id = 1, TtlSeconds = ttl, MaxBytes = max, RowVersion = 1, UpdatedAtUtc = now, UpdatedBy = actor
            };
            db.BasemapSettings.Add(setting);
        }
        else
        {
            setting.TtlSeconds = ttl;
            setting.MaxBytes = max;
            setting.RowVersion++;
            setting.UpdatedAtUtc = now;
            setting.UpdatedBy = actor;
        }
        db.BasemapAudits.Add(Audit(actor, null, null, "cache_settings_update", "success", null,
            $"ttlSeconds={ttl}, maxBytes={max}", correlation));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToCacheSettingsDto(setting);
    }

    private static BasemapCacheSettingsDto ToCacheSettingsDto(BasemapSetting setting) =>
        new(setting.TtlSeconds, setting.MaxBytes, setting.RowVersion, $"\"{setting.RowVersion}\"", setting.UpdatedAtUtc, setting.UpdatedBy);

    public async Task<object> DiscoverAsync(string? connectionKey, CancellationToken ct)
    {
        var connection = registry.FindConnection((connectionKey ?? "").Trim());
        if (connection is null)
            throw DomainException.BadRequest("alias اتصال انتخاب‌شده در فهرست مجاز سرور وجود ندارد", "connection_not_found");
        try
        {
            object result;
            if (connection.Protocol == "xyz")
            {
                result = new
                {
                    protocol = "xyz", connectionKey = connection.Key, label = connection.Label, serviceKind = connection.ServiceKind, version = connection.Version,
                    patterns = connection.Config.Xyz.Patterns.Select(p => new { key = p.Key, title = string.IsNullOrWhiteSpace(p.Value.Title) ? p.Key : p.Value.Title, format = p.Value.Format }),
                    grids = connection.Config.Xyz.Grids.Select(g => new
                    {
                        key = g.Key, title = string.IsNullOrWhiteSpace(g.Value.Title) ? g.Key : g.Value.Title, crs = BasemapDomain.NormalizeCrs(g.Value.Crs),
                        minZoom = g.Value.MinZoom, maxZoom = g.Value.MaxZoom, tileSizes = g.Value.TileSizes, tms = g.Value.Tms
                    })
                };
            }
            else
            {
                var capabilities = await upstream.GetWmtsCapabilitiesAsync(connection, ct);
                var layers = capabilities.Layers
                    .Where(l => l.MatrixSets.Any(m => m.Levels.Count > 0))
                    .Select(l => new
                    {
                        identifier = l.Identifier, title = l.Title,
                        styles = l.Styles.Select(s => new { identifier = s.Identifier, title = s.Title, isDefault = s.IsDefault }),
                        formats = l.Formats,
                        matrixSets = l.MatrixSets.Where(m => m.Levels.Count > 0).Select(m => new
                        {
                            identifier = m.Identifier, crs = m.Crs,
                            levels = m.Levels.Select(lv => new { level = lv.Level, resolution = lv.Resolution, origin = lv.Origin, tileSize = lv.TileSize, matrixSize = lv.MatrixSize, limits = lv.Limits })
                        })
                    }).ToList();
                if (layers.Count == 0)
                    throw DomainException.Domain("هیچ لایه WMTS سازگار با CRS نمای مصوب در capabilities یافت نشد", "no_compatible_wmts_layer");
                result = new { protocol = "wmts", connectionKey = connection.Key, label = connection.Label, serviceKind = connection.ServiceKind, version = connection.Version, layers };
            }
            await TryAuditStandaloneAsync(Actor, null, null, "discover", "success", null, null, ct);
            return result;
        }
        catch (BasemapUpstreamException ex)
        {
            await TryAuditStandaloneAsync(Actor, null, null, "discover", "failure", ex.Code, ex.SafeMessage, ct);
            throw new DomainException(ex.StatusCode, ex.Code, ex.SafeMessage);
        }
        catch (DomainException ex)
        {
            await TryAuditStandaloneAsync(Actor, null, null, "discover", "failure", ex.Code, ex.Message, ct);
            throw;
        }
    }

    public async Task<BasemapAdminDetail> CreateAsync(BasemapWriteRequest request, CancellationToken ct)
    {
        var actor = Actor;
        var correlation = CorrelationId;
        var sourceId = Guid.NewGuid();
        BasemapRevision revision;
        try
        {
            revision = await builder.BuildRevisionAsync(sourceId, 1, request, actor, ct);
        }
        catch (DomainException ex)
        {
            await TryAuditStandaloneAsync(actor, sourceId, 1, "create", "failure", ex.Code, ex.Message, ct);
            throw;
        }
        var now = DateTime.UtcNow;
        var source = new BasemapSource
        {
            Id = sourceId, State = "draft", PublishedRevision = null, RowVersion = 1,
            CreatedAtUtc = now, CreatedBy = actor, UpdatedAtUtc = now, UpdatedBy = actor
        };
        var draft = new BasemapDraft { SourceId = sourceId, ProposedRevision = 1 };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.BasemapSources.Add(source);
        await db.SaveChangesAsync(ct);
        db.BasemapRevisions.Add(revision);
        db.BasemapDrafts.Add(draft);
        db.BasemapAudits.Add(Audit(actor, sourceId, 1, "create", "success", null, null, correlation));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await LoadDetailAsync(sourceId, ct))!;
    }

    public async Task<BasemapAdminDetail> UpdateDraftAsync(Guid id, long expectedRowVersion, BasemapWriteRequest request, CancellationToken ct)
    {
        var snapshot = await db.BasemapSources.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct)
                       ?? throw DomainException.NotFound("منبع نقشه پایه یافت نشد", "basemap_not_found");
        if (snapshot.RowVersion != expectedRowVersion)
            throw new DomainException(412, "etag_mismatch", "منبع نقشه پایه توسط کاربر دیگری تغییر کرده است؛ اطلاعات را تازه‌سازی کنید");
        var actor = Actor;
        var correlation = CorrelationId;
        BasemapRevision candidate;
        try
        {
            candidate = await builder.BuildRevisionAsync(id, 0, request, actor, ct);
        }
        catch (DomainException ex)
        {
            await TryAuditStandaloneAsync(actor, id, null, "update_draft", "failure", ex.Code, ex.Message, ct);
            throw;
        }
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var source = await LockSourceAsync(id, expectedRowVersion, ct);
        var nextRevision = (await db.BasemapRevisions.Where(r => r.SourceId == id).MaxAsync(r => (long?)r.Revision, ct) ?? 0) + 1;
        candidate.Revision = nextRevision;
        if (source.State == "archived")
        {
            source.State = "draft";
            source.PublishedRevision = null;
        }
        db.BasemapRevisions.Add(candidate);
        var draft = await db.BasemapDrafts.FirstOrDefaultAsync(d => d.SourceId == id, ct);
        if (draft is null)
        {
            draft = new BasemapDraft { SourceId = id };
            db.BasemapDrafts.Add(draft);
        }
        draft.ProposedRevision = nextRevision;
        ResetEvidence(draft);
        Touch(source, actor);
        db.BasemapAudits.Add(Audit(actor, id, nextRevision, "update_draft", "success", null, null, correlation));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await LoadDetailAsync(id, ct))!;
    }

    public async Task<BasemapTestResult> TestAsync(Guid id, long requestedRevision, long expectedRowVersion, CancellationToken ct)
    {
        var snapshot = await db.BasemapSources.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct)
                       ?? throw DomainException.NotFound("منبع نقشه پایه یافت نشد", "basemap_not_found");
        if (snapshot.RowVersion != expectedRowVersion)
            throw new DomainException(412, "etag_mismatch", "منبع نقشه پایه توسط کاربر دیگری تغییر کرده است؛ اطلاعات را تازه‌سازی کنید");
        var draftSnapshot = await db.BasemapDrafts.AsNoTracking().FirstOrDefaultAsync(d => d.SourceId == id, ct);
        if (draftSnapshot?.ProposedRevision != requestedRevision)
            throw DomainException.Conflict("نسخه پیشنهادی پیش‌نویس تغییر کرده است؛ آزمون را از نو آغاز کنید", "basemap_draft_mismatch");
        var revision = await db.BasemapRevisions.AsNoTracking()
            .FirstOrDefaultAsync(r => r.SourceId == id && r.Revision == requestedRevision, ct)
            ?? throw DomainException.NotFound("نسخه پیشنهادی نقشه پایه یافت نشد", "basemap_revision_not_found");
        var connection = registry.FindConnection(revision.ConnectionKey);
        if (connection is not null)
            await EnsurePolicyAsync(revision, ct);

        bool passed;
        string code;
        string detail;
        string? connectionVersion = connection?.Version;
        if (connection is null)
        {
            passed = false; code = "basemap_connection_unavailable"; detail = "اتصال ثبت‌شده منبع در پیکربندی سرور موجود نیست";
        }
        else if (!string.Equals(BasemapSettingsBuilder.ComputeFingerprint(revision, connection), revision.Fingerprint, StringComparison.Ordinal))
        {
            passed = false; code = "basemap_connection_changed"; detail = "پیکربندی اتصال تغییر کرده است؛ پیش‌نویس جدید بسازید و آزمون را تکرار کنید";
        }
        else
        {
            var outcome = await ExecuteTestAsync(revision, connection, ct);
            passed = outcome.Passed; code = outcome.Code; detail = outcome.Detail;
        }

        var testedAt = DateTime.UtcNow;
        var actor = Actor;
        var correlation = CorrelationId;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var source = await LockSourceAsync(id, expectedRowVersion, ct);
        var draft = await db.BasemapDrafts.FirstOrDefaultAsync(d => d.SourceId == id, ct)
                    ?? throw DomainException.Conflict("پیش‌نویسی برای این منبع وجود ندارد", "basemap_no_draft");
        if (draft.ProposedRevision != requestedRevision)
            throw DomainException.Conflict("نسخه پیشنهادی پیش‌نویس هنگام آزمون تغییر کرده است", "basemap_draft_mismatch");
        draft.LastTestFingerprint = revision.Fingerprint;
        draft.LastTestConnectionVersion = connectionVersion;
        draft.LastTestAtUtc = testedAt;
        draft.LastTestBy = actor;
        draft.LastTestPassed = passed;
        draft.LastTestCode = code;
        draft.LastTestDetail = detail.Length > 500 ? detail[..500] : detail;
        Touch(source, actor);
        db.BasemapAudits.Add(Audit(actor, id, requestedRevision, "test", passed ? "success" : "failure", code, detail, correlation));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new BasemapTestResult(passed, code, detail, testedAt, requestedRevision, revision.Fingerprint, connectionVersion);
    }

    public async Task<BasemapPreviewResult> PreviewAsync(
        Guid id, string? revisionText, string? levelText, string? colText, string? rowText, CancellationToken ct)
    {
        if (!BasemapDomain.TryParseStrictLong(revisionText, out var revisionNumber) ||
            !BasemapDomain.TryParseStrictLong(levelText, out var level) ||
            !BasemapDomain.TryParseStrictLong(colText, out var col) ||
            !BasemapDomain.TryParseStrictLong(rowText, out var row) ||
            level > int.MaxValue)
            throw DomainException.BadRequest("مختصات یا نسخه پیش‌نمایش نامعتبر است", "preview_coordinates_invalid");
        var source = await db.BasemapSources.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct)
                     ?? throw DomainException.NotFound("منبع نقشه پایه یافت نشد", "basemap_not_found");
        var draft = await db.BasemapDrafts.AsNoTracking().FirstOrDefaultAsync(d => d.SourceId == id, ct);
        if (draft?.ProposedRevision != revisionNumber)
            throw DomainException.Conflict("پیش‌نمایش فقط برای پیش‌نویس فعلی مجاز است", "basemap_draft_mismatch");
        var revision = await db.BasemapRevisions.AsNoTracking()
            .FirstOrDefaultAsync(r => r.SourceId == id && r.Revision == revisionNumber, ct)
            ?? throw DomainException.NotFound("نسخه پیش‌نمایش یافت نشد", "basemap_revision_not_found");
        var connection = registry.FindConnection(revision.ConnectionKey)
                         ?? throw new DomainException(503, "basemap_connection_unavailable", "سرویس نقشه پایه در دسترس نیست");
        if (!string.Equals(BasemapSettingsBuilder.ComputeFingerprint(revision, connection), revision.Fingerprint, StringComparison.Ordinal))
            throw new DomainException(503, "basemap_connection_changed", "پیکربندی اتصال نقشه پایه تغییر کرده است");
        var grid = ParseGrid(revision);
        if (level < 0 || level >= grid.Levels.Count)
            throw DomainException.BadRequest("سطح پیش‌نمایش نامعتبر است", "tile_level_invalid");
        if (!BasemapDomain.TryGetAllowedTile(grid, revision.Extent, level, col, row))
            throw DomainException.BadRequest("کاشی پیش‌نمایش خارج از محدوده مجاز منبع است", "tile_out_of_range");
        await EnsurePolicyAsync(revision, ct);
        try
        {
            using var lease = await gate.AcquireAsync(ct);
            var tile = await upstream.FetchTileAsync(connection, revision, (int)level, col, row, ct);
            if (tile.NoContent)
                throw DomainException.Domain("برای این کاشی تصویر پیش‌نمایشی موجود نیست", "preview_no_data");
            var now = DateTime.UtcNow;
            var expires = now.AddMinutes(registry.Options.PreviewReceiptMinutes);
            var receipt = IssuePreviewReceipt(id, revision.Revision, revision.Fingerprint, Actor, expires);
            _ = source;
            return new BasemapPreviewResult(tile.Bytes, tile.ContentType, receipt, expires);
        }
        catch (BasemapUpstreamException ex)
        {
            if (ex.StatusCode == 429) throw new DomainException(429, ex.Code, ex.SafeMessage);
            throw new DomainException(ex.StatusCode is 400 or 502 or 503 or 504 ? ex.StatusCode : 503, ex.Code, ex.SafeMessage);
        }
    }

    public async Task<BasemapAdminDetail> ConfirmPreviewAsync(Guid id, long revisionNumber, string? receipt, long expectedRowVersion, CancellationToken ct)
    {
        var sourceSnapshot = await db.BasemapSources.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct)
                             ?? throw DomainException.NotFound("منبع نقشه پایه یافت نشد", "basemap_not_found");
        if (sourceSnapshot.RowVersion != expectedRowVersion)
            throw new DomainException(412, "etag_mismatch", "منبع نقشه پایه توسط کاربر دیگری تغییر کرده است؛ اطلاعات را تازه‌سازی کنید");
        var revision = await db.BasemapRevisions.AsNoTracking()
            .FirstOrDefaultAsync(r => r.SourceId == id && r.Revision == revisionNumber, ct)
            ?? throw DomainException.NotFound("نسخه پیش‌نویس یافت نشد", "basemap_revision_not_found");
        if (!ValidatePreviewReceipt(receipt, id, revision.Revision, revision.Fingerprint, Actor))
            throw DomainException.Domain("رسید پیش‌نمایش معتبر نیست یا منقضی شده است", "preview_receipt_invalid");
        var actor = Actor;
        var correlation = CorrelationId;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var source = await LockSourceAsync(id, expectedRowVersion, ct);
        var draft = await db.BasemapDrafts.FirstOrDefaultAsync(d => d.SourceId == id, ct);
        if (draft?.ProposedRevision != revisionNumber)
            throw DomainException.Conflict("نسخه پیش‌نویس تغییر کرده است؛ پیش‌نمایش و تأیید باید تکرار شوند", "basemap_draft_mismatch");
        draft.LastPreviewFingerprint = revision.Fingerprint;
        draft.LastPreviewAtUtc = DateTime.UtcNow;
        draft.LastPreviewBy = actor;
        Touch(source, actor);
        db.BasemapAudits.Add(Audit(actor, id, revisionNumber, "confirm_preview", "success", null, "تأیید پیش‌نمایش معتبر برای fingerprint فعلی", correlation));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await LoadDetailAsync(id, ct))!;
    }

    public async Task<BasemapAdminDetail> PublishAsync(Guid id, long revisionNumber, long expectedRowVersion, CancellationToken ct)
    {
        var actor = Actor;
        var correlation = CorrelationId;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var source = await LockSourceAsync(id, expectedRowVersion, ct);
            if (source.State == "archived")
                throw DomainException.Conflict("منبع بایگانی‌شده قابل انتشار نیست؛ ابتدا پیش‌نویس جدید بسازید", "basemap_archived");
            var draft = await db.BasemapDrafts.FirstOrDefaultAsync(d => d.SourceId == id, ct);
            if (draft?.ProposedRevision != revisionNumber)
                throw DomainException.Conflict("نسخه درخواستی پیش‌نویس فعلی این منبع نیست", "basemap_draft_mismatch");
            var revision = await db.BasemapRevisions.AsNoTracking()
                .FirstOrDefaultAsync(r => r.SourceId == id && r.Revision == revisionNumber, ct)
                ?? throw DomainException.NotFound("نسخه پیش‌نویس یافت نشد", "basemap_revision_not_found");
            var connection = registry.FindConnection(revision.ConnectionKey);
            if (connection is null)
                throw DomainException.Domain("اتصال ثبت‌شده منبع در پیکربندی سرور موجود نیست", "basemap_connection_unavailable");
            if (!string.Equals(BasemapSettingsBuilder.ComputeFingerprint(revision, connection), revision.Fingerprint, StringComparison.Ordinal))
                throw DomainException.Domain("پیکربندی اتصال پس از آزمون تغییر کرده است؛ آزمون و پیش‌نمایش باید تکرار شوند", "basemap_connection_changed");
            var grid = ParseGrid(revision);
            var gridError = BasemapDomain.ValidateGrid(grid, revision.Extent, registry.ViewCrs);
            if (gridError is not null)
                throw DomainException.Domain(gridError, "basemap_grid_invalid");
            if (draft.LastTestPassed != true || draft.LastTestFingerprint != revision.Fingerprint || draft.LastTestConnectionVersion != connection.Version)
            {
                var code = draft.LastTestPassed == false && draft.LastTestFingerprint == revision.Fingerprint ? "basemap_test_failed" : "basemap_test_required";
                throw DomainException.Domain("انتشار بدون آزمون موفق معتبر برای همین تنظیمات و اتصال مجاز نیست", code);
            }
            if (draft.LastPreviewFingerprint != revision.Fingerprint || draft.LastPreviewBy is null || draft.LastPreviewAtUtc is null)
                throw DomainException.Domain("انتشار بدون تأیید پیش‌نمایش معتبر برای همین تنظیمات مجاز نیست", "basemap_preview_not_confirmed");

            source.State = "active";
            source.PublishedRevision = revisionNumber;
            draft.ProposedRevision = null;
            ResetEvidence(draft);
            Touch(source, actor);
            db.BasemapAudits.Add(Audit(actor, id, revisionNumber, "publish", "success", null, null, correlation));
            db.OutboxEvents.Add(new WebGisOutboxEvent
            {
                Type = "BasemapCatalogChanged",
                Revision = revisionNumber,
                OccurredAtUtc = DateTime.UtcNow,
                PayloadJson = JsonSerializer.Serialize(new { sourceId = id, revision = revisionNumber, state = "active" }, BasemapDomain.StorageJson)
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            cache.InvalidateSource(id);
            await NotifyCatalogChangedAsync("publish", id, revisionNumber);
            return (await LoadDetailAsync(id, ct))!;
        }
        catch (DomainException ex)
        {
            await TryAuditStandaloneAsync(actor, id, revisionNumber, "publish", "failure", ex.Code, ex.Message, ct);
            throw;
        }
    }

    public async Task<BasemapAdminDetail> DisableAsync(Guid id, long expectedRowVersion, CancellationToken ct)
    {
        var actor = Actor;
        var correlation = CorrelationId;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var source = await LockSourceAsync(id, expectedRowVersion, ct);
            if (source.State == "archived")
                throw DomainException.Conflict("منبع بایگانی‌شده قابل غیرفعال‌سازی نیست", "basemap_archived");
            if (source.State != "disabled")
            {
                source.State = "disabled";
                Touch(source, actor);
                db.BasemapAudits.Add(Audit(actor, id, source.PublishedRevision, "disable", "success", null, null, correlation));
                db.OutboxEvents.Add(new WebGisOutboxEvent
                {
                    Type = "BasemapCatalogChanged", Revision = source.PublishedRevision ?? 0, OccurredAtUtc = DateTime.UtcNow,
                    PayloadJson = JsonSerializer.Serialize(new { sourceId = id, revision = source.PublishedRevision, state = "disabled" }, BasemapDomain.StorageJson)
                });
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                cache.InvalidateSource(id);
                await NotifyCatalogChangedAsync("disable", id, source.PublishedRevision);
            }
            else await tx.CommitAsync(ct);
        }
        catch (DomainException ex)
        {
            await TryAuditStandaloneAsync(actor, id, null, "disable", "failure", ex.Code, ex.Message, ct);
            throw;
        }
        return (await LoadDetailAsync(id, ct))!;
    }

    public async Task<BasemapAdminDetail> ArchiveAsync(Guid id, long expectedRowVersion, CancellationToken ct)
    {
        var actor = Actor;
        var correlation = CorrelationId;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var source = await LockSourceAsync(id, expectedRowVersion, ct);
            if (source.State != "archived")
            {
                var previousRevision = source.PublishedRevision;
                source.State = "archived";
                source.PublishedRevision = null;
                Touch(source, actor);
                var draft = await db.BasemapDrafts.FirstOrDefaultAsync(d => d.SourceId == id, ct);
                if (draft is not null)
                {
                    draft.ProposedRevision = null;
                    ResetEvidence(draft);
                }
                db.BasemapAudits.Add(Audit(actor, id, previousRevision, "archive", "success", null, null, correlation));
                db.OutboxEvents.Add(new WebGisOutboxEvent
                {
                    Type = "BasemapCatalogChanged", Revision = previousRevision ?? 0, OccurredAtUtc = DateTime.UtcNow,
                    PayloadJson = JsonSerializer.Serialize(new { sourceId = id, revision = previousRevision, state = "archived" }, BasemapDomain.StorageJson)
                });
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                cache.InvalidateSource(id);
                await NotifyCatalogChangedAsync("archive", id, previousRevision);
            }
            else await tx.CommitAsync(ct);
        }
        catch (DomainException ex)
        {
            await TryAuditStandaloneAsync(actor, id, null, "archive", "failure", ex.Code, ex.Message, ct);
            throw;
        }
        return (await LoadDetailAsync(id, ct))!;
    }

    private async Task<(bool Passed, string Code, string Detail)> ExecuteTestAsync(BasemapRevision revision, BasemapConnection connection, CancellationToken ct)
    {
        try
        {
            var grid = ParseGrid(revision);
            if (revision.Protocol == "wmts")
            {
                var options = JsonSerializer.Deserialize<WmtsRevisionOptions>(revision.OptionsJson, BasemapDomain.StorageJson)
                              ?? throw new BasemapUpstreamException(502, "capabilities_invalid", "تنظیمات WMTS ذخیره‌شده معتبر نیست");
                var capabilities = await upstream.GetWmtsCapabilitiesAsync(connection, ct);
                var layer = capabilities.Layers.FirstOrDefault(l => l.Identifier == options.Layer);
                var matrixSet = layer?.MatrixSets.FirstOrDefault(m => m.Identifier == options.MatrixSet && m.Levels.Count > 0);
                if (layer is null || !layer.Styles.Any(s => s.Identifier == options.Style) || !layer.Formats.Contains(options.Format, StringComparer.OrdinalIgnoreCase) || matrixSet is null)
                    return (false, "capabilities_changed", "لایه، style، format یا matrixSet انتخاب‌شده در capabilities فعلی موجود نیست");
                if (!GridsEquivalent(grid, matrixSet.Levels))
                    return (false, "capabilities_changed", "matrix یا limits سرویس WMTS تغییر کرده است؛ پیش‌نویس باید بازبینی شود");
            }
            if (!TryPickSampleTile(grid, revision.Extent, out var levelIndex, out var col, out var row))
                return (false, "no_sample_tile", "کاشی نمونه‌ای داخل گستره و limits معتبر برای آزمون یافت نشد");
            using var lease = await gate.AcquireAsync(ct);
            var tile = await upstream.FetchTileAsync(connection, revision, levelIndex, col, row, ct);
            return tile.NoContent
                ? (false, "no_sample_tile", "سرویس بالادست برای کاشی نمونه داخل گستره تصویری برنگرداند")
                : (true, "ok", "اتصال برقرار است؛ تصویر نمونه با MIME، رمزگشایی و ابعاد grid معتبر تأیید شد");
        }
        catch (BasemapUpstreamException ex)
        {
            if (ex.StatusCode == 429) throw new DomainException(429, ex.Code, ex.SafeMessage);
            return (false, ex.Code, ex.SafeMessage);
        }
    }

    private async Task EnsurePolicyAsync(BasemapRevision revision, CancellationToken ct)
    {
        var policy = registry.FindPolicy(revision.PolicyKey)
                     ?? throw DomainException.Forbidden("سیاست دسترسی این نقشه پایه در سرور تعریف نشده است");
        var decisions = await authz.DecideAsync(policy.RequiredActivities, ct);
        if (!policy.RequiredActivities.All(a => decisions.TryGetValue(a, out var allowed) && allowed))
            throw DomainException.Forbidden("خطا در دسترسی: شما به داده این نقشه پایه دسترسی ندارید");
    }

    private async Task<BasemapSource> LockSourceAsync(Guid id, long expected, CancellationToken ct)
    {
        var source = await db.BasemapSources.FromSqlInterpolated($"SELECT * FROM basemap.basemap_source WHERE id = {id} FOR UPDATE").FirstOrDefaultAsync(ct)
                     ?? throw DomainException.NotFound("منبع نقشه پایه یافت نشد", "basemap_not_found");
        if (source.RowVersion != expected)
            throw new DomainException(412, "etag_mismatch", "منبع نقشه پایه توسط کاربر دیگری تغییر کرده است؛ اطلاعات را تازه‌سازی کنید");
        return source;
    }

    private static void Touch(BasemapSource source, Guid actor)
    {
        source.RowVersion++;
        source.UpdatedAtUtc = DateTime.UtcNow;
        source.UpdatedBy = actor;
    }

    private static void ResetEvidence(BasemapDraft draft)
    {
        draft.LastTestFingerprint = null;
        draft.LastTestConnectionVersion = null;
        draft.LastTestAtUtc = null;
        draft.LastTestBy = null;
        draft.LastTestPassed = null;
        draft.LastTestCode = null;
        draft.LastTestDetail = null;
        draft.LastPreviewFingerprint = null;
        draft.LastPreviewAtUtc = null;
        draft.LastPreviewBy = null;
    }

    private BasemapAudit Audit(Guid actor, Guid? sourceId, long? revision, string operation, string result, string? code, string? detail, string correlationId) => new()
    {
        Id = Guid.NewGuid(), OccurredAtUtc = DateTime.UtcNow, ActorId = actor, SourceId = sourceId, Revision = revision,
        Operation = operation, Result = result, Code = code is { Length: > 80 } ? code[..80] : code,
        Detail = detail is { Length: > 500 } ? detail[..500] : detail, CorrelationId = correlationId
    };

    private async Task TryAuditStandaloneAsync(Guid? actor, Guid? sourceId, long? revision, string operation, string result, string? code, string? detail, CancellationToken ct)
    {
        try
        {
            db.BasemapAudits.Add(Audit(actor ?? Guid.Empty, sourceId, revision, operation, result, code, detail, CorrelationId));
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Basemap audit write failed for operation {Operation}", operation);
        }
    }

    private async Task NotifyCatalogChangedAsync(string operation, Guid sourceId, long? revision)
    {
        try
        {
            await hub.Clients.All.SendAsync("BasemapCatalogChanged", new { sourceId, revision, operation });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Basemap catalog notification failed for {SourceId}", sourceId);
        }
    }

    private async Task<BasemapAdminDetail?> LoadDetailAsync(Guid id, CancellationToken ct)
    {
        var source = await db.BasemapSources.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct);
        if (source is null) return null;
        var revisions = await db.BasemapRevisions.AsNoTracking().Where(r => r.SourceId == id).ToListAsync(ct);
        var draft = await db.BasemapDrafts.AsNoTracking().FirstOrDefaultAsync(d => d.SourceId == id, ct);
        var live = source.PublishedRevision is { } pr ? revisions.FirstOrDefault(r => r.Revision == pr) : null;
        var proposed = draft?.ProposedRevision is { } dr ? revisions.FirstOrDefault(r => r.Revision == dr) : null;
        var latest = revisions.OrderByDescending(r => r.Revision).FirstOrDefault();
        BasemapDraftAdminDto? draftDto = null;
        if (proposed is not null && draft is not null)
        {
            BasemapTestEvidenceDto? lastTest = draft.LastTestAtUtc is { } testedAt
                ? new BasemapTestEvidenceDto(draft.LastTestPassed == true, draft.LastTestCode, draft.LastTestDetail, draft.LastTestFingerprint ?? "", draft.LastTestConnectionVersion ?? "", testedAt, draft.LastTestBy)
                : null;
            BasemapPreviewEvidenceDto? lastPreview = draft.LastPreviewAtUtc is { } previewAt
                ? new BasemapPreviewEvidenceDto(draft.LastPreviewFingerprint ?? "", previewAt, draft.LastPreviewBy)
                : null;
            draftDto = new BasemapDraftAdminDto(proposed.Revision, ToAdminDto(proposed), lastTest, lastPreview);
        }
        return new BasemapAdminDetail(
            source.Id, source.State, source.PublishedRevision, source.RowVersion, $"\"{source.RowVersion}\"",
            source.CreatedAtUtc, source.CreatedBy, source.UpdatedAtUtc, source.UpdatedBy,
            live is null ? null : ToAdminDto(live), latest is null ? null : ToAdminDto(latest), draftDto);
    }

    private BasemapRevisionAdminDto ToAdminDto(BasemapRevision revision)
    {
        var grid = ParseGrid(revision);
        object? options = null;
        try
        {
            if (revision.Protocol == "xyz")
            {
                var xyz = JsonSerializer.Deserialize<XyzRevisionOptions>(revision.OptionsJson, BasemapDomain.StorageJson);
                if (xyz is not null) options = new { patternKey = xyz.PatternKey, gridKey = xyz.GridKey, minZoom = xyz.MinZoom, maxZoom = xyz.MaxZoom, tileSize = xyz.TileSize, format = xyz.Format };
            }
            else if (revision.Protocol == "wmts")
            {
                var wmts = JsonSerializer.Deserialize<WmtsRevisionOptions>(revision.OptionsJson, BasemapDomain.StorageJson);
                if (wmts is not null) options = new { layer = wmts.Layer, style = wmts.Style, format = wmts.Format, matrixSet = wmts.MatrixSet };
            }
        }
        catch (JsonException) { options = null; }
        return new BasemapRevisionAdminDto(
            revision.Revision, revision.Title, revision.SortOrder, revision.Protocol, revision.ConnectionKey,
            registry.FindConnection(revision.ConnectionKey)?.Label ?? revision.ConnectionKey, revision.ServiceKind, revision.Crs,
            revision.Extent.ToArray(), options, grid, revision.Attribution, revision.PolicyKey, revision.AllowCache, revision.AllowPrint,
            revision.Fingerprint, revision.CreatedAtUtc, revision.CreatedBy);
    }

    private static BasemapGridDocument ParseGrid(BasemapRevision revision)
    {
        try
        {
            return JsonSerializer.Deserialize<BasemapGridDocument>(revision.GridJson, BasemapDomain.StorageJson)
                   ?? throw new DomainException(503, "basemap_grid_invalid", "grid منبع معتبر نیست");
        }
        catch (JsonException)
        {
            throw new DomainException(503, "basemap_grid_invalid", "grid منبع معتبر نیست");
        }
    }

    private static bool GridsEquivalent(BasemapGridDocument stored, List<BasemapGridLevel> current)
    {
        if (stored.Levels.Count != current.Count) return false;
        for (var i = 0; i < stored.Levels.Count; i++)
        {
            var a = stored.Levels[i];
            var b = current[i];
            if (a.Level != b.Level || a.MatrixId != b.MatrixId || !a.TileSize.SequenceEqual(b.TileSize) ||
                !a.MatrixSize.SequenceEqual(b.MatrixSize) || !a.Limits.SequenceEqual(b.Limits)) return false;
            if (Math.Abs(a.Resolution - b.Resolution) > Math.Max(1e-12, Math.Abs(a.Resolution) * 1e-10)) return false;
            if (Math.Abs(a.Origin[0] - b.Origin[0]) > 1e-9 || Math.Abs(a.Origin[1] - b.Origin[1]) > 1e-9) return false;
        }
        return true;
    }

    private static bool TryPickSampleTile(BasemapGridDocument grid, double[] extent, out int levelIndex, out long col, out long row)
    {
        levelIndex = 0; col = 0; row = 0;
        for (var i = 0; i < grid.Levels.Count; i++)
        {
            var level = grid.Levels[i];
            var tileW = level.Resolution * level.TileSize[0];
            var tileH = level.Resolution * level.TileSize[1];
            var allowedMinX = level.Origin[0] + level.Limits[0] * tileW;
            var allowedMaxX = level.Origin[0] + (level.Limits[2] + 1) * tileW;
            var allowedMaxY = level.Origin[1] - level.Limits[1] * tileH;
            var allowedMinY = level.Origin[1] - (level.Limits[3] + 1) * tileH;
            var minX = Math.Max(extent[0], allowedMinX);
            var maxX = Math.Min(extent[2], allowedMaxX);
            var minY = Math.Max(extent[1], allowedMinY);
            var maxY = Math.Min(extent[3], allowedMaxY);
            if (!(minX < maxX && minY < maxY)) continue;
            var centerX = (minX + maxX) / 2;
            var centerY = (minY + maxY) / 2;
            var candidateCol = (long)Math.Floor((centerX - level.Origin[0]) / tileW);
            var candidateRow = (long)Math.Floor((level.Origin[1] - centerY) / tileH);
            candidateCol = Math.Clamp(candidateCol, level.Limits[0], level.Limits[2]);
            candidateRow = Math.Clamp(candidateRow, level.Limits[1], level.Limits[3]);
            if (BasemapDomain.TryGetAllowedTile(grid, extent, i, candidateCol, candidateRow))
            {
                levelIndex = i; col = candidateCol; row = candidateRow;
                return true;
            }
        }
        return false;
    }

    private string IssuePreviewReceipt(Guid sourceId, long revision, string fingerprint, Guid adminId, DateTime expiresAtUtc)
    {
        var payload = new PreviewReceiptPayload
        {
            Version = 1, SourceId = sourceId, Revision = revision, Fingerprint = fingerprint, AdminId = adminId,
            ExpiresAtUnix = new DateTimeOffset(expiresAtUtc).ToUnixTimeSeconds(), Nonce = Crypto.NewToken(12)
        };
        var payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, BasemapDomain.StorageJson));
        var payloadPart = Base64Url(payloadBytes);
        var signature = SignReceipt(payloadPart);
        return payloadPart + "." + signature;
    }

    private bool ValidatePreviewReceipt(string? receipt, Guid sourceId, long revision, string fingerprint, Guid adminId)
    {
        if (string.IsNullOrWhiteSpace(receipt) || receipt.Length > 4096) return false;
        var parts = receipt.Split('.');
        if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0) return false;
        var expectedSignature = SignReceipt(parts[0]);
        var provided = Encoding.UTF8.GetBytes(parts[1]);
        var expected = Encoding.UTF8.GetBytes(expectedSignature);
        if (provided.Length != expected.Length || !CryptographicOperations.FixedTimeEquals(provided, expected)) return false;
        try
        {
            var payload = JsonSerializer.Deserialize<PreviewReceiptPayload>(Base64UrlDecode(parts[0]), BasemapDomain.StorageJson);
            if (payload is null || payload.Version != 1) return false;
            return payload.SourceId == sourceId && payload.Revision == revision && payload.Fingerprint == fingerprint &&
                   payload.AdminId == adminId && payload.ExpiresAtUnix >= DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            return false;
        }
    }

    private string SignReceipt(string payloadPart)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(registry.Options.PreviewSigningKey));
        return Base64Url(hmac.ComputeHash(Encoding.UTF8.GetBytes(payloadPart)));
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string text)
    {
        var padded = text.Replace('-', '+').Replace('_', '/');
        padded += new string('=', (4 - padded.Length % 4) % 4);
        return Convert.FromBase64String(padded);
    }

    private sealed class PreviewReceiptPayload
    {
        public int Version { get; set; }
        public Guid SourceId { get; set; }
        public long Revision { get; set; }
        public string Fingerprint { get; set; } = "";
        public Guid AdminId { get; set; }
        public long ExpiresAtUnix { get; set; }
        public string Nonce { get; set; } = "";
    }
}
