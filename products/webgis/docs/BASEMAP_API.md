# Basemap Module REST API (WebGIS BFF)

All paths are same-origin under `/api/webgis/v1` unless noted. The gateway uses the existing WebGIS cookie session (`webgis.auth`), CSRF protection (`X-CSRF-Token` for mutating requests), online UAMS `check-batch` authorization on every request, and existing `ProblemDetails` error shape. No endpoint accepts an upstream URL, password, token, or arbitrary header from the client. The browser uses only relative gateway paths, including tiles, previews and capabilities discovery.

A machine-readable subset is in [openapi/basemap.yaml](openapi/basemap.yaml). The runtime host also exposes its generated OpenAPI document (`/openapi/v1.json` and Scalar when `Docs:Enabled` or in Development).

## Common error shape

```json
{
  "type": "about:blank",
  "title": "پیام امن فارسی",
  "detail": "پیام امن فارسی",
  "status": 409,
  "code": "basemap_revision_expired",
  "traceId": "…",
  "correlationId": "…",
  "errors": { "field": ["پیام اعتبارسنجی"] }
}
```

`correlationId` equals the trace identifier and is included in audit/metrics correlation. Upstream bodies, URLs, credentials, headers and XML never appear in error responses or logs.

Common status codes: `400` bad tile/preview coordinates or malformed JSON; `401` missing/revoked session (global security routine; client redirects to login, not a basemap toast); `403` missing permission/policy or admin denied; `404` source missing/not observable/disabled/archived; `409` expired revision for an authorized user, wrong draft state, print confirmation required; `412` If-Match missing/stale; `422` invalid configuration/evidence/receipt; `429` upstream queue full; `502` invalid upstream status/MIME/image/redirect/capabilities; `503` upstream unavailable/TLS/destination denied/credential unavailable; `504` upstream timeout.

## Public map endpoints

### `GET /basemaps`

Returns only `active` basemap sources whose current policy required activities are all granted to the session user (online UAMS check). Sorted by `sortOrder` then source `id`. Response `Cache-Control: private, no-store`. Contains no URL, connection alias, raw grid/matrix identifiers, options, secrets or policy keys.

```json
{
  "items": [{
    "id": "9dcadf9f-023b-4f73-8e54-cb64a31d97de",
    "revision": 3,
    "title": "پس‌زمینه آزمایشی",
    "sortOrder": 10,
    "protocol": "xyz",
    "crs": "EPSG:3857",
    "extent": [-20037508.342789244, -20037508.342789244, 20037508.342789244, 20037508.342789244],
    "levels": [{
      "level": 0, "resolution": 156543.03392804097,
      "origin": [-20037508.342789244, 20037508.342789244],
      "tileSize": [256, 256], "matrixSize": [1, 1], "limits": [0, 0, 0, 0]
    }],
    "attribution": "داده مصنوعی تست",
    "allowPrint": true
  }]
}
```

`level` is a local zero-based index into `levels`, sorted coarse-to-fine by descending resolution (not necessarily the OpenLayers zoom or WMTS TileMatrix identifier). `x` is TileCol increasing right, `y` is TileRow increasing down. `limits=[minCol,minRow,maxCol,maxRow]` is inclusive.

### `GET /basemaps/{id}/r/{revision}/tiles/{level}/{x}/{y}`

Validates the session, online `WebGIS.Map.View` and the live revision policy on **every** request (including cache hits), checks active state and exact published revision, validates non-negative integer coordinates/level/limits/extent before any upstream call, then serves from the shared cache only if `allowCache && policy.AllowSharedCache`.

- Success: `200` with bytes `image/png` or `image/jpeg` (validated MIME, magic and decoded dimensions equal to the grid tile size).
- No data: `204` only when the approved upstream returns `204`.
- Stale revision after a new publish: `409` code `basemap_revision_expired`; client refreshes the shared catalog once and does not loop.
- Disabled/archived/missing source or denied policy: no image bytes (404/403/401).
- Browser caching: `Cache-Control: private, no-store`, `Pragma: no-cache`, `X-Content-Type-Options: nosniff`. No service-worker caching.
- `429` when the bounded upstream queue is full; one transient retry with randomized delay applies only to upstream GET/5xx/timeout inside the configured timeout budget. Upstream 4xx is not retried.

Cache keys include source id, revision, connection+grid+options fingerprint and local `level/x/y`; old revision cache entries are never served under a new revision key. Cache entries are invalidated/purged for a source on disable/archive/publish.

### `POST /print/plan`

Permission `WebGIS.Map.Print` (re-checked online). The client sends only the current selection id/revision, view extent and display CRS; never URL or credential. Server re-validates session, access/policy, current published revision, `allowPrint` and reads attribution from the trusted revision.

Request:

```json
{
  "basemapId": "9dcadf9f-023b-4f73-8e54-cb64a31d97de",
  "basemapRevision": 3,
  "extent": [-1000000, -1000000, 1000000, 1000000],
  "crs": "EPSG:3857",
  "confirmWithoutBasemap": false
}
```

- Valid printable selection: `200` with `{ "basemap": { "id", "revision", "attribution" }, "basemapOmitted": false, "warning": null, "extent", "crs", "generatedAtUtc" }`.
- No basemap selected and not confirmed: `409` code `print_without_basemap_requires_confirmation` with a safe message. UI asks explicit confirmation and retries with `confirmWithoutBasemap: true`.
- Selection not printable, changed revision, disabled/removed/unauthorized: `409` code `print_confirmation_required` with a generic message (no old title/attribution). If the user confirms, retry with `confirmWithoutBasemap: true` and no basemap; response has `basemap: null`, `basemapOmitted: true`, warning explaining no background. No hidden substitution occurs.
- Unknown request properties are rejected (`JsonUnmappedMemberHandling.Disallow`). The rendering/PDF engine itself is outside this module per contract; the plan is the secure print contract for that adapter.

## Administration endpoints

All administration endpoints require `WebGIS.Administration.Layers`. Test/preview/confirm-preview additionally require the source policy's UAMS activities (an administrator is not automatically authorized to view restricted basemap data). Mutating endpoints on an existing source require a strong `If-Match` header matching the current `ETag` (derived from `basemap_source.row_version`). Missing/invalid If-Match or a stale value returns `412`. Successful mutations return the new `ETag` header. Responses are `Cache-Control: private, no-store`.

| Method | Path | Purpose |
|---|---|---|
| GET | `/admin/basemaps` | Management list: title, protocol, verified connection label/key, CRS, order, published/draft revision, state, last test result/time, updated time, ETag/rowVersion. |
| GET | `/admin/basemaps/connections` | Allowed connection aliases only (key, label, protocol, serviceKind, version) plus policy keys/titles and view CRS. No base URLs, templates, tokens, header names or secrets. |
| POST | `/admin/basemaps/discover` | Body `{connectionKey}`. XYZ: normalized server patterns/grids/zoom/tileSize metadata. WMTS: secure server-side capabilities discovery normalized to layers/styles/formats/matrix sets/levels/limits (no XML, no service URLs). |
| POST | `/admin/basemaps` | Create a new draft source (revision 1, state `draft`). Returns `201` + detail + ETag. |
| GET | `/admin/basemaps/{id}` | Safe configuration + live/draft/latest revisions, evidence and ETag. No URL/secret ever returned. |
| PUT | `/admin/basemaps/{id}/draft` | Save a new immutable draft snapshot (revision N+1). Active live revision is unchanged. Resets test/preview evidence. On archived source, explicitly starts a new draft lifecycle. Requires If-Match. |
| POST | `/admin/basemaps/{id}/test` | Body `{revision}`. Requires If-Match. Checks registry/credential, policy, connection fingerprint, grid/CRS compatibility, WMTS capabilities/grid still match, then fetches and decodes a real sample tile inside extent with MIME/dimension validation. Saves passed/code/time/actor/fingerprint/connection version evidence; returns `200` with result even when `passed=false`, plus new ETag. |
| GET | `/admin/basemaps/{id}/preview/{revision}/{level}/{x}/{y}` | Fetch a draft tile without shared cache/preview caching; validates bytes; returns image bytes plus `X-Basemap-Preview-Receipt` header bound by HMAC to admin id, source id, revision, fingerprint and expiry. |
| POST | `/admin/basemaps/{id}/confirm-preview` | Body `{revision, previewReceipt}`. Validates receipt HMAC, manager binding, expiry, current proposed revision/fingerprint and If-Match; records preview confirmation evidence + audit. |
| POST | `/admin/basemaps/{id}/publish` | Body `{revision}`. Requires If-Match. Transactional publish only when draft revision matches, connection fingerprint is current, grid/CRS valid, test passed for that fingerprint/connection, and preview confirmed for that fingerprint. Sets single live published revision, clears draft evidence, writes audit + durable `BasemapCatalogChanged` outbox event, invalidates source cache, broadcasts SignalR `BasemapCatalogChanged`, returns new ETag. Rejected publish leaves the old live revision serving. |
| POST | `/admin/basemaps/{id}/disable` | Requires If-Match. Immediately blocks all new reads including cached tiles; emits audit/outbox/SignalR event and purges source cache. Clients remove the layer and warn. Re-activation requires draft/test/preview/publish. |
| POST | `/admin/basemaps/{id}/archive` | Requires If-Match. Logical deletion: state `archived`, live pointer cleared, draft cleared, records/audits retained, other users' profiles untouched. Old settings can be brought back only through a new draft and full publish lifecycle. |
| GET | `/admin/basemaps/metrics` | Safe monitoring snapshot: total requests, hits, misses, hit ratio, p95 cold/warm ms, cold/warm counts, timeouts, source errors, queue rejected/current/waiting, cache entries/bytes. Requires admin permission. |

### Draft/create request body

```json
{
  "title": "نقشه پایه سازمانی",
  "sortOrder": 10,
  "protocol": "xyz",
  "connectionKey": "org-xyz",
  "attribution": "© سازمان …",
  "policyKey": "standard",
  "allowCache": true,
  "allowPrint": true,
  "extent": [-20037508.342789244, -20037508.342789244, 20037508.342789244, 20037508.342789244],
  "options": { "patternKey": "png", "gridKey": "webmercator", "minZoom": 0, "maxZoom": 18, "tileSize": [256, 256] }
}
```

WMTS options are only `{ "layer", "style", "format", "matrixSet" }` selected from normalized discovery. Extra/unknown keys (including URL/password/header/grid overrides) are rejected server-side. Protocol-specific whitelists are exact camelCase fields validated again by the builder. Grid is derived server-side from the registry preset or validated WMTS capabilities. `fingerprint` is SHA-256 over canonical settings including connection configuration fingerprint (non-secret metadata).

`test` result example:

```json
{ "passed": false, "code": "upstream_invalid_content_type", "detail": "نوع محتوای کاشی با فرمت تأییدشده سازگار نیست", "testedAtUtc": "…", "revision": 2, "fingerprint": "…", "connectionVersion": "2026-01" }
```

`GET /admin/basemaps/{id}` detail includes safe `liveRevision`, `latestRevision`, optional `draft` (`proposedRevision`, `revision`, `lastTest`, `lastPreview`) and `rowVersion`/`etag`. The frontend uses these to display status, preview, and enable the publish flow; server enforcement is authoritative.

## Compatibility endpoints

- Existing `GET /api/v1/catalog` and `GET /api/v1/basemaps` remain available for older clients. Their `basemaps` array is populated from the new **authorized active** catalog and sanitized (`url: ""`, no upstream/connection/secret fields). Legacy table `catalog.basemaps` is never read by the new module.
- Profile `/api/v1/profiles` keeps its existing ownership/system permission rules. Content with `basemapId` validates UUID-or-null; missing key, explicit null and invalid ids are resolved client-side against the authorized catalog per BASEMAP §8.

## Authorization/session behavior

- No separate authentication or user database. Every catalog/tile/admin/print request flows through existing WebGIS cookie auth, CSRF middleware for mutations, `BffTokenStore`, online UAMS `check-batch` and revocation handling.
- 401 from revoked/invalid user session is handled by the global login redirect; upstream 401/403 for operational credentials is converted to a safe 502 credential failure and is never mistaken for user logout.
- Policy activity sets are metadata-driven from server config. Missing/unknown policy = no data delivered. Admins with layer-management permission are not implicitly authorized for restricted data.
- New admin UI and selector are Persian RTL and fully offline (local assets/fonts).
