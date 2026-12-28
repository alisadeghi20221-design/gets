export type Row = Record<string, any>;

export const PERM = {
  MAP_VIEW: 'WebGIS.Map.View',
  MAP_PROFILES: 'WebGIS.Map.Profiles',
  MAP_BASEMAPS: 'WebGIS.Map.Basemaps',
  MAP_PRINT: 'WebGIS.Map.Print',
  EQUIPMENT_VIEW: 'WebGIS.Equipment.View',
  EQUIPMENT_CREATE: 'WebGIS.Equipment.Create',
  EQUIPMENT_UPDATE: 'WebGIS.Equipment.Update',
  EQUIPMENT_DELETE: 'WebGIS.Equipment.Delete',
  VERSION_EDIT_PRIVATE: 'WebGIS.Versioning.EditPrivate',
  VERSION_RECONCILE: 'WebGIS.Versioning.Reconcile',
  VERSION_POST: 'WebGIS.Versioning.Post',
  TEMPLATES_EXECUTE: 'WebGIS.Templates.Execute',
  TEMPLATES_MANAGE: 'WebGIS.Templates.Manage',
  ADMIN_SETTINGS: 'WebGIS.Administration.Settings',
  ADMIN_LAYERS: 'WebGIS.Administration.Layers',
  FIELD_IMPORT: 'WebGIS.Field.Import',
  NETWORK_TRACE: 'WebGIS.Network.Trace',
  NETWORK_SET_FLOW: 'WebGIS.Network.SetFlow',
  NETWORK_MANAGE: 'WebGIS.Network.Manage',
  REPORTS_RUN: 'WebGIS.Reports.Run',
  DASHBOARDS_VIEW: 'WebGIS.Dashboards.View',
  DEVICES_MANAGE: 'WebGIS.Devices.Manage',
} as const;

export interface Meta {
  organizationName: string;
  appTitle: string;
  version: string;
}

export interface Me {
  userId: string;
  username: string;
  displayName: string;
  sid: string;
  permissions: Record<string, boolean>;
  referenceRevision: number;
}

export type GeometryKind = 'Point' | 'LineString' | 'Polygon';

export interface GeoGeometry {
  type: GeometryKind;
  coordinates: any;
}

export type FieldType = 'string' | 'integer' | 'decimal' | 'boolean' | 'date' | 'enum' | 'reference';

export interface EnumValue {
  code: string;
  title: string;
}

export interface SchemaField {
  key: string;
  title: string;
  type: FieldType;
  required: boolean;
  unit?: string | null;
  enumValues?: EnumValue[] | null;
  min?: number | null;
  max?: number | null;
  /** The WebGIS backend currently serialises bounds as minValue/maxValue; the contract names them min/max. */
  minValue?: number | null;
  maxValue?: number | null;
}

export interface EntitySchema {
  id: string;
  number: number;
  fields: SchemaField[];
}

export interface EntityType {
  id: string;
  code: string;
  title: string;
  geometryKind: GeometryKind;
  schema: EntitySchema | null;
}

export interface LayerStyle {
  color?: string;
  strokeColor?: string;
  fillColor?: string;
  strokeWidth?: number;
  fillOpacity?: number;
  radius?: number;
  markerShape?: 'circle' | 'triangle' | 'square' | 'diamond' | 'star' | 'cross';
  lineDash?: 'solid' | 'dashed' | 'dotted';
  markerImage?: string;
  hatchPattern?: 'none' | 'diagonal' | 'cross' | 'horizontal' | 'vertical' | 'dots';
  hatchColor?: string;
  hatchOpacity?: number;
  hatchSpacing?: number;
}

export interface LayerDef {
  id: string;
  code: string;
  title: string;
  typeId: string;
  groupId?: string | null;
  typeCode: string;
  geometryKind: GeometryKind;
  isVisible: boolean;
  minZoom: number;
  maxZoom: number;
  style: LayerStyle;
  sortOrder: number;
}

export interface LayerGroupDef {
  id: string;
  code: string;
  title: string;
  parentGroupId?: string | null;
  sortOrder: number;
}

export interface BasemapDef {
  id: string;
  code: string;
  title: string;
  kind: string;
  url: string;
  attribution: string;
  isDefault: boolean;
  minZoom: number;
  maxZoom: number;
  sortOrder: number;
}

export interface BasemapLevel {
  level: number;
  resolution: number;
  origin: [number, number] | number[];
  tileSize: [number, number] | number[];
  matrixSize: [number, number] | number[];
  limits: [number, number, number, number] | number[];
  nativeZoom?: number | null;
  matrixId?: string | null;
}

export interface BasemapCatalogItem {
  id: string;
  revision: number;
  title: string;
  sortOrder: number;
  protocol: 'xyz' | 'wmts' | string;
  crs: string;
  extent: number[];
  levels: BasemapLevel[];
  attribution: string;
  allowPrint: boolean;
}

export interface BasemapCatalogResponse {
  items: BasemapCatalogItem[];
}

export type BasemapState = 'draft' | 'active' | 'disabled' | 'archived';

export interface BasemapRevisionAdmin {
  revision: number;
  title: string;
  sortOrder: number;
  protocol: 'xyz' | 'wmts' | string;
  connectionKey: string;
  connectionLabel: string;
  serviceKind: string;
  crs: string;
  extent: number[];
  options: Record<string, any> | null;
  grid: { schemaVersion: number; crs: string; levels: BasemapLevel[] };
  attribution: string;
  policyKey: string;
  allowCache: boolean;
  allowPrint: boolean;
  fingerprint: string;
  createdAtUtc: string;
  createdBy: string;
}

export interface BasemapTestEvidence {
  passed: boolean;
  code?: string | null;
  detail?: string | null;
  fingerprint: string;
  connectionVersion: string;
  testedAtUtc: string;
  testedBy?: string | null;
}

export interface BasemapPreviewEvidence {
  fingerprint: string;
  confirmedAtUtc: string;
  confirmedBy?: string | null;
}

export interface BasemapDraftAdmin {
  proposedRevision: number;
  revision: BasemapRevisionAdmin;
  lastTest?: BasemapTestEvidence | null;
  lastPreview?: BasemapPreviewEvidence | null;
}

export interface BasemapAdminDetail {
  id: string;
  state: BasemapState;
  publishedRevision?: number | null;
  rowVersion: number;
  etag: string;
  createdAtUtc: string;
  createdBy: string;
  updatedAtUtc: string;
  updatedBy: string;
  liveRevision?: BasemapRevisionAdmin | null;
  latestRevision?: BasemapRevisionAdmin | null;
  draft?: BasemapDraftAdmin | null;
}

export interface BasemapAdminListItem {
  id: string;
  title: string;
  protocol: string;
  connectionKey: string;
  connectionLabel: string;
  crs: string;
  serviceKind: string;
  sortOrder: number;
  publishedRevision?: number | null;
  state: BasemapState;
  draftRevision?: number | null;
  lastTestPassed?: boolean | null;
  lastTestCode?: string | null;
  lastTestAtUtc?: string | null;
  updatedAtUtc: string;
  rowVersion: number;
  etag: string;
}

export interface BasemapConnectionSummary {
  key: string;
  label: string;
  protocol: 'xyz' | 'wmts' | string;
  serviceKind: string;
  version: string;
}

export interface BasemapPolicySummary {
  key: string;
  title: string;
}

export interface BasemapConnectionsResponse {
  viewCrs: string;
  items: BasemapConnectionSummary[];
  policies: BasemapPolicySummary[];
}

export interface BasemapTestResult {
  passed: boolean;
  code: string;
  detail: string;
  testedAtUtc: string;
  revision: number;
  fingerprint: string;
  connectionVersion?: string | null;
}

export interface BasemapPrintPlan {
  basemap: { id: string; revision: number; attribution: string } | null;
  basemapOmitted: boolean;
  warning?: string | null;
  extent: number[];
  crs: string;
  generatedAtUtc: string;
}

export interface Catalog {
  entityTypes: EntityType[];
  layers: LayerDef[];
  layerGroups?: LayerGroupDef[];
  basemaps: BasemapDef[];
  referenceRevision: number;
}

export interface FeatureProperties {
  id: string;
  typeId: string;
  typeCode: string;
  layerId: string;
  layerCode: string;
  areaId?: string | null;
  areaCode?: string | null;
  areaTitle?: string | null;
  businessCode: string;
  state: string;
  attrs: Record<string, any>;
  revision: number;
  isLocal: boolean;
}

export interface GeoFeature {
  type: 'Feature';
  id: string;
  geometry: GeoGeometry | null;
  properties: FeatureProperties;
}

export interface BranchInfo {
  id: string;
  name: string;
  baseRevision: number;
  head: number;
  state: string;
}

export interface FeatureCollection {
  type: 'FeatureCollection';
  referenceRevision: number;
  branch?: BranchInfo | null;
  features: GeoFeature[];
}

export interface AreaInfo {
  id: string;
  code: string;
  title: string;
  activityCode: string;
  parentAreaId?: string | null;
  description?: string;
  isActive: boolean;
  sortOrder: number;
}

export interface Branch {
  id: string;
  name: string;
  baseRevision: number;
  head: number;
  state: string;
  createdAtUtc: string;
  updatedAtUtc: string;
  reconcileTargetRevision?: number | null;
  reconcilePlanId?: string | null;
}

export interface Conflict {
  objectId: string;
  businessCode: string;
  message: string;
  base: any;
  local: any;
  remote: any;
}

export interface ReconcileResult {
  planId?: string | null;
  targetRevision: number;
  conflicts: Conflict[];
}

/**
 * Map profile content. The WebGIS backend seeds system profiles as
 * `{version, extent, basemapId, layerIds, visibility}`, while user-saved views also carry
 * `center/zoom/rotation`. Both shapes are read; saved content contains both representations.
 */
export interface MapProfileContent {
  version?: number;
  center?: [number, number];
  zoom?: number;
  rotation?: number;
  extent?: number[];
  basemapCode?: string;
  basemapId?: string | null;
  hiddenLayerCodes?: string[];
  layerIds?: string[];
  visibility?: Record<string, boolean>;
}

export interface MapProfile {
  id: string;
  name: string;
  description: string;
  ownerId?: string | null;
  isSystem: boolean;
  isDefault: boolean;
  isOwner: boolean;
  createdAtUtc: string;
  updatedAtUtc: string;
  content?: MapProfileContent | string | null;
}

export interface ReportDefinition {
  code: string;
  title: string;
  description: string;
}

export interface ReportColumn {
  key: string;
  title: string;
}

export interface ReportResult {
  title: string;
  columns: ReportColumn[];
  rows: Row[];
  generatedAtUtc: string;
}

export interface DashboardItem {
  id: string;
  key: string;
  title: string;
  description: string;
  showTitle: boolean;
  showBorder: boolean;
  showNativeDateFilter: boolean;
  showManualDateFilter: boolean;
  refreshSeconds?: number | null;
}

export interface DashboardCategory {
  id: string;
  key: string;
  title: string;
  sortOrder: number;
  dashboards: DashboardItem[];
}

export interface DisplayLink {
  key: string;
  url: string;
  showManualDateFilter: boolean;
  expiresAtUtc: string;
}

export interface Device {
  id: string;
  name: string;
  username: string;
  hardwareId: string;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface DeviceWithToken {
  device?: Device;
  credentialToken?: string;
  id?: string;
  name?: string;
}

export interface NetworkMember {
  featureId: string;
  role: 'Source' | 'Sink' | 'None' | 'Edge' | string;
  fromNodeFeatureId?: string | null;
  toNodeFeatureId?: string | null;
  enabled: boolean;
}

export interface NetworkInfo {
  id: string;
  code: string;
  title: string;
  description: string;
  memberCount: number;
  flowRevision?: number | null;
  flowComputedAtUtc?: string | null;
  flowStale?: boolean;
  flowSourceIds?: string[];
  members: NetworkMember[];
  build?: NetworkBuildInfo | null;
}

export interface NetworkBuildJunction {
  id: string;
  kind: 'equipment' | 'endpoint' | 'source' | string;
  featureId?: string | null;
  areaId?: string | null;
  code: string;
  title?: string | null;
  lon: number;
  lat: number;
  degree: number;
}

export interface NetworkBuildEdge {
  featureId: string;
  businessCode: string;
  fromJunctionId: string;
  toJunctionId: string;
}

export interface NetworkBuildSource {
  featureId: string;
  businessCode: string;
  title?: string | null;
  geometryKind?: string;
  junctionId: string;
}

export interface NetworkBuildInfo {
  builtAtUtc: string;
  referenceRevision: number;
  stale: boolean;
  snapToleranceMeters: number;
  sourceTypeIds: string[];
  junctionCount: number;
  edgeCount: number;
  sourceCount: number;
  junctions: NetworkBuildJunction[];
  edges: NetworkBuildEdge[];
  sources: NetworkBuildSource[];
}

export interface FeatureTemplate {
  id: string;
  typeId: string;
  typeCode?: string | null;
  name: string;
  description: string;
  defaults: Record<string, any>;
  composite?: TemplateComposite | null;
  isActive: boolean;
  createdAtUtc?: string;
  updatedAtUtc?: string;
}

export interface TemplateComposite {
  version?: number;
  components: TemplateComponent[];
}

export interface TemplateComponent {
  typeId: string;
  typeCode?: string;
  typeTitle?: string;
  relativeGeometry: GeoGeometry;
  attrs: Record<string, any>;
}

export interface FlowDirection {
  featureId: string;
  direction: 'WithDigitized' | 'AgainstDigitized' | 'Indeterminate' | 'Uninitialized' | string;
  status: string;
}

export interface SetFlowResult {
  jobId?: string;
  networkId: string;
  referenceRevision: number;
  computedAtUtc: string;
  directions: FlowDirection[];
  sourceFeatureIds?: string[];
  stale?: boolean;
  diagnostics: string[];
}

export type TraceMode = 'Connected' | 'Path' | 'Upstream' | 'Downstream';

export interface TraceResult {
  networkId: string;
  referenceRevision: number;
  mode: TraceMode;
  fromFeatureId: string;
  toFeatureId?: string | null;
  elements: string[];
  flowUsed: boolean;
  diagnostics: string[];
  computedAtUtc: string;
}
