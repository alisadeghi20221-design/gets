# Basemap Module — Deployment, Configuration and Operations

This guide covers the WebGIS Basemap Management Module (BASEMAP.md v1.0). The module is part of the WebGIS modular monolith and its own PostgreSQL database. It never connects to the UAMS database, never creates end-user accounts or authenticates users, and delegates every session/permission decision to the existing WebGIS gateway (cookie session, CSRF, online UAMS check-batch, UAMS revocation webhook/SignalR).

## 1. Runtime components

- Database schema `basemap` in the WebGIS PostgreSQL database (`basemap_source`, `basemap_revision`, `basemap_draft`, `basemap_audit`).
- Existing WebGIS host exposes the same-origin REST/tile API under `/api/webgis/v1` and serves the React administration/selector UI.
- Server-side only configuration (`Basemap` section) defines approved connection aliases, naming templates, grids, policies, cache size/TTL, timeouts, and credential references. No upstream URL, credential, header or raw XML is ever sent to the browser or stored in the module tables.
- Optional development-only synthetic service serves generated PNG tiles at `Basemap:LocalFixture:Path` (default `/__basemap-fixture`) and is never mapped outside `Development`.

```text
Browser/OpenLayers -> WebGIS same-origin /api/webgis/v1 -> session + CSRF + UAMS online policy
  -> catalog / tile gateway / admin workflow / print plan
  -> cache (after auth + policy + revision) -> single-flight -> concurrency/queue gate
  -> XYZ | WMTS adapter -> connection registry destination -> approved internal service
```

## 2. Database migration and rollback

Run from the repository root after building (or with the .NET 10 SDK):

```powershell
dotnet ef database update --project products/webgis/backend/src/Host/WebGis.Host.csproj --startup-project products/webgis/backend/src/Host/WebGis.Host.csproj
# or the application startup path used by the Docker image:
dotnet WebGis.Host.dll --migrate
```

The migration is `products/webgis/backend/src/Host/Data/Migrations/20261228163357_AddBasemapManagement.cs` (`AddBasemapManagement`). It only creates schema `basemap` and its four tables/FKs/indexes/check constraints. It does **not** drop, rewrite, or migrate the legacy `catalog.basemaps` table or any operational data; legacy data remains intact for rollback/audit.

Rollback of this module's schema (product data in other schemas is untouched):

```powershell
dotnet ef database update 20261228161122_AddCompositeTemplates --project products/webgis/backend/src/Host/WebGis.Host.csproj --startup-project products/webgis/backend/src/Host/WebGis.Host.csproj
# HTTP-only deployments should back up `basemap.*` before rollback. The migration Down drops only basemap_audit,
# basemap_draft, basemap_revision and basemap_source. Existing catalog.basemaps/profile rows are not touched.
```

Notes:

- `basemap_source.published_revision` is a composite FK to `basemap_revision(source_id, revision)`; `basemap_draft.proposed_revision` is also a composite FK. A source cannot be `active` without a published revision.
- `row_version` is the optimistic concurrency token used by `If-Match`/ETag and 412 responses.
- `extent` is `double precision[]` with four values `[minX,minY,maxX,maxY]` in the normalized source CRS. `grid_json`/`options_json` are versioned JSONB snapshots validated by the server.
- No secret or credential is stored in these tables.

## 3. Configuration reference (`Basemap` section)

Environment variable mapping uses `__` for `:` (for example `Basemap__PreviewSigningKey`, `Basemap__Connections__local-fixture__BaseUrl`). In production supply secrets from the organization secret store/environment, not from committed files.

| Key | Default | Meaning |
|---|---|---|
| `ViewCrs` | `EPSG:3857` | Approved display CRS. Version 1 supports only `EPSG:3857`; unknown/unconverted CRS fail startup/publish. |
| `TileTimeoutMs` / `CapabilitiesTimeoutMs` | `5000` / `10000` | Total per-request upstream budget, including one transient retry. |
| `MaxImageBytes` / `MaxXmlBytes` | `5242880` / `2097152` | Caps after decompression (images/XML). |
| `MaxConcurrentUpstream` / `MaxQueuedUpstream` | `8` / `32` | Upstream concurrency gate and bounded queue. Queue overflow returns 429. |
| `RetryBaseDelayMs` | `60` | Base for one randomized retry on transient GET/5xx/timeout inside remaining budget. No retry for upstream 4xx. |
| `PreviewSigningKey` | empty (required) | HMAC key for preview receipts. Must be supplied in every environment; never sent/logged. |
| `PreviewReceiptMinutes` | `10` | Preview receipt lifetime. Receipt is bound to acting admin, source, revision, fingerprint and expiry. |
| `Cache:TtlSeconds` / `Cache:MaxBytes` | `300` / `67108864` | Shared tile cache TTL and LRU byte ceiling. Cache is used only when revision `allowCache` **and** policy `AllowSharedCache` are both true. |
| `OperationalTokens:RefreshSkewSeconds` / `MaxLifetimeHours` / `TimeoutMs` | `60` / `24` / `10000` | Server-side operational credential refresh skew, hard lifetime cap (actual expiry also applies) and token request timeout. |
| `AllowPublicConnectionsInDevelopment` | `false` | Explicitly allows connections marked `PublicNetwork=true` only in Development. Rejected in Production at startup and at connect. |
| `SeedLocalFixture` | `false` | Development-only: seed an active synthetic fixture when connection `local-fixture` exists. Rejected outside Development. |
| `LocalFixture:Enabled` / `Path` / `UpstreamKey` | `false` / `/__basemap-fixture` / empty | Development synthetic tile endpoint. Not mapped in Production. |
| `Policies` | `standard` requires `WebGIS.Map.View`, shared cache allowed | Policy registry. Each policy maps to existing UAMS activity codes; no synthetic user roles are created. A missing policy fails closed. |
| `Connections` | empty | Approved connection alias registry (see next section). |
| `Connections:<alias>:UserAgent` | `WebGIS-BasemapGateway/1.0` | Safe upstream User-Agent header (required by public services such as OSM); included in the connection fingerprint. |

`Policies:<key>:RequiredActivities` are evaluated online for every tile request, including cache hits. An admin with `WebGIS.Administration.Layers` is **not** automatically authorized for a restricted source policy; preview/test also require the policy's activities. Management metadata like disable/archive remains available to the layer administrator for safety.

## 4. Adding an XYZ connection (no code changes, no hardcoded provider)

Add an alias under `Basemap:Connections`. The admin UI only shows the alias label; it cannot enter a URL, token, header or credential.

```json
{
  "Basemap": {
    "PreviewSigningKey": "<from secret store>",
    "Connections": {
      "org-xyz": {
        "Label": "نقشه پایه XYZ سازمانی",
        "Protocol": "xyz",
        "ServiceKind": "organization",
        "Version": "2026-01",
        "BaseUrl": "https://tiles.internal.example",
        "PublicNetwork": false,
        "Xyz": {
          "Patterns": {
            "png": { "Title": "PNG", "Template": "/tiles/{z}/{x}/{y}.png", "Format": "image/png" },
            "jpg": { "Title": "JPEG", "Template": "/tiles/{z}/{x}/{y}.jpg", "Format": "image/jpeg" }
          },
          "Grids": {
            "webmercator": {
              "Title": "WebMercator 256", "Crs": "EPSG:3857",
              "Origin": [-20037508.342789244, 20037508.342789244],
              "WorldExtent": [-20037508.342789244, -20037508.342789244, 20037508.342789244, 20037508.342789244],
              "BaseResolution": 156543.03392804097, "MinZoom": 0, "MaxZoom": 22,
              "Tms": false, "TileSizes": [[256, 256]]
            }
          }
        },
        "Auth": { "Mode": "Header", "HeaderName": "X-Ops-Key", "Token": "<from secret store>" }
      }
    }
  }
}
```

- Named patterns are server-side templates with `{z}`, `{x}`, `{y}` only. The admin selects a pattern/grid, zoom range and tile size from discovery. Local `level` indices are mapped to the real `{z}` by the adapter. `Tms=true` is honored only in the adapter (`row = matrixHeight - 1 - y`).
- Use `ServiceKind="operational"` with `Auth.Mode="OAuthClientCredentials"`, `TokenPath`, `ClientId`, `ClientSecret` (server env only), optional `Scope` for a server-side operational service account. The client obtains/renews its own credential independent of the user session; upstream 401/403 is never returned as user 401. Lifetime is capped by actual `expires_in` and `MaxLifetimeHours` (default one day). Concurrent refresh is single-flight.
- For internal services requiring TLS, use `https://` and configure organizational trust in the host certificate store. Plain HTTP is accepted only in Development. Redirects are never followed; DNS results are validated/connected in the socket connect callback to prevent public-network bypass/rebinding.

## 5. Adding a WMTS 1.0.0 connection

```json
{
  "Basemap": {
    "Connections": {
      "org-wmts": {
        "Label": "WMTS سازمانی",
        "Protocol": "wmts",
        "ServiceKind": "organization",
        "Version": "2026-01",
        "BaseUrl": "https://gis.internal.example",
        "PublicNetwork": false,
        "Wmts": {
          "CapabilitiesPath": "/geoserver/gwc/service/wmts?SERVICE=WMTS&REQUEST=GetCapabilities&VERSION=1.0.0",
          "Mode": "KVP",
          "KvpPath": "/geoserver/gwc/service/wmts"
        },
        "Auth": { "Mode": "None" }
      }
    }
  }
}
```

- `GET /api/webgis/v1/admin/basemaps/connections` exposes only safe alias metadata. The admin picks an alias and calls discover. Capabilities XML is fetched server-side with DTD/external entities prohibited and a 2 MiB decompressed cap; only normalized Layer/Style/Format/TileMatrixSet options are returned (no operations URLs or raw XML).
- The parser preserves non-numeric `TileMatrix` identifiers, extracts `TileMatrixSetLimits` (inclusive), validates matrix dimensions, reads `TopLeftCorner` in CRS axis order (EPSG:3857 x,y), and computes `resolution = ScaleDenominator × 0.00028 / metersPerUnit`. Only matrix sets compatible with the approved display CRS are selectable; unknown CRS conversions are never guessed.
- `Mode: "KVP"` constructs GetTile strictly from the server registry (`KvpPath`, fixed `SERVICE/VERSION/REQUEST` and selected layer/style/format/matrixSet/matrix identifiers). Optional `Mode: "REST"` requires a server-approved `RestPattern`; XML-provided ResourceURLs are never trusted.
- A runtime capabilities change never silently changes the stored grid: test/publish re-read capabilities and reject mismatches; serving uses the immutable grid snapshot. Changing connection metadata/version invalidates the revision fingerprint until a new draft is tested and published.

## 6. Local synthetic fixture (development only)

`appsettings.Development.json` ships with connection `local-fixture` and `SeedLocalFixture=true`. It generates 256×256 four-quadrant colored PNG tiles using SkiaSharp, with column/row/zoom seven-segment markers, and requires the server-side upstream header (`X-Basemap-Fixture-Key`) that only the gateway knows. The fixture endpoint is mapped only in `Development`; `Program` fails if fixture settings are enabled outside Development.

Docker Compose overrides `Basemap__Connections__local-fixture__BaseUrl` to `http://127.0.0.1:8081` so the gateway calls the same container's synthetic endpoint. In a local ASP.NET run it defaults to `http://127.0.0.1:5081`. Offline CI tests start a separate synthetic HTTP service (XYZ, WMTS capabilities/tiles, OAuth token, bad/timeout/oversize/redirect endpoints) on loopback; no external network is required.

The seeded fixture source id is `9dcadf9f-023b-4f73-8e54-cb64a31d97de` (title «پس‌زمینه آزمایشی») and is intended only as synthetic data, never an organizational CRS/provider decision.

### Public OpenStreetMap and free imagery in Development

`appsettings.Development.json` also ships metadata-only public-network connections (`UserAgent`, no credentials in the database) plus `Basemap:DevelopmentSources` entries. With `SeedDevelopmentSources=true` and `AllowPublicConnectionsInDevelopment=true`, the Development host seeds each missing GUID as an active published source. They are immediately selectable from the «نقشه پایه» panel; the browser still talks only to the same-origin WebGIS tile gateway, never directly to the upstream host.

| Sort | Development source | Connection / pattern | Upstream | Zoom |
| --- | --- | --- | --- | --- |
| 5 | OpenStreetMap | `public-osm` / `png` | `tile.openstreetmap.org` | 0..19 |
| 6 | Sentinel-2 cloudless 2016 (free commercial use) | `public-eox-s2cloudless` / `s2cloudless-2016` | `tiles.maps.eox.at` (EOX) | 0..14 |
| 7 | Sentinel-2 cloudless 2025 (non-commercial only) | `public-eox-s2cloudless` / `s2cloudless-2025` | `tiles.maps.eox.at` (EOX) | 0..14 |
| 15 | OSM Humanitarian | `public-osm-fr` / `hot` | `a.tile.openstreetmap.fr` | 0..20 |
| 20 | CyclOSM | `public-cyclosm` / `png` | `a.tile-cyclosm.openstreetmap.fr` | 0..20 |
| 25 | OpenTopoMap | `public-opentopomap` / `png` | `a.tile.opentopomap.org` | 0..17 |
| 30 | OpenStreetMap France | `public-osm-fr` / `osmfr` | `a.tile.openstreetmap.fr` | 0..20 |
| 35 | OpenStreetMap Germany | `public-osm-de` / `png` | `tile.openstreetmap.de` | 0..18 |

The OSM standard source id is `9dcadf9f-023b-4f73-8e54-cb64a31d98de`; the added ids run from `9dcadf9f-023b-4f73-8e54-cb64a31d9901` through `...9907`. OSM itself publishes the standard raster style; the other OSM-based styles are community/regional renderings of OSM data and are not OSMF tile servers. The two Sentinel-2 entries are satellite imagery from EOX, not OSM data. All are raster images (PNG/JPEG); vector styles and an automatic satellite+labels hybrid are not part of this version.

These public connections are loaded **only** in Development and fail registry startup if copied into Production. For development/demo evaluation only:

- OSM Standard follows the [OSMF tile usage policy](https://operations.osmfoundation.org/policies/tiles/): visible attribution, an identifying User-Agent, normal interactive use only, and no bulk prefetch/offline download. The configured gateway sends its own User-Agent, so review proxy/header and cache requirements before any shared or long-running deployment.
- OSM France (Humanitarian, CyclOSM, OSM France) publishes a [usage policy](https://www.openstreetmap.fr/usage/) that permits free use only for public, non-profit, moderate-traffic sites; an authenticated corporate intranet needs the operator's permission or a self-hosted/licensed tile service. OpenTopoMap tiles are CC-BY-SA and larger projects are asked to contact its operators.
- EOX Sentinel-2 cloudless 2016 is CC BY 4.0 and permits reasonable commercial use with attribution. The newer 2025 layer is CC BY-NC-SA 4.0: non-commercial/pre-release evaluation only, and it requires a commercial licence for internal government/B2B or other commercial use. Keep the displayed EOX attribution and use the layer's own zoom ceiling.
- Sentinel-2 cloudless is 10 m imagery capped at zoom 14; it is suitable for wide-area context, not parcel-level work. High-resolution commercial satellite imagery needs an organisation-licensed/internal service and is not added as a free public connection.

For Production, point an `organization` connection at an internally approved/licensed raster service under `Basemap:Connections`, then create/test/preview/publish a basemap draft (or use deployment-managed seeding only where appropriate). No source code change is required to change provider or alias. Adding another Development seed is data-only as well: add a `Connections` alias/grid/pattern and a fresh GUID under `Basemap:DevelopmentSources`; the seeder inserts only missing ids and never overwrites an existing source revision.

## 7. Offline / internal deployment

- Build the frontend (`npm ci`, `npm run build` in `products/webgis/frontend`) and publish Host; all fonts/JS/CSS are local (`wwwroot/app`), no CDN/runtime Internet requirement.
- Build/publish the .NET 10 image on a connected machine, then transfer the image tar and NuGet/npm caches only if rebuilding offline. Runtime tile traffic uses the same-origin WebGIS gateway to internal aliases; no browser calls leave WebGIS.
- Ensure the internal DNS names resolve only to allowed internal addresses. For Production set `PublicNetwork=false`, use trusted HTTPS certificates and do not enable `AllowPublicConnectionsInDevelopment`/fixture settings.
- The WebGIS DB contains only aliases/policy keys in revisions; secrets belong to server config/secret store. Do not place tokens in `docker-compose.yml` for production; use your orchestrator's secret mechanism.

## 8. Tests and build commands

```powershell
# Frontend logic + TypeScript + production bundle
cd products/webgis/frontend
npm test
npm run build

# Backend build and tests (requires .NET 10 SDK; test suite uses PostGIS Testcontainer by default)
dotnet build products/webgis/backend/src/Host/WebGis.Host.csproj
dotnet test products/webgis/backend/tests/WebGis.Tests/WebGis.Tests.csproj

# Optional local harness used on Windows when Testcontainers pipe access is unavailable:
# start a PostGIS container and set TEST_POSTGRES_CONNECTION to its connection string;
# the fixture then skips Testcontainers and still starts the local synthetic HTTP upstream.
```

Docker demo (compose file includes the synthetic development connection):

```powershell
docker compose -f infrastructure/docker/docker-compose.yml up -d --build
# WebGIS: http://localhost:5081 (OIDC via UAMS http://localhost:5080)
# Admin menu: «مدیریت نقشه‌های پایه»
```

## 9. Production readiness gates (owner confirmation still required)

Before real production use confirm: internal WMTS/XYZ service addresses and contracts, operational service account/credential delivery, approved CRS/control points, real matrix sets/extents/limits, licensing/attribution/print/store rights, access policy mapping and restricted-area scopes, allowed public development sources, whether WMS is actually required (not implemented; feature flag only when confirmed), capacity/cache sizing and whether an external tile cache (e.g., GeoWebCache) is desired. The module is production-safe by fail-closed defaults but real provider connectivity cannot be declared ready without these decisions.
