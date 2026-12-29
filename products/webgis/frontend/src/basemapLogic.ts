import type { BasemapCatalogItem, BasemapLevel, LayerStyle, MapProfile, MapProfileContent } from './types';

export const BASEMAP_UNAVAILABLE_MESSAGE = 'نقشه پایه این پروفایل قابل نمایش نیست';
export const BASEMAP_TILE_ERROR_MESSAGE = 'نقشه پایه در دسترس نیست؛ لایه‌های عملیاتی همچنان قابل استفاده‌اند';
export const EPSG3857_ZERO_RESOLUTION = 156543.03392804097;

export interface ProfileBasemapResolution {
  basemapId: string | null;
  state: 'selected' | 'explicit-none' | 'missing-none' | 'system-compatible' | 'invalid';
  message?: string;
}

function hasOwn(obj: unknown, key: string): boolean {
  return !!obj && typeof obj === 'object' && Object.prototype.hasOwnProperty.call(obj, key);
}

/**
 * Resolution rules (BASEMAP §8):
 * - basemapId null means explicitly no background.
 * - A valid, currently authorized id resolves to the live revision.
 * - A removed/disabled/unauthorized id => no background + generic message; never show old name.
 * - Missing key on a legacy profile => authorized basemapId of the system profile if present, otherwise none.
 *   There is no recursive fallback and explicit null on the system profile means none.
 */
export function resolveProfileBasemap(
  profileContent: MapProfileContent | null | undefined,
  catalog: BasemapCatalogItem[],
  systemContent?: MapProfileContent | null,
): ProfileBasemapResolution {
  const content = profileContent ?? {};
  const authorized = new Set(catalog.map((item) => item.id));
  if (hasOwn(content, 'basemapId')) {
    const raw = content.basemapId;
    if (raw === null) return { basemapId: null, state: 'explicit-none' };
    if (typeof raw === 'string' && authorized.has(raw)) return { basemapId: raw, state: 'selected' };
    return { basemapId: null, state: 'invalid', message: BASEMAP_UNAVAILABLE_MESSAGE };
  }
  if (systemContent && hasOwn(systemContent, 'basemapId')) {
    const systemId = systemContent.basemapId;
    if (typeof systemId === 'string' && authorized.has(systemId)) return { basemapId: systemId, state: 'system-compatible' };
  }
  return { basemapId: null, state: 'missing-none' };
}

/** Personal default wins; otherwise the system profile; otherwise none. */
export function resolveStartupProfile(profiles: MapProfile[]): MapProfile | null {
  return profiles.find((p) => p.isOwner && !p.isSystem && p.isDefault)
    ?? profiles.find((p) => p.isSystem)
    ?? null;
}

/** Maps a user may see and switch between: their own maps plus the shared system default map. */
export function selectableProfiles(profiles: MapProfile[]): { own: MapProfile[]; system: MapProfile | null } {
  return {
    own: profiles.filter((p) => p.isOwner && !p.isSystem),
    system: profiles.find((p) => p.isSystem) ?? null,
  };
}

export function normalizeProfileName(name: string): string {
  return name.trim();
}

/** Saving with an existing own map name updates that map (case-insensitive) instead of creating a duplicate. */
export function findOwnProfileByName(profiles: MapProfile[], name: string): MapProfile | null {
  const wanted = normalizeProfileName(name).toLowerCase();
  if (!wanted) return null;
  return profiles.find((p) => p.isOwner && !p.isSystem && normalizeProfileName(p.name).toLowerCase() === wanted) ?? null;
}

/** Merges a user's per-layer symbology override over the catalog (system default) style. */
export function mergeLayerStyle(base?: LayerStyle | null, override?: LayerStyle | null): LayerStyle {
  return { ...(base ?? {}), ...(override ?? {}) };
}

/** Effective style for a layer in the active map profile. */
export function resolveLayerStyle(
  layerId: string,
  base: LayerStyle | undefined,
  styles: Record<string, LayerStyle> | null | undefined,
): LayerStyle {
  const override = styles && Object.prototype.hasOwnProperty.call(styles, layerId) ? styles[layerId] : undefined;
  return override ? mergeLayerStyle(base, override) : { ...(base ?? {}) };
}

const HEX_COLOR = /^#(?:[0-9a-f]{3}|[0-9a-f]{6})$/i;
const MARKER_SHAPES = ['circle', 'triangle', 'square', 'diamond', 'star', 'cross'] as const;
const LINE_DASHES = ['solid', 'dashed', 'dotted'] as const;
const HATCH_PATTERNS = ['none', 'diagonal', 'cross', 'horizontal', 'vertical', 'dots'] as const;
const MARKER_IMAGE_PREFIX = 'data:image/png;base64,';
export const MAX_MARKER_IMAGE_LENGTH = 720 * 1024;
export const MAX_PROFILE_CONTENT_LENGTH = 2 * 1024 * 1024;

/**
 * Whitelists profile-stored symbology before it reaches OpenLayers/SVG: unknown keys, malformed colours,
 * non-PNG marker images and non-numeric values are dropped instead of trusting stored profile JSON.
 */
export function normalizeProfileStyles(raw: unknown): Record<string, LayerStyle> {
  const result: Record<string, LayerStyle> = {};
  if (!raw || typeof raw !== 'object' || Array.isArray(raw)) return result;
  for (const [layerId, value] of Object.entries(raw as Record<string, unknown>)) {
    if (!value || typeof value !== 'object' || Array.isArray(value)) continue;
    const input = value as Record<string, unknown>;
    const style: LayerStyle = {};
    for (const key of ['color', 'strokeColor', 'fillColor', 'hatchColor'] as const) {
      const v = input[key];
      if (typeof v === 'string' && HEX_COLOR.test(v)) style[key] = v;
    }
    for (const key of ['strokeWidth', 'fillOpacity', 'radius', 'hatchOpacity', 'hatchSpacing'] as const) {
      const v = input[key];
      if (typeof v === 'number' && Number.isFinite(v)) style[key] = v;
    }
    if (typeof input.markerShape === 'string' && (MARKER_SHAPES as readonly string[]).includes(input.markerShape)) {
      style.markerShape = input.markerShape as LayerStyle['markerShape'];
    }
    if (typeof input.lineDash === 'string' && (LINE_DASHES as readonly string[]).includes(input.lineDash)) {
      style.lineDash = input.lineDash as LayerStyle['lineDash'];
    }
    if (typeof input.hatchPattern === 'string' && (HATCH_PATTERNS as readonly string[]).includes(input.hatchPattern)) {
      style.hatchPattern = input.hatchPattern as LayerStyle['hatchPattern'];
    }
    if (typeof input.markerImage === 'string' && input.markerImage.startsWith(MARKER_IMAGE_PREFIX) && input.markerImage.length <= MAX_MARKER_IMAGE_LENGTH) {
      style.markerImage = input.markerImage;
    }
    if (Object.keys(style).length > 0) result[layerId] = style;
  }
  return result;
}

/**
 * Merge a new view into the existing profile content so unrelated keys are preserved.
 * Legacy basemapCode is dropped because basemapId is now the single source of truth.
 */
export function buildProfileContent(
  existing: MapProfileContent | null | undefined,
  updates: MapProfileContent,
): MapProfileContent {
  const base: MapProfileContent = { ...(existing ?? {}) };
  delete base.basemapCode;
  return { ...base, ...updates };
}

export function isTileWithinBasemap(item: BasemapCatalogItem, levelIndex: number, x: number, y: number): boolean {
  if (!Number.isInteger(levelIndex) || !Number.isInteger(x) || !Number.isInteger(y)) return false;
  if (levelIndex < 0 || levelIndex >= item.levels.length || x < 0 || y < 0) return false;
  const level = item.levels[levelIndex];
  if (!level || level.level !== levelIndex) return false;
  const [minCol, minRow, maxCol, maxRow] = level.limits;
  if (x < minCol || x > maxCol || y < minRow || y > maxRow) return false;
  if (x >= level.matrixSize[0] || y >= level.matrixSize[1]) return false;
  const tileW = level.resolution * level.tileSize[0];
  const tileH = level.resolution * level.tileSize[1];
  const minX = level.origin[0] + x * tileW;
  const maxX = level.origin[0] + (x + 1) * tileW;
  const maxY = level.origin[1] - y * tileH;
  const minY = level.origin[1] - (y + 1) * tileH;
  const [eMinX, eMinY, eMaxX, eMaxY] = item.extent;
  return minX < eMaxX && maxX > eMinX && minY < eMaxY && maxY > eMinY;
}

export function buildBasemapTileUrl(item: BasemapCatalogItem, levelIndex: number, x: number, y: number): string | null {
  if (!isTileWithinBasemap(item, levelIndex, x, y)) return null;
  return `/api/webgis/v1/basemaps/${encodeURIComponent(item.id)}/r/${item.revision}/tiles/${levelIndex}/${x}/${y}`;
}

export function basemapZoomRange(item: BasemapCatalogItem, zeroResolution = EPSG3857_ZERO_RESOLUTION): { minZoom: number; maxZoom: number } | null {
  if (item.levels.length === 0) return null;
  const first = item.levels[0].resolution;
  const last = item.levels[item.levels.length - 1].resolution;
  if (!(first > 0) || !(last > 0)) return null;
  const minZoom = Math.max(0, Math.log2(zeroResolution / first));
  const maxZoom = Math.max(minZoom, Math.log2(zeroResolution / last));
  return { minZoom, maxZoom };
}

export function isViewOutsideBasemap(item: BasemapCatalogItem, viewExtent: number[]): boolean {
  if (viewExtent.length !== 4) return true;
  const [eMinX, eMinY, eMaxX, eMaxY] = item.extent;
  return !(viewExtent[0] < eMaxX && viewExtent[2] > eMinX && viewExtent[1] < eMaxY && viewExtent[3] > eMinY);
}

export function isResolutionOutsideBasemap(item: BasemapCatalogItem, resolution: number | undefined): boolean {
  if (!resolution || !Number.isFinite(resolution) || item.levels.length === 0) return false;
  const coarsest = item.levels[0].resolution;
  const finest = item.levels[item.levels.length - 1].resolution;
  return resolution > coarsest * (1 + 1e-9) || resolution < finest * (1 - 1e-9);
}

export function tileSizeMatchesLevel(level: BasemapLevel, width: number, height: number): boolean {
  return level.tileSize[0] === width && level.tileSize[1] === height;
}
