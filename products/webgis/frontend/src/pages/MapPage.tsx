import { useEffect, useId, useMemo, useRef, useState } from 'react';
import {
  Alert, Button, Checkbox, Descriptions, Empty, Form, Input, InputNumber, Modal, Popconfirm, Popover, Radio, Result,
  Segmented, Select, Space, Spin, Switch, Table, Tag, Tooltip, message,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  AimOutlined, BgColorsOutlined, CheckCircleOutlined, CloseOutlined, CloudDownloadOutlined, CloudUploadOutlined, DeleteOutlined, EditOutlined,
  ColumnWidthOutlined, DownOutlined, FolderOpenOutlined, FolderOutlined, FormOutlined, GlobalOutlined, HomeOutlined,
  InfoCircleOutlined, InsertRowBelowOutlined, LeftOutlined, MinusOutlined, MenuFoldOutlined, MenuUnfoldOutlined, NodeIndexOutlined,
  PartitionOutlined, PlusOutlined, PrinterOutlined, ProfileOutlined, PushpinOutlined, ReloadOutlined,
  SaveOutlined, StopOutlined, SyncOutlined, TableOutlined, ZoomInOutlined, ZoomOutOutlined,
} from '@ant-design/icons';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { z } from 'zod';
import OlMap from 'ol/Map';
import View from 'ol/View';
import LayerGroup from 'ol/layer/Group';
import VectorLayer from 'ol/layer/Vector';
import VectorSource from 'ol/source/Vector';
import GeoJSON from 'ol/format/GeoJSON';
import Draw from 'ol/interaction/Draw';
import Modify from 'ol/interaction/Modify';
import Snap from 'ol/interaction/Snap';
import DoubleClickZoom from 'ol/interaction/DoubleClickZoom';
import Collection from 'ol/Collection';
import Feature from 'ol/Feature';
import type { FeatureLike } from 'ol/Feature';
import type { Geometry } from 'ol/geom';
import { fromLonLat, toLonLat, transformExtent } from 'ol/proj';
import { getArea, getLength } from 'ol/sphere';
import { extend as extendExtent } from 'ol/extent';
import { defaults as defaultControls, ScaleLine } from 'ol/control';
import { defaults as defaultInteractions } from 'ol/interaction/defaults';
import { Circle as CircleStyle, Fill, RegularShape, Stroke, Style } from 'ol/style';
import Icon from 'ol/style/Icon';
import { api, ApiError, buildQuery, downloadApiFile } from '../api';
import type {
  AreaInfo, BasemapCatalogItem, BasemapCatalogResponse, BasemapPrintPlan, Branch, Catalog, Conflict, EntitySchema, EntityType, FeatureCollection, FeatureTemplate, GeoFeature, GeoGeometry,
  GeometryKind, LayerDef, LayerGroupDef, LayerStyle, MapProfile, MapProfileContent, Me, ReconcileResult, SchemaField,
} from '../types';
import { PERM } from '../types';
import { apiErrorMessage, faNum, formatJalali, gregorianDateToJalali, parseProfileContent, showApiError } from '../utils';
import {
  BASEMAP_TILE_ERROR_MESSAGE, basemapZoomRange, buildProfileContent, isResolutionOutsideBasemap,
  isViewOutsideBasemap, resolveProfileBasemap, resolveStartupProfile,
} from '../basemapLogic';
import { createBasemapTileLayer } from '../components/basemapTiles';
import type { BasemapTileHandle } from '../components/basemapTiles';
import BasemapSelector from '../components/BasemapSelector';
import {
  EXPORT_FORMATS, EXPORT_FORMAT_SHORT_LABELS, exportFilename, exportRequestBody, previewTotal, type ExportFormat, type PolygonExportPreview,
} from '../exportLogic';

const DEFAULT_CENTER: [number, number] = [53.688, 32.427];
const DEFAULT_ZOOM = 5;
const MIN_ZOOM = 2;
const MAX_ZOOM = 19;
// The features endpoint accepts an optional bbox; the whole world keeps the current branch fully loaded.
const WORLD_BBOX = '-180,-90,180,90';
const GEOMETRY_KINDS: GeometryKind[] = ['Point', 'LineString', 'Polygon'];
const DRAW_LABEL: Record<GeometryKind, string> = { Point: 'افزودن نقطه', LineString: 'افزودن خط', Polygon: 'افزودن چندضلعی' };
const GEOMETRY_LABEL: Record<string, string> = { Point: 'نقطه', LineString: 'خط', Polygon: 'چندضلعی' };

// ---------------------------------------------------------------------------
// Pure helpers (style, formatting, validation)
// ---------------------------------------------------------------------------

function withAlpha(color: string | undefined, alpha: number, fallback: string): string {
  const value = (color || fallback).trim();
  const hex = /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(value);
  if (hex) {
    const raw = hex[1].length === 3 ? hex[1].split('').map((c) => c + c).join('') : hex[1];
    const r = parseInt(raw.slice(0, 2), 16);
    const g = parseInt(raw.slice(2, 4), 16);
    const b = parseInt(raw.slice(4, 6), 16);
    return `rgba(${r},${g},${b},${alpha})`;
  }
  const rgb = /^rgba?\(([^)]+)\)$/i.exec(value);
  if (rgb) {
    const parts = rgb[1].split(',').map((p) => Number(p.trim()));
    if (parts.length >= 3 && parts.slice(0, 3).every((n) => Number.isFinite(n))) return `rgba(${parts[0]},${parts[1]},${parts[2]},${alpha})`;
  }
  return value;
}

/** OL style for one vector feature, honouring the layer style from the catalog and the current selection. */
const MARKER_SHAPE_OPTIONS = [
  { value: 'circle', label: 'دایره' }, { value: 'triangle', label: 'مثلث' }, { value: 'square', label: 'مربع' },
  { value: 'diamond', label: 'لوزی' }, { value: 'star', label: 'ستاره' }, { value: 'cross', label: 'صلیب' },
];
const LINE_DASH_OPTIONS = [
  { value: 'solid', label: 'پیوسته' }, { value: 'dashed', label: 'خط‌چین' }, { value: 'dotted', label: 'نقطه‌چین' },
];
const HATCH_PATTERN_OPTIONS = [
  { value: 'none', label: 'بدون هاشور' }, { value: 'diagonal', label: 'هاشور مورب' }, { value: 'cross', label: 'هاشور ضربدری' },
  { value: 'horizontal', label: 'خطوط افقی' }, { value: 'vertical', label: 'خطوط عمودی' }, { value: 'dots', label: 'نقطه‌ای (خال‌دار)' },
];

function styleWithDefaults(style?: LayerStyle): Required<LayerStyle> {
  const s = style ?? {};
  return {
    color: s.color || '#0b6272',
    strokeColor: s.strokeColor || s.color || '#084b58',
    fillColor: s.fillColor || s.color || '#0b6272',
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

const hatchPatternCache = new Map<string, CanvasPattern | null>();

function createHatchPattern(pattern: string, color: string, opacity: number, spacing: number): CanvasPattern | null {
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

function hatchFillFor(s: Required<LayerStyle>): Fill {
  const base = new Fill({ color: withAlpha(s.fillColor, s.fillOpacity, '#0b6272') });
  if (s.hatchPattern === 'none' || typeof document === 'undefined') return base;
  const key = `${s.hatchPattern}|${s.hatchColor}|${s.hatchOpacity}|${s.hatchSpacing}`;
  let pattern = hatchPatternCache.get(key);
  if (pattern === undefined) {
    pattern = createHatchPattern(s.hatchPattern, s.hatchColor, s.hatchOpacity, s.hatchSpacing);
    hatchPatternCache.set(key, pattern);
  }
  return pattern ? new Fill({ color: pattern }) : base;
}

function buildStyles(style: LayerStyle | undefined, selected: boolean): Style[] {
  const s = styleWithDefaults(style);
  const strokeColor = s.strokeColor;
  const fillColor = s.fillColor;
  const strokeWidth = s.strokeWidth;
  const opacity = s.fillOpacity;
  const radius = s.radius;
  const lineDash = s.lineDash === 'dashed' ? [8, 6] : s.lineDash === 'dotted' ? [2, 6] : undefined;
  const pointFill = new Fill({ color: withAlpha(fillColor, Math.max(opacity, 0.85), '#0b6272') });
  const pointStroke = new Stroke({ color: selected ? '#083b46' : strokeColor, width: selected ? strokeWidth + 1 : strokeWidth });
  const markerImage = s.markerImage
    ? new Icon({ src: s.markerImage, anchor: [0.5, 0.5], width: Math.round(Math.min(120, Math.max(16, radius * 3.2))) })
    : s.markerShape === 'circle'
      ? new CircleStyle({ radius, fill: pointFill, stroke: pointStroke })
      : new RegularShape({
        points: s.markerShape === 'triangle' ? 3 : s.markerShape === 'star' ? 5 : 4,
        radius: s.markerShape === 'square' ? radius + 1.5 : radius + 2,
        radius2: s.markerShape === 'star' ? radius * 0.48 : s.markerShape === 'cross' ? radius * 0.32 : undefined,
        angle: s.markerShape === 'square' ? Math.PI / 4 : 0,
        fill: pointFill,
        stroke: pointStroke,
      });
  const styles: Style[] = [];
  if (selected) {
    styles.push(new Style({
      image: new CircleStyle({ radius: radius + 4, fill: new Fill({ color: 'rgba(255,255,255,0.95)' }), stroke: new Stroke({ color: '#0b6272', width: 2 }) }),
      stroke: new Stroke({ color: '#ffffff', width: strokeWidth + 5, lineJoin: 'round' as CanvasLineJoin, lineCap: 'round' as CanvasLineCap }),
      fill: new Fill({ color: 'rgba(255,255,255,0.05)' }),
    }));
  }
  styles.push(new Style({
    image: markerImage,
    stroke: new Stroke({
      color: selected ? '#083b46' : strokeColor, width: selected ? strokeWidth + 2 : strokeWidth,
      lineJoin: 'round' as CanvasLineJoin, lineCap: 'round' as CanvasLineCap, lineDash: selected ? undefined : lineDash,
    }),
    fill: hatchFillFor(s),
  }));
  return styles;
}

function StylePreview({ style, geometryKind, size = 24 }: { style?: LayerStyle; geometryKind?: GeometryKind; size?: number }) {
  const s = styleWithDefaults(style);
  const patternId = `hatch-${useId().replace(/:/g, '')}`;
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
    const hatchPath = s.hatchPattern === 'diagonal'
      ? <path d={`M0 0 L${tile} ${tile}`} stroke={s.hatchColor} strokeOpacity={s.hatchOpacity} strokeWidth={Math.max(1, tile * 0.14)} fill="none" />
      : s.hatchPattern === 'cross'
        ? <><path d={`M0 0 L${tile} ${tile}`} stroke={s.hatchColor} strokeOpacity={s.hatchOpacity} strokeWidth={Math.max(1, tile * 0.14)} fill="none" /><path d={`M0 ${tile} L${tile} 0`} stroke={s.hatchColor} strokeOpacity={s.hatchOpacity} strokeWidth={Math.max(1, tile * 0.14)} fill="none" /></>
        : s.hatchPattern === 'horizontal'
          ? <line x1={0} y1={tile / 2} x2={tile} y2={tile / 2} stroke={s.hatchColor} strokeOpacity={s.hatchOpacity} strokeWidth={Math.max(1, tile * 0.14)} />
          : s.hatchPattern === 'vertical'
            ? <line x1={tile / 2} y1={0} x2={tile / 2} y2={tile} stroke={s.hatchColor} strokeOpacity={s.hatchOpacity} strokeWidth={Math.max(1, tile * 0.14)} />
            : <circle cx={tile / 2} cy={tile / 2} r={Math.max(1, tile * 0.13)} fill={s.hatchColor} fillOpacity={s.hatchOpacity} />;
    return (
      <svg width={size} height={size} viewBox={`0 0 ${size} ${size}`} className="style-preview-svg" aria-hidden="true">
        {hatch ? <defs><pattern id={patternId} width={tile} height={tile} patternUnits="userSpaceOnUse">{hatchPath}</pattern></defs> : null}
        <rect x={4} y={4} width={size - 8} height={size - 8} rx={2} fill={withAlpha(s.fillColor, s.fillOpacity, '#0b6272')} />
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
  const fill = withAlpha(s.fillColor, Math.max(s.fillOpacity, 0.85), '#0b6272');
  const shape = s.markerShape ?? 'circle';
  const marker = shape === 'circle' ? (
    <circle cx={center} cy={center} r={r} fill={fill} stroke={stroke} strokeWidth={Math.min(sw, 3)} />
  ) : (
    <polygon
      points={shape === 'triangle' ? pointsFor(3, r * 1.18) : shape === 'square' ? pointsFor(4, r * 1.12, undefined, Math.PI / 4)
        : shape === 'diamond' ? pointsFor(4, r * 1.25) : shape === 'star' ? pointsFor(5, r * 1.3, r * 0.55) : pointsFor(4, r * 1.3, r * 0.38)}
      fill={fill} stroke={stroke} strokeWidth={Math.min(sw, 3)} strokeLinejoin="round"
    />
  );
  return (
    <svg width={size} height={size} viewBox={`0 0 ${size} ${size}`} className="style-preview-svg" aria-hidden="true">
      <circle cx={center} cy={center} r={r + 3} fill="rgba(248,252,252,.9)" />
      {marker}
    </svg>
  );
}

function ColorField({ label, value, onChange }: { label: string; value: string; onChange: (value: string) => void }) {
  const safe = /^#[0-9a-f]{6}$/i.test(value) ? value : '#0b6272';
  return (
    <div className="form-field">
      <label className="map-field-label">{label}</label>
      <div className="symbology-color-row">
        <input type="color" value={safe} onChange={(event) => onChange(event.target.value)} aria-label={label} />
        <span dir="ltr" className="soft-text">{value}</span>
      </div>
    </div>
  );
}

function attrText(value: any): React.ReactNode {
  if (value === null || value === undefined || value === '') return <span className="muted">—</span>;
  if (typeof value === 'boolean') return value ? 'بله' : 'خیر';
  if (typeof value === 'object') return <span dir="ltr">{JSON.stringify(value)}</span>;
  return String(value);
}

function formatAttr(field: SchemaField | undefined, value: any): React.ReactNode {
  if (value === null || value === undefined || value === '') return <span className="muted">—</span>;
  if (!field) return attrText(value);
  if (field.type === 'boolean') return value === true || value === 'true' ? 'بله' : 'خیر';
  if (field.type === 'enum') return <span>{field.enumValues?.find((e) => e.code === value)?.title ?? String(value)}</span>;
  if (field.type === 'date') {
    const jalali = typeof value === 'string' ? gregorianDateToJalali(value) : '';
    return <span>{jalali || String(value)}{jalali ? <> <span className="muted" dir="ltr">({String(value).slice(0, 10)})</span></> : null}</span>;
  }
  if (typeof value === 'number') return <span>{new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 6 }).format(value)}{field.unit ? ` ${field.unit}` : ''}</span>;
  return <span>{String(value)}{field.unit ? ` ${field.unit}` : ''}</span>;
}

function geometrySummary(geometry: GeoGeometry | null | undefined): string {
  if (!geometry) return '—';
  try {
    if (geometry.type === 'Point') {
      const [lon, lat] = geometry.coordinates as number[];
      return `نقطه · طول ${faNum(Number(lon).toFixed(5))} · عرض ${faNum(Number(lat).toFixed(5))}`;
    }
    if (geometry.type === 'LineString') return `خط با ${faNum((geometry.coordinates as any[]).length)} رأس`;
    if (geometry.type === 'Polygon') {
      const rings = geometry.coordinates as any[][];
      const holes = Math.max(0, rings.length - 1);
      return `چندضلعی با ${faNum(rings[0]?.length ?? 0)} رأس${holes > 0 ? ` و ${faNum(holes)} حفره` : ''}`;
    }
  } catch { /* malformed geometry is reported as unknown */ }
  return GEOMETRY_LABEL[geometry.type] ?? 'هندسه';
}

interface AttributeRow {
  key: string;
  id: string;
  businessCode: string;
  areaTitle: string;
  areaCode: string;
  typeTitle: string;
  layerTitle: string;
  state: string;
  revision: number;
  source: string;
  geometrySummary: string;
  attrs: Record<string, any>;
}

function buildAttributeRow(feature: GeoFeature, layerById: Map<string, LayerDef>, typeById: Map<string, EntityType>): AttributeRow {
  const p = feature.properties;
  const layer = layerById.get(p.layerId);
  const type = typeById.get(p.typeId);
  return {
    key: p.id, id: p.id, businessCode: p.businessCode,
    areaTitle: p.areaTitle ?? '—', areaCode: p.areaCode ?? '', typeTitle: type?.title ?? p.typeCode,
    layerTitle: layer?.title ?? p.layerCode, state: p.state || '—', revision: p.revision,
    source: p.isLocal ? 'محلی (نسخه خصوصی)' : 'منتشرشده (مرجع)', geometrySummary: geometrySummary(feature.geometry),
    attrs: p.attrs ?? {},
  };
}

function buildAttributeColumns(schema: EntitySchema | null | undefined, extraKeys: string[] = []): ColumnsType<AttributeRow> {
  const fields = schema?.fields ?? [];
  const columns: ColumnsType<AttributeRow> = [
    {
      title: 'کد شناسایی', dataIndex: 'businessCode', key: 'businessCode', fixed: 'right', width: 150,
      sorter: (a, b) => a.businessCode.localeCompare(b.businessCode, 'fa'),
      render: (value: string) => <strong dir="ltr">{value}</strong>,
    },
    {
      title: 'امور', dataIndex: 'areaTitle', key: 'areaTitle', width: 190,
      sorter: (a, b) => a.areaTitle.localeCompare(b.areaTitle, 'fa'),
      render: (_: unknown, row) => row.areaTitle === '—' ? '—' : `${row.areaTitle}${row.areaCode ? ` (${row.areaCode})` : ''}`,
    },
    { title: 'نوع عارضه', dataIndex: 'typeTitle', key: 'typeTitle', width: 150 },
    { title: 'لایه', dataIndex: 'layerTitle', key: 'layerTitle', width: 160 },
    { title: 'وضعیت', dataIndex: 'state', key: 'state', width: 90 },
    { title: 'بازنگری', dataIndex: 'revision', key: 'revision', width: 90, sorter: (a, b) => a.revision - b.revision, render: (value: number) => faNum(value) },
    { title: 'منبع تغییر', dataIndex: 'source', key: 'source', width: 160 },
    ...fields.map((field) => ({
      title: `${field.title}${field.unit ? ` (${field.unit})` : ''}`,
      key: `field-${field.key}`,
      width: field.type === 'string' ? 190 : 150,
      sorter: (a: AttributeRow, b: AttributeRow) => {
        const va = a.attrs?.[field.key]; const vb = b.attrs?.[field.key];
        if (typeof va === 'number' && typeof vb === 'number') return va - vb;
        return String(va ?? '').localeCompare(String(vb ?? ''), 'fa', { numeric: true });
      },
      render: (_: unknown, row: AttributeRow) => formatAttr(field, row.attrs?.[field.key]),
    })),
    ...extraKeys.map((key) => ({
      title: key, key: `extra-${key}`, width: 160,
      render: (_: unknown, row: AttributeRow) => attrText(row.attrs?.[key]),
    })),
    { title: 'هندسه', dataIndex: 'geometrySummary', key: 'geometrySummary', width: 220 },
  ];
  return columns;
}

function branchStateLabel(state: string | undefined): string {
  switch ((state ?? '').toLowerCase()) {
    case 'open': return 'باز';
    case 'posted': return 'ثبت‌شده';
    case 'abandoned': return 'رها شده';
    default: return state || '—';
  }
}

function prettyJson(value: any): string {
  if (value === null || value === undefined) return '—';
  if (typeof value === 'string') return value;
  try { return JSON.stringify(value, null, 2); } catch { return String(value); }
}

// ---------------------------------------------------------------------------
// Feature create / edit form (dynamic schema fields + zod validation)
// ---------------------------------------------------------------------------

function finiteNumber(value: unknown): number | null {
  return typeof value === 'number' && Number.isFinite(value) ? value : null;
}

/** Field bounds: the contract uses min/max, the current backend catalog serialises minValue/maxValue. */
function fieldMin(field: SchemaField): number | null {
  return finiteNumber(field.min) ?? finiteNumber(field.minValue);
}

function fieldMax(field: SchemaField): number | null {
  return finiteNumber(field.max) ?? finiteNumber(field.maxValue);
}

function normalizeRaw(field: SchemaField, raw: any): any {
  if (field.type === 'boolean') return raw === undefined || raw === null ? false : !!raw;
  if (field.type === 'integer' || field.type === 'decimal') {
    if (raw === undefined || raw === null || raw === '') return undefined;
    return typeof raw === 'number' ? raw : Number(raw);
  }
  return raw === undefined || raw === null ? '' : String(raw);
}

function fieldValidator(field: SchemaField, raw: any): string | null {
  const value = normalizeRaw(field, raw);
  if (!field.required && (value === undefined || value === '')) return null;
  if (field.type === 'boolean') return typeof value === 'boolean' ? null : `${field.title} را مشخص کنید`;
  if (field.type === 'integer' || field.type === 'decimal') {
    if (typeof value !== 'number' || Number.isNaN(value)) return `${field.title} باید عدد باشد`;
    let schema = z.number({ error: `${field.title} باید عدد باشد` });
    if (field.type === 'integer') schema = schema.int(`${field.title} باید عدد صحیح باشد`);
    const min = fieldMin(field); const max = fieldMax(field);
    if (min !== null) schema = schema.min(min, `${field.title} نباید کمتر از ${faNum(min)} باشد`);
    if (max !== null) schema = schema.max(max, `${field.title} نباید بیشتر از ${faNum(max)} باشد`);
    const result = schema.safeParse(value);
    return result.success ? null : (result.error.issues[0]?.message ?? `${field.title} معتبر نیست`);
  }
  let text = z.string({ error: `${field.title} الزامی است` }).trim().min(field.required ? 1 : 0, `${field.title} الزامی است`);
  if (field.type === 'enum' && field.enumValues && field.enumValues.length > 0) {
    const codes = field.enumValues.map((e) => e.code);
    text = text.refine((v) => v === '' || codes.includes(v), `${field.title} باید یکی از مقادیر مجاز باشد`);
  }
  const result = text.safeParse(value);
  return result.success ? null : (result.error.issues[0]?.message ?? `${field.title} معتبر نیست`);
}

function DateInput({ value, onChange, label }: { value?: string; onChange?: (value: string) => void; label?: string }) {
  return (
    <div>
      <Input type="date" dir="ltr" value={value ?? ''} onChange={(e) => onChange?.(e.target.value)} aria-label={label} />
      {value ? <div className="soft-text" style={{ marginTop: 3 }}>شمسی: {gregorianDateToJalali(value)}</div> : null}
    </div>
  );
}

/**
 * Renders one schema field. Form.Item injects `value` + `onChange` (or `checked` for switches) into this
 * component, so it must forward those props to the real AntD control.
 */
function FieldControl({ field, value, onChange, checked }: {
  field: SchemaField;
  value?: any;
  checked?: boolean;
  onChange?: (...args: any[]) => void;
}) {
  const label = `${field.title}${field.unit ? ` (${field.unit})` : ''}`;
  switch (field.type) {
    case 'integer':
    case 'decimal': {
      const min = fieldMin(field); const max = fieldMax(field);
      return (
        <InputNumber
          style={{ width: '100%' }} dir="ltr" aria-label={label} value={value ?? null} onChange={onChange}
          step={field.type === 'integer' ? 1 : 'any'} precision={field.type === 'integer' ? 0 : undefined}
          min={min ?? undefined} max={max ?? undefined}
          placeholder={min != null || max != null ? `بازه مجاز: ${min ?? '…'} تا ${max ?? '…'}` : undefined}
        />
      );
    }
    case 'boolean':
      return <Switch checkedChildren="بله" unCheckedChildren="خیر" aria-label={label} checked={!!checked} onChange={onChange} />;
    case 'enum':
      return <Select aria-label={label} placeholder="انتخاب کنید" value={value} onChange={onChange} options={(field.enumValues ?? []).map((v) => ({ value: v.code, label: v.title || v.code }))} notFoundContent="مقدار مجازی تعریف نشده است" />;
    case 'date':
      return <DateInput label={label} value={value} onChange={onChange} />;
    case 'reference':
      return <Input dir="ltr" aria-label={label} placeholder="شناسه ارجاع" autoComplete="off" value={value ?? ''} onChange={onChange} />;
    default:
      return <Input aria-label={label} maxLength={500} autoComplete="off" value={value ?? ''} onChange={onChange} placeholder={field.required ? undefined : 'اختیاری'} />;
  }
}

function FeatureFormModal(props: {
  open: boolean;
  title: string;
  okText: string;
  schema: EntitySchema;
  initialBusinessCode?: string;
  initialAttrs?: Record<string, any>;
  templates?: FeatureTemplate[];
  areas?: AreaInfo[];
  initialAreaId?: string;
  codeLabel?: string;
  codePlaceholder?: string;
  busy?: boolean;
  onCancel: () => void;
  onSubmit: (values: { businessCode: string; attrs: Record<string, any>; templateId?: string; areaId?: string }) => void;
}) {
  const [form] = Form.useForm();
  const fields = props.schema.fields ?? [];
  const [templateId, setTemplateId] = useState<string | undefined>(undefined);

  const applyTemplate = (value?: string) => {
    setTemplateId(value);
    const selected = props.templates?.find((t) => t.id === value);
    const businessCode = form.getFieldValue('businessCode');
    const areaId = form.getFieldValue('areaId');
    form.resetFields();
    form.setFieldsValue({ businessCode, areaId, attrs: { ...(selected?.defaults ?? {}) } });
  };

  const initialValues = useMemo(() => {
    const attrs: Record<string, any> = {};
    for (const field of fields) {
      const value = props.initialAttrs?.[field.key];
      if (field.type === 'boolean') attrs[field.key] = value === true || value === 'true';
      else if (value === undefined || value === null) attrs[field.key] = undefined;
      else if (field.type === 'date') attrs[field.key] = String(value).slice(0, 10);
      else attrs[field.key] = value;
    }
    return { businessCode: props.initialBusinessCode ?? '', areaId: props.initialAreaId ?? props.areas?.[0]?.id, attrs };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [props.schema.id, props.initialAreaId, props.areas]);

  const initialAttrsRef = useRef(props.initialAttrs ?? {});
  initialAttrsRef.current = props.initialAttrs ?? {};

  const submit = (values: any) => {
    // Keep attributes the schema does not know about (forward compatibility with server-side fields).
    const attrs: Record<string, any> = { ...initialAttrsRef.current };
    for (const field of fields) {
      const raw = values.attrs?.[field.key];
      if (field.type === 'boolean') { attrs[field.key] = !!raw; continue; }
      if (raw === undefined || raw === null || raw === '') { delete attrs[field.key]; continue; }
      attrs[field.key] = typeof raw === 'string' ? raw.trim() : raw;
    }
    props.onSubmit({ businessCode: String(values.businessCode ?? '').trim(), attrs, templateId, areaId: values.areaId });
  };
  const selectedTemplate = props.templates?.find((t) => t.id === templateId);

  return (
    <Modal
      open={props.open} title={props.title} okText={props.okText} cancelText="انصراف" confirmLoading={props.busy}
      onOk={() => form.submit()} onCancel={props.onCancel} width={640} destroyOnHidden maskClosable={!props.busy}
    >
      <Form form={form} layout="vertical" requiredMark={false} initialValues={initialValues} onFinish={submit} autoComplete="off">
        {props.areas ? (
          <Form.Item
            name="areaId" label={<span>امور (محدوده سازمانی) <span className="req-star">*</span></span>}
            rules={[{ required: true, message: 'انتخاب امور اجباری است' }]}
          >
            <Select
              aria-label="انتخاب امور" showSearch optionFilterProp="label" placeholder="امور را انتخاب کنید"
              options={props.areas.map((area) => ({ value: area.id, label: `${area.title} (${area.code})` }))}
            />
          </Form.Item>
        ) : null}
        {props.templates && props.templates.length > 0 ? (
          <>
            <Form.Item label="قالب درج (اختیاری)">
              <Select
                allowClear showSearch optionFilterProp="label" value={templateId} onChange={applyTemplate}
                placeholder="بدون قالب — مقادیر را دستی وارد کنید"
                options={props.templates.map((t) => ({ value: t.id, label: `${t.name}${t.composite?.components?.length ? ` — ${faNum(t.composite.components.length)} تجهیز همراه` : ''}` }))}
                aria-label="انتخاب قالب درج"
              />
            </Form.Item>
            {selectedTemplate?.composite?.components?.length ? (
              <Alert
                type="info" showIcon style={{ marginBottom: 12 }}
                title={`این قالب ترکیبی است؛ همراه با عارضه اصلی ${faNum(selectedTemplate.composite.components.length)} تجهیز دیگر نیز با همان چیدمان ذخیره می‌شود`}
                description={`تجهیزات همراه: ${selectedTemplate.composite.components.map((component, index) => `${component.typeTitle ?? component.typeCode ?? 'تجهیز'} ${faNum(index + 1)}`).join('، ')}`}
              />
            ) : null}
          </>
        ) : null}
        <Form.Item
          name="businessCode" label={<span>{props.codeLabel ?? 'کد شناسایی عارضه'} <span className="req-star">*</span></span>}
          rules={[{ required: true, whitespace: true, message: 'کد شناسایی عارضه را وارد کنید' }, { max: 100, message: 'کد شناسایی حداکثر ۱۰۰ نویسه است' }]}
        >
          <Input dir="ltr" maxLength={100} placeholder={props.codePlaceholder ?? 'مثلاً EQ-1001'} />
        </Form.Item>
        {fields.length === 0 ? (
          <Alert type="info" showIcon title="این نوع عارضه فیلد اختصاصی ندارد؛ فقط کد شناسایی و هندسه ثبت می‌شود." style={{ marginBottom: 8 }} />
        ) : null}
        <div className="two-col">
          {fields.map((field) => (
            <Form.Item
              key={field.key} name={['attrs', field.key]} valuePropName={field.type === 'boolean' ? 'checked' : 'value'}
              label={<span>{field.title}{field.unit ? ` (${field.unit})` : ''}{field.required ? <span className="req-star"> *</span> : null}</span>}
              rules={[{ validator: async (_rule, value) => { const error = fieldValidator(field, value); if (error) throw new Error(error); } }]}
            >
              <FieldControl field={field} />
            </Form.Item>
          ))}
        </div>
      </Form>
    </Modal>
  );
}

// ---------------------------------------------------------------------------
// Map page
// ---------------------------------------------------------------------------

type LayerRenderInfo = { style: LayerStyle; visible: boolean; minZoom: number; maxZoom: number };
type VersionPlan = { branchId: string; branchName: string; planId: string | null; targetRevision: number };
type PostResult = { revision?: number; affectedLayers: string[]; message: string };

function regionAreaLabel(area: number): string {
  if (area >= 1_000_000) return `مساحت محدوده: ${faNum(Math.round(area / 10_000) / 100)} کیلومترمربع`;
  if (area >= 10_000) return `مساحت محدوده: ${faNum(Math.round(area / 100) / 100)} هکتار`;
  return `مساحت محدوده: ${faNum(Math.round(area))} مترمربع`;
}

export default function MapPage() {
  const queryClient = useQueryClient();
  const [searchParams] = useSearchParams();

  const meQuery = useQuery({ queryKey: ['me'], queryFn: () => api<Me>('/api/v1/me') });
  const permissions = meQuery.data?.permissions ?? {};
  const canView = !!permissions[PERM.MAP_VIEW];
  const canCreate = !!permissions[PERM.EQUIPMENT_CREATE];
  const canUpdate = !!permissions[PERM.EQUIPMENT_UPDATE];
  const canDelete = !!permissions[PERM.EQUIPMENT_DELETE];
  const canEditPrivate = !!permissions[PERM.VERSION_EDIT_PRIVATE];
  const canReconcile = !!permissions[PERM.VERSION_RECONCILE];
  const canPost = !!permissions[PERM.VERSION_POST];
  const canProfiles = !!permissions[PERM.MAP_PROFILES];
  const canPrint = !!permissions[PERM.MAP_PRINT];
  const canUseTemplates = !!permissions[PERM.TEMPLATES_EXECUTE];
  const canManageLayers = !!permissions[PERM.ADMIN_LAYERS];
  const canEdit = canEditPrivate && (canCreate || canUpdate || canDelete);

  // ---- UI state -----------------------------------------------------------
  const [sidebarTab, setSidebarTab] = useState<'layers' | 'branches'>('layers');
  const [branchId, setBranchId] = useState<string | null>(null);
  const [basemapId, setBasemapId] = useState<string | null>(null);
  const [layerVisible, setLayerVisible] = useState<Record<string, boolean>>({});
  const [areaVisible, setAreaVisible] = useState<Record<string, boolean>>({});
  const [targetLayerId, setTargetLayerId] = useState<string | null>(null);
  const [selectedFeatureId, setSelectedFeatureId] = useState<string | null>(null);
  const [drawMode, setDrawMode] = useState<GeometryKind | null>(null);
  const [pendingCreate, setPendingCreate] = useState<{ layerId: string; geometry: GeoGeometry } | null>(null);
  const [editGeomMode, setEditGeomMode] = useState(false);
  const [attrEditor, setAttrEditor] = useState<GeoFeature | null>(null);
  const [mutationBusy, setMutationBusy] = useState(false);
  const [measureKind, setMeasureKind] = useState<'LineString' | 'Polygon' | null>(null);
  const [measureResult, setMeasureResult] = useState<string | null>(null);
  const [snapEnabled, setSnapEnabled] = useState(true);
  const [bulkMode, setBulkMode] = useState(false);
  const [bulkGeometries, setBulkGeometries] = useState<GeoGeometry[]>([]);
  const [bulkModalOpen, setBulkModalOpen] = useState(false);
  const [toolbarPanel, setToolbarPanel] = useState<'measure' | 'export' | null>(null);
  const [exportFormat, setExportFormat] = useState<ExportFormat>('geojson');
  const [networkExporting, setNetworkExporting] = useState(false);
  const [regionDrawMode, setRegionDrawMode] = useState(false);
  const [regionGeometry, setRegionGeometry] = useState<GeoGeometry | null>(null);
  const [regionAreaM2, setRegionAreaM2] = useState<number | null>(null);
  const [regionPreview, setRegionPreview] = useState<PolygonExportPreview | null>(null);
  const [regionPreviewLoading, setRegionPreviewLoading] = useState(false);
  const [regionPreviewError, setRegionPreviewError] = useState<string | null>(null);
  const [regionModalOpen, setRegionModalOpen] = useState(false);
  const [regionExporting, setRegionExporting] = useState(false);
  const [basemapPanelOpen, setBasemapPanelOpen] = useState(false);
  const [basemapError, setBasemapError] = useState(false);
  const [basemapLoaded, setBasemapLoaded] = useState(false);
  const [basemapNotice, setBasemapNotice] = useState<string | null>(null);
  const [basemapRetryTick, setBasemapRetryTick] = useState(0);
  const [basemapViewState, setBasemapViewState] = useState({ outsideExtent: false, outsideLevel: false });
  const [printLoading, setPrintLoading] = useState(false);
  const [printConfirm, setPrintConfirm] = useState<{ message: string; code: string } | null>(null);
  const [printPlan, setPrintPlan] = useState<BasemapPrintPlan | null>(null);
  const [layerTableOpen, setLayerTableOpen] = useState(false);
  const [layerTableId, setLayerTableId] = useState<string | null>(null);
  const [layerTableSearch, setLayerTableSearch] = useState('');
  const [layerTableHeight, setLayerTableHeight] = useState(() => {
    try { const value = Number(localStorage.getItem('webgis.layerTable.height')); return Number.isFinite(value) && value >= 170 ? value : 420; } catch { return 420; }
  });
  const [infoMode, setInfoMode] = useState(false);
  const [infoFeatureId, setInfoFeatureId] = useState<string | null>(null);
  const [styleEditorId, setStyleEditorId] = useState<string | null>(null);
  const [styleDraft, setStyleDraft] = useState<Required<LayerStyle>>(styleWithDefaults());
  const [styleSaving, setStyleSaving] = useState(false);
  const [collapsedGroups, setCollapsedGroups] = useState<Record<string, boolean>>({});
  const [mapSidebarOpen, setMapSidebarOpen] = useState(() => {
    try { return localStorage.getItem('webgis.map.sidebar.open') !== '0'; } catch { return true; }
  });

  const [newBranchOpen, setNewBranchOpen] = useState(false);
  const [branchBusy, setBranchBusy] = useState(false);
  const [deletingBranchId, setDeletingBranchId] = useState<string | null>(null);
  const [newBranchForm] = Form.useForm();
  const [captureOpen, setCaptureOpen] = useState(false);
  const [captureBusy, setCaptureBusy] = useState(false);
  const [captureForm] = Form.useForm();

  const [versionOpen, setVersionOpen] = useState(false);
  const [versionBusy, setVersionBusy] = useState<'reconcile' | 'resolve' | 'post' | null>(null);
  const [versionError, setVersionError] = useState<string | null>(null);
  const [reconcile, setReconcile] = useState<ReconcileResult | null>(null);
  const [plan, setPlan] = useState<VersionPlan | null>(null);
  const [resolutions, setResolutions] = useState<Record<string, 'local' | 'remote'>>({});
  const [postResult, setPostResult] = useState<PostResult | null>(null);
  const [postedBranchName, setPostedBranchName] = useState('');

  const [saveProfileOpen, setSaveProfileOpen] = useState(false);
  const [saveProfileId, setSaveProfileId] = useState<string | undefined>();
  const [savingProfile, setSavingProfile] = useState(false);

  // ---- Server data --------------------------------------------------------
  const catalogQuery = useQuery({ queryKey: ['catalog'], queryFn: () => api<Catalog>('/api/v1/catalog'), enabled: canView });
  const basemapsQuery = useQuery({ queryKey: ['basemaps'], queryFn: () => api<BasemapCatalogResponse>('/api/webgis/v1/basemaps'), enabled: canView });
  const featuresQuery = useQuery({
    queryKey: ['features', branchId ?? 'default'],
    queryFn: () => api<FeatureCollection>(`/api/v1/features${buildQuery({ branchId: branchId ?? undefined, bbox: WORLD_BBOX })}`),
    enabled: canView,
  });
  const branchesQuery = useQuery({
    queryKey: ['branches'], queryFn: () => api<{ items: Branch[] }>('/api/v1/versions/branches'),
    enabled: canView && canEditPrivate,
  });
  const profilesQuery = useQuery({
    queryKey: ['profiles'], queryFn: () => api<{ items: MapProfile[] }>('/api/v1/profiles'),
    enabled: canView && canProfiles,
  });
  const templatesQuery = useQuery({
    queryKey: ['templates'], queryFn: () => api<{ items: FeatureTemplate[] }>('/api/v1/templates'),
    enabled: canView && canCreate && canEditPrivate && canUseTemplates,
  });
  const areasQuery = useQuery({
    queryKey: ['areas'], queryFn: () => api<{ items: AreaInfo[] }>('/api/v1/areas'),
    enabled: canView,
  });

  const catalog = catalogQuery.data;
  const features = useMemo(() => featuresQuery.data?.features ?? [], [featuresQuery.data]);
  const areas = useMemo(() => areasQuery.data?.items ?? [], [areasQuery.data]);
  const layerGroups = useMemo(
    () => [...(catalog?.layerGroups ?? [])].sort((a, b) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0) || a.title.localeCompare(b.title, 'fa')),
    [catalog],
  );
  const visibleFeatures = useMemo(
    () => features.filter((feature) => !feature.properties.areaId || areaVisible[feature.properties.areaId] !== false),
    [features, areaVisible],
  );
  const layers = useMemo(() => [...(catalog?.layers ?? [])].sort((a, b) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0)), [catalog]);
  const layerById = useMemo(() => new Map(layers.map((l) => [l.id, l])), [layers]);
  const typeById = useMemo(() => new Map((catalog?.entityTypes ?? []).map((t) => [t.id, t])), [catalog]);
  const basemaps = useMemo(
    () => [...(basemapsQuery.data?.items ?? [])].sort((a, b) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0) || a.id.localeCompare(b.id)),
    [basemapsQuery.data],
  );
  const branches = useMemo(
    () => (branchesQuery.data?.items ?? []).filter((b) => (b.state ?? 'Open').toLowerCase() === 'open'),
    [branchesQuery.data],
  );
  const activeBranch = branchId ? branches.find((b) => b.id === branchId) ?? null : null;
  const effectiveBranchId = activeBranch?.id ?? null;
  const selectedBasemap = basemaps.find((b) => b.id === basemapId) ?? null;
  const selectedFeature = visibleFeatures.find((f) => f.id === selectedFeatureId) ?? null;
  const infoFeature = infoFeatureId ? visibleFeatures.find((f) => f.id === infoFeatureId) ?? null : null;
  const selectedLayer = selectedFeature ? layerById.get(selectedFeature.properties.layerId) : undefined;
  const selectedType = selectedFeature ? typeById.get(selectedFeature.properties.typeId) : undefined;
  const targetLayer = targetLayerId ? layerById.get(targetLayerId) ?? null : null;
  const canCreateNow = canCreate && canEditPrivate && !!activeBranch && !!targetLayer && (areasQuery.data?.items?.length ?? 0) > 0 && GEOMETRY_KINDS.includes(targetLayer.geometryKind);
  const canUpdateNow = canUpdate && canEditPrivate && !!activeBranch;
  const canDeleteNow = canDelete && canEditPrivate && !!activeBranch;
  const ownProfiles = useMemo(
    () => (profilesQuery.data?.items ?? []).filter((p) => p.isOwner && !p.isSystem),
    [profilesQuery.data],
  );
  const templates = useMemo(() => templatesQuery.data?.items ?? [], [templatesQuery.data]);
  const targetTemplates = useMemo(() => templates.filter((t) => t.typeId === targetLayer?.typeId), [templates, targetLayer]);
  const captureFeatureOptions = useMemo(
    () => features.map((feature) => ({
      value: feature.id,
      label: `${feature.properties.businessCode} · ${typeById.get(feature.properties.typeId)?.title ?? feature.properties.typeCode}${feature.properties.isLocal ? ' · محلی' : ''}`,
    })).sort((a, b) => a.label.localeCompare(b.label, 'fa')),
    [features, typeById],
  );
  const tableLayer = layerTableId ? layerById.get(layerTableId) ?? null : null;
  const tableType = tableLayer ? typeById.get(tableLayer.typeId) : undefined;
  const styleEditorLayer = styleEditorId ? layerById.get(styleEditorId) ?? null : null;
  const tableRows = useMemo(
    () => layerTableId ? visibleFeatures.filter((f) => f.properties.layerId === layerTableId).map((f) => buildAttributeRow(f, layerById, typeById)) : [],
    [visibleFeatures, layerTableId, layerById, typeById],
  );
  const tableExtraKeys = useMemo(() => {
    const known = new Set((tableType?.schema?.fields ?? []).map((f) => f.key));
    const keys = new Set<string>();
    for (const row of tableRows) for (const key of Object.keys(row.attrs)) if (!known.has(key)) keys.add(key);
    return [...keys];
  }, [tableRows, tableType]);
  const tableColumns = useMemo(() => buildAttributeColumns(tableType?.schema, tableExtraKeys), [tableType, tableExtraKeys]);
  const filteredTableRows = useMemo(() => {
    const q = layerTableSearch.trim().toLowerCase();
    if (!q) return tableRows;
    return tableRows.filter((row) => `${row.businessCode} ${row.areaTitle} ${row.areaCode} ${row.typeTitle} ${row.layerTitle} ${row.state} ${JSON.stringify(row.attrs)}`.toLowerCase().includes(q));
  }, [tableRows, layerTableSearch]);

  // ---- OpenLayers object refs (never trigger renders) ---------------------
  const mapElRef = useRef<HTMLDivElement | null>(null);
  const mapMainRef = useRef<HTMLElement | null>(null);
  const mapRef = useRef<OlMap | null>(null);
  const vectorSourceRef = useRef<VectorSource | null>(null);
  const vectorLayerRef = useRef<VectorLayer | null>(null);
  const measureSourceRef = useRef<VectorSource | null>(null);
  const regionSourceRef = useRef<VectorSource | null>(null);
  const draftSourceRef = useRef<VectorSource | null>(null);
  const basemapGroupRef = useRef<LayerGroup | null>(null);
  const basemapHandleRef = useRef<BasemapTileHandle | null>(null);
  const basemapGenerationRef = useRef(0);
  const basemapConflictHandledRef = useRef<Set<string>>(new Set());
  const dblClickRef = useRef<DoubleClickZoom | null>(null);
  const featureMapRef = useRef<Map<string, Feature<Geometry>>>(new Map());
  const tooltipRef = useRef<HTMLDivElement | null>(null);
  const dockResizeRef = useRef<{ startY: number; startHeight: number } | null>(null);
  const layersRef = useRef<Map<string, LayerRenderInfo>>(new Map());
  const selectionRef = useRef<string | null>(null);
  const uiRef = useRef({ allowSelect: true });
  const infoModeRef = useRef(false);
  const appliedProfileRef = useRef<string | null>(null);
  const initialFitDoneRef = useRef(false);
  const regionPreviewTokenRef = useRef(0);

  // Latest-value refs read by OL handlers / the style function (which are created once).
  layersRef.current = new Map(layers.map((l) => [l.id, {
    style: l.style ?? {}, visible: layerVisible[l.id] !== false, minZoom: l.minZoom ?? 0, maxZoom: l.maxZoom ?? 24,
  }]));
  selectionRef.current = selectedFeatureId;
  infoModeRef.current = infoMode;
  uiRef.current.allowSelect = !drawMode && !editGeomMode && !measureKind && !bulkMode && !regionDrawMode;

  const styleFunction = (feature: FeatureLike, resolution: number): Style[] | undefined => {
    const layerId = feature.get('layerId') as string | undefined;
    const info = layerId ? layersRef.current.get(layerId) : undefined;
    if (!info || !info.visible) return undefined;
    const zoom = mapRef.current?.getView().getZoomForResolution(resolution);
    if (zoom != null && info.maxZoom > 0 && (zoom < info.minZoom || zoom > info.maxZoom)) return undefined;
    return buildStyles(info.style, selectionRef.current != null && String(feature.getId()) === selectionRef.current);
  };
  const styleFunctionRef = useRef(styleFunction);
  styleFunctionRef.current = styleFunction;

  /** Fits the view to every currently loaded feature; returns false when there is nothing to fit. */
  function fitAllFeatures(duration = 0): boolean {
    const map = mapRef.current;
    if (!map) return false;
    let combined: number[] | null = null;
    for (const f of featureMapRef.current.values()) {
      const geom = f.getGeometry();
      if (!geom) continue;
      combined = combined ? extendExtent(combined, geom.getExtent()) : geom.getExtent().slice();
    }
    if (!combined) return false;
    map.getView().fit(combined, { padding: [60, 60, 60, 60], maxZoom: 16, duration });
    return true;
  }

  // ---- Map initialisation (once) ------------------------------------------
  useEffect(() => {
    const el = mapElRef.current;
    if (!el) return;
    const source = new VectorSource();
    const vectorLayer = new VectorLayer({ source, style: (feature, resolution) => styleFunctionRef.current(feature, resolution), zIndex: 10 });
    const measureSource = new VectorSource();
    const measureLayer = new VectorLayer({
      source: measureSource, zIndex: 20,
      style: new Style({
        stroke: new Stroke({ color: '#d97706', width: 2.5, lineDash: [7, 5] }),
        fill: new Fill({ color: 'rgba(217, 119, 6, .12)' }),
        image: new CircleStyle({ radius: 5, fill: new Fill({ color: '#d97706' }), stroke: new Stroke({ color: '#fff', width: 1.5 }) }),
      }),
    });
    const regionSource = new VectorSource();
    const regionLayer = new VectorLayer({
      source: regionSource, zIndex: 25,
      style: new Style({
        stroke: new Stroke({ color: '#0e7490', width: 3, lineDash: [9, 5] }),
        fill: new Fill({ color: 'rgba(14, 116, 144, .14)' }),
        image: new CircleStyle({ radius: 6, fill: new Fill({ color: '#0e7490' }), stroke: new Stroke({ color: '#fff', width: 1.5 }) }),
      }),
    });
    const draftSource = new VectorSource();
    const draftLayer = new VectorLayer({
      source: draftSource, zIndex: 15,
      style: new Style({
        stroke: new Stroke({ color: '#7c3aed', width: 3 }),
        fill: new Fill({ color: 'rgba(124, 58, 237, .16)' }),
        image: new CircleStyle({ radius: 7, fill: new Fill({ color: '#7c3aed' }), stroke: new Stroke({ color: '#fff', width: 2 }) }),
      }),
    });
    const view = new View({ center: fromLonLat(DEFAULT_CENTER), zoom: DEFAULT_ZOOM, minZoom: MIN_ZOOM, maxZoom: MAX_ZOOM });
    const basemapGroup = new LayerGroup({ layers: [], zIndex: 0 });
    const map = new OlMap({
      target: el,
      layers: [basemapGroup, vectorLayer, draftLayer, measureLayer, regionLayer],
      view,
      controls: defaultControls({ attribution: false, zoom: false, rotate: false }).extend([
        new ScaleLine({ units: 'metric', bar: false, minWidth: 90, text: true }),
      ]),
      interactions: defaultInteractions({ altShiftDragRotate: false, pinchRotate: false }),
    });
    const dblClick = map.getInteractions().getArray().find((i) => i instanceof DoubleClickZoom) as DoubleClickZoom | undefined;
    dblClickRef.current = dblClick ?? null;
    mapRef.current = map;
    vectorSourceRef.current = source;
    vectorLayerRef.current = vectorLayer;
    measureSourceRef.current = measureSource;
    regionSourceRef.current = regionSource;
    draftSourceRef.current = draftSource;
    basemapGroupRef.current = basemapGroup;
    basemapGenerationRef.current++;

    map.on('singleclick', (evt) => {
      if (!uiRef.current.allowSelect) return;
      const hit = map.forEachFeatureAtPixel(evt.pixel, (f) => f as Feature<Geometry>, {
        hitTolerance: 6, layerFilter: (layer) => layer === vectorLayerRef.current,
      });
      const hitId = hit ? String(hit.getId()) : null;
      setSelectedFeatureId(hitId);
      if (hitId && infoModeRef.current) setInfoFeatureId(hitId);
    });

    map.on('pointermove', (evt) => {
      const tip = tooltipRef.current;
      if (!tip) return;
      if (evt.dragging) { tip.style.display = 'none'; return; }
      const hit = map.forEachFeatureAtPixel(evt.pixel, (f) => f as Feature<Geometry>, {
        hitTolerance: 4, layerFilter: (layer) => layer === vectorLayerRef.current,
      });
      const code = hit?.get('businessCode') as string | undefined;
      if (hit && code) {
        tip.textContent = code;
        tip.style.display = 'block';
        tip.style.left = `${evt.pixel[0]}px`;
        tip.style.top = `${evt.pixel[1]}px`;
      } else {
        tip.style.display = 'none';
      }
    });

    const hideTooltip = () => { if (tooltipRef.current) tooltipRef.current.style.display = 'none'; };
    el.addEventListener('pointerleave', hideTooltip);

    return () => {
      el.removeEventListener('pointerleave', hideTooltip);
      map.setTarget(undefined);
      mapRef.current = null;
      vectorSourceRef.current = null;
      vectorLayerRef.current = null;
      measureSourceRef.current = null;
      regionSourceRef.current = null;
      draftSourceRef.current = null;
      basemapGenerationRef.current++;
      basemapHandleRef.current?.dispose();
      basemapHandleRef.current = null;
      basemapGroup.getLayers().clear();
      basemapGroupRef.current = null;
      basemapConflictHandledRef.current.clear();
      dblClickRef.current = null;
      featureMapRef.current = new Map();
      // A fresh map instance (e.g. React StrictMode remount in dev) must get its initial profile/fit again.
      appliedProfileRef.current = null;
      initialFitDoneRef.current = false;
    };
  }, []);

  // Re-style features when visibility, selection or the catalog changes.
  useEffect(() => {
    vectorLayerRef.current?.changed();
  }, [layerVisible, selectedFeatureId, catalog]);

  // Default visibility / target layer once the catalog arrives.
  useEffect(() => {
    if (!catalog) return;
    setLayerVisible((prev) => {
      let changed = false;
      const next = { ...prev };
      for (const l of catalog.layers) if (!(l.id in next)) { next[l.id] = l.isVisible !== false; changed = true; }
      return changed ? next : prev;
    });
    setTargetLayerId((prev) => {
      if (prev && catalog.layers.some((l) => l.id === prev)) return prev;
      const sorted = [...catalog.layers].sort((a, b) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0));
      return (sorted.find((l) => l.isVisible !== false) ?? sorted[0])?.id ?? null;
    });
  }, [catalog]);

  // Basemap catalog refresh/disable: never keep a stale basemap id or cached image.
  useEffect(() => {
    if (!basemapsQuery.isSuccess) return;
    if (basemapId && !basemaps.some((item) => item.id === basemapId)) {
      setBasemapId(null);
      setBasemapNotice('نقشه پایه انتخاب‌شده غیرفعال شده یا دیگر در دسترس نیست؛ نمایش بدون پس‌زمینه ادامه می‌یابد.');
    }
  }, [basemapsQuery.isSuccess, basemaps, basemapId]);

  // Basemap is the only thing replaced inside the fixed LayerGroup below operational layers.
  // Map, View, interactions, sketch, selection, undo and all operational layers stay intact.
  useEffect(() => {
    const map = mapRef.current;
    const group = basemapGroupRef.current;
    if (!map || !group) return;
    const generation = ++basemapGenerationRef.current;
    basemapHandleRef.current?.dispose();
    basemapHandleRef.current = null;
    group.getLayers().clear();
    setBasemapError(false);
    setBasemapLoaded(false);
    if (!selectedBasemap) return;
    const refreshKeys = basemapConflictHandledRef.current;
    const refreshOnce = () => {
      const key = `${selectedBasemap.id}:${selectedBasemap.revision}`;
      if (refreshKeys.has(key)) return;
      refreshKeys.add(key);
      void queryClient.invalidateQueries({ queryKey: ['basemaps'], exact: true });
    };
    const { layer, handle } = createBasemapTileLayer(selectedBasemap, {
      isCurrent: () => basemapGenerationRef.current === generation,
      onTileError: () => { if (basemapGenerationRef.current === generation) setBasemapError(true); },
      onConflict: refreshOnce,
      onForbidden: refreshOnce,
      onUnauthorized: () => { window.location.replace('/login?reason=session-ended'); },
      onTileLoad: () => { if (basemapGenerationRef.current === generation) setBasemapLoaded(true); },
    });
    basemapHandleRef.current = handle;
    group.getLayers().push(layer);
    return () => {
      handle.dispose();
      if (basemapHandleRef.current === handle) basemapHandleRef.current = null;
      group.getLayers().clear();
    };
  }, [selectedBasemap, basemapRetryTick, queryClient]);

  // Track whether the current view is outside the selected basemap's extent or level range.
  // Nothing here changes the view or zoom automatically.
  useEffect(() => {
    const map = mapRef.current;
    if (!map) return;
    const update = () => {
      if (!selectedBasemap) { setBasemapViewState({ outsideExtent: false, outsideLevel: false }); return; }
      const size = map.getSize();
      const view = map.getView();
      const viewExtent = size ? view.calculateExtent(size) : [0, 0, 0, 0];
      const outsideExtent = isViewOutsideBasemap(selectedBasemap, viewExtent);
      const resolution = view.getResolution();
      const range = basemapZoomRange(selectedBasemap);
      const outsideLevel = !range ? true : isResolutionOutsideBasemap(selectedBasemap, resolution);
      setBasemapViewState((prev) => prev.outsideExtent === outsideExtent && prev.outsideLevel === outsideLevel ? prev : { outsideExtent, outsideLevel });
    };
    update();
    const view = map.getView();
    map.on('moveend', update);
    view.on('change:resolution', update);
    return () => { map.un('moveend', update); view.un('change:resolution', update); };
  }, [selectedBasemap]);

  // Rebuild vector features from the API (EPSG:4326 -> EPSG:3857).
  useEffect(() => {
    const source = vectorSourceRef.current;
    if (!source) return;
    source.clear();
    const map = new Map<string, Feature<Geometry>>();
    const format = new GeoJSON();
    for (const f of visibleFeatures) {
      if (!f?.geometry) continue;
      try {
        const olFeature = format.readFeature(
          { type: 'Feature', id: f.id, geometry: f.geometry, properties: { ...(f.properties ?? {}) } } as any,
          { dataProjection: 'EPSG:4326', featureProjection: 'EPSG:3857' },
        ) as Feature<Geometry>;
        olFeature.setId(f.id);
        olFeature.setProperties({ ...(f.properties ?? {}), businessCode: f.properties?.businessCode ?? f.id });
        map.set(f.id, olFeature);
        source.addFeature(olFeature);
      } catch { /* skip malformed geometry instead of breaking the whole layer */ }
    }
    featureMapRef.current = map;
    vectorLayerRef.current?.changed();
  }, [visibleFeatures]);

  // Drop a selection whose feature disappeared (e.g. after a refetch or branch switch).
  useEffect(() => {
    if (selectedFeatureId && featuresQuery.isSuccess && !featuresQuery.isFetching && !visibleFeatures.some((f) => f.id === selectedFeatureId)) {
      setSelectedFeatureId(null);
    }
  }, [visibleFeatures, featuresQuery.isFetching, featuresQuery.isSuccess, selectedFeatureId]);

  useEffect(() => {
    try { localStorage.setItem('webgis.layerTable.height', String(Math.round(layerTableHeight))); } catch { /* storage unavailable */ }
  }, [layerTableHeight]);

  useEffect(() => {
    if (editGeomMode && !selectedFeature) setEditGeomMode(false);
  }, [editGeomMode, selectedFeature]);

  // If the selected branch vanished from the open-branch list, fall back to the default branch.
  useEffect(() => {
    if (!branchId || !branchesQuery.isSuccess || branchesQuery.isFetching) return;
    if (!branches.some((b) => b.id === branchId)) {
      setBranchId(null); setSelectedFeatureId(null); setEditGeomMode(false); setDrawMode(null);
    }
  }, [branchId, branches, branchesQuery.isSuccess, branchesQuery.isFetching]);

  // ---- Map profile: explicit ?profile=<id> or startup personal default / system profile ----
  const requestedProfileId = searchParams.get('profile');
  useEffect(() => {
    if (!requestedProfileId) appliedProfileRef.current = null;
  }, [requestedProfileId]);
  useEffect(() => {
    if (!catalog || !mapRef.current) return;
    if (canProfiles && profilesQuery.isLoading) return;
    if (basemapsQuery.isLoading) return;
    const profiles = profilesQuery.data?.items ?? [];
    const applyKey = requestedProfileId ? `req:${requestedProfileId}` : 'startup';
    if (appliedProfileRef.current === applyKey) return;
    let profile: MapProfile | null;
    if (requestedProfileId) {
      if (!canProfiles || !profilesQuery.data) return;
      appliedProfileRef.current = applyKey;
      profile = profiles.find((p) => p.id === requestedProfileId) ?? null;
      if (!profile) { initialFitDoneRef.current = true; message.warning('پروفایل انتخاب‌شده یافت نشد'); return; }
    } else {
      appliedProfileRef.current = applyKey;
      if (!canProfiles) return;
      if (profilesQuery.isError) {
        setBasemapNotice('دریافت پروفایل‌های نقشه ناموفق بود؛ نمایش بدون پس‌زمینه ادامه می‌یابد.');
        return;
      }
      profile = resolveStartupProfile(profiles);
      if (!profile) return;
    }
    const content = parseProfileContent(profile.content);
    const systemProfile = profiles.find((p) => p.isSystem);
    const systemContent = !profile.isSystem && systemProfile ? parseProfileContent(systemProfile.content) : undefined;
    const basemapResolution = resolveProfileBasemap(content, basemaps, systemContent);
    initialFitDoneRef.current = true;
    const view = mapRef.current.getView();
    const center = Array.isArray(content.center) && content.center.length === 2 && content.center.every((n) => typeof n === 'number' && Number.isFinite(n)) ? content.center : null;
    const extent = Array.isArray(content.extent) && content.extent.length === 4 && content.extent.every((n) => typeof n === 'number' && Number.isFinite(n)) ? (content.extent as number[]) : null;
    const zoom = finiteNumber(content.zoom) != null ? Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, Number(content.zoom))) : null;
    if (center) {
      view.setCenter(fromLonLat(center));
      if (zoom != null) view.setZoom(zoom);
      if (finiteNumber(content.rotation) != null) view.setRotation(Number(content.rotation));
      // A saved extent is only a fallback for profiles that predate center/zoom (backend-seeded system profiles).
      if (extent && zoom == null) view.fit(transformExtent(extent, 'EPSG:4326', 'EPSG:3857'), { padding: [40, 40, 40, 40], maxZoom: 16, duration: 0 });
    } else if (extent) {
      view.fit(transformExtent(extent, 'EPSG:4326', 'EPSG:3857'), { padding: [40, 40, 40, 40], maxZoom: 16, duration: 0 });
    } else if (zoom != null) {
      view.setZoom(zoom);
    }
    setBasemapId(basemapResolution.basemapId);
    setBasemapNotice(basemapResolution.state === 'invalid' ? (basemapResolution.message ?? 'نقشه پایه این پروفایل قابل نمایش نیست') : null);
    setLayerVisible((prev) => {
      const next = { ...prev };
      if (content.visibility && typeof content.visibility === 'object') {
        // Backend-seeded profiles store visibility keyed by layer id.
        for (const l of catalog.layers) if (l.id in content.visibility!) next[l.id] = content.visibility![l.id] !== false;
      } else if (Array.isArray(content.hiddenLayerCodes)) {
        const hidden = new Set(content.hiddenLayerCodes);
        for (const l of catalog.layers) next[l.id] = !hidden.has(l.code);
      }
      return next;
    });
    if (requestedProfileId) message.success(`پروفایل «${profile.name}» روی نقشه اعمال شد`);
  }, [requestedProfileId, catalog, basemaps, basemapsQuery.isLoading, profilesQuery.isLoading, profilesQuery.data, profilesQuery.isError, canProfiles]);

  // Initial view: fit the loaded features once, unless a profile already decided the view.
  useEffect(() => {
    if (initialFitDoneRef.current) return;
    if (requestedProfileId && appliedProfileRef.current !== `req:${requestedProfileId}`) return;
    if (canProfiles && profilesQuery.isLoading) return;
    if (!featuresQuery.isSuccess || !featuresQuery.data || !mapRef.current) return;
    initialFitDoneRef.current = true;
    fitAllFeatures(0);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [featuresQuery.isSuccess, featuresQuery.data, requestedProfileId, canProfiles, profilesQuery.isLoading]);

  // ---- Draw interaction ----------------------------------------------------
  useEffect(() => {
    const map = mapRef.current;
    const activeType = bulkMode ? targetLayer?.geometryKind ?? null : drawMode;
    if (!map || !activeType || !targetLayer || !canCreateNow) return;
    const draftSource = bulkMode ? draftSourceRef.current : null;
    const draw = draftSource ? new Draw({ type: activeType, source: draftSource }) : new Draw({ type: activeType });
    dblClickRef.current?.setActive(false);
    draw.on('drawend', (evt) => {
      const geom = evt.feature.getGeometry();
      if (!geom) return;
      const geometry = new GeoJSON().writeGeometryObject(geom, { dataProjection: 'EPSG:4326', featureProjection: 'EPSG:3857', decimals: 7 }) as unknown as GeoGeometry;
      if (bulkMode) {
        setBulkGeometries((prev) => [...prev, geometry]);
      } else {
        setPendingCreate({ layerId: targetLayer.id, geometry });
        setDrawMode(null);
      }
    });
    map.addInteraction(draw);
    return () => {
      map.removeInteraction(draw);
      dblClickRef.current?.setActive(true);
    };
  }, [drawMode, bulkMode, targetLayer, canCreateNow]);

  // ---- Modify interaction (selected feature only, private branch only) -----
  useEffect(() => {
    const map = mapRef.current;
    if (!map || !editGeomMode || !selectedFeatureId || !effectiveBranchId || !canUpdate) return;
    const feature = featureMapRef.current.get(selectedFeatureId);
    if (!feature) return;
    const modify = new Modify({ features: new Collection([feature]) });
    map.addInteraction(modify);
    return () => { map.removeInteraction(modify); };
  }, [editGeomMode, selectedFeatureId, effectiveBranchId, canUpdate, featuresQuery.dataUpdatedAt]);

  // ---- Measurement tool (distance / area, client-side, not persisted) ------------------
  useEffect(() => {
    const map = mapRef.current;
    const source = measureSourceRef.current;
    if (!map || !source || !measureKind) return;
    source.clear();
    setMeasureResult(null);
    const draw = new Draw({ type: measureKind, source });
    dblClickRef.current?.setActive(false);
    draw.on('drawend', (evt) => {
      const geom = evt.feature.getGeometry();
      if (!geom) return;
      let text: string;
      if (measureKind === 'LineString') {
        const meters = getLength(geom, { projection: 'EPSG:3857' });
        text = meters >= 1000 ? `فاصله: ${faNum(Math.round(meters / 10) / 100)} کیلومتر` : `فاصله: ${faNum(Math.round(meters))} متر`;
      } else {
        const area = getArea(geom, { projection: 'EPSG:3857' });
        text = area >= 1_000_000 ? `مساحت: ${faNum(Math.round(area / 10_000) / 100)} کیلومترمربع` : area >= 10_000 ? `مساحت: ${faNum(Math.round(area / 100) / 100)} هکتار` : `مساحت: ${faNum(Math.round(area))} مترمربع`;
      }
      setMeasureResult(text);
      setMeasureKind(null);
      message.info(text);
    });
    map.addInteraction(draw);
    return () => {
      map.removeInteraction(draw);
      dblClickRef.current?.setActive(true);
    };
  }, [measureKind]);

  const clearMeasurement = () => {
    setMeasureKind(null);
    measureSourceRef.current?.clear();
    setMeasureResult(null);
  };

  const startMeasure = (kind: 'LineString' | 'Polygon') => {
    setRegionDrawMode(false);
    setDrawMode(null);
    setEditGeomMode(false);
    setBulkMode(false); setBulkModalOpen(false); draftSourceRef.current?.clear(); setBulkGeometries([]);
    setToolbarPanel(null);
    setMeasureKind(kind);
  };

  // ---- Polygon export: draw a polygon and export every equipment inside it ------------------
  async function loadRegionPreview(geometry: GeoGeometry) {
    const token = ++regionPreviewTokenRef.current;
    setRegionPreviewLoading(true);
    setRegionPreviewError(null);
    setRegionPreview(null);
    try {
      const result = await api<PolygonExportPreview>('/api/v1/export/polygon/preview', {
        method: 'POST', body: exportRequestBody(geometry),
      });
      if (token === regionPreviewTokenRef.current) setRegionPreview(result);
    } catch (error) {
      if (token === regionPreviewTokenRef.current) setRegionPreviewError(apiErrorMessage(error, 'محاسبه تعداد تجهیزات محدوده ناموفق بود'));
    } finally {
      if (token === regionPreviewTokenRef.current) setRegionPreviewLoading(false);
    }
  }

  const startRegionExportDraw = () => {
    setToolbarPanel(null);
    clearMeasurement();
    setDrawMode(null);
    setBulkMode(false); setBulkModalOpen(false); draftSourceRef.current?.clear(); setBulkGeometries([]);
    setEditGeomMode(false);
    setRegionModalOpen(false);
    setRegionGeometry(null);
    setRegionAreaM2(null);
    setRegionPreview(null);
    setRegionPreviewError(null);
    regionPreviewTokenRef.current++;
    regionSourceRef.current?.clear();
    setRegionDrawMode(true);
  };

  const clearRegionExport = () => {
    regionPreviewTokenRef.current++;
    setRegionDrawMode(false);
    setRegionModalOpen(false);
    setRegionGeometry(null);
    setRegionAreaM2(null);
    setRegionPreview(null);
    setRegionPreviewError(null);
    regionSourceRef.current?.clear();
  };

  const downloadNetworkExport = async () => {
    setNetworkExporting(true);
    try {
      const filename = await downloadApiFile(`/api/v1/export/network?format=${encodeURIComponent(exportFormat)}`, {
        fallbackFilename: exportFilename('network', exportFormat),
      });
      message.success(`فایل خروجی «${filename}» آماده شد`);
    } catch (error) { showApiError(error); } finally { setNetworkExporting(false); }
  };

  const downloadRegionExport = async () => {
    if (!regionGeometry || regionExporting) return;
    setRegionExporting(true);
    try {
      const filename = await downloadApiFile(`/api/v1/export/polygon?format=${encodeURIComponent(exportFormat)}`, {
        method: 'POST', body: exportRequestBody(regionGeometry), fallbackFilename: exportFilename('network_selection', exportFormat),
      });
      message.success(`فایل خروجی «${filename}» آماده شد`);
    } catch (error) { showApiError(error); } finally { setRegionExporting(false); }
  };

  // ---- Region (polygon) export draw interaction ------------------------------
  useEffect(() => {
    const map = mapRef.current;
    const source = regionSourceRef.current;
    if (!map || !source || !regionDrawMode) return;
    const draw = new Draw({ type: 'Polygon', source });
    dblClickRef.current?.setActive(false);
    draw.on('drawend', (evt) => {
      const geom = evt.feature.getGeometry();
      if (!geom) return;
      const geometry = new GeoJSON().writeGeometryObject(geom, { dataProjection: 'EPSG:4326', featureProjection: 'EPSG:3857', decimals: 7 }) as unknown as GeoGeometry;
      setRegionGeometry(geometry);
      setRegionAreaM2(getArea(geom, { projection: 'EPSG:3857' }));
      setRegionDrawMode(false);
      setRegionModalOpen(true);
      void loadRegionPreview(geometry);
    });
    map.addInteraction(draw);
    return () => {
      map.removeInteraction(draw);
      dblClickRef.current?.setActive(true);
    };
  }, [regionDrawMode]);

  // ---- Snapping (vertices + edges of current published/local features) -----------------
  useEffect(() => {
    const map = mapRef.current;
    const source = vectorSourceRef.current;
    if (!map || !source || !snapEnabled || (!drawMode && !editGeomMode && !bulkMode && !measureKind && !regionDrawMode)) return;
    const snap = new Snap({ source, pixelTolerance: 12, vertex: true, edge: true });
    map.addInteraction(snap);
    return () => { map.removeInteraction(snap); };
  }, [snapEnabled, drawMode, editGeomMode, bulkMode, measureKind, regionDrawMode]);

  // ---- Mutations -----------------------------------------------------------
  const refreshData = async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: ['features'] }),
      queryClient.invalidateQueries({ queryKey: ['catalog'] }),
      queryClient.invalidateQueries({ queryKey: ['me'] }),
      queryClient.invalidateQueries({ queryKey: ['branches'] }),
    ]);
  };

  const openLayerTable = (requestedLayerId?: string | null) => {
    const targetId = requestedLayerId ?? selectedLayer?.id ?? targetLayer?.id ?? layers[0]?.id ?? null;
    if (!targetId || !layerById.has(targetId)) { message.warning('لایه‌ای برای نمایش جدولی موجود نیست'); return; }
    setLayerTableId(targetId);
    setLayerTableSearch('');
    setLayerTableOpen(true);
  };

  const toggleMapSidebar = (next?: boolean) => {
    const value = next ?? !mapSidebarOpen;
    setMapSidebarOpen(value);
    try { localStorage.setItem('webgis.map.sidebar.open', value ? '1' : '0'); } catch { /* storage unavailable */ }
  };

  const openStyleEditor = (layer: LayerDef) => {
    setStyleDraft(styleWithDefaults(layer.style));
    setStyleEditorId(layer.id);
  };

  const saveLayerStyle = async () => {
    if (!styleEditorLayer || styleSaving) return;
    setStyleSaving(true);
    try {
      await api(`/api/v1/admin/layers/${styleEditorLayer.id}/style`, {
        method: 'PUT',
        body: {
          color: styleDraft.color, strokeColor: styleDraft.strokeColor, fillColor: styleDraft.fillColor,
          strokeWidth: styleDraft.strokeWidth, fillOpacity: styleDraft.fillOpacity, radius: styleDraft.radius,
          markerShape: styleDraft.markerShape, lineDash: styleDraft.lineDash,
          markerImage: styleDraft.markerImage, hatchPattern: styleDraft.hatchPattern, hatchColor: styleDraft.hatchColor,
          hatchOpacity: styleDraft.hatchOpacity, hatchSpacing: styleDraft.hatchSpacing,
        },
      });
      message.success(`سیمبولوژی لایه «${styleEditorLayer.title}» ذخیره شد`);
      setStyleEditorId(null);
      await queryClient.invalidateQueries({ queryKey: ['catalog'] });
    } catch (error) { showApiError(error); } finally { setStyleSaving(false); }
  };

  const handleMarkerFile = (event: React.ChangeEvent<HTMLInputElement>) => {
    const input = event.currentTarget;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    if (file.type !== 'image/png') { message.warning('فقط فایل PNG مجاز است'); return; }
    if (file.size > 512 * 1024) { message.warning('حجم فایل PNG باید حداکثر ۵۱۲ کیلوبایت باشد'); return; }
    const reader = new FileReader();
    reader.onload = () => {
      const result = typeof reader.result === 'string' ? reader.result : '';
      if (!result.startsWith('data:image/png;base64,')) { message.warning('فایل انتخاب‌شده PNG معتبر نیست'); return; }
      const image = new window.Image();
      image.onload = () => {
        if (image.width > 1024 || image.height > 1024) { message.warning('ابعاد تصویر PNG باید حداکثر ۱۰۲۴×۱۰۲۴ باشد'); return; }
        setStyleDraft((prev) => ({ ...prev, markerImage: result }));
      };
      image.onerror = () => message.warning('فایل انتخاب‌شده PNG معتبر نیست');
      image.src = result;
    };
    reader.onerror = () => message.error('خواندن فایل ناموفق بود');
    reader.readAsDataURL(file);
  };

  const startDockResize = (event: React.PointerEvent<HTMLDivElement>) => {
    dockResizeRef.current = { startY: event.clientY, startHeight: layerTableHeight };
    event.currentTarget.setPointerCapture(event.pointerId);
    event.preventDefault();
  };

  const moveDockResize = (event: React.PointerEvent<HTMLDivElement>) => {
    const state = dockResizeRef.current;
    if (!state) return;
    const main = mapMainRef.current;
    const toolbar = main?.querySelector('.map-toolbar') as HTMLElement | null;
    const available = main ? main.clientHeight - (toolbar?.offsetHeight ?? 52) - 60 : window.innerHeight - 160;
    const minHeight = 170;
    const maxHeight = Math.max(minHeight, available);
    const next = Math.min(maxHeight, Math.max(minHeight, state.startHeight + (state.startY - event.clientY)));
    setLayerTableHeight(next);
  };

  const endDockResize = (event: React.PointerEvent<HTMLDivElement>) => {
    if (!dockResizeRef.current) return;
    dockResizeRef.current = null;
    try { event.currentTarget.releasePointerCapture(event.pointerId); } catch { /* already released */ }
  };

  const resetDockHeight = () => {
    setLayerTableHeight(420);
  };

  const dockHeight = layerTableHeight;
  const layerTableScrollY = Math.max(90, Math.round(dockHeight - 190));

  const selectBranch = (id: string | null) => {
    setBranchId(id);
    setSelectedFeatureId(null);
    setDrawMode(null);
    setBulkMode(false); setBulkModalOpen(false); draftSourceRef.current?.clear(); setBulkGeometries([]);
    setEditGeomMode(false);
    setPendingCreate(null);
    setAttrEditor(null);
    setPlan(null);
    setReconcile(null);
    setVersionOpen(false);
    setVersionError(null);
    setPostResult(null);
  };

  const startBulk = () => {
    if (!activeBranch) { message.warning('برای درج گروهی ابتدا یک نسخه خصوصی انتخاب یا ایجاد کنید'); setSidebarTab('branches'); return; }
    if (areas.length === 0) { message.warning('هیچ اموری به حساب شما تخصیص نیافته است؛ برای تخصیص امور با مدیر سامانه تماس بگیرید'); return; }
    if (!targetLayer) { message.warning('ابتدا لایه مقصد را از فهرست لایه‌ها انتخاب کنید'); return; }
    if (!canCreateNow) return;
    clearMeasurement();
    setRegionDrawMode(false);
    setDrawMode(null);
    setEditGeomMode(false);
    setPendingCreate(null);
    setAttrEditor(null);
    setSidebarTab('layers');
    draftSourceRef.current?.clear();
    setBulkGeometries([]);
    setBulkMode(true);
  };

  const cancelBulk = () => {
    setBulkMode(false);
    setBulkModalOpen(false);
    draftSourceRef.current?.clear();
    setBulkGeometries([]);
  };

  const submitBulk = async (values: { businessCode: string; attrs: Record<string, any>; templateId?: string; areaId?: string }) => {
    if (!activeBranch || !targetLayer || bulkGeometries.length === 0) return;
    const prefix = values.businessCode.trim();
    if (prefix.length + 4 > 120) { message.warning('پیشوند کد شناسایی طولانی است؛ حداکثر ۱۱۶ نویسه مجاز است'); return; }
    setMutationBusy(true);
    try {
      const items = bulkGeometries.map((geometry, index) => ({
        businessCode: `${prefix}-${String(index + 1).padStart(3, '0')}`, attrs: values.attrs, geometry,
      }));
      await api('/api/v1/features/batch', {
        method: 'POST',
        body: { branchId: activeBranch.id, typeId: targetLayer.typeId, layerId: targetLayer.id, templateId: values.templateId, areaId: values.areaId, items },
      });
      const template = templates.find((t) => t.id === values.templateId);
      const childCount = (template?.composite?.components?.length ?? 0) * items.length;
      message.success(childCount > 0
        ? `${faNum(items.length)} عارضه و ${faNum(childCount)} تجهیز قالب به‌صورت گروهی در نسخه خصوصی ثبت شد`
        : `${faNum(items.length)} عارضه به‌صورت گروهی در نسخه خصوصی ثبت شد`);
      setBulkModalOpen(false);
      setBulkMode(false);
      draftSourceRef.current?.clear();
      setBulkGeometries([]);
      await refreshData();
    } catch (error) { showApiError(error); } finally { setMutationBusy(false); }
  };

  const openCaptureTemplate = () => {
    if (!canCreate || !canEditPrivate || !canUseTemplates) { message.warning('دسترسی لازم برای ثبت قالب ترکیبی را ندارید'); return; }
    if (!activeBranch) {
      message.warning('برای ثبت قالب ترکیبی ابتدا یک نسخه خصوصی فعال ایجاد یا انتخاب کنید');
      setSidebarTab('branches');
      return;
    }
    captureForm.resetFields();
    setCaptureOpen(true);
  };

  const submitCaptureTemplate = async () => {
    if (!activeBranch) return;
    let values: { name?: string; description?: string; parentFeatureId?: string; childFeatureIds?: string[] };
    try { values = await captureForm.validateFields(); } catch { return; }
    const parentId = String(values.parentFeatureId ?? '');
    const childIds = (values.childFeatureIds ?? []).filter((id) => id !== parentId);
    if (!parentId) { message.warning('تجهیز والد را انتخاب کنید'); return; }
    if (childIds.length === 0) { message.warning('حداقل یک تجهیز فرزند (به‌جز والد) انتخاب کنید'); return; }
    setCaptureBusy(true);
    try {
      const result = await api<FeatureTemplate>('/api/v1/templates/from-branch', {
        method: 'POST',
        body: {
          branchId: activeBranch.id, parentFeatureId: parentId, childFeatureIds: childIds,
          name: String(values.name ?? '').trim(), description: String(values.description ?? '').trim(),
        },
      });
      const count = result.composite?.components?.length ?? childIds.length;
      message.success(`قالب ترکیبی «${result.name}» با ${faNum(count)} تجهیز همراه ثبت شد`);
      setCaptureOpen(false);
      captureForm.resetFields();
      await queryClient.invalidateQueries({ queryKey: ['templates'] });
    } catch (error) { showApiError(error); } finally { setCaptureBusy(false); }
  };

  const toggleLayer = (layerId: string, checked: boolean) => {
    setLayerVisible((prev) => ({ ...prev, [layerId]: checked }));
  };

  const descendantLayerIds = (groupId: string): string[] => {
    const result = new Set<string>();
    const stack = [groupId];
    const visited = new Set<string>();
    while (stack.length > 0) {
      const current = stack.pop()!;
      if (visited.has(current)) continue;
      visited.add(current);
      for (const group of layerGroups) if (group.parentGroupId === current) stack.push(group.id);
      for (const layer of layers) if (layer.groupId === current) result.add(layer.id);
    }
    return [...result];
  };

  const toggleGroupVisibility = (groupId: string, checked: boolean) => {
    const ids = descendantLayerIds(groupId);
    setLayerVisible((prev) => {
      const next = { ...prev };
      for (const id of ids) next[id] = checked;
      return next;
    });
  };

  const toggleArea = (areaId: string, checked: boolean) => {
    setAreaVisible((prev) => ({ ...prev, [areaId]: checked }));
    if (!checked) {
      if (selectedFeature?.properties.areaId === areaId) {
        setSelectedFeatureId(null);
        setEditGeomMode(false);
        setAttrEditor(null);
      }
      if (attrEditor?.properties.areaId === areaId) setAttrEditor(null);
      if (infoFeature?.properties.areaId === areaId) setInfoFeatureId(null);
    }
  };

  const toggleInfoMode = () => {
    const next = !infoMode;
    setInfoMode(next);
    if (next) {
      setRegionDrawMode(false);
      setDrawMode(null);
      setEditGeomMode(false);
      setBulkMode(false);
      setBulkModalOpen(false);
      draftSourceRef.current?.clear();
      setBulkGeometries([]);
      if (measureKind) clearMeasurement();
    }
  };

  const toggleDraw = () => {
    if (!activeBranch) { message.warning('برای افزودن عارضه ابتدا یک نسخه خصوصی انتخاب یا ایجاد کنید'); setSidebarTab('branches'); return; }
    if (!targetLayer) { message.warning('ابتدا لایه مقصد را از فهرست لایه‌ها انتخاب کنید'); return; }
    if (!canCreateNow) return;
    clearMeasurement();
    setRegionDrawMode(false);
    setBulkMode(false); setBulkModalOpen(false); draftSourceRef.current?.clear(); setBulkGeometries([]);
    setEditGeomMode(false);
    setDrawMode((prev) => (prev ? null : targetLayer.geometryKind));
  };

  const startGeometryEdit = () => {
    if (!selectedFeature) return;
    if (!activeBranch) { message.warning('برای ویرایش هندسه ابتدا یک نسخه خصوصی انتخاب کنید'); return; }
    if (!selectedType?.schema) { message.warning('طرح‌واره این نوع عارضه تعریف نشده است؛ ویرایش ممکن نیست'); return; }
    clearMeasurement();
    setRegionDrawMode(false);
    setBulkMode(false); setBulkModalOpen(false); draftSourceRef.current?.clear(); setBulkGeometries([]);
    setDrawMode(null);
    setEditGeomMode(true);
  };

  const cancelGeometryEdit = () => {
    setEditGeomMode(false);
    void queryClient.invalidateQueries({ queryKey: ['features'] });
  };

  const submitCreate = async (values: { businessCode: string; attrs: Record<string, any>; templateId?: string; areaId?: string }) => {
    if (!pendingCreate || !activeBranch) return;
    const layer = layerById.get(pendingCreate.layerId);
    if (!layer) { message.error('لایه انتخاب‌شده یافت نشد'); setPendingCreate(null); return; }
    setMutationBusy(true);
    try {
      const response = await api<any>('/api/v1/features', {
        method: 'POST',
        body: { branchId: activeBranch.id, typeId: layer.typeId, layerId: layer.id, areaId: values.areaId, businessCode: values.businessCode, attrs: values.attrs, geometry: pendingCreate.geometry, templateId: values.templateId },
      });
      const saved = response?.feature ?? response;
      const template = templates.find((t) => t.id === values.templateId);
      const childCount = template?.composite?.components?.length ?? 0;
      message.success(childCount > 0
        ? `عارضه جدید و ${faNum(childCount)} تجهیز قالب در نسخه خصوصی ثبت شد`
        : 'عارضه جدید در نسخه خصوصی ثبت شد');
      setPendingCreate(null);
      await refreshData();
      // Select the new feature only after the refreshed list has arrived.
      if (saved?.id) setSelectedFeatureId(String(saved.id));
    } catch (error) { showApiError(error); } finally { setMutationBusy(false); }
  };

  const submitAttrEdit = async (values: { businessCode: string; attrs: Record<string, any>; areaId?: string }) => {
    if (!attrEditor || !activeBranch) return;
    setMutationBusy(true);
    try {
      await api(`/api/v1/features/${attrEditor.properties.id}`, {
        method: 'PUT',
        body: { branchId: activeBranch.id, businessCode: values.businessCode, attrs: values.attrs, geometry: attrEditor.geometry, areaId: values.areaId ?? attrEditor.properties.areaId },
      });
      message.success('مشخصات عارضه ویرایش شد');
      setAttrEditor(null);
      await refreshData();
    } catch (error) { showApiError(error); } finally { setMutationBusy(false); }
  };

  const saveGeometry = async () => {
    if (!selectedFeature || !activeBranch) return;
    const olFeature = featureMapRef.current.get(selectedFeature.id);
    const geom = olFeature?.getGeometry();
    if (!geom) { message.error('هندسه عارضه در دسترس نیست'); return; }
    const geometry = new GeoJSON().writeGeometryObject(geom, { dataProjection: 'EPSG:4326', featureProjection: 'EPSG:3857', decimals: 7 }) as unknown as GeoGeometry;
    setMutationBusy(true);
    try {
      await api(`/api/v1/features/${selectedFeature.properties.id}`, {
        method: 'PUT',
        body: { branchId: activeBranch.id, businessCode: selectedFeature.properties.businessCode, attrs: selectedFeature.properties.attrs ?? {}, geometry },
      });
      message.success('هندسه عارضه ویرایش شد');
      setEditGeomMode(false);
      await refreshData();
    } catch (error) { showApiError(error); } finally { setMutationBusy(false); }
  };

  const deleteFeature = async () => {
    if (!selectedFeature || !activeBranch) return;
    setMutationBusy(true);
    try {
      await api(`/api/v1/features/${selectedFeature.properties.id}${buildQuery({ branchId: activeBranch.id })}`, { method: 'DELETE' });
      message.success('عارضه حذف شد');
      setSelectedFeatureId(null);
      setAttrEditor(null);
      setEditGeomMode(false);
      await refreshData();
    } catch (error) { showApiError(error); } finally { setMutationBusy(false); }
  };

  // ---- Private branches ----------------------------------------------------
  const createBranch = async (values: { name: string }) => {
    setBranchBusy(true);
    try {
      const response = await api<any>('/api/v1/versions/branches', { method: 'POST', body: { name: values.name.trim() } });
      const created: Branch | undefined = response?.branch ?? response;
      message.success('نسخه خصوصی جدید ایجاد شد');
      setNewBranchOpen(false);
      newBranchForm.resetFields();
      await queryClient.invalidateQueries({ queryKey: ['branches'] });
      await queryClient.refetchQueries({ queryKey: ['branches'], type: 'active' });
      if (created?.id) { selectBranch(created.id); setSidebarTab('layers'); }
    } catch (error) { showApiError(error); } finally { setBranchBusy(false); }
  };

  const removeBranch = async (branch: Branch) => {
    setDeletingBranchId(branch.id);
    try {
      await api(`/api/v1/versions/branches/${branch.id}`, { method: 'DELETE' });
      message.success(`نسخه خصوصی «${branch.name}» حذف شد`);
      if (branchId === branch.id) selectBranch(null);
      await refreshData();
    } catch (error) { showApiError(error); } finally { setDeletingBranchId(null); }
  };

  // ---- Reconcile / Post workflow --------------------------------------------
  const resetVersionDialog = () => {
    setVersionOpen(false); setVersionError(null); setReconcile(null); setResolutions({}); setPostResult(null); setPostedBranchName('');
  };

  const runReconcile = async (branch: Branch) => {
    setVersionBusy('reconcile');
    setVersionError(null);
    setReconcile(null);
    setPlan(null);
    setPostResult(null);
    try {
      const result = await api<ReconcileResult>(`/api/v1/versions/branches/${branch.id}/reconcile`, { method: 'POST', body: {} });
      const conflicts = result?.conflicts ?? [];
      if (conflicts.length > 0) {
        setReconcile({ planId: result.planId ?? null, targetRevision: result.targetRevision, conflicts });
        setResolutions({});
      } else {
        setPlan({ branchId: branch.id, branchName: branch.name, planId: result?.planId ?? null, targetRevision: result?.targetRevision });
      }
      void queryClient.invalidateQueries({ queryKey: ['branches'] });
    } catch (error) {
      showApiError(error);
      setVersionError(apiErrorMessage(error, 'همگام‌سازی نسخه خصوصی ناموفق بود'));
    } finally { setVersionBusy(null); }
  };

  const openReconcile = (branch: Branch) => {
    setVersionOpen(true); setVersionError(null); setReconcile(null); setResolutions({}); setPlan(null); setPostResult(null);
    void runReconcile(branch);
  };

  const openPost = (branch: Branch) => {
    setVersionOpen(true); setVersionError(null); setReconcile(null); setResolutions({}); setPostResult(null);
    if (plan && plan.branchId === branch.id) return;
    if (branch.reconcilePlanId && branch.reconcileTargetRevision !== null && branch.reconcileTargetRevision !== undefined) {
      setPlan({ branchId: branch.id, branchName: branch.name, planId: branch.reconcilePlanId, targetRevision: branch.reconcileTargetRevision });
      return;
    }
    void runReconcile(branch);
  };

  const conflictKey = (c: Conflict, index: number) => (c.objectId ? String(c.objectId) : `conflict-${index}`);

  const resolveConflicts = async () => {
    if (!reconcile || !activeBranch) return;
    const pending = reconcile.conflicts.filter((c, i) => !resolutions[conflictKey(c, i)]);
    if (pending.length > 0) { message.warning('برای همه تعارض‌ها یکی از دو گزینه محلی یا سرور را انتخاب کنید'); return; }
    setVersionBusy('resolve');
    setVersionError(null);
    try {
      const body = {
        targetRevision: reconcile.targetRevision,
        resolutions: reconcile.conflicts.map((c, i) => ({ objectId: c.objectId, choice: resolutions[conflictKey(c, i)] })),
      };
      const result = await api<{ planId: string; targetRevision: number }>(`/api/v1/versions/branches/${activeBranch.id}/resolve`, { method: 'POST', body });
      setPlan({ branchId: activeBranch.id, branchName: activeBranch.name, planId: result?.planId ?? null, targetRevision: result?.targetRevision ?? reconcile.targetRevision });
      setReconcile(null);
      setResolutions({});
    } catch (error) {
      showApiError(error);
      setVersionError(apiErrorMessage(error, 'اعمال انتخاب تعارض‌ها ناموفق بود'));
    } finally { setVersionBusy(null); }
  };

  const doPost = async () => {
    if (!plan) return;
    setVersionBusy('post');
    setVersionError(null);
    try {
      let planId = plan.planId;
      let targetRevision = plan.targetRevision;
      if (!planId) {
        // No conflicts and no plan id: ask the server to materialise the plan, then post it.
        const resolved = await api<{ planId: string; targetRevision: number }>(`/api/v1/versions/branches/${plan.branchId}/resolve`, { method: 'POST', body: { targetRevision, resolutions: [] } });
        planId = resolved?.planId ?? null;
        targetRevision = resolved?.targetRevision ?? targetRevision;
        if (!planId) throw new Error('شناسه برنامه ثبت نسخه از سوی سرور بازگردانده نشد؛ لطفاً دوباره همگام‌سازی کنید.');
      }
      const result = await api<{ revision: number; affectedLayers: string[]; message: string }>(`/api/v1/versions/branches/${plan.branchId}/post`, { method: 'POST', body: { planId, targetRevision } });
      // Posting closes the private branch: go back to the default branch (selectBranch resets dialog state),
      // then show the success result for the branch that was just posted.
      selectBranch(null);
      setPostedBranchName(plan.branchName);
      setPostResult({ revision: result?.revision, affectedLayers: Array.isArray(result?.affectedLayers) ? result.affectedLayers : [], message: result?.message ?? '' });
      setVersionOpen(true);
      await Promise.all([
        refreshData(),
        queryClient.invalidateQueries({ queryKey: ['profiles'] }),
      ]);
    } catch (error) {
      showApiError(error);
      setVersionError(apiErrorMessage(error, 'ثبت نسخه خصوصی ناموفق بود'));
    } finally { setVersionBusy(null); }
  };

  // ---- Save current view as a profile ---------------------------------------
  const openSaveProfile = () => {
    const preferred = ownProfiles.find((p) => p.id === requestedProfileId) ?? ownProfiles.find((p) => p.isDefault) ?? ownProfiles[0];
    setSaveProfileId(preferred?.id);
    setSaveProfileOpen(true);
  };

  const saveViewToProfile = async () => {
    const map = mapRef.current;
    if (!map) return;
    if (!saveProfileId) { message.warning('ابتدا پروفایل مقصد را انتخاب کنید'); return; }
    const view = map.getView();
    const center = view.getCenter();
    if (!center) return;
    const [lon, lat] = toLonLat(center).map((n) => Number(n.toFixed(7)));
    const size = map.getSize();
    const extent = size ? transformExtent(view.calculateExtent(size), 'EPSG:3857', 'EPSG:4326').map((n) => Number(n.toFixed(7))) : undefined;
    // Canonical superset: backend-compatible extent/basemapId/visibility plus our center/zoom/rotation.
    // Preserve unrelated keys from the target profile; basemapId is the only basemap setting.
    const updates: MapProfileContent = {
      version: 1,
      center: [lon, lat],
      zoom: Number((view.getZoom() ?? DEFAULT_ZOOM).toFixed(3)),
      rotation: Number((view.getRotation() ?? 0).toFixed(5)),
      extent,
      basemapId: selectedBasemap?.id ?? null,
      layerIds: layers.map((l) => l.id),
      visibility: Object.fromEntries(layers.map((l) => [l.id, layerVisible[l.id] !== false])),
      hiddenLayerCodes: layers.filter((l) => layerVisible[l.id] === false).map((l) => l.code),
    };
    const targetProfile = profilesQuery.data?.items.find((p) => p.id === saveProfileId);
    const content = buildProfileContent(parseProfileContent(targetProfile?.content), updates);
    setSavingProfile(true);
    try {
      await api(`/api/v1/profiles/${saveProfileId}/content`, { method: 'PUT', body: { content } });
      message.success('نمای فعلی نقشه در پروفایل ذخیره شد');
      setSaveProfileOpen(false);
      await queryClient.invalidateQueries({ queryKey: ['profiles'] });
    } catch (error) { showApiError(error); } finally { setSavingProfile(false); }
  };

  // ---- Print contract (print engine itself is outside this module) -----------
  const requestPrint = async (confirmWithoutBasemap = false) => {
    const map = mapRef.current;
    if (!map) return;
    const size = map.getSize();
    if (!size) { message.warning('نقشه هنوز آماده چاپ نیست'); return; }
    const extent = map.getView().calculateExtent(size).map((n) => Number(n.toFixed(6)));
    const body = confirmWithoutBasemap
      ? { basemapId: null, basemapRevision: null, extent, crs: 'EPSG:3857', confirmWithoutBasemap: true }
      : { basemapId: selectedBasemap?.id ?? null, basemapRevision: selectedBasemap?.revision ?? null, extent, crs: selectedBasemap?.crs ?? 'EPSG:3857', confirmWithoutBasemap: false };
    setPrintLoading(true);
    try {
      const plan = await api<BasemapPrintPlan>('/api/webgis/v1/print/plan', { method: 'POST', body });
      setPrintConfirm(null);
      setPrintPlan(plan);
    } catch (error) {
      if (error instanceof ApiError && error.status === 409 &&
          (error.code === 'print_confirmation_required' || error.code === 'print_without_basemap_requires_confirmation')) {
        setPrintConfirm({ message: error.message, code: error.code });
        return;
      }
      showApiError(error);
    } finally {
      setPrintLoading(false);
    }
  };

  // ---- View controls --------------------------------------------------------
  const zoomBy = (delta: number) => {
    const view = mapRef.current?.getView();
    if (!view) return;
    view.animate({ zoom: Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, (view.getZoom() ?? DEFAULT_ZOOM) + delta)), duration: 200 });
  };
  const resetView = () => {
    const view = mapRef.current?.getView();
    if (!view) return;
    // Home = all loaded features when there are any, otherwise the default country-wide view.
    if (fitAllFeatures(300)) { view.animate({ rotation: 0, duration: 250 }); return; }
    view.animate({ center: fromLonLat(DEFAULT_CENTER), zoom: DEFAULT_ZOOM, rotation: 0, duration: 300 });
  };
  const zoomToFeature = (featureId: string) => {
    const map = mapRef.current;
    const geom = featureMapRef.current.get(featureId)?.getGeometry();
    if (!map || !geom) return;
    map.getView().fit(geom.getExtent(), { padding: [70, 70, 70, 70], maxZoom: 16, duration: 350 });
  };

  // ---- Derived UI values -----------------------------------------------------
  const drawButtonText = drawMode ? 'لغو ترسیم' : (targetLayer && GEOMETRY_KINDS.includes(targetLayer.geometryKind) ? DRAW_LABEL[targetLayer.geometryKind] : 'افزودن عارضه');
  const drawDisabledReason = !activeBranch ? 'برای افزودن عارضه ابتدا یک نسخه خصوصی انتخاب یا ایجاد کنید'
    : areasQuery.isLoading ? 'در حال بارگذاری امور قابل دسترسی…'
      : areas.length === 0 ? 'هیچ اموری به حساب شما تخصیص نیافته است؛ برای تخصیص امور با مدیر سامانه تماس بگیرید'
        : !targetLayer ? 'ابتدا لایه مقصد را از فهرست لایه‌ها انتخاب کنید'
          : !GEOMETRY_KINDS.includes(targetLayer.geometryKind) ? 'نوع هندسه این لایه برای ترسیم پشتیبانی نمی‌شود' : '';
  const updateDisabledReason = !activeBranch ? 'برای ویرایش ابتدا یک نسخه خصوصی انتخاب کنید' : '';
  const conflicts = reconcile?.conflicts ?? [];
  const allResolved = conflicts.length > 0 && conflicts.every((c, i) => !!resolutions[conflictKey(c, i)]);

  function renderLayerCard(layer: LayerDef) {
    const type = typeById.get(layer.typeId);
    const count = visibleFeatures.filter((f) => f.properties.layerId === layer.id).length;
    const checked = layerVisible[layer.id] !== false;
    const isTarget = targetLayerId === layer.id;
    return (
      <div key={layer.id} className={`layer-item${isTarget ? ' layer-item--target' : ''}`}>
        <div className="layer-item-top">
          <Checkbox checked={checked} onChange={(e) => toggleLayer(layer.id, e.target.checked)} aria-label={`نمایش لایه ${layer.title}`} />
          <span className="layer-symbol" aria-hidden="true"><StylePreview style={layer.style} geometryKind={layer.geometryKind} size={24} /></span>
          <span className="layer-title">{layer.title}</span>
          <span className="layer-count" title="تعداد عارضه‌های بارگذاری‌شده">{faNum(count)}</span>
          {canManageLayers ? (
            <Tooltip title={`ویرایش سیمبولوژی لایه «${layer.title}»`}>
              <Button
                type="text" size="small" className="layer-style-btn" icon={<BgColorsOutlined />}
                aria-label={`سیمبولوژی لایه ${layer.title}`} onClick={() => openStyleEditor(layer)}
              />
            </Tooltip>
          ) : null}
          <Tooltip title={`جدول داده‌های لایه «${layer.title}»`}>
            <Button
              type="text" size="small" className="layer-table-btn" icon={<TableOutlined />}
              aria-label={`جدول لایه ${layer.title}`} onClick={() => openLayerTable(layer.id)}
            />
          </Tooltip>
        </div>
        <div className="layer-item-bottom">
          <Radio
            checked={isTarget} onChange={() => { if (bulkMode) cancelBulk(); if (drawMode) setDrawMode(null); setTargetLayerId(layer.id); }}
            aria-label={`انتخاب لایه ${layer.title} به‌عنوان لایه مقصد`}
          >
            <span className="layer-target-label">لایه مقصد</span>
          </Radio>
          <span className="layer-meta">{type?.title ?? layer.typeCode} · {GEOMETRY_LABEL[layer.geometryKind] ?? layer.geometryKind}</span>
        </div>
      </div>
    );
  }

  function renderLayerGroup(group: LayerGroupDef): React.ReactNode {
    const ids = descendantLayerIds(group.id);
    const visibleLayerCount = ids.filter((id) => layerVisible[id] !== false).length;
    const checked = ids.length > 0 && visibleLayerCount === ids.length;
    const indeterminate = visibleLayerCount > 0 && visibleLayerCount < ids.length;
    const collapsed = collapsedGroups[group.id] === true;
    const groupCount = visibleFeatures.filter((feature) => ids.includes(feature.properties.layerId)).length;
    return (
      <div className="layer-group" key={`group-${group.id}`}>
        <div className="layer-group-row">
          <Button
            type="text" size="small" className="layer-group-toggle"
            icon={collapsed ? <LeftOutlined /> : <DownOutlined />}
            aria-label={collapsed ? `باز کردن گروه ${group.title}` : `بستن گروه ${group.title}`}
            aria-expanded={!collapsed}
            onClick={() => setCollapsedGroups((prev) => ({ ...prev, [group.id]: !collapsed }))}
          />
          <Checkbox
            checked={checked} indeterminate={indeterminate} disabled={ids.length === 0}
            aria-label={`نمایش گروه ${group.title}`}
            onChange={(event) => toggleGroupVisibility(group.id, event.target.checked)}
          />
          {collapsed ? <FolderOutlined className="layer-group-icon" /> : <FolderOpenOutlined className="layer-group-icon" />}
          <span className="layer-group-title" title={group.title}>{group.title}</span>
          <span className="layer-count" title="تعداد تجهیزات قابل نمایش در این گروه">{faNum(groupCount)}</span>
        </div>
        {!collapsed ? <div className="layer-group-children">{renderLayerTree(group.id)}</div> : null}
      </div>
    );
  }

  function renderLayerTree(parentGroupId: string | null): React.ReactNode[] {
    const groups = layerGroups.filter((group) => (group.parentGroupId ?? null) === parentGroupId);
    const childLayers = layers.filter((layer) => (layer.groupId ?? null) === parentGroupId);
    return [...groups.map((group) => renderLayerGroup(group)), ...childLayers.map((layer) => renderLayerCard(layer))];
  }

  if (catalogQuery.isError && !catalog) {
    return (
      <div className="map-page">
        <div className="map-fatal">
          <Result status="warning" title="دریافت کاتالوگ نقشه ناموفق بود" subTitle={apiErrorMessage(catalogQuery.error, 'ارتباط با سرویس کاتالوگ برقرار نشد')}
            extra={<Button type="primary" icon={<ReloadOutlined />} onClick={() => { void catalogQuery.refetch(); }}>تلاش دوباره</Button>} />
        </div>
      </div>
    );
  }

  return (
    <div className="map-page">
      <div className={`map-workspace${mapSidebarOpen ? '' : ' map-workspace--sidebar-closed'}`}>
        {/* ---------- Right-side (RTL start) sidebar ---------- */}
        <aside className={`map-sidebar${mapSidebarOpen ? '' : ' map-sidebar--closed'}`} aria-label="پنل مدیریت نقشه">
          <div className="map-sidebar-head">
            <div className="map-sidebar-title-row">
              <span className="map-sidebar-title">پنل نقشه</span>
              <Tooltip title="بستن سایدبار نقشه">
                <Button
                  type="text" size="small" className="map-sidebar-close" icon={<MenuFoldOutlined />}
                  aria-label="بستن سایدبار نقشه" onClick={() => toggleMapSidebar(false)}
                >بستن</Button>
              </Tooltip>
            </div>
            <div className="map-branch-row">
              <label htmlFor="branch-select" className="map-field-label">نسخه کاری</label>
              <Select
                id="branch-select" className="branch-select" value={branchId ?? ''} aria-label="انتخاب نسخه کاری"
                onChange={(value) => selectBranch(value ? String(value) : null)}
                options={[
                  { value: '', label: 'نسخه اصلی (DEFAULT)' },
                  ...branches.map((b) => ({ value: b.id, label: `${b.name} (بازنگری ${faNum(b.head)})` })),
                ]}
                popupMatchSelectWidth={false}
              />
            </div>
            {activeBranch ? (
              <Tag color="green" className="branch-active-tag">نسخه خصوصی فعال: {activeBranch.name}</Tag>
            ) : canEdit && canEditPrivate ? (
              <Alert className="map-hint" type="warning" showIcon title="برای درج، ویرایش یا حذف عارضه یک نسخه خصوصی بسازید؛ سپس ابزارهای ترسیم و ویرایش فعال می‌شوند." />
            ) : (
              <Alert className="map-hint" type="info" showIcon title="حالت فقط‌خواندنی: برای ویرایش داده‌ها دسترسی لازم را ندارید." />
            )}
            {!areasQuery.isLoading && !areasQuery.isError ? (
              areas.length === 0 ? (
                <Alert className="map-hint" type="error" showIcon title="هیچ اموری به حساب شما تخصیص نیافته است؛ تجهیزات هیچ اموری نمایش داده نمی‌شود." />
              ) : null
            ) : null}
            {canEditPrivate ? (
              <Button type="primary" ghost block icon={<PlusOutlined />} onClick={() => { newBranchForm.resetFields(); setNewBranchOpen(true); }}>
                ایجاد نسخه خصوصی جدید
              </Button>
            ) : null}
            {canCreate && canEditPrivate && canUseTemplates ? (
              <Button block style={{ marginTop: 8 }} icon={<SaveOutlined />} onClick={openCaptureTemplate}>
                ثبت قالب ترکیبی از مدل ترسیم‌شده
              </Button>
            ) : null}
          </div>

          <div className="map-sidebar-tabs">
            <Segmented
              block value={sidebarTab} onChange={(value) => setSidebarTab(value as 'layers' | 'branches')}
              options={[{ label: 'لایه‌ها و فرم‌ها', value: 'layers' }, { label: 'نسخه‌های خصوصی', value: 'branches' }]}
            />
          </div>

          <div className="map-sidebar-body">
            {sidebarTab === 'layers' ? (
              <>
                {areas.length > 0 ? (
                  <div className="area-filter">
                    <div className="area-filter-head">
                      <span className="area-filter-head-title">امورها</span>
                      {areas.some((area) => areaVisible[area.id] === false) ? (
                        <Button type="link" size="small" className="area-filter-reset" onClick={() => { setAreaVisible({}); setAttrEditor(null); setSelectedFeatureId(null); }}>همه روشن</Button>
                      ) : (
                        <span className="soft-text">نمایش/پنهان‌سازی تجهیزات هر امور</span>
                      )}
                    </div>
                    <div className="area-filter-list">
                      {areas.map((area) => {
                        const total = features.filter((f) => f.properties.areaId === area.id).length;
                        const checked = areaVisible[area.id] !== false;
                        return (
                          <Checkbox
                            key={area.id} className="area-filter-item" checked={checked}
                            onChange={(event) => toggleArea(area.id, event.target.checked)}
                            aria-label={`نمایش تجهیزات ${area.title}`}
                          >
                            <span className="area-filter-name" title={`${area.title} (${area.code})`}>{area.title}</span>
                            <span className="area-filter-code" dir="ltr">{area.code}</span>
                            <span className="area-filter-count" title="تعداد تجهیزات این امور در نسخه فعال">{faNum(total)}</span>
                          </Checkbox>
                        );
                      })}
                    </div>
                  </div>
                ) : null}
                {catalogQuery.isLoading ? <div className="center-pad"><Spin /></div> : null}
                {catalogQuery.isError && catalog ? (
                  <Alert type="warning" showIcon style={{ marginBottom: 10 }} title="به‌روزرسانی کاتالوگ ناموفق بود؛ آخرین نسخه نمایش داده می‌شود."
                    action={<Button size="small" onClick={() => { void catalogQuery.refetch(); }}>تلاش دوباره</Button>} />
                ) : null}
                {!catalogQuery.isLoading && layers.length === 0 ? <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="لایه‌ای تعریف نشده است" /> : null}
                <div className="layer-list layer-tree">{renderLayerTree(null)}</div>
                {layers.length > 0 ? (
                  <div className="soft-text map-sidebar-note">با انتخاب لایه مقصد و زدن دکمه افزودن در نوار ابزار نقشه، عارضه جدید ترسیم می‌شود. برای مشاهده اطلاعات کامل تجهیز، آیکون i را در نوار ابزار فعال کنید و سپس روی عارضه کلیک کنید؛ جدول کامل داده‌های هر لایه هم از آیکون جدول باز می‌شود.</div>
                ) : null}
              </>
            ) : (
              <>
                {!canEditPrivate ? <Alert type="info" showIcon title="شما دسترسی مدیریت نسخه‌های خصوصی را ندارید." /> : null}
                {canEditPrivate && branchesQuery.isLoading ? <div className="center-pad"><Spin /></div> : null}
                {canEditPrivate && branchesQuery.isError ? (
                  <Alert type="error" showIcon title="دریافت نسخه‌های خصوصی ناموفق بود" description={apiErrorMessage(branchesQuery.error)}
                    action={<Button size="small" onClick={() => { void branchesQuery.refetch(); }}>تلاش دوباره</Button>} />
                ) : null}
                {canEditPrivate && !branchesQuery.isLoading && branches.length === 0 ? (
                  <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="نسخه خصوصی بازی ندارید؛ با دکمه بالا یکی ایجاد کنید." />
                ) : null}
                {canEditPrivate ? branches.map((branch) => {
                  const isActive = branchId === branch.id;
                  return (
                    <div key={branch.id} className={`branch-item${isActive ? ' branch-item--active' : ''}`}>
                      <div className="branch-item-head">
                        <PartitionOutlined />
                        <strong className="branch-name" title={branch.name}>{branch.name}</strong>
                        {isActive ? <Tag color="green">فعال</Tag> : <Tag>{branchStateLabel(branch.state)}</Tag>}
                      </div>
                      <div className="branch-item-meta">
                        <span>پایه: بازنگری {faNum(branch.baseRevision)}</span>
                        <span>آخرین تغییر: بازنگری {faNum(branch.head)}</span>
                        <span>ایجاد: {formatJalali(branch.createdAtUtc, false)}</span>
                      </div>
                      <div className="branch-item-actions">
                        {!isActive ? (
                          <Button size="small" type="primary" ghost onClick={() => selectBranch(branch.id)}>انتخاب این نسخه</Button>
                        ) : null}
                        <Popconfirm
                          title="حذف (رها کردن) نسخه خصوصی"
                          description={<span>نسخه «<strong>{branch.name}</strong>» و همه تغییرات ذخیره‌نشده آن حذف می‌شود. ادامه می‌دهید؟</span>}
                          okText="حذف نسخه" cancelText="انصراف" okButtonProps={{ danger: true, loading: deletingBranchId === branch.id }}
                          onConfirm={() => removeBranch(branch)}
                        >
                          <Button size="small" danger icon={<DeleteOutlined />} loading={deletingBranchId === branch.id}>حذف / رها کردن</Button>
                        </Popconfirm>
                      </div>
                    </div>
                  );
                }) : null}
                {canEditPrivate ? (
                  <div className="soft-text map-sidebar-note">هر نسخه خصوصی فقط برای شما قابل مشاهده است. پس از پایان ویرایش، ابتدا «Reconcile» را اجرا کنید تا تعارض‌ها مشخص شوند و سپس نسخه را ثبت (Post) کنید.</div>
                ) : null}
              </>
            )}
          </div>
        </aside>

        {/* ---------- Map + toolbar + feature panel ---------- */}
        <section className="map-main" aria-label="نقشه تعاملی" ref={mapMainRef}>
          <div className="map-toolbar" role="toolbar" aria-label="نوار ابزار نقشه">
            <Tooltip title={mapSidebarOpen ? 'بستن پنل لایه‌ها و امور' : 'باز کردن پنل لایه‌ها و امور'}>
              <Button
                className="toolbar-icon-btn" icon={mapSidebarOpen ? <MenuFoldOutlined /> : <MenuUnfoldOutlined />}
                aria-label={mapSidebarOpen ? 'بستن پنل لایه‌ها و امور' : 'باز کردن پنل لایه‌ها و امور'}
                onClick={() => toggleMapSidebar()}
              />
            </Tooltip>
            <Tooltip title={`نقشه پایه: ${selectedBasemap?.title ?? 'بدون پس‌زمینه'}`}>
              <Button
                className="toolbar-icon-btn" aria-label="نقشه پایه" aria-haspopup="dialog" aria-expanded={basemapPanelOpen}
                type={basemapPanelOpen ? 'primary' : 'default'} icon={<GlobalOutlined />}
                loading={basemapsQuery.isLoading && !basemapsQuery.data} onClick={() => setBasemapPanelOpen(true)}
              />
            </Tooltip>
            {canPrint ? (
              <Tooltip title="چاپ نقشه (قرارداد چاپ)">
                <Button className="toolbar-icon-btn" aria-label="چاپ نقشه" icon={<PrinterOutlined />} loading={printLoading} onClick={() => { void requestPrint(false); }} />
              </Tooltip>
            ) : null}

            <Popover
              open={toolbarPanel === 'export'} onOpenChange={(open) => setToolbarPanel(open ? 'export' : null)}
              trigger="click" placement="bottomRight" title="خروجی داده"
              content={
                <div className="toolbar-popover export-popover">
                  <span className="map-field-label" id="map-export-format-label">فرمت خروجی</span>
                  <Radio.Group
                    aria-labelledby="map-export-format-label" className="export-format-radio"
                    value={exportFormat} onChange={(event) => setExportFormat(event.target.value as ExportFormat)}
                  >
                    {EXPORT_FORMATS.map((option) => (
                      <Radio key={option.value} value={option.value}>{EXPORT_FORMAT_SHORT_LABELS[option.value]}</Radio>
                    ))}
                  </Radio.Group>
                  <Button type="primary" icon={<CloudDownloadOutlined />} loading={networkExporting} onClick={() => { void downloadNetworkExport(); }}>
                    دانلود خروجی کل شبکه
                  </Button>
                  <Button type={regionDrawMode ? 'primary' : 'default'} icon={<AimOutlined />} onClick={startRegionExportDraw}>
                    رسم پلیگون و خروجی محدوده
                  </Button>
                  <div className="soft-text toolbar-popover-hint">
                    «خروجی کل شبکه» همه لایه‌ها و تجهیزات امور قابل دسترسی شما را در یک فایل می‌گیرد. با رسم پلیگون، فقط تجهیزات داخل (یا متقاطع با) محدوده خروجی گرفته می‌شود.
                  </div>
                </div>
              }
            >
              <Tooltip title={regionDrawMode ? 'در حال ترسیم محدوده خروجی' : 'خروجی داده — کل شبکه یا محدوده ترسیمی'}>
                <Button
                  className="toolbar-icon-btn" aria-label="خروجی داده" aria-haspopup="dialog" aria-expanded={toolbarPanel === 'export'}
                  type={toolbarPanel === 'export' || regionDrawMode || regionGeometry ? 'primary' : 'default'}
                  icon={<CloudDownloadOutlined />}
                />
              </Tooltip>
            </Popover>

            <Popover
              open={toolbarPanel === 'measure'} onOpenChange={(open) => setToolbarPanel(open ? 'measure' : null)}
              trigger="click" placement="bottomRight" title="اندازه‌گیری"
              content={
                <div className="toolbar-popover">
                  <Button type={measureKind === 'LineString' ? 'primary' : 'default'} icon={<ColumnWidthOutlined />} onClick={() => startMeasure('LineString')}>فاصله</Button>
                  <Button type={measureKind === 'Polygon' ? 'primary' : 'default'} icon={<ColumnWidthOutlined />} onClick={() => startMeasure('Polygon')}>مساحت</Button>
                  {measureResult ? <Alert type="success" showIcon title={measureResult} style={{ padding: '6px 10px' }} /> : null}
                  {measureKind || measureResult ? <Button danger onClick={clearMeasurement}>پاک کردن اندازه‌گیری</Button> : null}
                  <div className="soft-text toolbar-popover-hint">نتیجه اندازه‌گیری فقط روی نقشه نمایش داده می‌شود و ذخیره نمی‌شود.</div>
                </div>
              }
            >
              <Tooltip title={measureKind ? (measureKind === 'LineString' ? 'اندازه‌گیری فاصله فعال است' : 'اندازه‌گیری مساحت فعال است') : 'اندازه‌گیری فاصله/مساحت'}>
                <Button className="toolbar-icon-btn" aria-label="اندازه‌گیری" aria-haspopup="dialog" type={measureKind ? 'primary' : 'default'} icon={<ColumnWidthOutlined />} />
              </Tooltip>
            </Popover>

            <Tooltip title={snapEnabled ? 'چسبیدن (Snap) فعال است' : 'چسبیدن (Snap) غیرفعال است'}>
              <Button
                className="toolbar-icon-btn" aria-label="چسبیدن (Snap)" aria-pressed={snapEnabled} type={snapEnabled ? 'primary' : 'default'}
                icon={<PushpinOutlined />} onClick={() => setSnapEnabled((value) => !value)}
              />
            </Tooltip>

            <Tooltip title={infoMode ? 'ابزار اطلاعات عارضه فعال است — روی عارضه کلیک کنید' : 'ابزار اطلاعات عارضه (i) — نمایش اطلاعات تجهیز در پنجره'}>
              <Button
                className="toolbar-icon-btn" aria-label="ابزار اطلاعات عارضه" aria-pressed={infoMode} type={infoMode ? 'primary' : 'default'}
                icon={<InfoCircleOutlined />} onClick={toggleInfoMode}
              />
            </Tooltip>

            <span className="toolbar-sep" aria-hidden="true" />

            <div className="map-toolbar-group map-toolbar-group--grow">
              {canEdit && canEditPrivate && canCreate && !editGeomMode && !activeBranch ? (
                <Tooltip title="شروع ویرایش — ساخت نسخه خصوصی و فعال‌سازی ابزارهای درج و ویرایش">
                  <Button className="toolbar-icon-btn" type="primary" aria-label="شروع ویرایش" icon={<EditOutlined />} onClick={() => { newBranchForm.resetFields(); setNewBranchOpen(true); }} />
                </Tooltip>
              ) : null}
              {canEdit && canEditPrivate && canCreate && !editGeomMode && activeBranch ? (
                <Tooltip title={drawMode ? 'لغو ترسیم' : drawDisabledReason || drawButtonText}>
                  <Button
                    className="toolbar-icon-btn" aria-label={drawButtonText} type={drawMode ? 'primary' : 'default'} danger={!!drawMode}
                    icon={drawMode ? <StopOutlined /> : <PlusOutlined />} disabled={!drawMode && !canCreateNow} onClick={toggleDraw}
                  />
                </Tooltip>
              ) : null}
              {canEdit && canEditPrivate && canCreate && !editGeomMode && activeBranch ? (
                <Tooltip title={bulkMode ? 'در حال درج گروهی؛ برای ثبت از نوار بالای نقشه استفاده کنید' : 'درج گروهی — ترسیم چند هندسه پیاپی و ثبت با قالب/مشخصات مشترک'}>
                  <Button
                    className="toolbar-icon-btn" aria-label="درج گروهی" type={bulkMode ? 'primary' : 'default'}
                    icon={<InsertRowBelowOutlined />} disabled={bulkMode} onClick={startBulk}
                  />
                </Tooltip>
              ) : null}
              {editGeomMode ? (
                <>
                  <Tooltip title="ذخیره هندسه"><Button className="toolbar-icon-btn" type="primary" aria-label="ذخیره هندسه" icon={<SaveOutlined />} loading={mutationBusy} onClick={() => { void saveGeometry(); }} /></Tooltip>
                  <Tooltip title="انصراف از ویرایش"><Button className="toolbar-icon-btn" aria-label="انصراف از ویرایش" icon={<CloseOutlined />} disabled={mutationBusy} onClick={cancelGeometryEdit} /></Tooltip>
                </>
              ) : (
                <>
                  {canUpdate && canEditPrivate && selectedFeature ? (
                    <Tooltip title={updateDisabledReason || 'ویرایش هندسه با جابه‌جایی رأس‌ها'}>
                      <Button className="toolbar-icon-btn" aria-label="ویرایش هندسه" icon={<NodeIndexOutlined />} disabled={!canUpdateNow || !selectedType?.schema} onClick={startGeometryEdit} />
                    </Tooltip>
                  ) : null}
                  {canUpdate && canEditPrivate && selectedFeature ? (
                    <Tooltip title={updateDisabledReason || 'ویرایش مشخصات عارضه'}>
                      <Button className="toolbar-icon-btn" aria-label="ویرایش مشخصات" icon={<FormOutlined />} disabled={!canUpdateNow || !selectedType?.schema} onClick={() => { setDrawMode(null); setAttrEditor(selectedFeature); }} />
                    </Tooltip>
                  ) : null}
                  {canDelete && canEditPrivate && selectedFeature ? (
                    <Popconfirm
                      title="حذف عارضه"
                      description={<span>عارضه «<strong>{selectedFeature.properties.businessCode}</strong>» از نسخه خصوصی حذف شود؟</span>}
                      okText="حذف عارضه" cancelText="انصراف" okButtonProps={{ danger: true, loading: mutationBusy }} disabled={!canDeleteNow}
                      onConfirm={deleteFeature}
                    >
                      <Button className="toolbar-icon-btn" danger aria-label="حذف عارضه" icon={<DeleteOutlined />} disabled={!canDeleteNow} />
                    </Popconfirm>
                  ) : null}
                </>
              )}
              <Tooltip title="جدول داده‌های لایه — نمایش همه عارضه‌های لایه انتخاب‌شده">
                <Button className="toolbar-icon-btn" aria-label="جدول داده‌های لایه" icon={<TableOutlined />} disabled={layers.length === 0} onClick={() => openLayerTable()} />
              </Tooltip>
              {canProfiles ? (
                <>
                  <span className="toolbar-sep" aria-hidden="true" />
                  <Tooltip title="ذخیره نمای فعلی در پروفایل نقشه">
                    <Button className="toolbar-icon-btn" aria-label="ذخیره در پروفایل" icon={<ProfileOutlined />} onClick={openSaveProfile} />
                  </Tooltip>
                </>
              ) : null}
            </div>
          </div>

          {activeBranch ? (
            <div className="map-version-bar" role="region" aria-label="عملیات نسخه خصوصی فعال">
              <span className="map-version-title"><PartitionOutlined /> نسخه خصوصی فعال: {activeBranch.name}</span>
              <Tag color="green">باز</Tag>
              <span className="map-version-meta">پایه: بازنگری {faNum(activeBranch.baseRevision)} · آخرین تغییر: بازنگری {faNum(activeBranch.head)}</span>
              <div className="map-version-actions">
                {canReconcile ? (
                  <Tooltip title="همگام‌سازی (Reconcile)">
                    <Button className="toolbar-icon-btn" aria-label="همگام‌سازی (Reconcile)" icon={<SyncOutlined />} disabled={!!versionBusy} onClick={() => openReconcile(activeBranch)} />
                  </Tooltip>
                ) : null}
                {canPost ? (
                  <Tooltip title="ثبت نسخه (Post)">
                    <Button className="toolbar-icon-btn" type="primary" aria-label="ثبت نسخه (Post)" icon={<CloudUploadOutlined />} disabled={!!versionBusy} onClick={() => openPost(activeBranch)} />
                  </Tooltip>
                ) : null}
                <Popconfirm
                  title="حذف (رها کردن) نسخه خصوصی"
                  description={<span>نسخه «<strong>{activeBranch.name}</strong>» و همه تغییرات آن حذف می‌شود. ادامه می‌دهید؟</span>}
                  okText="حذف نسخه" cancelText="انصراف" okButtonProps={{ danger: true, loading: deletingBranchId === activeBranch.id }}
                  onConfirm={() => removeBranch(activeBranch)}
                >
                  <Button className="toolbar-icon-btn" danger aria-label="رها کردن نسخه" title="رها کردن نسخه" icon={<DeleteOutlined />} loading={deletingBranchId === activeBranch.id} />
                </Popconfirm>
              </div>
            </div>
          ) : null}

          <div className={`map-canvas-wrap${infoMode ? ' map-canvas-wrap--info' : ''}`}>
            <div ref={mapElRef} className="map-canvas" role="application" aria-label="نقشه تعاملی؛ برای انتخاب عارضه کلیک کنید" tabIndex={0} />
            <div ref={tooltipRef} className="map-tooltip" aria-hidden="true" />
            {!mapSidebarOpen ? (
              <Tooltip title="باز کردن پنل لایه‌ها، امور و نسخه‌ها">
                <Button
                  type="primary" icon={<MenuUnfoldOutlined />} className="map-sidebar-reopen"
                  onClick={() => toggleMapSidebar(true)}
                >پنل لایه‌ها و امور</Button>
              </Tooltip>
            ) : null}

            <div className="map-zoom-controls" role="group" aria-label="کنترل‌های بزرگنمایی نقشه">
              <Tooltip title="بزرگ‌نمایی" placement="left"><Button icon={<ZoomInOutlined />} aria-label="بزرگ‌نمایی" onClick={() => zoomBy(1)} /></Tooltip>
              <Tooltip title="کوچک‌نمایی" placement="left"><Button icon={<ZoomOutOutlined />} aria-label="کوچک‌نمایی" onClick={() => zoomBy(-1)} /></Tooltip>
              <Tooltip title="بازنشانی نما به محدوده اولیه" placement="left"><Button icon={<HomeOutlined />} aria-label="بازنشانی نمای نقشه" onClick={resetView} /></Tooltip>
            </div>

            {drawMode ? (
              <div className="map-mode-banner" role="status">
                <PlusOutlined /> در حال ترسیم {GEOMETRY_LABEL[drawMode] ?? ''} در لایه «{targetLayer?.title}» — برای نقطه کلیک کنید؛ برای خط و چندضلعی کلیک‌های متوالی و سپس دوبار کلیک کنید.
                <Button size="small" onClick={() => setDrawMode(null)}>لغو</Button>
              </div>
            ) : null}
            {bulkMode ? (
              <div className="map-mode-banner map-mode-banner--edit" role="status">
                <PlusOutlined /> درج گروهی در لایه «{targetLayer?.title}» — {faNum(bulkGeometries.length)} هندسه آماده است. هندسه‌های بعدی را رسم کنید و سپس «ثبت گروهی» را بزنید.
                <Button size="small" type="primary" disabled={bulkGeometries.length === 0} onClick={() => setBulkModalOpen(true)}>ثبت گروهی ({faNum(bulkGeometries.length)})</Button>
                <Button size="small" onClick={cancelBulk}>لغو</Button>
              </div>
            ) : null}
            {editGeomMode && selectedFeature ? (
              <div className="map-mode-banner map-mode-banner--edit" role="status">
                <EditOutlined /> ویرایش هندسه «{selectedFeature.properties.businessCode}» — رأس‌ها را جابه‌جا یا اضافه/حذف کنید و سپس «ذخیره هندسه» را بزنید.
              </div>
            ) : null}
            {measureKind ? (
              <div className="map-mode-banner" role="status">
                اندازه‌گیری {measureKind === 'LineString' ? 'فاصله' : 'مساحت'} — {measureKind === 'LineString' ? 'روی نقشه کلیک‌های متوالی و سپس دوبار کلیک کنید.' : 'رأس‌های چندضلعی را کلیک کنید و برای پایان دوبار کلیک کنید.'}
                <Button size="small" onClick={clearMeasurement}>لغو</Button>
              </div>
            ) : null}
            {measureResult ? (
              <div className="map-mode-banner map-mode-banner--edit" role="status">
                {measureResult}
                <Button size="small" onClick={clearMeasurement}>پاک کردن</Button>
              </div>
            ) : null}
            {regionDrawMode ? (
              <div className="map-mode-banner" role="status">
                <AimOutlined /> در حال ترسیم محدوده خروجی — رأس‌های پلیگون را روی نقشه کلیک کنید و برای پایان دوبار کلیک کنید.
                <Button size="small" onClick={() => setRegionDrawMode(false)}>لغو</Button>
              </div>
            ) : null}
            {regionGeometry && !regionDrawMode && !regionModalOpen ? (
              <div className="map-mode-banner map-mode-banner--edit" role="status">
                <AimOutlined /> محدوده خروجی روی نقشه مشخص است
                {regionPreview ? ` — ${faNum(previewTotal(regionPreview))} تجهیز در ${faNum(regionPreview.layers.length)} لایه` : regionPreviewLoading ? ' — در حال شمارش تجهیزات…' : ''}
                <Button size="small" type="primary" onClick={() => setRegionModalOpen(true)}>مشاهده و دانلود خروجی</Button>
                <Button size="small" onClick={clearRegionExport}>پاک کردن محدوده</Button>
              </div>
            ) : null}
            {featuresQuery.isFetching ? (
              <div className="map-loading" role="status"><Spin size="small" /> در حال بارگذاری عوارض…</div>
            ) : null}
            {selectedBasemap && !basemapError && !basemapLoaded && !basemapViewState.outsideExtent && !basemapViewState.outsideLevel ? (
              <div className="map-basemap-loading" role="status"><Spin size="small" /> در حال بارگذاری نقشه پایه…</div>
            ) : null}
            {selectedBasemap && !basemapError && (basemapViewState.outsideExtent || basemapViewState.outsideLevel) ? (
              <div className="map-basemap-note" role="status">
                {basemapViewState.outsideExtent ? 'نمای فعلی خارج از محدوده این نقشه پایه است' : 'سطح بزرگ‌نمایی فعلی خارج از سطوح مجاز این نقشه پایه است'} — کاشی جدیدی درخواست نمی‌شود.
              </div>
            ) : null}
            {selectedBasemap && basemapError ? (
              <div className="map-basemap-error" role="alert">
                <Alert
                  type="warning" showIcon title={BASEMAP_TILE_ERROR_MESSAGE}
                  description="لایه‌های عملیاتی و ویرایش شما بدون تغییر باقی مانده‌اند. با «تلاش دوباره» فقط منبع نقشه پایه دوباره بارگذاری می‌شود."
                  action={<Button size="small" icon={<ReloadOutlined />} onClick={() => setBasemapRetryTick((tick) => tick + 1)}>تلاش دوباره</Button>}
                />
              </div>
            ) : null}
            {basemapNotice ? (
              <div className="map-basemap-error" role="status">
                <Alert type="warning" showIcon closable title={basemapNotice} onClose={() => setBasemapNotice(null)} />
              </div>
            ) : null}
            {selectedBasemap?.attribution ? <div className="map-attribution" dir="auto">{selectedBasemap.attribution}</div> : null}
          </div>

          {layerTableOpen ? (
          <div className="table-dock table-dock--layer" style={{ height: dockHeight }}>
            <div
              className="dock-resize-handle" role="separator" aria-orientation="horizontal" aria-label="تغییر ارتفاع جدول"
              title="برای بزرگ یا کوچک کردن جدول بکشید؛ دوبار کلیک: اندازه پیش‌فرض"
              onPointerDown={startDockResize} onPointerMove={moveDockResize} onPointerUp={endDockResize}
              onPointerCancel={endDockResize} onDoubleClick={resetDockHeight}
            >
              <span className="dock-resize-grip" aria-hidden="true" />
            </div>
              <div className="layer-table-dock">
                <div className="layer-table-dock-head">
                  <div className="layer-table-dock-title">
                    <TableOutlined />
                    <strong>{tableLayer ? `جدول داده‌های لایه «${tableLayer.title}»` : 'جدول داده‌های لایه'}</strong>
                    <span className="soft-text">همه ستون‌ها و مقادیر عارضه‌های قابل دسترسی در امور</span>
                  </div>
                  <Button size="small" icon={<CloseOutlined />} onClick={() => setLayerTableOpen(false)}>بستن جدول</Button>
                </div>
                <div className="layer-table-toolbar layer-table-toolbar--dock">
                  <div className="layer-table-layer-select">
                    <label htmlFor="layer-table-select" className="map-field-label">لایه</label>
                    <Select
                      id="layer-table-select" aria-label="انتخاب لایه برای جدول" style={{ minWidth: 230, maxWidth: 360 }} value={layerTableId ?? undefined}
                      onChange={(value) => { setLayerTableId(value); setLayerTableSearch(''); }}
                      options={layers.map((l) => ({ value: l.id, label: `${l.title} (${faNum(visibleFeatures.filter((f) => f.properties.layerId === l.id).length)} عارضه)` }))}
                    />
                  </div>
                  <Input
                    allowClear value={layerTableSearch} onChange={(event) => setLayerTableSearch(event.target.value)}
                    placeholder="جست‌وجو در کد، امور، وضعیت یا مقادیر…" aria-label="جست‌وجو در جدول لایه" style={{ maxWidth: 300 }}
                  />
                  <span className="soft-text">نمایش {faNum(filteredTableRows.length)} از {faNum(tableRows.length)} عارضه · نسخه {activeBranch ? `خصوصی «${activeBranch.name}»` : 'اصلی (DEFAULT)'}</span>
                </div>
                <div className="layer-table-dock-table">
                  <Table<AttributeRow>
                    className="layer-data-table" size="small" bordered sticky columns={tableColumns} dataSource={filteredTableRows}
                    scroll={{ x: 'max-content', y: layerTableScrollY }} pagination={{ pageSize: 10, showSizeChanger: true, pageSizeOptions: [10, 20, 50, 100], showTotal: (total) => `${faNum(total)} عارضه` }}
                    locale={{ emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description={areas.length === 0 ? 'به هیچ اموری دسترسی ندارید' : 'برای این لایه عارضه‌ای در دسترس شما نیست'} /> }}
                    onRow={(record) => ({
                      onClick: () => { setSelectedFeatureId(record.id); setInfoFeatureId(record.id); },
                      style: { cursor: 'pointer' }, title: 'برای مشاهده اطلاعات کامل این عارضه کلیک کنید',
                    })}
                  />
                </div>
                <div className="soft-text layer-table-dock-hint">با کلیک روی هر سطر، پنجره اطلاعات کامل همان تجهیز باز می‌شود. داده‌های این جدول همان عارضه‌های قابل دسترسی شما در امور است.</div>
              </div>
          </div>
          ) : null}
        </section>
      </div>

      {/* ---------- Polygon-scoped export modal ---------- */}
      <Modal
        open={regionModalOpen && !!regionGeometry}
        onCancel={() => setRegionModalOpen(false)}
        title={<span><AimOutlined /> خروجی تجهیزات داخل پلیگون</span>}
        width={640} destroyOnHidden
        footer={[
          <Button key="close" onClick={() => setRegionModalOpen(false)}>بستن</Button>,
          <Button key="redraw" icon={<AimOutlined />} onClick={() => { setRegionModalOpen(false); startRegionExportDraw(); }}>رسم مجدد پلیگون</Button>,
          <Button
            key="download" type="primary" icon={<CloudDownloadOutlined />} loading={regionExporting}
            disabled={regionPreviewLoading || previewTotal(regionPreview) === 0} onClick={() => { void downloadRegionExport(); }}
          >
            دانلود خروجی محدوده
          </Button>,
        ]}
      >
        <div className="export-region-modal">
          <div className="export-region-summary">
            <Tag color="cyan">پلیگون ترسیم‌شده روی نقشه</Tag>
            {regionAreaM2 != null ? <Tag>{regionAreaLabel(regionAreaM2)}</Tag> : null}
            {regionPreview ? <Tag color="blue">{faNum(previewTotal(regionPreview))} تجهیز</Tag> : null}
          </div>
          {regionPreviewLoading ? (
            <div className="center-pad export-region-preview"><Spin size="small" /> در حال بررسی تجهیزات داخل پلیگون…</div>
          ) : regionPreviewError ? (
            <Alert
              type="error" showIcon title="محاسبه تجهیزات داخل محدوده ناموفق بود" description={regionPreviewError}
              action={<Button size="small" onClick={() => { if (regionGeometry) void loadRegionPreview(regionGeometry); }}>تلاش دوباره</Button>}
            />
          ) : regionPreview && previewTotal(regionPreview) > 0 ? (
            <>
              <Alert type="success" showIcon title={`${faNum(previewTotal(regionPreview))} تجهیز در ${faNum(regionPreview.layers.length)} لایه داخل این پلیگون یافت شد`} />
              <div className="export-region-layers">
                {regionPreview.layers.map((layer) => (
                  <Tag key={layer.layerId} color="blue">{layer.layerTitle}: {faNum(layer.count)}</Tag>
                ))}
              </div>
            </>
          ) : (
            <Alert
              type="warning" showIcon title="هیچ تجهیزی داخل این پلیگون یافت نشد"
              description="پلیگون دیگری رسم کنید یا محدوده را بزرگ‌تر بگیرید تا تجهیزات در آن قرار گیرند."
            />
          )}
          <div className="form-field export-region-format">
            <label className="map-field-label" htmlFor="region-export-format">فرمت خروجی</label>
            <Select
              id="region-export-format" aria-label="انتخاب فرمت خروجی محدوده" style={{ width: '100%' }} value={exportFormat}
              onChange={(value) => setExportFormat(value as ExportFormat)} options={EXPORT_FORMATS}
            />
          </div>
          <div className="soft-text export-region-hint">
            خروجی محدوده از داده‌های منتشرشده اصلی (DEFAULT) و فقط از امور قابل دسترسی شما تهیه می‌شود؛ تغییرات نسخه خصوصی فعال در آن نیست. همه لایه‌ها شامل می‌شوند (حتی لایه‌های خاموش روی نقشه) و تجهیزاتی که هندسه‌شان داخل پلیگون است یا آن را قطع می‌کند (مانند خطوط عبوری) نیز در خروجی می‌آیند.
          </div>
        </div>
      </Modal>

      {/* ---------- Equipment info modal (opened by the i tool on the map) ---------- */}
      {infoFeature ? (() => {
        const layer = layerById.get(infoFeature.properties.layerId);
        const type = typeById.get(infoFeature.properties.typeId);
        const p = infoFeature.properties;
        const schemaFields = type?.schema?.fields ?? [];
        const extraKeys = Object.keys(p.attrs ?? {}).filter((key) => !schemaFields.some((field) => field.key === key));
        return (
          <Modal
            open title={<span className="feature-info-title"><InfoCircleOutlined /> اطلاعات تجهیز <span dir="ltr">{p.businessCode}</span></span>}
            onCancel={() => setInfoFeatureId(null)} footer={<Button onClick={() => setInfoFeatureId(null)}>بستن</Button>}
            width={780} className="feature-info-modal" destroyOnHidden
          >
            <div className="feature-info-tags">
              <Tag color="blue">{type?.title ?? p.typeCode}</Tag>
              <Tag>{layer?.title ?? p.layerCode}</Tag>
              <Tag color={p.isLocal ? 'gold' : 'default'}>{p.isLocal ? 'تغییر محلی' : 'منتشرشده'}</Tag>
              <Tag color="purple">بازنگری {faNum(p.revision)}</Tag>
              {p.state ? <Tag color="green">{p.state}</Tag> : null}
              <Button size="small" icon={<AimOutlined />} onClick={() => { zoomToFeature(infoFeature.id); setInfoFeatureId(null); }}>بزرگ‌نمایی روی عارضه</Button>
            </div>
            <Descriptions
              bordered size="small" column={{ xs: 1, sm: 2 }}
              items={[
                { key: 'code', label: 'کد شناسایی', children: <strong dir="ltr">{p.businessCode}</strong> },
                { key: 'area', label: 'امور', children: p.areaTitle ? `${p.areaTitle} (${p.areaCode ?? '—'})` : '—' },
                { key: 'type', label: 'نوع عارضه', children: `${type?.title ?? p.typeCode} (${p.typeCode})` },
                { key: 'layer', label: 'لایه', children: layer?.title ?? p.layerCode },
                { key: 'geom', label: 'هندسه', children: geometrySummary(infoFeature.geometry) },
                { key: 'source', label: 'منبع تغییر', children: p.isLocal ? 'ویرایش محلی در نسخه خصوصی' : 'نسخه منتشرشده (مرجع)' },
                ...schemaFields.map((field) => ({
                  key: `attr-${field.key}`,
                  label: `${field.title}${field.unit ? ` (${field.unit})` : ''}`,
                  children: formatAttr(field, p.attrs?.[field.key]),
                })),
                ...extraKeys.map((key) => ({ key: `extra-${key}`, label: key, children: attrText(p.attrs?.[key]) })),
              ]}
            />
            <div className="soft-text feature-info-hint">این اطلاعات از نسخه فعال (اصلی یا نسخه خصوصی) خوانده شده و شامل همه فیلدهای ثبت‌شده این تجهیز است.</div>
          </Modal>
        );
      })() : null}

      {/* ---------- Create feature modal (after drawing) ---------- */}
      {pendingCreate ? (() => {
        const layer = layerById.get(pendingCreate.layerId);
        const type = layer ? typeById.get(layer.typeId) : undefined;
        if (!layer || !type) {
          return (
            <Modal open title="افزودن عارضه" onCancel={() => setPendingCreate(null)} footer={<Button onClick={() => setPendingCreate(null)}>بستن</Button>}>
              <Alert type="error" showIcon title="نوع عارضه مربوط به این لایه در کاتالوگ یافت نشد؛ امکان ثبت وجود ندارد." />
            </Modal>
          );
        }
        if (!type.schema) {
          return (
            <Modal open title="افزودن عارضه" onCancel={() => setPendingCreate(null)} footer={<Button onClick={() => setPendingCreate(null)}>بستن</Button>}>
              <Alert type="error" showIcon title="طرح‌واره (Schema) این نوع عارضه تعریف نشده است؛ امکان ثبت وجود ندارد." />
            </Modal>
          );
        }
        return (
          <FeatureFormModal
            open title={`افزودن ${GEOMETRY_LABEL[layer.geometryKind] ?? 'عارضه'} جدید به لایه «${layer.title}»`}
            okText="ثبت عارضه" busy={mutationBusy} schema={type.schema}
            templates={canUseTemplates ? targetTemplates : undefined}
            areas={areas}
            onCancel={() => { if (!mutationBusy) setPendingCreate(null); }}
            onSubmit={(values) => { void submitCreate(values); }}
          />
        );
      })() : null}

      {/* ---------- Bulk create modal (shared attrs/template for drawn geometries) ---------- */}
      {bulkModalOpen && targetLayer && typeById.get(targetLayer.typeId)?.schema ? (
        <FeatureFormModal
          open title={`ثبت گروهی ${faNum(bulkGeometries.length)} عارضه در لایه «${targetLayer.title}»`}
          okText="ثبت گروهی" busy={mutationBusy} schema={typeById.get(targetLayer.typeId)!.schema!}
          templates={canUseTemplates ? targetTemplates : undefined}
          areas={areas}
          codeLabel="پیشوند کد شناسایی (کدها با 001، 002 … شماره‌گذاری می‌شوند)" codePlaceholder="مثلاً T-BULK"
          onCancel={() => { if (!mutationBusy) setBulkModalOpen(false); }}
          onSubmit={(values) => { void submitBulk(values); }}
        />
      ) : null}

      {/* ---------- Edit attributes modal ---------- */}
      {attrEditor && selectedType?.schema ? (
        <FeatureFormModal
          open title={`ویرایش مشخصات عارضه «${attrEditor.properties.businessCode}»`}
          okText="ذخیره تغییرات" busy={mutationBusy} schema={selectedType.schema}
          initialBusinessCode={attrEditor.properties.businessCode} initialAttrs={attrEditor.properties.attrs ?? {}}
          areas={areas} initialAreaId={attrEditor.properties.areaId ?? undefined}
          onCancel={() => { if (!mutationBusy) setAttrEditor(null); }}
          onSubmit={(values) => { void submitAttrEdit(values); }}
        />
      ) : null}

      {/* ---------- Capture composite template from the drawn model in the active private branch ---------- */}
      <Modal
        open={captureOpen} width={680} title="ثبت قالب ترکیبی از مدل ترسیم‌شده" okText="ثبت قالب" cancelText="انصراف"
        confirmLoading={captureBusy} onOk={() => { void submitCaptureTemplate(); }}
        onCancel={() => { if (!captureBusy) setCaptureOpen(false); }} destroyOnHidden
      >
        <Alert
          type="info" showIcon style={{ marginBottom: 12 }}
          title="مدل نمونه را یک‌بار در نسخه خصوصی فعال ترسیم کنید"
          description="تجهیز والد (مثلاً پست) و همه تجهیزات همراه آن (مثلاً یک یا چند ترانسفورماتور) را در همین نسخه با ابزار درج رسم کنید؛ سپس در این پنجره والد و فرزندان را انتخاب کنید. موقعیت و شکل فرزندان نسبت به والد ذخیره می‌شود و هر بار درج با این قالب، همه تجهیزات با همان چیدمان ساخته می‌شوند."
        />
        <Form form={captureForm} layout="vertical" requiredMark={false} autoComplete="off">
          <Form.Item name="name" label="نام قالب" rules={[{ required: true, whitespace: true, message: 'نام قالب را وارد کنید' }, { max: 200, message: 'نام حداکثر ۲۰۰ نویسه است' }]}>
            <Input maxLength={200} placeholder="مثلاً پست ۲۳۰ کیلوولت با دو ترانسفورماتور" />
          </Form.Item>
          <Form.Item name="description" label="توضیح (اختیاری)">
            <Input.TextArea rows={2} maxLength={1000} placeholder="مثلاً قالب پست همراه با ترانسفورماتورهای داخل آن" />
          </Form.Item>
          <Form.Item name="parentFeatureId" label="تجهیز والد (عارضه اصلی)" rules={[{ required: true, message: 'تجهیز والد را انتخاب کنید' }]}>
            <Select
              showSearch optionFilterProp="label" options={captureFeatureOptions} placeholder="مثلاً پست ترسیم‌شده"
              aria-label="انتخاب تجهیز والد قالب"
              onChange={(parentId) => {
                const current = (captureForm.getFieldValue('childFeatureIds') as string[] | undefined) ?? [];
                if (current.includes(parentId)) captureForm.setFieldValue('childFeatureIds', current.filter((id) => id !== parentId));
              }}
            />
          </Form.Item>
          <Form.Item
            name="childFeatureIds" label="تجهیزات فرزند — هر تعداد تجهیز که همراه والد درج شود"
            rules={[{ required: true, message: 'حداقل یک تجهیز فرزند انتخاب کنید' }]}
          >
            <Select
              mode="multiple" showSearch optionFilterProp="label" options={captureFeatureOptions}
              placeholder="مثلاً ترانسفورماتورها و سایر تجهیزات همراه"
              aria-label="انتخاب تجهیزات فرزند قالب"
            />
          </Form.Item>
          <Alert type="warning" showIcon title="تجهیز والد را به‌عنوان فرزند انتخاب نکنید؛ در صورت انتخاب، به‌صورت خودکار حذف می‌شود. قالب برای همه کاربران دارای مجوز درج قابل استفاده است." />
        </Form>
      </Modal>

      {/* ---------- New private branch modal ---------- */}
      <Modal
        open={newBranchOpen} title="ایجاد نسخه خصوصی جدید" okText="ایجاد نسخه" cancelText="انصراف" confirmLoading={branchBusy}
        onOk={() => newBranchForm.submit()} onCancel={() => { if (!branchBusy) setNewBranchOpen(false); }} forceRender destroyOnHidden={false}
      >
        <Form form={newBranchForm} layout="vertical" requiredMark={false} onFinish={createBranch} autoComplete="off">
          <div className="form-hint">تغییرات شما ابتدا در نسخه خصوصی ذخیره می‌شود و تا زمان ثبت (Post) روی داده‌های اصلی و سایر کاربران اثری ندارد.</div>
          <Form.Item name="name" label="نام نسخه خصوصی" rules={[{ required: true, whitespace: true, message: 'نام نسخه خصوصی را وارد کنید' }, { max: 200, message: 'نام حداکثر ۲۰۰ نویسه است' }]}>
            <Input maxLength={200} placeholder="مثلاً اصلاح شبکه منطقه ۳ — کاربر" autoComplete="off" />
          </Form.Item>
        </Form>
      </Modal>

      {/* ---------- Reconcile / resolve / post dialog ---------- */}
      <Modal
        open={versionOpen} width={conflicts.length > 0 ? 780 : 580} maskClosable={false} keyboard={!versionBusy} closable={!versionBusy}
        title={postResult ? 'نتیجه ثبت نسخه خصوصی' : conflicts.length > 0 ? `رفع تعارض نسخه «${activeBranch?.name ?? plan?.branchName ?? ''}»` : `همگام‌سازی و ثبت نسخه «${plan?.branchName ?? activeBranch?.name ?? ''}»`}
        onCancel={() => { if (!versionBusy) resetVersionDialog(); }}
        footer={postResult ? [<Button key="close" type="primary" onClick={resetVersionDialog}>بستن</Button>] : conflicts.length > 0 ? [
          <Button key="cancel" disabled={versionBusy === 'resolve'} onClick={resetVersionDialog}>انصراف</Button>,
          <Button key="resolve" type="primary" loading={versionBusy === 'resolve'} disabled={!allResolved} onClick={() => { void resolveConflicts(); }}>اعمال انتخاب‌ها</Button>,
        ] : plan ? [
          <Button key="cancel" disabled={versionBusy === 'post'} onClick={resetVersionDialog}>انصراف</Button>,
          <Button key="post" type="primary" icon={<CloudUploadOutlined />} loading={versionBusy === 'post'} onClick={() => { void doPost(); }}>ثبت نسخه (Post)</Button>,
        ] : [<Button key="cancel" disabled={versionBusy === 'reconcile'} onClick={resetVersionDialog}>انصراف</Button>]}
      >
        {versionError ? <Alert type="error" showIcon title="عملیات ناموفق بود" description={versionError} style={{ marginBottom: 12 }} /> : null}

        {postResult ? (
          <>
            <Result
              status="success" icon={<CheckCircleOutlined style={{ color: '#2f8f5b' }} />}
              title="نسخه خصوصی با موفقیت ثبت و منتشر شد"
              subTitle={postResult.message || `تغییرات نسخه «${postedBranchName}» روی داده‌های اصلی اعمال شد و نسخه خصوصی بسته شد.`}
            />
            <Descriptions bordered size="small" column={1} items={[
              { key: 'branch', label: 'نسخه خصوصی', children: postedBranchName || '—' },
              { key: 'revision', label: 'بازنگری جدید (Revision)', children: postResult.revision !== undefined && postResult.revision !== null ? <strong>{faNum(postResult.revision)}</strong> : '—' },
              { key: 'layers', label: 'لایه‌های تأثیرگرفته', children: postResult.affectedLayers.length > 0 ? <Space wrap size={4}>{postResult.affectedLayers.map((l) => <Tag key={l} color="blue">{layerById.get(l)?.title ?? l}</Tag>)}</Space> : '—' },
            ]} />
            <Alert style={{ marginTop: 12 }} type="info" showIcon title="نسخه کاری به «نسخه اصلی (DEFAULT)» بازگشت و داده‌های نقشه با آخرین بازنگری مرجع بارگذاری شد." />
          </>
        ) : conflicts.length > 0 && reconcile ? (
          <>
            <Alert
              type="warning" showIcon style={{ marginBottom: 12 }}
              title={`${faNum(conflicts.length)} تعارض بین نسخه خصوصی شما و بازنگری ${faNum(reconcile.targetRevision)} سرور پیدا شد`}
              description="برای هر تعارض مشخص کنید کدام مقدار (نسخه محلی شما یا نسخه سرور) در نسخه نهایی نگه داشته شود. تا انتخاب همه موارد، امکان ادامه وجود ندارد."
            />
            <Space wrap style={{ marginBottom: 12 }}>
              <Button size="small" onClick={() => setResolutions(Object.fromEntries(conflicts.map((c, i) => [conflictKey(c, i), 'local' as const])))}>انتخاب «محلی» برای همه</Button>
              <Button size="small" onClick={() => setResolutions(Object.fromEntries(conflicts.map((c, i) => [conflictKey(c, i), 'remote' as const])))}>انتخاب «سرور» برای همه</Button>
              <span className="soft-text">انتخاب‌شده: {faNum(conflicts.filter((c, i) => !!resolutions[conflictKey(c, i)]).length)} از {faNum(conflicts.length)}</span>
            </Space>
            <div className="conflict-list">
              {conflicts.map((conflict, index) => {
                const key = conflictKey(conflict, index);
                return (
                  <div className="conflict-item" key={key}>
                    <div className="conflict-head">
                      <strong dir="ltr">{conflict.businessCode || conflict.objectId}</strong>
                      <span>{conflict.message || 'این عارضه در نسخه شما و سرور به شکل متفاوتی تغییر کرده است.'}</span>
                    </div>
                    <Radio.Group
                      className="conflict-radio" value={resolutions[key]} onChange={(e) => setResolutions((prev) => ({ ...prev, [key]: e.target.value }))}
                      aria-label={`انتخاب راه‌حل تعارض ${conflict.businessCode || conflict.objectId}`}
                      options={[
                        { value: 'local', label: 'نگه‌داشتن نسخه من (محلی)' },
                        { value: 'remote', label: 'پذیرش نسخه سرور (راه دور)' },
                      ]}
                    />
                    <div className="conflict-values">
                      <div><span className="conflict-label">پایه (Base)</span><pre dir="ltr">{prettyJson(conflict.base)}</pre></div>
                      <div><span className="conflict-label">نسخه من (Local)</span><pre dir="ltr">{prettyJson(conflict.local)}</pre></div>
                      <div><span className="conflict-label">نسخه سرور (Remote)</span><pre dir="ltr">{prettyJson(conflict.remote)}</pre></div>
                    </div>
                  </div>
                );
              })}
            </div>
          </>
        ) : plan ? (
          <>
            <Result
              status="success" icon={<CheckCircleOutlined style={{ color: '#2f8f5b' }} />}
              title="برنامه ثبت نسخه آماده است"
              subTitle={`نسخه «${plan.branchName}» با بازنگری مرجع ${faNum(plan.targetRevision)} همگام شده و آماده انتشار روی داده‌های اصلی است.`}
            />
            <Descriptions bordered size="small" column={1} items={[
              { key: 'branch', label: 'نسخه خصوصی', children: plan.branchName },
              { key: 'target', label: 'بازنگری مقصد (Target Revision)', children: faNum(plan.targetRevision) },
              { key: 'plan', label: 'شناسه برنامه (Plan)', children: plan.planId ? <span dir="ltr" className="mono">{plan.planId}</span> : <span className="muted">در زمان ثبت توسط سرور ایجاد می‌شود</span> },
            ]} />
            <Alert style={{ marginTop: 12 }} type="info" showIcon title="با زدن «ثبت نسخه (Post)» تغییرات این نسخه خصوصی روی داده‌های اصلی منتشر و نسخه خصوصی بسته می‌شود." />
          </>
        ) : (
          <div className="center-pad"><Spin tip={versionBusy === 'reconcile' ? 'در حال بررسی تعارض‌ها با آخرین بازنگری سرور…' : 'در حال آماده‌سازی…'}><div style={{ height: 72, width: 260 }} /></Spin></div>
        )}
      </Modal>

      {/* ---------- Layer symbology editor ---------- */}
      {styleEditorLayer ? (() => {
        const kind = styleEditorLayer.geometryKind;
        const isPoint = kind === 'Point';
        const isLine = kind === 'LineString';
        const isPolygon = kind === 'Polygon';
        return (
          <Modal
            open title={`سیمبولوژی لایه «${styleEditorLayer.title}»`} okText="ذخیره سیمبولوژی" cancelText="انصراف"
            confirmLoading={styleSaving} onOk={() => { void saveLayerStyle(); }} onCancel={() => { if (!styleSaving) setStyleEditorId(null); }}
            width={660} destroyOnHidden
          >
            <div className="symbology-editor">
              <div className="symbology-preview-box">
                <div className="symbology-preview"><StylePreview style={styleDraft} geometryKind={kind} size={78} /></div>
                <div>
                  <strong>پیش‌نمایش نماد</strong>
                  <div className="soft-text">تغییرات قبل از ذخیره در این کادر دیده می‌شود؛ پس از ذخیره روی نقشه و راهنمای لایه‌ها اعمال می‌شود.</div>
                </div>
              </div>
              <div className="symbology-grid">
                {isPoint ? (
                  <div className="form-field symbology-file-field">
                    <label className="map-field-label" htmlFor="symbology-png">تصویر PNG نماد نقطه</label>
                    <input
                      id="symbology-png" type="file" accept="image/png" onChange={handleMarkerFile}
                      aria-label="فایل PNG نماد نقطه" className="symbology-file-input"
                    />
                    <div className="soft-text">فقط PNG تا ۵۱۲ کیلوبایت و ابعاد حداکثر ۱۰۲۴×۱۰۲۴؛ تصویر PNG بر شکل برداری اولویت دارد و در صورت نبود تصویر، شکل و رنگ برداری استفاده می‌شود.</div>
                    {styleDraft.markerImage ? (
                      <Button size="small" danger icon={<DeleteOutlined />} onClick={() => setStyleDraft((prev) => ({ ...prev, markerImage: '' }))}>
                        حذف تصویر PNG (بازگشت به نماد برداری)
                      </Button>
                    ) : null}
                  </div>
                ) : null}
                {isPoint && !styleDraft.markerImage ? (
                  <div className="form-field">
                    <label className="map-field-label" htmlFor="symbology-shape">شکل نماد</label>
                    <Select
                      id="symbology-shape" aria-label="شکل نماد" value={styleDraft.markerShape} options={MARKER_SHAPE_OPTIONS} style={{ width: '100%' }}
                      onChange={(value) => setStyleDraft((prev) => ({ ...prev, markerShape: value }))}
                    />
                  </div>
                ) : null}
                {isPoint && !styleDraft.markerImage ? (
                  <ColorField
                    label="رنگ نماد" value={styleDraft.fillColor}
                    onChange={(color) => setStyleDraft((prev) => ({ ...prev, fillColor: color }))}
                  />
                ) : null}
                {isPolygon ? (
                  <ColorField
                    label="رنگ پر" value={styleDraft.fillColor}
                    onChange={(color) => setStyleDraft((prev) => ({ ...prev, fillColor: color }))}
                  />
                ) : null}
                {!styleDraft.markerImage ? (
                  <>
                    <ColorField
                      label={isLine ? 'رنگ خط' : 'رنگ حاشیه'} value={styleDraft.strokeColor}
                      onChange={(color) => setStyleDraft((prev) => ({ ...prev, strokeColor: color, ...(isLine ? { color } : {}) }))}
                    />
                    {isLine || isPolygon ? (
                      <div className="form-field">
                        <label className="map-field-label" htmlFor="symbology-dash">نوع خط</label>
                        <Select
                          id="symbology-dash" aria-label="نوع خط" value={styleDraft.lineDash} options={LINE_DASH_OPTIONS} style={{ width: '100%' }}
                          onChange={(value) => setStyleDraft((prev) => ({ ...prev, lineDash: value }))}
                        />
                      </div>
                    ) : null}
                    <div className="form-field">
                      <label className="map-field-label">{isLine ? 'ضخامت خط (px)' : 'ضخامت حاشیه (px)'}</label>
                      <InputNumber
                        min={0.5} max={20} step={0.5} value={styleDraft.strokeWidth} style={{ width: '100%' }} aria-label="ضخامت خط یا حاشیه"
                        onChange={(value) => setStyleDraft((prev) => ({ ...prev, strokeWidth: typeof value === 'number' ? value : prev.strokeWidth }))}
                      />
                    </div>
                  </>
                ) : null}
                {isPoint ? (
                  <div className="form-field">
                    <label className="map-field-label">{styleDraft.markerImage ? 'اندازه نماد PNG (px)' : 'اندازه نماد (px)'}</label>
                    <InputNumber
                      min={3} max={30} step={1} value={styleDraft.radius} style={{ width: '100%' }} aria-label="اندازه نماد"
                      onChange={(value) => setStyleDraft((prev) => ({ ...prev, radius: typeof value === 'number' ? value : prev.radius }))}
                    />
                  </div>
                ) : null}
                {isPolygon ? (
                  <div className="form-field">
                    <label className="map-field-label">شفافیت پر (٪)</label>
                    <InputNumber
                      min={5} max={100} step={5} value={Math.round(styleDraft.fillOpacity * 100)} style={{ width: '100%' }} aria-label="شفافیت پر"
                      onChange={(value) => setStyleDraft((prev) => ({ ...prev, fillOpacity: (typeof value === 'number' ? value : prev.fillOpacity * 100) / 100 }))}
                    />
                  </div>
                ) : null}
                {isPolygon ? (
                  <div className="form-field">
                    <label className="map-field-label" htmlFor="symbology-hatch">الگوی هاشور</label>
                    <Select
                      id="symbology-hatch" aria-label="الگوی هاشور" value={styleDraft.hatchPattern} options={HATCH_PATTERN_OPTIONS} style={{ width: '100%' }}
                      onChange={(value) => setStyleDraft((prev) => ({ ...prev, hatchPattern: value }))}
                    />
                  </div>
                ) : null}
                {isPolygon && styleDraft.hatchPattern !== 'none' ? (
                  <>
                    <ColorField
                      label="رنگ هاشور" value={styleDraft.hatchColor}
                      onChange={(color) => setStyleDraft((prev) => ({ ...prev, hatchColor: color }))}
                    />
                    <div className="form-field">
                      <label className="map-field-label">شفافیت هاشور (٪)</label>
                      <InputNumber
                        min={5} max={100} step={5} value={Math.round(styleDraft.hatchOpacity * 100)} style={{ width: '100%' }} aria-label="شفافیت هاشور"
                        onChange={(value) => setStyleDraft((prev) => ({ ...prev, hatchOpacity: (typeof value === 'number' ? value : prev.hatchOpacity * 100) / 100 }))}
                      />
                    </div>
                    <div className="form-field">
                      <label className="map-field-label">فاصله خطوط هاشور (px)</label>
                      <InputNumber
                        min={3} max={24} step={1} value={styleDraft.hatchSpacing} style={{ width: '100%' }} aria-label="فاصله خطوط هاشور"
                        onChange={(value) => setStyleDraft((prev) => ({ ...prev, hatchSpacing: typeof value === 'number' ? value : prev.hatchSpacing }))}
                      />
                    </div>
                  </>
                ) : null}
              </div>
              <Alert type="info" showIcon title="این سیمبولوژی برای همه تجهیزات این لایه اعمال می‌شود و فقط مدیران با مجوز مدیریت لایه‌ها می‌توانند آن را تغییر دهند." />
            </div>
          </Modal>
        );
      })() : null}

      {/* ---------- Save map view as profile ---------- */}
      <Modal
        open={saveProfileOpen} title="ذخیره نمای فعلی در پروفایل نقشه" okText="ذخیره نما" cancelText="انصراف"
        confirmLoading={savingProfile} onOk={() => { void saveViewToProfile(); }} onCancel={() => { if (!savingProfile) setSaveProfileOpen(false); }}
        forceRender destroyOnHidden={false}
      >
        <div className="form-hint">محدوده نمایش، سطح زوم، نقشه پایه انتخاب‌شده و لایه‌های پنهان‌شده در پروفایل انتخاب‌شده ذخیره می‌شود تا بعداً با «باز کردن در نقشه» همان نما بازیابی شود.</div>
        {ownProfiles.length === 0 ? (
          <Alert type="warning" showIcon title="پروفایل شخصی قابل ویرایشی ندارید" description="ابتدا از صفحه «پروفایل‌های نقشه» یک پروفایل شخصی بسازید یا از پروفایل سیستم نسخه شخصی ذخیره کنید." />
        ) : (
          <div className="form-field">
            <label htmlFor="save-profile-select" className="map-field-label">پروفایل مقصد</label>
            <Select
              id="save-profile-select" style={{ width: '100%' }} value={saveProfileId} onChange={setSaveProfileId} aria-label="پروفایل مقصد برای ذخیره نما"
              placeholder="انتخاب پروفایل شخصی"
              options={ownProfiles.map((p) => ({ value: p.id, label: `${p.name}${p.isDefault ? ' (پیش‌فرض)' : ''}` }))}
            />
          </div>
        )}
        <div className="soft-text" style={{ marginTop: 10 }}>مرکز فعلی: {(() => { const c = mapRef.current?.getView().getCenter(); if (!c) return '—'; const [lon, lat] = toLonLat(c); return `${faNum(lon.toFixed(4))}° شرقی، ${faNum(lat.toFixed(4))}° شمالی`; })()} · زوم {faNum((mapRef.current?.getView().getZoom() ?? DEFAULT_ZOOM).toFixed(1))}</div>
      </Modal>

      <BasemapSelector
        open={basemapPanelOpen}
        onClose={() => setBasemapPanelOpen(false)}
        items={basemaps}
        selectedId={basemapId}
        loading={basemapsQuery.isLoading && !basemapsQuery.data}
        catalogError={basemapsQuery.isError ? apiErrorMessage(basemapsQuery.error, 'دریافت فهرست نقشه‌های پایه ناموفق بود') : null}
        onRetryCatalog={() => { void basemapsQuery.refetch(); }}
        notice={basemapNotice}
        outsideExtent={!!selectedBasemap && basemapViewState.outsideExtent}
        outsideLevel={!!selectedBasemap && basemapViewState.outsideLevel}
        onSelect={(id) => { setBasemapNotice(null); setBasemapId(id); }}
        onGoToExtent={selectedBasemap ? () => {
          const map = mapRef.current;
          if (!map) return;
          map.getView().fit(selectedBasemap.extent as [number, number, number, number], { padding: [50, 50, 50, 50], duration: 350 });
        } : undefined}
      />

      <Modal
        open={!!printConfirm} title="تأیید ادامه چاپ" okText="ادامه بدون نقشه پایه" cancelText="انصراف"
        onOk={() => { setPrintConfirm(null); void requestPrint(true); }}
        onCancel={() => setPrintConfirm(null)}
        forceRender
      >
        <Alert type="warning" showIcon title={printConfirm?.message ?? 'ادامه چاپ بدون نقشه پایه نیازمند تأیید است'} />
        <div className="soft-text" style={{ marginTop: 10 }}>در صورت ادامه، انتساب و اطلاعات منبع قبلی حذف می‌شود و خلاصه چاپ صریحاً «بدون پس‌زمینه» خواهد بود.</div>
      </Modal>

      <Modal
        open={!!printPlan} title="خلاصه قرارداد چاپ" footer={[<Button key="close" type="primary" onClick={() => setPrintPlan(null)}>بستن</Button>]}
        onCancel={() => setPrintPlan(null)} forceRender
      >
        {printPlan?.basemap ? (
          <Descriptions column={1} bordered size="small">
            <Descriptions.Item label="شناسه منبع">{printPlan.basemap.id}</Descriptions.Item>
            <Descriptions.Item label="بازنگری">{faNum(printPlan.basemap.revision)}</Descriptions.Item>
            <Descriptions.Item label="انتساب منبع">{printPlan.basemap.attribution}</Descriptions.Item>
            <Descriptions.Item label="CRS">{printPlan.crs}</Descriptions.Item>
            <Descriptions.Item label="گستره">{printPlan.extent.map((v) => faNum(Math.round(v))).join(' ، ')}</Descriptions.Item>
          </Descriptions>
        ) : (
          <Alert type="warning" showIcon title="چاپ بدون پس‌زمینه" description={printPlan?.warning ?? 'برای این چاپ نقشه پایه‌ای لحاظ نمی‌شود.'} />
        )}
        <div className="soft-text" style={{ marginTop: 12 }}>
          این خلاصه، قرارداد امن چاپ را برای موتور چاپ آماده می‌کند؛ انتشار فایل یا PDF در دامنه این ماژول نیست. انتساب از منبع معتبر سمت سرور خوانده شده و URL یا رمز از مرورگر پذیرفته نشده است.
        </div>
      </Modal>
    </div>
  );
}
