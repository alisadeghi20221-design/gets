import type { BasemapCatalogItem, BasemapLevel, MapProfile, MapProfileContent } from './types';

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
