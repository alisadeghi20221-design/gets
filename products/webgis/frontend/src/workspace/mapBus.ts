import type { LayerPref } from '../map/clientTypes';

export type MapPanelKey = 'layers' | 'basemap' | 'search' | 'style' | 'thematic' | 'profiles' | 'external' | 'coords' | 'print';
export type MapCommand =
  | { type: 'open-panel'; panel: MapPanelKey }
  | { type: 'open-bottom'; tab: 'entry' | 'monitor' | 'results' | 'table' }
  | { type: 'close-overlays' }
  | { type: 'set-measure'; mode: 'location' | 'distance' | 'area' | null }
  | { type: 'set-identify'; enabled?: boolean; toggle?: boolean }
  | { type: 'update-layer-pref'; layerId: string; patch: Partial<LayerPref> }
  | { type: 'clear-temp' }
  | { type: 'history'; dir: -1 | 1 }
  | { type: 'zoom'; dir: -1 | 1 }
  | { type: 'home' }
  | { type: 'rect-zoom'; active?: boolean }
  | { type: 'fly-to-feature'; featureId: string }
  | { type: 'draw-track'; points: Array<{ lon: number; lat: number; time?: string; speed?: number }>; color?: string }
  | { type: 'show-layer'; layerId: string; visible?: boolean };

type Listener = (command: MapCommand) => void;
const listeners = new Set<Listener>();

export function sendMapCommand(command: MapCommand): void {
  listeners.forEach((listener) => listener(command));
}

export function onMapCommand(listener: Listener): () => void {
  listeners.add(listener);
  return () => { listeners.delete(listener); };
}

export function formatJalali(value?: string | Date | null): string {
  if (!value) return '—';
  try {
    const d = typeof value === 'string' ? new Date(value) : value;
    if (Number.isNaN(d.getTime())) return String(value);
    return new Intl.DateTimeFormat('fa-IR-u-ca-persian', { year: 'numeric', month: '2-digit', day: '2-digit' }).format(d);
  } catch { return String(value); }
}

export function formatNumber(value: number | null | undefined, digits = 0): string {
  if (value === null || value === undefined || Number.isNaN(value)) return '—';
  return Number(value).toLocaleString('fa-IR', { maximumFractionDigits: digits });
}
