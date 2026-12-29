import { useId } from 'react';
import { Fill } from 'ol/style';
import type { GeometryKind, LayerStyle } from '../types';

export const DEFAULT_SYMBOLOGY_COLOR = '#0f766e';

export const MARKER_SHAPE_KEYS = ['circle', 'triangle', 'square', 'diamond', 'star', 'cross'] as const;
export const LINE_DASH_KEYS = ['solid', 'dashed', 'dotted'] as const;
export const HATCH_PATTERN_KEYS = ['none', 'diagonal', 'cross', 'horizontal', 'vertical', 'dots'] as const;

/** Fills every optional LayerStyle field with safe defaults (same defaults as the original WebGIS symbology editor). */
export function styleWithDefaults(style?: LayerStyle): Required<LayerStyle> {
  const s = style ?? {};
  return {
    color: s.color || DEFAULT_SYMBOLOGY_COLOR,
    strokeColor: s.strokeColor || s.color || '#0b5c68',
    fillColor: s.fillColor || s.color || DEFAULT_SYMBOLOGY_COLOR,
    strokeWidth: Math.max(0.5, Number.isFinite(s.strokeWidth) ? Number(s.strokeWidth) : 2),
    fillOpacity: Math.min(1, Math.max(0.05, Number.isFinite(s.fillOpacity) ? Number(s.fillOpacity) : 0.3)),
    radius: Math.max(3, Number.isFinite(s.radius) ? Number(s.radius) : 6),
    markerShape: s.markerShape ?? 'circle',
    lineDash: s.lineDash ?? 'solid',
    markerImage: s.markerImage ?? '',
    hatchPattern: s.hatchPattern ?? 'none',
    hatchColor: s.hatchColor ?? '#8a5a12',
    hatchOpacity: Math.min(1, Math.max(0.05, Number.isFinite(s.hatchOpacity) ? Number(s.hatchOpacity) : 0.65)),
    hatchSpacing: Math.min(24, Math.max(3, Number.isFinite(s.hatchSpacing) ? Number(s.hatchSpacing) : 8)),
  };
}

export function withAlpha(value: string | undefined, alpha: number, fallback = DEFAULT_SYMBOLOGY_COLOR): string {
  const rawValue = value || fallback;
  const hex = /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(rawValue);
  if (hex) {
    const raw = hex[1].length === 3 ? hex[1].split('').map((c) => c + c).join('') : hex[1];
    return `rgba(${parseInt(raw.slice(0, 2), 16)},${parseInt(raw.slice(2, 4), 16)},${parseInt(raw.slice(4, 6), 16)},${alpha})`;
  }
  const rgb = /^rgba?\(([^)]+)\)$/i.exec(rawValue);
  if (rgb) {
    const parts = rgb[1].split(',').map((p) => Number(p.trim()));
    if (parts.length >= 3 && parts.slice(0, 3).every((n) => Number.isFinite(n))) return `rgba(${parts[0]},${parts[1]},${parts[2]},${alpha})`;
  }
  return rawValue;
}

const hatchPatternCache = new Map<string, CanvasPattern | null>();

export function createHatchPattern(pattern: string, color: string, opacity: number, spacing: number): CanvasPattern | null {
  if (typeof document === 'undefined') return null;
  const tile = Math.max(4, Math.min(48, Math.round(spacing)));
  const canvas = document.createElement('canvas');
  canvas.width = tile; canvas.height = tile;
  const ctx = canvas.getContext('2d');
  if (!ctx) return null;
  const stroke = withAlpha(color, opacity, '#8a5a12');
  ctx.strokeStyle = stroke; ctx.fillStyle = stroke; ctx.lineWidth = 1.3; ctx.lineCap = 'square';
  if (pattern === 'diagonal' || pattern === 'cross') {
    for (let offset = -tile; offset <= tile * 2; offset += tile) {
      ctx.beginPath(); ctx.moveTo(offset, 0); ctx.lineTo(offset + tile, tile); ctx.stroke();
      if (pattern === 'cross') { ctx.beginPath(); ctx.moveTo(offset, 0); ctx.lineTo(offset - tile, tile); ctx.stroke(); }
    }
  } else if (pattern === 'horizontal') {
    ctx.beginPath(); ctx.moveTo(0, tile / 2); ctx.lineTo(tile, tile / 2); ctx.stroke();
  } else if (pattern === 'vertical') {
    ctx.beginPath(); ctx.moveTo(tile / 2, 0); ctx.lineTo(tile / 2, tile); ctx.stroke();
  } else if (pattern === 'dots') {
    ctx.beginPath(); ctx.arc(tile / 2, tile / 2, Math.max(1, tile * 0.12), 0, Math.PI * 2); ctx.fill();
  }
  return ctx.createPattern(canvas, 'repeat');
}

export function hatchFillFor(s: Required<LayerStyle>, layerOpacity = 1): Fill {
  const base = new Fill({ color: withAlpha(s.fillColor, s.fillOpacity * layerOpacity, DEFAULT_SYMBOLOGY_COLOR) });
  if (s.hatchPattern === 'none' || typeof document === 'undefined') return base;
  const key = `${s.hatchPattern}|${s.hatchColor}|${s.hatchOpacity}|${layerOpacity}|${s.hatchSpacing}`;
  let pattern = hatchPatternCache.get(key);
  if (pattern === undefined) {
    pattern = createHatchPattern(s.hatchPattern, s.hatchColor, s.hatchOpacity * layerOpacity, s.hatchSpacing);
    hatchPatternCache.set(key, pattern);
  }
  return pattern ? new Fill({ color: pattern }) : base;
}

/** Live SVG preview matching the OL renderer: vector/PNG markers, dashed lines and polygon hatch patterns. */
export function StylePreview({ style, geometryKind, size = 24 }: { style?: LayerStyle; geometryKind: GeometryKind; size?: number }) {
  const s = styleWithDefaults(style);
  const rawId = useId();
  const patternId = `hatch-${rawId.replace(/[^a-zA-Z0-9_-]/g, '')}`;
  const stroke = s.strokeColor || s.color;
  const sw = Math.max(1.5, Math.min(5, s.strokeWidth ?? 2));
  const dash = s.lineDash === 'dashed' ? '6 4' : s.lineDash === 'dotted' ? '1.5 4' : undefined;
  if (geometryKind === 'LineString') {
    return (
      <svg width={size} height={size} viewBox={`0 0 ${size} ${size}`} className="style-preview-svg" aria-hidden="true">
        <line x1={3} y1={size / 2} x2={size - 3} y2={size / 2} stroke={stroke} strokeWidth={Math.min(sw + 0.5, 4)} strokeDasharray={dash} strokeLinecap="round" />
      </svg>
    );
  }
  if (geometryKind === 'Polygon') {
    const tile = Math.max(4, Math.min(20, s.hatchSpacing));
    const hatch = s.hatchPattern !== 'none';
    const strokeWidth = Math.max(1, tile * 0.14);
    const hatchPath = s.hatchPattern === 'diagonal'
      ? <path d={`M0 0 L${tile} ${tile}`} stroke={s.hatchColor} strokeOpacity={s.hatchOpacity} strokeWidth={strokeWidth} fill="none" />
      : s.hatchPattern === 'cross'
        ? <><path d={`M0 0 L${tile} ${tile}`} stroke={s.hatchColor} strokeOpacity={s.hatchOpacity} strokeWidth={strokeWidth} fill="none" /><path d={`M0 ${tile} L${tile} 0`} stroke={s.hatchColor} strokeOpacity={s.hatchOpacity} strokeWidth={strokeWidth} fill="none" /></>
        : s.hatchPattern === 'horizontal'
          ? <line x1={0} y1={tile / 2} x2={tile} y2={tile / 2} stroke={s.hatchColor} strokeOpacity={s.hatchOpacity} strokeWidth={strokeWidth} />
          : s.hatchPattern === 'vertical'
            ? <line x1={tile / 2} y1={0} x2={tile / 2} y2={tile} stroke={s.hatchColor} strokeOpacity={s.hatchOpacity} strokeWidth={strokeWidth} />
            : <circle cx={tile / 2} cy={tile / 2} r={Math.max(1, tile * 0.13)} fill={s.hatchColor} fillOpacity={s.hatchOpacity} />;
    return (
      <svg width={size} height={size} viewBox={`0 0 ${size} ${size}`} className="style-preview-svg" aria-hidden="true">
        {hatch ? <defs><pattern id={patternId} width={tile} height={tile} patternUnits="userSpaceOnUse">{hatchPath}</pattern></defs> : null}
        <rect x={4} y={4} width={size - 8} height={size - 8} rx={2} fill={withAlpha(s.fillColor, s.fillOpacity, DEFAULT_SYMBOLOGY_COLOR)} />
        {hatch ? <rect x={4} y={4} width={size - 8} height={size - 8} rx={2} fill={`url(#${patternId})`} /> : null}
        <rect x={4} y={4} width={size - 8} height={size - 8} rx={2} fill="none" stroke={stroke} strokeWidth={Math.min(sw + 0.5, 3)} strokeDasharray={dash} />
      </svg>
    );
  }
  if (s.markerImage) {
    return (
      <svg width={size} height={size} viewBox={`0 0 ${size} ${size}`} className="style-preview-svg" aria-hidden="true">
        <image href={s.markerImage} x={3} y={3} width={size - 6} height={size - 6} preserveAspectRatio="xMidYMid meet" />
      </svg>
    );
  }
  const center = size / 2;
  const r = Math.min(size * 0.36, Math.max(3, s.radius * 0.85));
  const pointsFor = (count: number, outer: number, inner?: number, rotation = -Math.PI / 2) => {
    const total = inner ? count * 2 : count;
    const points: string[] = [];
    for (let i = 0; i < total; i++) {
      const angle = rotation + (i * 2 * Math.PI) / total;
      const rr = inner && i % 2 === 1 ? inner : outer;
      points.push(`${center + rr * Math.cos(angle)},${center + rr * Math.sin(angle)}`);
    }
    return points.join(' ');
  };
  const fill = withAlpha(s.fillColor, Math.max(s.fillOpacity, 0.85), DEFAULT_SYMBOLOGY_COLOR);
  const shape = s.markerShape ?? 'circle';
  const marker = shape === 'circle' ? (
    <circle cx={center} cy={center} r={r} fill={fill} stroke={stroke} strokeWidth={Math.min(sw, 3)} />
  ) : shape === 'triangle' ? (
    <polygon points={pointsFor(3, r * 1.12)} fill={fill} stroke={stroke} strokeWidth={Math.min(sw, 3)} />
  ) : shape === 'square' ? (
    <rect x={center - r * 0.78} y={center - r * 0.78} width={r * 1.56} height={r * 1.56} rx={1} fill={fill} stroke={stroke} strokeWidth={Math.min(sw, 3)} />
  ) : shape === 'diamond' ? (
    <polygon points={pointsFor(4, r * 1.15)} fill={fill} stroke={stroke} strokeWidth={Math.min(sw, 3)} />
  ) : shape === 'star' ? (
    <polygon points={pointsFor(5, r * 1.22, r * 0.52)} fill={fill} stroke={stroke} strokeWidth={Math.min(sw, 3)} />
  ) : (
    <polygon points={pointsFor(4, r * 1.05, r * 0.34, Math.PI / 4)} fill={fill} stroke={stroke} strokeWidth={Math.min(sw, 3)} />
  );
  return <svg width={size} height={size} viewBox={`0 0 ${size} ${size}`} className="style-preview-svg" aria-hidden="true">{marker}</svg>;
}
