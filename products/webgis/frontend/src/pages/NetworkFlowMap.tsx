import { useEffect, useRef } from 'react';
import OlMap from 'ol/Map';
import View from 'ol/View';
import VectorLayer from 'ol/layer/Vector';
import VectorSource from 'ol/source/Vector';
import GeoJSON from 'ol/format/GeoJSON';
import Feature from 'ol/Feature';
import type { FeatureLike } from 'ol/Feature';
import type { Geometry } from 'ol/geom';
import LineString from 'ol/geom/LineString';
import Point from 'ol/geom/Point';
import Polygon from 'ol/geom/Polygon';
import { Circle as CircleStyle, Fill, Stroke, Style, Text } from 'ol/style';
import { fromLonLat } from 'ol/proj';
import { extend as extendExtent, isEmpty as isEmptyExtent } from 'ol/extent';
import type { GeoFeature, NetworkBuildInfo, NetworkInfo, SetFlowResult } from '../types';

const EDGE_COLOR: Record<string, string> = {
  WithDigitized: '#15803d',
  AgainstDigitized: '#1d4ed8',
  Indeterminate: '#d97706',
  Uninitialized: '#64748b',
};

function makeChevrons(coords: [number, number][]): LineString[] {
  if (coords.length < 2) return [];
  const lengths: number[] = [];
  let total = 0;
  for (let i = 1; i < coords.length; i++) {
    const dx = coords[i][0] - coords[i - 1][0];
    const dy = coords[i][1] - coords[i - 1][1];
    const length = Math.hypot(dx, dy);
    lengths.push(length);
    total += length;
  }
  if (!Number.isFinite(total) || total <= 0) return [];
  const size = total * 0.04;
  const arrows: LineString[] = [];
  for (const fraction of [0.28, 0.52, 0.76]) {
    let remaining = total * fraction;
    let segment = 0;
    while (segment < lengths.length - 1 && remaining > lengths[segment]) {
      remaining -= lengths[segment];
      segment++;
    }
    const segLength = lengths[segment];
    if (segLength <= 0) continue;
    const ux = (coords[segment + 1][0] - coords[segment][0]) / segLength;
    const uy = (coords[segment + 1][1] - coords[segment][1]) / segLength;
    const px = coords[segment][0] + ux * remaining;
    const py = coords[segment][1] + uy * remaining;
    const nx = -uy;
    const ny = ux;
    const half = size * 0.42;
    const back = size * 0.36;
    const tip: [number, number] = [px + ux * back, py + uy * back];
    const baseX = px - ux * back;
    const baseY = py - uy * back;
    const wing1: [number, number] = [baseX + nx * half, baseY + ny * half];
    const wing2: [number, number] = [baseX - nx * half, baseY - ny * half];
    arrows.push(new LineString([wing1, tip, wing2]));
  }
  return arrows;
}

function styleForFeature(feature: FeatureLike): Style {
  const kind = feature.get('kind') as string | undefined;
  if (kind === 'arrow') {
    return new Style({
      stroke: new Stroke({ color: '#ffffff', width: 2.6, lineCap: 'round', lineJoin: 'round' }),
    });
  }
  if (kind === 'edge') {
    const direction = feature.get('direction') as string | null | undefined;
    const color = direction ? EDGE_COLOR[direction] ?? '#94a3b8' : '#94a3b8';
    const dashed = direction === 'Indeterminate' || direction === 'Uninitialized';
    return new Style({
      stroke: new Stroke({
        color, width: dashed ? 4 : 5, lineDash: dashed ? [8, 6] : undefined,
        lineCap: 'round', lineJoin: 'round',
      }),
    });
  }
  if (kind === 'source-equipment') {
    return new Style({
      fill: new Fill({ color: 'rgba(234,88,12,.10)' }),
      stroke: new Stroke({ color: '#ea580c', width: 2, lineDash: [6, 4] }),
    });
  }
  if (kind === 'source-label') {
    return new Style({
      text: new Text({
        text: `منبع: ${String(feature.get('businessCode') ?? '')}`,
        offsetY: 22, font: 'bold 11px Vazirmatn, sans-serif',
        fill: new Fill({ color: '#c2410c' }), stroke: new Stroke({ color: 'rgba(255,255,255,.95)', width: 3 }),
        textAlign: 'center',
      }),
    });
  }
  const isSource = feature.get('isSource') === true;
  const code = String(feature.get('businessCode') ?? '');
  return new Style({
    image: new CircleStyle({
      radius: isSource ? 10 : 7,
      fill: new Fill({ color: isSource ? '#ea580c' : '#ffffff' }),
      stroke: new Stroke({ color: isSource ? '#ffffff' : '#0b6272', width: isSource ? 3 : 3 }),
    }),
    text: new Text({
      text: isSource ? `★ ${code}` : code,
      offsetY: isSource ? -24 : -18,
      font: isSource ? 'bold 12px Vazirmatn, sans-serif' : '12px Vazirmatn, sans-serif',
      fill: new Fill({ color: isSource ? '#9a3412' : '#123f48' }),
      stroke: new Stroke({ color: 'rgba(255,255,255,.95)', width: 3 }),
      textAlign: 'center',
    }),
  });
}

const FORMAT = new GeoJSON();

export default function NetworkFlowMap({
  features, network, flow, build, selectedSourceId, height = 420,
}: {
  features: GeoFeature[];
  network: NetworkInfo;
  flow: SetFlowResult | null;
  build?: NetworkBuildInfo | null;
  selectedSourceId?: string | null;
  height?: number;
}) {
  const mapElRef = useRef<HTMLDivElement | null>(null);
  const mapRef = useRef<OlMap | null>(null);
  const sourceRef = useRef<VectorSource | null>(null);
  const fittedSignatureRef = useRef<string | null>(null);
  const flowRef = useRef<SetFlowResult | null>(flow);
  flowRef.current = flow;

  useEffect(() => {
    const el = mapElRef.current;
    if (!el) return;
    const source = new VectorSource();
    const layer = new VectorLayer({ source, style: styleForFeature });
    const map = new OlMap({
      target: el, layers: [layer],
      view: new View({ center: fromLonLat([51.42, 35.71]), zoom: 12, minZoom: 3, maxZoom: 20 }),
      controls: [],
    });
    mapRef.current = map;
    sourceRef.current = source;
    return () => {
      map.setTarget(undefined);
      mapRef.current = null;
      sourceRef.current = null;
      fittedSignatureRef.current = null;
    };
  }, []);

  useEffect(() => {
    const map = mapRef.current;
    const source = sourceRef.current;
    if (!map || !source) return;
    source.clear();
    const featureById = new Map(features.map((f) => [f.id, f]));
    const directions = new Map((flowRef.current?.directions ?? []).map((d) => [d.featureId, d.direction]));
    const project = (feature: GeoFeature) => FORMAT.readFeature(
      { type: 'Feature', geometry: feature.geometry, properties: { ...feature.properties } } as never,
      { dataProjection: 'EPSG:4326', featureProjection: 'EPSG:3857' },
    ) as Feature<Geometry>;

    let combined: number[] | null = null;
    const addExtent = (geometry: Geometry) => {
      const extent = geometry.getExtent();
      combined = combined ? extendExtent(combined, extent) : extent.slice();
    };

    if (build) {
      const appliedSourceIds = new Set<string>(flowRef.current?.sourceFeatureIds ?? []);
      const sourceJunctionIds = new Set<string>(
        build.sources
          .filter((source) => !flowRef.current || appliedSourceIds.size === 0 || appliedSourceIds.has(source.featureId))
          .map((source) => source.junctionId),
      );
      // Built network: edges from line features between junction ids; junctions come from the build snapshot.
      for (const edge of build.edges) {
        const geo = featureById.get(edge.featureId);
        if (!geo) continue;
        const olFeature = project(geo);
        const geometry = olFeature.getGeometry();
        if (!(geometry instanceof LineString)) continue;
        addExtent(geometry);
        const direction = directions.get(edge.featureId) ?? null;
        source.addFeature(new Feature({ geometry, kind: 'edge', direction, businessCode: geo.properties.businessCode }));
        if (direction === 'WithDigitized' || direction === 'AgainstDigitized') {
          const coords = geometry.getCoordinates().map((c) => [c[0], c[1]] as [number, number]);
          const ordered = direction === 'AgainstDigitized' ? [...coords].reverse() : coords;
          for (const chevron of makeChevrons(ordered)) source.addFeature(new Feature({ geometry: chevron, kind: 'arrow' }));
        }
      }
      // Polygon source equipment (e.g. substation) is drawn as a dashed orange outline under its junction.
      for (const sourceInfo of build.sources) {
        const geo = featureById.get(sourceInfo.featureId);
        if (!geo || !geo.geometry || geo.geometry.type === 'Point') continue;
        const geometry = project(geo).getGeometry();
        if (!geometry) continue;
        addExtent(geometry);
        source.addFeature(new Feature({ geometry, kind: 'source-equipment', businessCode: geo.properties.businessCode }));
        if (geometry instanceof Polygon) {
          const interior = geometry.getInteriorPoint();
          source.addFeature(new Feature({ geometry: new Point(interior.getCoordinates()), kind: 'source-label', businessCode: geo.properties.businessCode }));
        }
      }
      for (const junction of build.junctions) {
        const geometry = new Point(fromLonLat([junction.lon, junction.lat]));
        addExtent(geometry);
        source.addFeature(new Feature({
          geometry, kind: 'node', isSource: sourceJunctionIds.has(junction.id), businessCode: junction.code, role: junction.kind,
        }));
      }
    } else {
      // Legacy/manual network members fallback.
      const appliedSources = new Set<string>(
        (flowRef.current?.sourceFeatureIds?.length ? flowRef.current.sourceFeatureIds : selectedSourceId ? [selectedSourceId] : []),
      );
      for (const member of network.members.filter((m) => m.role === 'Edge')) {
        const geo = featureById.get(member.featureId);
        if (!geo) continue;
        const olFeature = project(geo);
        const geometry = olFeature.getGeometry();
        if (!geometry) continue;
        addExtent(geometry);
        const direction = directions.get(member.featureId) ?? null;
        source.addFeature(new Feature({ geometry, kind: 'edge', direction, businessCode: geo.properties.businessCode }));
        if ((direction === 'WithDigitized' || direction === 'AgainstDigitized') && geometry instanceof LineString) {
          const coords = geometry.getCoordinates().map((c) => [c[0], c[1]] as [number, number]);
          const ordered = direction === 'AgainstDigitized' ? [...coords].reverse() : coords;
          for (const chevron of makeChevrons(ordered)) source.addFeature(new Feature({ geometry: chevron, kind: 'arrow' }));
        }
      }
      for (const member of network.members.filter((m) => m.role !== 'Edge')) {
        const geo = featureById.get(member.featureId);
        if (!geo) continue;
        const olFeature = project(geo);
        const geometry = olFeature.getGeometry();
        if (!geometry) continue;
        addExtent(geometry);
        source.addFeature(new Feature({
          geometry, kind: 'node', isSource: appliedSources.has(member.featureId), businessCode: geo.properties.businessCode, role: member.role,
        }));
      }
    }
    if (combined && !isEmptyExtent(combined)) {
      const signature = `${network.id}:${features.length}:${build?.builtAtUtc ?? 'legacy'}`;
      if (fittedSignatureRef.current !== signature) {
        map.getView().fit(combined, { padding: [64, 64, 64, 64], maxZoom: 16, duration: 0 });
        fittedSignatureRef.current = signature;
      }
    }
  }, [features, network, flow, build, selectedSourceId]);

  return <div ref={mapElRef} className="network-flow-map" style={{ height }} role="application" aria-label="نقشه شبکه و جهت جریان" />;
}
