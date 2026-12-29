import type { GeoGeometry, GeoFeature, LayerStyle, ClientGeometryKind } from '../types';
import type {
  BasemapPreset, CoordinateRow, Defect, DraftFeature, Incident, MonitoringData,
  MonitorSelection, ScaleLock, ThematicConfig, ThematicResult, ViewHistory, ViewSnapshot,
} from './clientTypes';

// ---------------------------------------------------------------------------
// Basemaps: public providers + organization maps from the secure gateway
// ---------------------------------------------------------------------------

const GOOGLE_TILE = (lyrs: string) => `https://mt1.google.com/vt/lyrs=${lyrs}&x={x}&y={y}&z={z}`;

export const PUBLIC_BASEMAP_PRESETS: BasemapPreset[] = [
  { key: 'public:osm', titleFa: 'OpenStreetMap', titleEn: 'OpenStreetMap', group: 'public', url: 'https://tile.openstreetmap.org/{z}/{x}/{y}.png', attribution: '© OpenStreetMap contributors', maxZoom: 19, online: true },
  { key: 'public:google-road', titleFa: 'گوگل جاده', titleEn: 'Google Road', group: 'public', url: GOOGLE_TILE('h'), attribution: '© Google', maxZoom: 21, online: true },
  { key: 'public:google-standard', titleFa: 'گوگل استاندارد', titleEn: 'Google Standard', group: 'public', url: GOOGLE_TILE('m'), attribution: '© Google', maxZoom: 21, online: true },
  { key: 'public:google-satellite', titleFa: 'گوگل ماهواره‌ای', titleEn: 'Google Satellite', group: 'public', url: GOOGLE_TILE('s'), attribution: '© Google', maxZoom: 21, online: true },
  { key: 'public:google-terrain', titleFa: 'گوگل زمین', titleEn: 'Google Terrain', group: 'public', url: GOOGLE_TILE('p'), attribution: '© Google', maxZoom: 21, online: true },
  { key: 'public:google-hybrid', titleFa: 'گوگل ترکیبی', titleEn: 'Google Hybrid', group: 'public', url: GOOGLE_TILE('y'), attribution: '© Google', maxZoom: 21, online: true },
  { key: 'public:wikimedia', titleFa: 'ویکی‌مدیا', titleEn: 'Wikimedia', group: 'public', url: 'https://maps.wikimedia.org/osm-intl/{z}/{x}/{y}.png', attribution: '© Wikimedia contributors', maxZoom: 19, online: true },
];

export const DEFAULT_BASEMAP_KEY = 'public:osm';

export function visibleBasemapPresets(hiddenKeys: string[] | null | undefined, orgOnlineKeys: string[] | null | undefined): BasemapPreset[] {
  const hidden = new Set(hiddenKeys ?? []);
  const orgOnline = new Set(orgOnlineKeys ?? []);
  return PUBLIC_BASEMAP_PRESETS
    .filter((preset) => !hidden.has(preset.key))
    .map((preset) => ({ ...preset, online: true }));
  // Organization entries are merged by the UI from /api/webgis/v1/basemaps; they may be
  // flagged online/offline from the backend and hidden locally, so they are not returned here.
}

export function basemapTitle(preset: Pick<BasemapPreset, 'titleFa' | 'titleEn'>, lang: string): string {
  return lang === 'en' ? preset.titleEn : preset.titleFa;
}

// ---------------------------------------------------------------------------
// View history and local persistence helpers
// ---------------------------------------------------------------------------

export const MAX_VIEW_HISTORY = 40;
export const VIEW_EPS = 1e-7;

export function sameView(a: ViewSnapshot | null | undefined, b: ViewSnapshot | null | undefined): boolean {
  if (!a || !b) return false;
  return Math.abs(a.center[0] - b.center[0]) < VIEW_EPS
    && Math.abs(a.center[1] - b.center[1]) < VIEW_EPS
    && Math.abs(a.zoom - b.zoom) < 0.002
    && Math.abs(a.rotation - b.rotation) < 0.0001;
}

/** Pushes a view unless it equals the current snapshot; truncates any forward history. */
export function pushViewHistory(history: ViewHistory, snapshot: ViewSnapshot, max = MAX_VIEW_HISTORY): ViewHistory {
  const current = history.items[history.index];
  if (sameView(current, snapshot)) return history;
  const items = history.items.slice(0, history.index + 1);
  items.push({ center: [...snapshot.center] as [number, number], zoom: snapshot.zoom, rotation: snapshot.rotation });
  while (items.length > max) items.shift();
  return { items, index: items.length - 1 };
}

export function stepViewHistory(history: ViewHistory, direction: -1 | 1): { history: ViewHistory; view: ViewSnapshot | null } {
  const index = history.index + direction;
  if (index < 0 || index >= history.items.length) return { history, view: null };
  return { history: { ...history, index }, view: history.items[index] };
}

export function clampZoom(zoom: number, minZoom = 2, maxZoom = 21): number {
  return Math.min(maxZoom, Math.max(minZoom, zoom));
}

export function sanitizeViewSnapshot(raw: unknown): ViewSnapshot | null {
  if (!raw || typeof raw !== 'object') return null;
  const value = raw as Record<string, unknown>;
  const center = value.center;
  if (!Array.isArray(center) || center.length !== 2 || !center.every((n) => typeof n === 'number' && Number.isFinite(n))) return null;
  const zoom = value.zoom;
  const rotation = value.rotation;
  if (typeof zoom !== 'number' || !Number.isFinite(zoom)) return null;
  return {
    center: [center[0] as number, center[1] as number],
    zoom: clampZoom(zoom),
    rotation: typeof rotation === 'number' && Number.isFinite(rotation) ? rotation : 0,
  };
}

export function replaceLastView(history: ViewHistory, snapshot: ViewSnapshot): ViewHistory {
  if (history.items.length === 0) return { items: [snapshot], index: 0 };
  const items = history.items.slice();
  items[items.length - 1] = snapshot;
  return { items, index: items.length - 1 };
}

// ---------------------------------------------------------------------------
// Idle logout
// ---------------------------------------------------------------------------

export function idleDeadline(lastActivityMs: number, timeoutMinutes: number): number {
  return lastActivityMs + Math.max(1, timeoutMinutes) * 60_000;
}

export function shouldWarnIdle(lastActivityMs: number, nowMs: number, timeoutMinutes: number, warnSeconds = 60): boolean {
  const deadline = idleDeadline(lastActivityMs, timeoutMinutes);
  return nowMs >= deadline - warnSeconds * 1000 && nowMs < deadline;
}

export function shouldLogoutIdle(lastActivityMs: number, nowMs: number, timeoutMinutes: number): boolean {
  return nowMs >= idleDeadline(lastActivityMs, timeoutMinutes);
}

// ---------------------------------------------------------------------------
// Coordinates: WGS84, WebMercator, UTM 39N (central meridian 51°E), DMS
// ---------------------------------------------------------------------------

const WGS84_A = 6378137;
const WGS84_F = 1 / 298.257223563;
const WGS84_E2 = WGS84_F * (2 - WGS84_F);
const WGS84_EP2 = WGS84_E2 / (1 - WGS84_E2);
const UTM_K0 = 0.9996;
const RAD = Math.PI / 180;

export function wgs84ToWebMercator(lon: number, lat: number): [number, number] {
  const clampedLat = Math.max(-85.05112878, Math.min(85.05112878, lat));
  return [lon * 20037508.342789244 / 180, Math.log(Math.tan((90 + clampedLat) * RAD / 2)) / RAD * 20037508.342789244 / 180];
}

export function webMercatorToWgs84(x: number, y: number): [number, number] {
  const lon = x / 20037508.342789244 * 180;
  const lat = Math.atan(Math.exp(y / 20037508.342789244 * Math.PI)) * 360 / Math.PI - 90;
  return [lon, lat];
}

function utmMeridianArc(phi: number): number {
  const e4 = WGS84_E2 * WGS84_E2;
  const e6 = e4 * WGS84_E2;
  return WGS84_A * ((1 - WGS84_E2 / 4 - 3 * e4 / 64 - 5 * e6 / 256) * phi
    - (3 * WGS84_E2 / 8 + 3 * e4 / 32 + 45 * e6 / 1024) * Math.sin(2 * phi)
    + (15 * e4 / 256 + 45 * e6 / 1024) * Math.sin(4 * phi)
    - (35 * e6 / 3072) * Math.sin(6 * phi));
}

export function wgs84ToUtm(lon: number, lat: number, zone?: number): [number, number, number] {
  const actualZone = zone ?? Math.floor((lon + 180) / 6) + 1;
  const lonOrigin = (actualZone - 1) * 6 - 180 + 3;
  const phi = lat * RAD;
  const lam = lon * RAD;
  const lam0 = lonOrigin * RAD;
  const n = WGS84_A / Math.sqrt(1 - WGS84_E2 * Math.sin(phi) ** 2);
  const t = Math.tan(phi) ** 2;
  const c = WGS84_EP2 * Math.cos(phi) ** 2;
  const a = Math.cos(phi) * (lam - lam0);
  const m = utmMeridianArc(phi);
  const x = UTM_K0 * n * (a + (1 - t + c) * a ** 3 / 6 + (5 - 18 * t + t * t + 72 * c - 58 * WGS84_EP2) * a ** 5 / 120) + 500000;
  let y = UTM_K0 * (m + n * Math.tan(phi) * (a * a / 2 + (5 - t + 9 * c + 4 * c * c) * a ** 4 / 24
    + (61 - 58 * t + t * t + 600 * c - 330 * WGS84_EP2) * a ** 6 / 720));
  if (lat < 0) y += 10_000_000;
  return [x, y, actualZone];
}

export function utmToWgs84(easting: number, northing: number, zone = 39, northern = true): [number, number] {
  const x = easting - 500000;
  const y = northern ? northing : northing - 10_000_000;
  const lonOrigin = (zone - 1) * 6 - 180 + 3;
  const m = y / UTM_K0;
  const mu = m / (WGS84_A * (1 - WGS84_E2 / 4 - 3 * WGS84_E2 ** 2 / 64 - 5 * WGS84_E2 ** 3 / 256));
  const e1 = (1 - Math.sqrt(1 - WGS84_E2)) / (1 + Math.sqrt(1 - WGS84_E2));
  const phi1 = mu + (3 * e1 / 2 - 27 * e1 ** 3 / 32) * Math.sin(2 * mu)
    + (21 * e1 * e1 / 16 - 55 * e1 ** 4 / 32) * Math.sin(4 * mu)
    + (151 * e1 ** 3 / 96) * Math.sin(6 * mu)
    + (1097 * e1 ** 4 / 512) * Math.sin(8 * mu);
  const sin1 = Math.sin(phi1);
  const cos1 = Math.cos(phi1);
  const tan1 = Math.tan(phi1);
  const n1 = WGS84_A / Math.sqrt(1 - WGS84_E2 * sin1 * sin1);
  const r1 = WGS84_A * (1 - WGS84_E2) / (1 - WGS84_E2 * sin1 * sin1) ** 1.5;
  const t1 = tan1 * tan1;
  const c1 = WGS84_EP2 * cos1 * cos1;
  const d = x / (n1 * UTM_K0);
  const lat = phi1 - (n1 * tan1 / r1) * (d * d / 2 - (5 + 3 * t1 + 10 * c1 - 4 * c1 * c1 - 9 * WGS84_EP2) * d ** 4 / 24
    + (61 + 90 * t1 + 298 * c1 + 45 * t1 * t1 - 252 * WGS84_EP2 - 3 * c1 * c1) * d ** 6 / 720);
  const lon = (d - (1 + 2 * t1 + c1) * d ** 3 / 6 + (5 - 2 * c1 + 28 * t1 - 3 * c1 * c1 + 8 * WGS84_EP2 + 24 * t1 * t1) * d ** 5 / 120) / cos1;
  return [lonOrigin + lon / RAD, lat / RAD];
}

export function formatDms(decimal: number, positive: string, negative: string): string {
  const hemisphere = decimal >= 0 ? positive : negative;
  const abs = Math.abs(decimal);
  const degrees = Math.floor(abs);
  const minutesFull = (abs - degrees) * 60;
  const minutes = Math.floor(minutesFull);
  const seconds = (minutesFull - minutes) * 60;
  return `${degrees}°${String(minutes).padStart(2, '0')}'${seconds.toFixed(2).padStart(5, '0')}"${hemisphere}`;
}

export function coordinateRows(lon: number, lat: number, zone = 39): CoordinateRow[] {
  const [mx, my] = wgs84ToWebMercator(lon, lat);
  const [ux, uy] = wgs84ToUtm(lon, lat, zone);
  return [
    { system: 'wgs84', titleFa: 'WGS 84 (درجه اعشاری)', titleEn: 'WGS 84 (decimal degrees)', x: lon.toFixed(6), y: lat.toFixed(6) },
    { system: 'webmercator', titleFa: 'Web Mercator (EPSG:3857)', titleEn: 'Web Mercator (EPSG:3857)', x: mx.toFixed(2), y: my.toFixed(2) },
    { system: `utm${zone}n`, titleFa: `UTM منطقه ${zone}N (متر)`, titleEn: `UTM zone ${zone}N (metres)`, x: ux.toFixed(2), y: uy.toFixed(2) },
    { system: 'dms', titleFa: 'درجه، دقیقه، ثانیه', titleEn: 'Degrees, minutes, seconds', x: formatDms(lon, 'E', 'W'), y: formatDms(lat, 'N', 'S') },
  ];
}

export type CoordinateSystem = 'wgs84' | 'webmercator' | 'utm39n';

/** Converts coordinates from any supported system to WGS84. Invalid input returns null. */
export function convertToWgs84(system: CoordinateSystem, x: number, y: number): [number, number] | null {
  if (!Number.isFinite(x) || !Number.isFinite(y)) return null;
  if (system === 'wgs84') {
    if (x < -180 || x > 180 || y < -90 || y > 90) return null;
    return [x, y];
  }
  if (system === 'webmercator') {
    if (Math.abs(x) > 20037508.35 || Math.abs(y) > 20048966.1) return null;
    return webMercatorToWgs84(x, y);
  }
  if (x < 100000 || x > 900000 || y < 0 || y > 10000000) return null;
  return utmToWgs84(x, y, 39, y >= 0);
}

export function excelTableHtml(title: string, columns: { key: string; title: string }[], rows: Record<string, unknown>[]): string {
  const escape = (v: unknown) => String(v ?? '').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
  const head = columns.map((c) => `<th>${escape(c.title)}</th>`).join('');
  const body = rows.map((row) => `<tr>${columns.map((c) => `<td>${escape(row[c.key])}</td>`).join('')}</tr>`).join('');
  return `<html xmlns:o="urn:schemas-microsoft-com:office:office" xmlns:x="urn:schemas-microsoft-com:office:excel" xmlns="http://www.w3.org/TR/REC-html40"><head><meta charset="utf-8"><title>${escape(title)}</title></head><body dir="rtl"><table border="1"><thead><tr>${head}</tr></thead><tbody>${body}</tbody></table></body></html>`;
}

// ---------------------------------------------------------------------------
// Geometry helpers used by spatial entry and monitoring
// ---------------------------------------------------------------------------

const METERS_PER_DEG = 111_320;

function mapCoords(coordinates: any, fn: (x: number, y: number) => [number, number]): any {
  if (typeof coordinates?.[0] === 'number') return fn(coordinates[0], coordinates[1]);
  return coordinates.map((part: any) => mapCoords(part, fn));
}

export function translateGeometryMeters(geometry: GeoGeometry, dxMeters: number, dyMeters: number): GeoGeometry {
  let refLat = geometry.type === 'Point' ? geometry.coordinates[1] : 35.7;
  if (geometry.type !== 'Point') refLat = geometryCenter(geometry)[1];
  const lonFactor = Math.max(0.1, Math.cos(refLat * RAD));
  const dLon = dxMeters / (METERS_PER_DEG * lonFactor);
  const dLat = dyMeters / METERS_PER_DEG;
  return { type: geometry.type, coordinates: mapCoords(geometry.coordinates, (x, y) => [x + dLon, y + dLat]) };
}

function walkLonLat(coordinates: any, fn: (x: number, y: number) => [number, number]): any {
  if (typeof coordinates?.[0] === 'number') return fn(coordinates[0], coordinates[1]);
  return coordinates.map((part: any) => walkLonLat(part, fn));
}

export function geometryCenter(geometry: GeoGeometry): [number, number] {
  let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
  walkLonLat(geometry.coordinates, (x, y) => {
    if (x < minX) minX = x;
    if (x > maxX) maxX = x;
    if (y < minY) minY = y;
    if (y > maxY) maxY = y;
    return [x, y];
  });
  return [(minX + maxX) / 2, (minY + maxY) / 2];
}

export function rotateGeometry(geometry: GeoGeometry, degrees: number): GeoGeometry {
  const [cx, cy] = geometryCenter(geometry);
  const theta = degrees * RAD;
  const alpha = Math.cos(cy * RAD);
  const cos = Math.cos(theta);
  const sin = Math.sin(theta);
  return {
    type: geometry.type,
    coordinates: walkLonLat(geometry.coordinates, (x, y) => {
      const dx = (x - cx) * alpha;
      const dy = y - cy;
      return [cx + (dx * cos - dy * sin) / alpha, cy + dx * sin + dy * cos];
    }),
  };
}

/** Creates an axis-aligned rectangular polygon or aligns every consecutive line segment to horizontal/vertical. */
export function constrainOrtho(geometry: GeoGeometry, mode: 'horizontal' | 'vertical'): GeoGeometry {
  const align = (coords: number[][]) => {
    const out = coords.map((p) => [p[0], p[1]]);
    for (let i = 1; i < out.length; i++) {
      if (mode === 'horizontal') out[i][1] = out[i - 1][1];
      else out[i][0] = out[i - 1][0];
    }
    return out;
  };
  if (geometry.type === 'LineString') return { type: 'LineString', coordinates: align(geometry.coordinates) };
  if (geometry.type === 'Polygon') return { type: 'Polygon', coordinates: geometry.coordinates.map((ring: number[][]) => align(ring)) };
  return geometry;
}

/** Adds an ortho rectangle from two view-projected corners; corners are WGS84 [lon,lat]. */
export function rectanglePolygon(a: [number, number], b: [number, number]): GeoGeometry {
  const [x1, y1] = mapCoords(a, (x, y) => [x, y]);
  const [x2, y2] = mapCoords(b, (x, y) => [x, y]);
  return { type: 'Polygon', coordinates: [[[x1, y1], [x2, y1], [x2, y2], [x1, y2], [x1, y1]]] };
}

export function circlePolygon(center: [number, number], radiusMeters: number, steps = 48): GeoGeometry {
  const ring: [number, number][] = [];
  const lonFactor = Math.max(0.1, Math.cos(center[1] * RAD));
  for (let i = 0; i <= steps; i++) {
    const angle = (i / steps) * Math.PI * 2;
    ring.push([center[0] + (Math.cos(angle) * radiusMeters) / (METERS_PER_DEG * lonFactor), center[1] + (Math.sin(angle) * radiusMeters) / METERS_PER_DEG]);
  }
  return { type: 'Polygon', coordinates: [ring] };
}

/** Offsets a line to its left for a positive metre value (right for negative). */
export function offsetLine(line: [number, number][], meters: number): [number, number][] {
  const [cx, cy] = line[Math.floor(line.length / 2)] ?? [0, 0];
  const lonFactor = Math.max(0.1, Math.cos(cy * RAD));
  const toMeters = ([lon, lat]: [number, number]) => [(lon - cx) * METERS_PER_DEG * lonFactor, (lat - cy) * METERS_PER_DEG];
  const fromMeters = ([x, y]: [number, number]): [number, number] => [cx + x / (METERS_PER_DEG * lonFactor), cy + y / METERS_PER_DEG];
  const pts = line.map(toMeters);
  const normals: [number, number][] = [];
  for (let i = 0; i < pts.length - 1; i++) {
    const dx = pts[i + 1][0] - pts[i][0];
    const dy = pts[i + 1][1] - pts[i][1];
    const len = Math.hypot(dx, dy) || 1;
    normals.push([-dy / len, dx / len]);
  }
  return pts.map((p, i) => {
    let nx = 0, ny = 0;
    if (i === 0) { nx = normals[0][0]; ny = normals[0][1]; }
    else if (i === pts.length - 1) { nx = normals[normals.length - 1][0]; ny = normals[normals.length - 1][1]; }
    else {
      nx = normals[i - 1][0] + normals[i][0];
      ny = normals[i - 1][1] + normals[i][1];
      const len = Math.hypot(nx, ny) || 1;
      nx /= len; ny /= len;
    }
    return fromMeters([p[0] + nx * meters, p[1] + ny * meters]);
  });
}

export function pointInPolygon(lon: number, lat: number, polygon: GeoGeometry | null | undefined): boolean {
  if (!polygon) return false;
  const insideRing = (ring: number[][]): boolean => {
    let inside = false;
    for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
      const xi = ring[i][0], yi = ring[i][1];
      const xj = ring[j][0], yj = ring[j][1];
      const intersect = ((yi > lat) !== (yj > lat)) && lon < ((xj - xi) * (lat - yi)) / ((yj - yi) || 1e-15) + xi;
      if (intersect) inside = !inside;
    }
    return inside;
  };
  if (polygon.type === 'Polygon') {
    const rings = polygon.coordinates as number[][][];
    return rings.length > 0 && insideRing(rings[0]) && !rings.slice(1).some(insideRing);
  }
  if (polygon.type === 'MultiPolygon') {
    return (polygon.coordinates as number[][][][]).some((poly) => poly.length > 0 && insideRing(poly[0]) && !poly.slice(1).some(insideRing));
  }
  return false;
}

/** Merges polygons into one multi-part polygon draft (union-by-container; no topological clipping). */
export function mergePolygonDrafts(drafts: DraftFeature[], idFactory: () => string, now = Date.now()): { drafts: DraftFeature[]; merged: DraftFeature } | null {
  const polys = drafts.filter((d) => d.geometry.type === 'Polygon' || d.geometry.type === 'MultiPolygon');
  if (polys.length < 2) return null;
  const parts: number[][][][] = [];
  for (const d of polys) {
    if (d.geometry.type === 'Polygon') parts.push(d.geometry.coordinates);
    else parts.push(...d.geometry.coordinates);
  }
  const merged: DraftFeature = {
    id: idFactory(),
    name: `Merged (${polys.length})`,
    geometry: { type: 'MultiPolygon', coordinates: parts },
    changeType: 'merged',
    color: '#7c3aed',
    symbolAngle: 0,
    sourceLayerId: polys[0].sourceLayerId ?? null,
    createdAt: now,
  };
  const mergedIds = new Set(polys.map((p) => p.id));
  return { drafts: [...drafts.filter((d) => !mergedIds.has(d.id)), merged], merged };
}

export function patternDrafts(
  drafts: DraftFeature[],
  rows: number,
  cols: number,
  spacingX: number,
  spacingY: number,
  idFactory: () => string,
  now = Date.now(),
): DraftFeature[] {
  const rowCount = Math.max(1, Math.floor(rows));
  const colCount = Math.max(1, Math.floor(cols));
  const result: DraftFeature[] = [];
  for (let r = 0; r < rowCount; r++) {
    for (let c = 0; c < colCount; c++) {
      if (r === 0 && c === 0) continue;
      for (const d of drafts) {
        result.push({
          ...d,
          id: idFactory(),
          name: `${d.name} ${r + 1}-${c + 1}`,
          geometry: translateGeometryMeters(d.geometry, c * spacingX, r * spacingY),
          changeType: 'new',
          color: d.color,
          createdAt: now,
        });
      }
    }
  }
  return result;
}

export function isScaleLocked(lock: ScaleLock, zoom: number | undefined): boolean {
  if (!lock.enabled || zoom == null) return false;
  return zoom < lock.minZoom || zoom > lock.maxZoom;
}

// ---------------------------------------------------------------------------
// Thematic maps by one or two fields
// ---------------------------------------------------------------------------

export const THEMATIC_PALETTE = ['#0f766e', '#2563eb', '#d97706', '#dc2626', '#7c3aed', '#0891b2', '#65a30d', '#db2777', '#475569', '#b45309', '#4338ca', '#0d9488'];

export function featureFieldValue(feature: GeoFeature, field: string): unknown {
  const p = feature.properties;
  if (p.attrs && Object.prototype.hasOwnProperty.call(p.attrs, field)) return p.attrs[field];
  const builtins: Record<string, unknown> = {
    businessCode: p.businessCode, state: p.state, areaTitle: p.areaTitle, areaCode: p.areaCode,
    typeTitle: p.typeCode, layerTitle: p.layerCode, revision: p.revision, id: p.id,
  };
  return builtins[field];
}

export function buildThematic(features: GeoFeature[], layerId: string | null, config: ThematicConfig | null | undefined): ThematicResult {
  if (!config?.field1) return { legend: [], colors: {} };
  const palette = config.palette && config.palette.length >= 2 ? config.palette : THEMATIC_PALETTE;
  const scoped = features.filter((f) => !layerId || f.properties.layerId === layerId);
  const counts = new Map<string, number>();
  for (const f of scoped) {
    const a = featureFieldValue(f, config.field1);
    const b = config.field2 ? featureFieldValue(f, config.field2) : undefined;
    const key = `${a == null || a === '' ? '—' : String(a)}${config.field2 ? ` | ${b == null || b === '' ? '—' : String(b)}` : ''}`;
    counts.set(key, (counts.get(key) ?? 0) + 1);
  }
  const sorted = [...counts.entries()].sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]));
  const maxEntries = Math.max(2, palette.length);
  const kept = sorted.slice(0, maxEntries);
  const overflow = sorted.slice(maxEntries);
  const legend: ThematicResult['legend'] = kept.map(([key, count], index) => ({ key, label: key, color: palette[index % palette.length], count }));
  if (overflow.length > 0) legend.push({ key: '__other__', label: 'Other', color: '#94a3b8', count: overflow.reduce((s, [, n]) => s + n, 0) });
  const colorByKey = new Map(legend.map((item) => [item.key, item.color]));
  const colors: Record<string, string> = {};
  for (const f of scoped) {
    const a = featureFieldValue(f, config.field1);
    const b = config.field2 ? featureFieldValue(f, config.field2) : undefined;
    const key = `${a == null || a === '' ? '—' : String(a)}${config.field2 ? ` | ${b == null || b === '' ? '—' : String(b)}` : ''}`;
    colors[f.id] = colorByKey.get(key) ?? colorByKey.get('__other__') ?? '#94a3b8';
  }
  return { legend, colors };
}

export function uniqueFieldValues(features: GeoFeature[], layerId: string | null, field: string): { value: string; count: number }[] {
  const counts = new Map<string, number>();
  for (const f of features) {
    if (layerId && f.properties.layerId !== layerId) continue;
    const raw = featureFieldValue(f, field);
    if (raw === null || raw === undefined || raw === '') continue;
    const text = String(raw);
    counts.set(text, (counts.get(text) ?? 0) + 1);
  }
  return [...counts.entries()].map(([value, count]) => ({ value, count })).sort((a, b) => a.value.localeCompare(b.value));
}

export function combineMatchSets(sets: GeoFeature[][], operator: 'AND' | 'OR'): GeoFeature[] {
  if (sets.length === 0) return [];
  if (operator === 'OR') {
    const seen = new Set<string>();
    const out: GeoFeature[] = [];
    for (const set of sets) for (const f of set) if (!seen.has(f.id)) { seen.add(f.id); out.push(f); }
    return out;
  }
  let current = new Set(sets[0].map((f) => f.id));
  for (const set of sets.slice(1)) {
    const next = new Set(set.map((f) => f.id));
    current = new Set([...current].filter((id) => next.has(id)));
  }
  return sets[0].filter((f) => current.has(f.id));
}

// ---------------------------------------------------------------------------
// Layers present in a profile's saved view
// ---------------------------------------------------------------------------

export function profileLayerStyle(base: LayerStyle | undefined, override: LayerStyle | undefined): LayerStyle {
  return { ...(base ?? {}), ...(override ?? {}) };
}

// ---------------------------------------------------------------------------
// Lightweight ZIP writer (stored entries) + KML/KMZ for portable mobile export
// ---------------------------------------------------------------------------

const CRC_TABLE = (() => {
  const table = new Uint32Array(256);
  for (let n = 0; n < 256; n++) {
    let c = n;
    for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
    table[n] = c >>> 0;
  }
  return table;
})();

export function crc32(bytes: Uint8Array): number {
  let crc = 0xffffffff;
  for (let i = 0; i < bytes.length; i++) crc = CRC_TABLE[(crc ^ bytes[i]) & 0xff] ^ (crc >>> 8);
  return (crc ^ 0xffffffff) >>> 0;
}

export function createZip(entries: { name: string; data: Uint8Array }[]): Uint8Array {
  const encoder = new TextEncoder();
  const now = new Date();
  const dosTime = ((now.getHours() & 0x1f) << 11) | ((now.getMinutes() & 0x3f) << 5) | ((now.getSeconds() >> 1) & 0x1f);
  const dosDate = (((Math.max(1980, now.getFullYear()) - 1980) & 0x7f) << 9) | (((now.getMonth() + 1) & 0x0f) << 5) | (now.getDate() & 0x1f);
  const localParts: Uint8Array[] = [];
  const centralParts: Uint8Array[] = [];
  let offset = 0;
  for (const entry of entries) {
    const name = encoder.encode(entry.name.replace(/\\/g, '/'));
    const data = entry.data;
    const crc = crc32(data);
    const local = new Uint8Array(30 + name.length);
    const lv = new DataView(local.buffer);
    lv.setUint32(0, 0x04034b50, true); lv.setUint16(4, 20, true); lv.setUint16(6, 0x0800, true); lv.setUint16(8, 0, true);
    lv.setUint16(10, dosTime, true); lv.setUint16(12, dosDate, true); lv.setUint32(14, crc, true);
    lv.setUint32(18, data.length, true); lv.setUint32(22, data.length, true); lv.setUint16(26, name.length, true); lv.setUint16(28, 0, true);
    local.set(name, 30);
    localParts.push(local, data);
    const central = new Uint8Array(46 + name.length);
    const cv = new DataView(central.buffer);
    cv.setUint32(0, 0x02014b50, true); cv.setUint16(4, 20, true); cv.setUint16(6, 20, true); cv.setUint16(8, 0x0800, true); cv.setUint16(10, 0, true);
    cv.setUint16(12, dosTime, true); cv.setUint16(14, dosDate, true); cv.setUint32(16, crc, true);
    cv.setUint32(20, data.length, true); cv.setUint32(24, data.length, true); cv.setUint16(28, name.length, true); cv.setUint16(30, 0, true);
    cv.setUint16(32, 0, true); cv.setUint16(34, 0, true); cv.setUint16(36, 0, true); cv.setUint32(38, 0, true); cv.setUint32(42, offset, true);
    central.set(name, 46);
    centralParts.push(central);
    offset += local.length + data.length;
  }
  const centralSize = centralParts.reduce((s, p) => s + p.length, 0);
  const end = new Uint8Array(22);
  const ev = new DataView(end.buffer);
  ev.setUint32(0, 0x06054b50, true); ev.setUint16(4, 0, true); ev.setUint16(6, 0, true); ev.setUint16(8, entries.length, true); ev.setUint16(10, entries.length, true);
  ev.setUint32(12, centralSize, true); ev.setUint32(16, offset, true); ev.setUint16(20, 0, true);
  const result = new Uint8Array(offset + centralSize + end.length);
  let cursor = 0;
  for (const part of [...localParts, ...centralParts, end]) { result.set(part, cursor); cursor += part.length; }
  return result;
}

const xmlEscape = (value: unknown) => String(value ?? '').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;').replace(/'/g, '&apos;');

function kmlColor(hex: string): string {
  const clean = /^#[0-9a-f]{6}$/i.test(hex) ? hex.slice(1) : '0f766e';
  return `ff${clean.slice(4, 6)}${clean.slice(2, 4)}${clean.slice(0, 2)}`;
}

function kmlGeometryLines(geometry: GeoGeometry): string {
  const coord = (p: number[]) => `${p[0]},${p[1]},0`;
  const line = (coords: number[][]) => coords.map(coord).join(' ');
  const ring = (coords: number[][]) => `<LinearRing><coordinates>${line(coords)}</coordinates></LinearRing>`;
  switch (geometry.type) {
    case 'Point': return `<Point><coordinates>${coord(geometry.coordinates)}</coordinates></Point>`;
    case 'LineString': return `<LineString><coordinates>${line(geometry.coordinates)}</coordinates></LineString>`;
    case 'Polygon': return `<Polygon><outerBoundaryIs>${ring(geometry.coordinates[0])}</outerBoundaryIs>${geometry.coordinates.slice(1).map((r: number[][]) => `<innerBoundaryIs>${ring(r)}</innerBoundaryIs>`).join('')}</Polygon>`;
    case 'MultiPolygon': return geometry.coordinates.map((poly: number[][][]) => `<Polygon><outerBoundaryIs>${ring(poly[0])}</outerBoundaryIs>${poly.slice(1).map((r) => `<innerBoundaryIs>${ring(r)}</innerBoundaryIs>`).join('')}</Polygon>`).join('');
    default: return '';
  }
}

export interface KmlLayerInput {
  id: string;
  title: string;
  color: string;
  geometryKind?: ClientGeometryKind;
  features: { geometry: GeoGeometry | null; properties: Record<string, unknown> }[];
}

export function buildKml(layers: KmlLayerInput[]): string {
  const styles = layers.map((layer) => {
    const color = kmlColor(layer.color);
    return `<Style id="s-${xmlEscape(layer.id)}"><IconStyle><color>${color}</color><scale>1</scale><Icon><href>http://maps.google.com/mapfiles/kml/shapes/placemark_circle.png</href></Icon></IconStyle><LineStyle><color>${color}</color><width>2</width></LineStyle><PolyStyle><color>${color}</color><fill>1</fill><outline>1</outline></PolyStyle></Style>`;
  }).join('');
  const folders = layers.map((layer) => {
    const placemarks = layer.features.filter((f) => f.geometry).map((f) => {
      const extended = Object.entries(f.properties).filter(([, v]) => v !== null && v !== undefined && typeof v !== 'object')
        .map(([k, v]) => `<Data name="${xmlEscape(k)}"><value>${xmlEscape(v)}</value></Data>`).join('');
      return `<Placemark><name>${xmlEscape(f.properties.businessCode ?? f.properties.name ?? '')}</name><styleUrl>#s-${xmlEscape(layer.id)}</styleUrl>${extended ? `<ExtendedData>${extended}</ExtendedData>` : ''}${kmlGeometryLines(f.geometry!)}</Placemark>`;
    }).join('');
    return `<Folder><name>${xmlEscape(layer.title)}</name>${placemarks}</Folder>`;
  }).join('');
  return `<?xml version="1.0" encoding="UTF-8"?><kml xmlns="http://www.opengis.net/kml/2.2"><Document><name>WebGIS Mobile Export</name>${styles}${folders}</Document></kml>`;
}

export function buildMobileKmz(layers: KmlLayerInput[], mapInfo: Record<string, unknown>): Uint8Array {
  const encoder = new TextEncoder();
  return createZip([
    { name: 'doc.kml', data: encoder.encode(buildKml(layers)) },
    { name: 'webgis-map.json', data: encoder.encode(JSON.stringify(mapInfo, null, 2)) },
  ]);
}

// ---------------------------------------------------------------------------
// Monitoring demo data and report helpers
// ---------------------------------------------------------------------------

export const DEFAULT_MONITORING: MonitoringData = {
  defects: [
    { id: 'd-01', code: 'DEF-101', title: 'خوردگی اتصال دکل T-001', titleEn: 'Corroded joint at tower T-001', severity: 'critical', status: 'open', lat: 35.7012, lon: 51.3518, area: 'AM-01', reportedAtUtc: '2026-12-20T07:30:00Z', description: 'خوردگی شدید در اتصال پیچی بازوی دکل؛ نیاز به تعویض فوری.', descriptionEn: 'Severe corrosion on the tower arm bolted joint; urgent replacement required.' },
    { id: 'd-02', code: 'DEF-102', title: 'فرسودگی مقره خط L-003', titleEn: 'Insulator wear on line L-003', severity: 'major', status: 'in_progress', lat: 35.713, lon: 51.402, area: 'AM-01', reportedAtUtc: '2026-12-21T09:10:00Z', description: 'ترک سطحی در دو مقره رشته‌ای مشاهده شد.', descriptionEn: 'Surface cracks found on two suspension insulators.' },
    { id: 'd-03', code: 'DEF-103', title: 'نشتی روغن ترانسفورماتور', titleEn: 'Transformer oil seepage', severity: 'critical', status: 'open', lat: 35.7325, lon: 51.411, area: 'AM-01', reportedAtUtc: '2026-12-22T11:45:00Z', description: 'نشتی روغن از واشر مخزن اصلی ترانس TR-004.', descriptionEn: 'Oil seepage from the main tank gasket of transformer TR-004.' },
    { id: 'd-04', code: 'DEF-104', title: 'پوشش گیاهی زیر خط', titleEn: 'Vegetation under line', severity: 'minor', status: 'open', lat: 35.683, lon: 51.418, area: 'AM-01', reportedAtUtc: '2026-12-23T06:20:00Z', description: 'رشد درختان در حریم خط انتقال.', descriptionEn: 'Trees growing into the transmission line corridor.' },
    { id: 'd-05', code: 'DEF-105', title: 'شکستگی پایه دکل', titleEn: 'Cracked tower foundation', severity: 'major', status: 'open', lat: 35.744, lon: 51.473, area: 'AM-02', reportedAtUtc: '2026-12-24T08:05:00Z', description: 'ترک مویی در بتن پایه دکل T-115.', descriptionEn: 'Hairline crack in concrete foundation of tower T-115.' },
    { id: 'd-06', code: 'DEF-106', title: 'نقص سیستم ارت پست', titleEn: 'Substation earthing fault', severity: 'major', status: 'resolved', lat: 35.685, lon: 51.415, area: 'AM-01', reportedAtUtc: '2026-12-18T13:00:00Z', description: 'مقاومت زمین بالاتر از حد مجاز؛ پس از اصلاح تایید شد.', descriptionEn: 'Earth resistance exceeded limits; verified after repair.' },
    { id: 'd-07', code: 'DEF-107', title: 'لرزش غیرعادی هادی', titleEn: 'Abnormal conductor vibration', severity: 'minor', status: 'in_progress', lat: 35.717, lon: 51.527, area: 'AM-02', reportedAtUtc: '2026-12-25T10:40:00Z', description: 'لرزش هادی در اسپن طولانی مشاهده شد.', descriptionEn: 'Conductor galloping observed on a long span.' },
    { id: 'd-08', code: 'DEF-108', title: 'عیب تابلو کنترل', titleEn: 'Control panel fault', severity: 'major', status: 'open', lat: 35.727, lon: 51.333, area: 'AM-03', reportedAtUtc: '2026-12-26T12:15:00Z', description: 'آلارم دمای تابلو در پست S-002 فعال است.', descriptionEn: 'Panel temperature alarm active at substation S-002.' },
    { id: 'd-09', code: 'DEF-109', title: 'خوردگی برجک روشنایی', titleEn: 'Lighting mast corrosion', severity: 'minor', status: 'open', lat: 35.671, lon: 51.326, area: 'AM-03', reportedAtUtc: '2026-12-26T14:50:00Z', description: 'پوست‌شدن رنگ برجک روشنایی محوطه.', descriptionEn: 'Paint peeling from the yard lighting mast.' },
    { id: 'd-10', code: 'DEF-110', title: 'قطع جزئی کلمپ', titleEn: 'Loose conductor clamp', severity: 'major', status: 'open', lat: 35.669, lon: 51.481, area: 'AM-02', reportedAtUtc: '2026-12-27T07:55:00Z', description: 'کلمپ اتصال شل شده و نیاز به سفت‌کردن دارد.', descriptionEn: 'Connector clamp is loose and requires tightening.' },
    { id: 'd-11', code: 'DEF-111', title: 'سوراخ‌شدگی حصار پست', titleEn: 'Damaged substation fence', severity: 'minor', status: 'open', lat: 35.735, lon: 51.488, area: 'AM-02', reportedAtUtc: '2026-12-27T15:30:00Z', description: 'بخشی از حصار پست S-005 آسیب دیده است.', descriptionEn: 'Part of the S-005 substation fence is damaged.' },
    { id: 'd-12', code: 'DEF-112', title: 'دمای بالای اتصال', titleEn: 'High connection temperature', severity: 'critical', status: 'open', lat: 35.692, lon: 51.317, area: 'AM-03', reportedAtUtc: '2026-12-28T06:10:00Z', description: 'دمای اتصال در تصویربرداری حرارتی ۹۸ درجه ثبت شد.', descriptionEn: 'Thermal imaging recorded a 98°C connection hot spot.' },
  ],
  visitBases: [
    { id: 'vb-01', title: 'پایگاه مرکزی تهران', titleEn: 'Central Tehran base', lat: 35.708, lon: 51.392, progress: 72, completedVisits: 18, plannedVisits: 25, team: 'تیم الف' },
    { id: 'vb-02', title: 'پایگاه شرق', titleEn: 'East base', lat: 35.721, lon: 51.503, progress: 45, completedVisits: 9, plannedVisits: 20, team: 'تیم ب' },
    { id: 'vb-03', title: 'پایگاه غرب', titleEn: 'West base', lat: 35.681, lon: 51.334, progress: 88, completedVisits: 22, plannedVisits: 25, team: 'تیم ج' },
    { id: 'vb-04', title: 'پایگاه جنوب', titleEn: 'South base', lat: 35.662, lon: 51.443, progress: 30, completedVisits: 6, plannedVisits: 20, team: 'تیم د' },
  ],
  incidents: [
    { id: 'i-01', code: 'INC-2026-041', title: 'قطع خط ۲۳۰ کیلوولت شرق', titleEn: '230 kV east line outage', type: 'outage', severity: 'critical', status: 'investigating', lat: 35.714, lon: 51.462, occurredAtUtc: '2026-12-22T18:42:00Z', description: 'قطع ناگهانی خط به دلیل عملکرد رله دیستانس.', descriptionEn: 'Sudden line trip caused by distance relay operation.', actions: 'تیم عملیات به محل اعزام شد؛ مسیر جایگزین بارگیری شد.', actionsEn: 'Field crew dispatched; alternate path loaded.' },
    { id: 'i-02', code: 'INC-2026-042', title: 'جرقه‌زدن مقره', titleEn: 'Insulator flashover', type: 'equipment', severity: 'major', status: 'open', lat: 35.733, lon: 51.412, occurredAtUtc: '2026-12-24T03:15:00Z', description: 'فلش‌اور روی مقره پست در باران شدید.', descriptionEn: 'Flashover on substation insulator during heavy rain.', actions: 'بازرسی و تمیزکاری مقره در برنامه قرار گرفت.', actionsEn: 'Inspection and insulator cleaning scheduled.' },
    { id: 'i-03', code: 'INC-2026-043', title: 'برخورد جرثقیل با حریم خط', titleEn: 'Crane encroachment near line', type: 'third_party', severity: 'critical', status: 'investigating', lat: 35.684, lon: 51.424, occurredAtUtc: '2026-12-25T09:05:00Z', description: 'جرثقیل ساختمانی حریم ایمنی خط را نقض کرد.', descriptionEn: 'Construction crane violated the line safety corridor.', actions: 'عملیات متوقف و تذکر کتبی صادر شد.', actionsEn: 'Work halted and formal notice issued.' },
    { id: 'i-04', code: 'INC-2026-044', title: 'آتش‌سوزی علفزار زیر دکل', titleEn: 'Grass fire under tower', type: 'fire', severity: 'major', status: 'closed', lat: 35.747, lon: 51.36, occurredAtUtc: '2026-12-19T12:20:00Z', description: 'آتش‌سوزی سطحی در حریم دکل T-105.', descriptionEn: 'Surface fire in the corridor of tower T-105.', actions: 'آتش توسط تیم محلی مهار شد؛ دکل سالم است.', actionsEn: 'Fire contained by local team; tower undamaged.' },
    { id: 'i-05', code: 'INC-2026-045', title: 'نشست زمین اطراف پایه', titleEn: 'Ground settlement near footing', type: 'geotechnical', severity: 'major', status: 'open', lat: 35.664, lon: 51.475, occurredAtUtc: '2026-12-26T16:30:00Z', description: 'نشست خاک در مجاورت پایه دکل T-117.', descriptionEn: 'Soil settlement adjacent to tower T-117 footing.', actions: 'نیاز به نقشه‌برداری و تثبیت خاک.', actionsEn: 'Survey and soil stabilisation required.' },
    { id: 'i-06', code: 'INC-2026-046', title: 'خطای ترانسفورماتور قدرت', titleEn: 'Power transformer fault', type: 'equipment', severity: 'critical', status: 'investigating', lat: 35.688, lon: 51.417, occurredAtUtc: '2026-12-27T21:10:00Z', description: 'عملکرد رله بوخهلتس ترانس TR-006.', descriptionEn: 'Buchholz relay operated on transformer TR-006.', actions: 'ترانس از مدار خارج و نمونه‌گیری روغن انجام شد.', actionsEn: 'Transformer isolated and oil sampling completed.' },
    { id: 'i-07', code: 'INC-2026-047', title: 'پرشدن آب محوطه پست', titleEn: 'Substation yard flooding', type: 'weather', severity: 'minor', status: 'closed', lat: 35.733, lon: 51.487, occurredAtUtc: '2026-12-20T05:50:00Z', description: 'آب‌گرفتگی جزئی محوطه پس از بارندگی شدید.', descriptionEn: 'Minor yard flooding after heavy rainfall.', actions: 'زهکشی و پاکسازی انجام شد.', actionsEn: 'Drainage cleared and site cleaned.' },
    { id: 'i-08', code: 'INC-2026-048', title: 'هشدار دود در اتاق کنترل', titleEn: 'Smoke alarm in control room', type: 'fire', severity: 'minor', status: 'open', lat: 35.754, lon: 51.514, occurredAtUtc: '2026-12-28T02:35:00Z', description: 'هشدار دود بدون آتش‌سوزی؛ بررسی تجهیزات در حال انجام است.', descriptionEn: 'Smoke alarm without fire; equipment inspection ongoing.', actions: 'اتاق کنترل تهویه شد؛ علت در دست بررسی است.', actionsEn: 'Control room ventilated; cause under investigation.' },
  ],
  gpsRoute: [
    [51.35, 35.700], [51.365, 35.705], [51.38, 35.713], [51.398, 35.718], [51.41, 35.725], [51.425, 35.73],
    [51.445, 35.726], [51.46, 35.718], [51.48, 35.71], [51.495, 35.698], [51.48, 35.686], [51.455, 35.68], [51.43, 35.684],
  ],
  visitPolygon: null,
};

export function filterDefects(data: MonitoringData, useSpatialFilter: boolean): Defect[] {
  if (!useSpatialFilter || !data.visitPolygon) return data.defects;
  return data.defects.filter((d) => pointInPolygon(d.lon, d.lat, data.visitPolygon));
}

export function monitoringReportRows(data: MonitoringData): { key: string; title: string; open: number; critical: number; resolved: number; visitsProgress: number }[] {
  const areas = [...new Set([...data.defects.map((d) => d.area), ...data.incidents.map((i) => '')].filter(Boolean))].sort();
  return areas.map((area, index) => {
    const defects = data.defects.filter((d) => d.area === area);
    const base = data.visitBases[index % Math.max(1, data.visitBases.length)];
    return {
      key: area,
      title: area,
      open: defects.filter((d) => d.status !== 'resolved').length,
      critical: defects.filter((d) => d.severity === 'critical').length,
      resolved: defects.filter((d) => d.status === 'resolved').length,
      visitsProgress: base?.progress ?? 0,
    };
  });
}

export function buildIncidentReportHtml(incident: Incident, lang: 'fa' | 'en' = 'fa'): string {
  const fa = lang === 'fa';
  const dir = fa ? 'rtl' : 'ltr';
  const title = fa ? incident.title : incident.titleEn;
  const description = fa ? incident.description : incident.descriptionEn;
  const actions = fa ? incident.actions : incident.actionsEn;
  const labels = fa
    ? { code: 'کد حادثه', type: 'نوع', severity: 'شدت', status: 'وضعیت', time: 'زمان وقوع', coords: 'مختصات', desc: 'شرح حادثه', actions: 'اقدامات انجام‌شده', printed: 'گزارش چاپی WebGIS', close: 'چاپ' }
    : { code: 'Incident code', type: 'Type', severity: 'Severity', status: 'Status', time: 'Occurred at', coords: 'Coordinates', desc: 'Description', actions: 'Actions taken', printed: 'WebGIS incident print report', close: 'Print' };
  const row = (label: string, value: string) => `<tr><th>${xmlEscape(label)}</th><td>${xmlEscape(value)}</td></tr>`;
  return `<!doctype html><html lang="${lang}" dir="${dir}"><head><meta charset="utf-8"><title>${xmlEscape(title)}</title><style>body{font-family:Vazirmatn,Tahoma,sans-serif;color:#0f172a;margin:32px;line-height:1.9}h1{font-size:22px;margin:0 0 6px}.brand{color:#0f766e;font-weight:700}.meta{color:#64748b;font-size:12px}table{width:100%;border-collapse:collapse;margin-top:20px}th,td{border:1px solid #cbd5e1;padding:9px 12px;text-align:start;vertical-align:top}th{width:190px;background:#f1f5f9;font-weight:700}button{margin-top:20px;padding:8px 22px;border:0;border-radius:8px;background:#0f766e;color:#fff;font:inherit}@media print{button{display:none}body{margin:12mm}}</style></head><body><div class="brand">${xmlEscape(labels.printed)}</div><h1>${xmlEscape(title)}</h1><div class="meta">${xmlEscape(incident.code)} · ${xmlEscape(incident.occurredAtUtc)}</div><table>${row(labels.code, incident.code)}${row(labels.type, incident.type)}${row(labels.severity, incident.severity)}${row(labels.status, incident.status)}${row(labels.time, incident.occurredAtUtc)}${row(labels.coords, `${incident.lat.toFixed(6)}, ${incident.lon.toFixed(6)}`)}${row(labels.desc, description)}${row(labels.actions, actions)}</table><button onclick="window.print()">${xmlEscape(labels.close)}</button></body></html>`;
}

// ---------------------------------------------------------------------------
// Misc helpers
// ---------------------------------------------------------------------------

export function monitorSelectionId(selection: MonitorSelection): string | null {
  if (!selection) return null;
  return selection.id;
}

export function isEditableElement(target: EventTarget | null): boolean {
  const el = target as HTMLElement | null;
  if (!el) return false;
  const tag = el.tagName?.toLowerCase();
  return tag === 'input' || tag === 'textarea' || tag === 'select' || el.isContentEditable === true;
}

export function safeFileStem(value: string): string {
  const stem = value.trim().replace(/[\\/:*?"<>|]+/g, '-').replace(/\s+/g, '-');
  return stem || 'webgis';
}

export const DEFAULT_SCALE_LOCK: ScaleLock = { enabled: false, minZoom: 12, maxZoom: 19 };
