import type { ClientGeometryKind, GeoGeometry, GeoFeature, LayerStyle } from '../types';

export type BasemapGroup = 'public' | 'org';

export interface BasemapPreset {
  key: string;
  titleFa: string;
  titleEn: string;
  group: BasemapGroup;
  /** XYZ template for built-in public providers. Organization basemaps use the secure gateway instead. */
  url?: string;
  attribution: string;
  maxZoom: number;
  online: boolean;
  needsKey?: string;
}

export interface ViewSnapshot {
  center: [number, number];
  zoom: number;
  rotation: number;
}

export interface ViewHistory {
  items: ViewSnapshot[];
  index: number;
}

export interface LabelConfig {
  field: string;
  color: string;
  fontSize: number;
  minZoom: number;
  maxZoom: number;
}

export interface ThematicConfig {
  field1: string;
  field2?: string | null;
  palette?: string[];
}

export interface ThematicLegendItem {
  key: string;
  label: string;
  color: string;
  count: number;
}

export interface ThematicResult {
  legend: ThematicLegendItem[];
  colors: Record<string, string>;
}

export interface CoordinateRow {
  system: string;
  titleFa: string;
  titleEn: string;
  x: string;
  y: string;
}

export interface ExternalLayerPref {
  layerId: string;
  title: string;
  filename: string;
  color?: string;
  visible?: boolean;
  createdAtUtc: string;
}

export type DraftChangeType = 'new' | 'edited' | 'merged';

export interface DraftFeature {
  id: string;
  name: string;
  geometry: GeoGeometry;
  changeType: DraftChangeType;
  color: string;
  symbolAngle: number;
  sourceLayerId?: string | null;
  createdAt: number;
  entityTypeId?: string;
  areaId?: string;
  businessCode?: string;
  attrs?: Record<string, any>;
}

export type EntryDrawMode = 'Point' | 'LineString' | 'Polygon' | 'Rectangle' | 'Circle' | 'PointOnLine';

export interface ScaleLock {
  enabled: boolean;
  minZoom: number;
  maxZoom: number;
}

export type DefectSeverity = 'critical' | 'major' | 'minor';
export type DefectStatus = 'open' | 'in_progress' | 'resolved';

export interface Defect {
  id: string;
  code: string;
  title: string;
  titleEn: string;
  severity: DefectSeverity;
  status: DefectStatus;
  lat: number;
  lon: number;
  area: string;
  reportedAtUtc: string;
  description: string;
  descriptionEn: string;
}

export interface VisitBase {
  id: string;
  title: string;
  titleEn: string;
  lat: number;
  lon: number;
  progress: number;
  completedVisits: number;
  plannedVisits: number;
  team: string;
}

export interface Incident {
  id: string;
  code: string;
  title: string;
  titleEn: string;
  type: string;
  severity: DefectSeverity;
  status: 'open' | 'investigating' | 'closed';
  lat: number;
  lon: number;
  occurredAtUtc: string;
  description: string;
  descriptionEn: string;
  actions: string;
  actionsEn: string;
}

export interface MonitoringData {
  defects: Defect[];
  visitBases: VisitBase[];
  incidents: Incident[];
  gpsRoute: [number, number][];
  visitPolygon: GeoGeometry | null;
}

export type DefectDisplayMode = 'list' | 'cluster' | 'heat';
export type IncidentDisplayMode = 'items' | 'cluster';

export interface MonitoringDisplay {
  showDefects: boolean;
  defectMode: DefectDisplayMode;
  showIncidents: boolean;
  incidentMode: IncidentDisplayMode;
  showVisitBases: boolean;
  showVisitPolygon: boolean;
  showGps: boolean;
  spatialDefectFilter: boolean;
}

export interface LayerPref {
  visible?: boolean;
  opacity?: number;
  style?: LayerStyle;
  label?: LabelConfig | null;
  tooltipFields?: string[];
}

export interface ClientCatalogContext {
  layerById: Map<string, { id: string; title: string; style?: LayerStyle }>;
}

export type MonitorSelection =
  | { kind: 'defect'; id: string; pixel?: [number, number] }
  | { kind: 'incident'; id: string; pixel?: [number, number] }
  | { kind: 'visitBase'; id: string; pixel?: [number, number] }
  | null;

export type ClientFeatureGeometry = GeoGeometry;
export type ClientFeature = GeoFeature;
