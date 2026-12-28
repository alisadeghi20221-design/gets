/** Shared, dependency-free helpers for the GIS export UI (whole network + drawn polygon). */

export type ExportFormat = 'kmz' | 'kml' | 'shp' | 'gdb' | 'geojson';

export interface ExportFormatOption {
  value: ExportFormat;
  label: string;
}

export const EXPORT_FORMATS: ExportFormatOption[] = [
  { value: 'kmz', label: 'KMZ — Google Earth فشرده' },
  { value: 'kml', label: 'KML — Google Earth' },
  { value: 'shp', label: 'Shapefile — ZIP (shp / shx / dbf / prj / cpg)' },
  { value: 'gdb', label: 'File Geodatabase (GDB) — ZIP' },
  { value: 'geojson', label: 'GeoJSON' },
];

/** Compact labels for the radio group in the map toolbar popover. */
export const EXPORT_FORMAT_SHORT_LABELS: Record<ExportFormat, string> = {
  kmz: 'KMZ',
  kml: 'KML',
  shp: 'Shapefile (ZIP)',
  gdb: 'File GDB (ZIP)',
  geojson: 'GeoJSON',
};

export type ExportScope = 'layer' | 'network';

/** Human-readable explanation of what the multi-layer formats contain. */
export const EXPORT_SCOPE_HINTS: Record<ExportScope, string> = {
  layer: 'خروجی یک لایه انتخاب‌شده',
  network: 'خروجی کل شبکه: همه لایه‌ها و همه تجهیزات امور قابل دسترسی شما در یک فایل',
};

/** Extension used by the server for a format (shapefile/GDB are delivered as ZIP archives). */
export function exportExtension(format: ExportFormat): string {
  return format === 'shp' || format === 'gdb' ? 'zip' : format;
}

/** Fallback filename matching the server's Content-Disposition for `baseName`. */
export function exportFilename(baseName: string, format: ExportFormat): string {
  if (format === 'shp') return `${baseName}_shp.zip`;
  if (format === 'gdb') return `${baseName}_gdb.zip`;
  return `${baseName}.${format}`;
}

/** Reads the filename from a Content-Disposition header (RFC 5987 `filename*` first, then `filename`). */
export function filenameFromContentDisposition(disposition: string | null | undefined): string | null {
  if (!disposition) return null;
  const star = /filename\*\s*=\s*(?:utf-8|UTF-8)''([^;]+)/i.exec(disposition);
  const plain = /filename\s*=\s*"?([^";]+)"?/i.exec(disposition);
  const raw = (star?.[1] ?? plain?.[1] ?? '').trim().replace(/^"|"$/g, '');
  if (!raw) return null;
  try { return decodeURIComponent(raw); } catch { return raw; }
}

export interface PolygonExportLayerCount {
  layerId: string;
  layerCode: string;
  layerTitle: string;
  geometryKind: string;
  count: number;
}

export interface PolygonExportPreview {
  total: number;
  layers: PolygonExportLayerCount[];
}

/** Minimal structural check for a GeoJSON Polygon produced by the map draw tool. */
export function isExportablePolygon(geometry: unknown): boolean {
  if (!geometry || typeof geometry !== 'object') return false;
  const candidate = geometry as { type?: unknown; coordinates?: unknown };
  if (candidate.type !== 'Polygon' || !Array.isArray(candidate.coordinates)) return false;
  const ring = candidate.coordinates[0];
  return Array.isArray(ring) && ring.length >= 4;
}

/** GeoJSON FeatureCollection body shared by the whole-network and polygon exports. */
export function exportRequestBody(geometry: unknown, layerIds?: string[]): Record<string, unknown> {
  const body: Record<string, unknown> = { geometry };
  if (layerIds && layerIds.length > 0) body.layerIds = layerIds;
  return body;
}

/** Sum of per-layer preview counts; tolerates malformed payloads by returning zero. */
export function previewTotal(preview: PolygonExportPreview | null | undefined): number {
  if (!preview) return 0;
  if (typeof preview.total === 'number' && Number.isFinite(preview.total)) return preview.total;
  return (preview.layers ?? []).reduce((sum, layer) => sum + (Number.isFinite(layer.count) ? layer.count : 0), 0);
}
