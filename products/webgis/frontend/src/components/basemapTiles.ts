import TileLayer from 'ol/layer/Tile';
import XYZ from 'ol/source/XYZ';
import TileGrid from 'ol/tilegrid/TileGrid';
import TileState from 'ol/TileState';
import type ImageTile from 'ol/ImageTile';
import type { BasemapCatalogItem } from '../types';
import { basemapZoomRange, buildBasemapTileUrl, isTileWithinBasemap } from '../basemapLogic';

export interface BasemapTileCallbacks {
  isCurrent?: () => boolean;
  onTileError?: (status?: number, code?: string) => void;
  onConflict?: () => void;
  onForbidden?: () => void;
  onUnauthorized?: () => void;
  onReceipt?: (receipt: string) => void;
  onTileLoad?: () => void;
}

export interface BasemapTileHandle {
  source: XYZ;
  abortAll: () => void;
  dispose: () => void;
}

export type BasemapTileUrlBuilder = (level: number, x: number, y: number) => string | null;

export function defaultBasemapTileUrl(item: BasemapCatalogItem): BasemapTileUrlBuilder {
  return (level, x, y) => buildBasemapTileUrl(item, level, x, y);
}

function createSource(item: BasemapCatalogItem, urlForTile: BasemapTileUrlBuilder, callbacks: BasemapTileCallbacks): BasemapTileHandle {
  const controllers = new Set<AbortController>();
  const objectUrls = new Set<string>();
  let disposed = false;

  const abortAll = () => {
    for (const controller of controllers) controller.abort();
    controllers.clear();
    for (const url of objectUrls) URL.revokeObjectURL(url);
    objectUrls.clear();
  };

  const source = new XYZ({
    wrapX: false,
    crossOrigin: 'anonymous',
    transition: 80,
    tileGrid: new TileGrid({
      origins: item.levels.map((level) => [level.origin[0], level.origin[1]]),
      resolutions: item.levels.map((level) => level.resolution),
      tileSizes: item.levels.map((level) => [level.tileSize[0], level.tileSize[1]]),
      sizes: item.levels.map((level) => [level.matrixSize[0], level.matrixSize[1]]),
      extent: [item.extent[0], item.extent[1], item.extent[2], item.extent[3]],
    }),
    tileUrlFunction: (tileCoord) => {
      if (!tileCoord) return undefined;
      const [level, x, y] = tileCoord;
      if (!isTileWithinBasemap(item, level, x, y)) return undefined;
      return urlForTile(level, x, y) ?? undefined;
    },
    tileLoadFunction: (tile, src) => {
      const imageTile = tile as ImageTile;
      const image = imageTile.getImage() as HTMLImageElement | null;
      const controller = new AbortController();
      controllers.add(controller);
      let objectUrl: string | null = null;
      let settled = false;
      const originalDispose = tile.dispose.bind(tile);
      const disposeOverride = () => {
        if (!settled) controller.abort();
        originalDispose();
      };
      (tile as any).dispose = disposeOverride;

      const cleanup = (revoke: boolean) => {
        controllers.delete(controller);
        if (revoke && objectUrl) {
          URL.revokeObjectURL(objectUrl);
          objectUrls.delete(objectUrl);
          objectUrl = null;
        }
        if ((tile as any).dispose === disposeOverride) (tile as any).dispose = originalDispose;
      };
      const current = () => !disposed && !controller.signal.aborted && (callbacks.isCurrent ? callbacks.isCurrent() : true);
      const fail = (status: number | undefined, code: string, reportSourceError = true) => {
        if (settled) return;
        settled = true;
        cleanup(true);
        if (!current()) return;
        if (reportSourceError) callbacks.onTileError?.(status, code);
        try { imageTile.setState(TileState.ERROR); } catch { /* tile already disposed */ }
      };

      fetch(src, {
        method: 'GET',
        credentials: 'include',
        cache: 'no-store',
        signal: controller.signal,
        headers: { Accept: 'image/png,image/jpeg' },
      }).then(async (response) => {
        if (response.status === 401) {
          callbacks.onUnauthorized?.();
          fail(401, 'session_revoked', false);
          return;
        }
        if (response.status === 403) {
          callbacks.onForbidden?.();
          fail(403, 'forbidden', true);
          return;
        }
        if (response.status === 409) {
          callbacks.onConflict?.();
          fail(409, 'basemap_revision_expired', true);
          return;
        }
        if (response.status === 204) {
          if (settled) return;
          settled = true;
          cleanup(false);
          callbacks.onTileLoad?.();
          try { imageTile.setState(TileState.EMPTY); } catch { /* disposed */ }
          return;
        }
        if (!response.ok) {
          let code = 'tile_request_failed';
          try {
            const payload = await response.json();
            if (typeof payload?.code === 'string') code = payload.code;
          } catch { /* non-JSON problem */ }
          fail(response.status, code, true);
          return;
        }
        const contentType = (response.headers.get('Content-Type') ?? '').split(';')[0].trim().toLowerCase();
        if (contentType !== 'image/png' && contentType !== 'image/jpeg') {
          fail(502, 'invalid_tile_content_type', true);
          return;
        }
        const receipt = response.headers.get('X-Basemap-Preview-Receipt');
        if (receipt) callbacks.onReceipt?.(receipt);
        const blob = await response.blob();
        if (!current()) return;
        if (!image) { fail(502, 'image_unavailable', true); return; }
        objectUrl = URL.createObjectURL(blob);
        objectUrls.add(objectUrl);
        const localUrl = objectUrl;
        image.addEventListener('load', () => {
          if (settled) return;
          settled = true;
          cleanup(true);
          callbacks.onTileLoad?.();
        }, { once: true });
        image.addEventListener('error', () => {
          if (settled) return;
          fail(502, 'invalid_tile_image', true);
          if (localUrl) URL.revokeObjectURL(localUrl);
        }, { once: true });
        image.src = localUrl;
      }).catch((error: unknown) => {
        if (controller.signal.aborted || (error instanceof DOMException && error.name === 'AbortError')) {
          controllers.delete(controller);
          return;
        }
        fail(undefined, 'tile_network_error', true);
      });
    },
  });

  return {
    source,
    abortAll,
    dispose: () => {
      disposed = true;
      abortAll();
      source.dispose();
    },
  };
}

export function createBasemapTileLayer(
  item: BasemapCatalogItem,
  callbacks: BasemapTileCallbacks = {},
  urlForTile: BasemapTileUrlBuilder = defaultBasemapTileUrl(item),
): { layer: TileLayer<XYZ>; handle: BasemapTileHandle } {
  const handle = createSource(item, urlForTile, callbacks);
  const range = basemapZoomRange(item);
  const layer = new TileLayer({
    source: handle.source,
    zIndex: 0,
    minZoom: range?.minZoom,
    maxZoom: range?.maxZoom,
    preload: 0,
  });
  return { layer, handle };
}
