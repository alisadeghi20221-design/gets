import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import ts from 'typescript';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const source = path.join(root, 'src', 'basemapLogic.ts');
const outputDir = fs.mkdtempSync(path.join(os.tmpdir(), 'webgis-basemap-test-'));
const output = path.join(outputDir, 'basemapLogic.mjs');
const compiled = ts.transpileModule(fs.readFileSync(source, 'utf8'), {
  compilerOptions: { module: ts.ModuleKind.ESNext, target: ts.ScriptTarget.ES2022 },
  fileName: source,
});
fs.writeFileSync(output, compiled.outputText);
const logic = await import(pathToFileURL(output).href + `?t=${Date.now()}`);

const id = '9dcadf9f-023b-4f73-8e54-cb64a31d97de';
const fixture = {
  id, revision: 3, title: 'پس‌زمینه آزمایشی', sortOrder: 10, protocol: 'xyz', crs: 'EPSG:3857',
  extent: [-20037508.342789244, -20037508.342789244, 20037508.342789244, 20037508.342789244],
  levels: [
    { level: 0, resolution: 156543.03392804097, origin: [-20037508.342789244, 20037508.342789244], tileSize: [256, 256], matrixSize: [1, 1], limits: [0, 0, 0, 0] },
    { level: 1, resolution: 78271.51696402048, origin: [-20037508.342789244, 20037508.342789244], tileSize: [256, 256], matrixSize: [2, 2], limits: [0, 0, 1, 1] },
  ],
  attribution: 'داده مصنوعی تست', allowPrint: true,
};

// BM-T02/BM-T04: fixed local level + relative gateway URL; outside matrix/extent => null, never an upstream URL.
assert.equal(logic.buildBasemapTileUrl(fixture, 1, 1, 0), `/api/webgis/v1/basemaps/${id}/r/3/tiles/1/1/0`);
assert.equal(logic.buildBasemapTileUrl(fixture, 1, 2, 0), null);
assert.equal(logic.buildBasemapTileUrl(fixture, 1, -1, 0), null);
assert.equal(logic.buildBasemapTileUrl(fixture, 1.5, 1, 0), null);
assert.equal(logic.buildBasemapTileUrl(fixture, 2, 0, 0), null);
assert.ok(!logic.buildBasemapTileUrl(fixture, 0, 0, 0).includes('http'));

// BM-T03: limits are inclusive and enforced independently from matrixSize.
const limited = {
  ...fixture, levels: [{ level: 0, resolution: 1000, origin: [-300000, 300000], tileSize: [256, 256], matrixSize: [3, 2], limits: [1, 0, 2, 0] }],
  extent: [-300000, 0, 300000, 300000],
};
assert.equal(logic.isTileWithinBasemap(limited, 0, 1, 0), true);
assert.equal(logic.isTileWithinBasemap(limited, 0, 0, 0), false);
assert.equal(logic.isTileWithinBasemap(limited, 0, 1, 1), false);
assert.equal(logic.isTileWithinBasemap(limited, 0, 2, 0), true);

// Valid-level mapping is derived from resolutions, not local index == map zoom.
const deep = {
  ...fixture,
  levels: [10, 11, 12].map((z, index) => ({
    level: index, resolution: 156543.03392804097 / 2 ** z, origin: fixture.levels[0].origin,
    tileSize: [256, 256], matrixSize: [2 ** z, 2 ** z], limits: [0, 0, 2 ** z - 1, 2 ** z - 1],
  })),
};
const range = logic.basemapZoomRange(deep);
assert.ok(Math.abs(range.minZoom - 10) < 1e-9);
assert.ok(Math.abs(range.maxZoom - 12) < 1e-9);
assert.equal(logic.isViewOutsideBasemap(fixture, [0, 0, 10, 10]), false);
assert.equal(logic.isViewOutsideBasemap(fixture, [30_000_000, 30_000_000, 31_000_000, 31_000_000]), true);

// BM-T09: explicit null, missing key, invalid id and system compatibility are distinct.
const validProfile = { center: [51.4, 35.7], zoom: 7, extraKey: { keep: true }, basemapId: id };
assert.deepEqual(logic.resolveProfileBasemap(validProfile, [fixture], { basemapId: null }), { basemapId: id, state: 'selected' });
assert.deepEqual(logic.resolveProfileBasemap({ basemapId: null }, [fixture], { basemapId: id }), { basemapId: null, state: 'explicit-none' });
assert.deepEqual(logic.resolveProfileBasemap({ zoom: 7 }, [fixture], { basemapId: id }), { basemapId: id, state: 'system-compatible' });
assert.deepEqual(logic.resolveProfileBasemap({ zoom: 7 }, [fixture], { zoom: 5 }), { basemapId: null, state: 'missing-none' });
assert.deepEqual(logic.resolveProfileBasemap({ zoom: 7 }, [fixture], { basemapId: null }), { basemapId: null, state: 'missing-none' });
assert.deepEqual(logic.resolveProfileBasemap({}, [fixture], {}), { basemapId: null, state: 'missing-none' });
assert.deepEqual(logic.resolveProfileBasemap({}, [fixture], { basemapId: 'deleted-id' }), { basemapId: null, state: 'missing-none' });
for (const bad of ['deleted-id', 42, '', undefined]) {
  const resolved = logic.resolveProfileBasemap({ basemapId: bad }, [fixture], { basemapId: id });
  assert.equal(resolved.basemapId, null);
  assert.equal(resolved.state, 'invalid');
  assert.equal(resolved.message, logic.BASEMAP_UNAVAILABLE_MESSAGE);
}
// System profile itself missing the key must not recursively fall back to itself.
assert.deepEqual(logic.resolveProfileBasemap({ zoom: 5 }, [fixture], undefined), { basemapId: null, state: 'missing-none' });

// Other keys survive a save; basemapId becomes the single source of truth.
const merged = logic.buildProfileContent(validProfile, { basemapId: null, center: [50, 36], zoom: 8 });
assert.deepEqual(merged.extraKey, { keep: true });
assert.equal(merged.basemapId, null);
assert.equal(merged.zoom, 8);
assert.ok(!('basemapCode' in merged));
const legacy = { basemapCode: 'old-code', basemapId: id, labels: { a: true } };
assert.deepEqual(logic.buildProfileContent(legacy, { basemapId: null }).labels, { a: true });
assert.ok(!('basemapCode' in logic.buildProfileContent(legacy, { basemapId: null })));

// Startup chooses personal default, otherwise system.
const profiles = [
  { id: 'sys', name: 'system', description: '', isSystem: true, isDefault: false, isOwner: false, createdAtUtc: '', updatedAtUtc: '' },
  { id: 'p1', name: 'mine', description: '', isSystem: false, isDefault: false, isOwner: true, createdAtUtc: '', updatedAtUtc: '' },
  { id: 'p2', name: 'default', description: '', isSystem: false, isDefault: true, isOwner: true, createdAtUtc: '', updatedAtUtc: '' },
];
assert.equal(logic.resolveStartupProfile(profiles).id, 'p2');
assert.equal(logic.resolveStartupProfile(profiles.slice(0, 2)).id, 'sys');
assert.equal(logic.resolveStartupProfile([]), null);

console.log('basemapLogic: all assertions passed');

// ---- exportLogic (whole network + drawn polygon export helpers) ----
const exportSource = path.join(root, 'src', 'exportLogic.ts');
const exportOutput = path.join(outputDir, 'exportLogic.mjs');
const exportCompiled = ts.transpileModule(fs.readFileSync(exportSource, 'utf8'), {
  compilerOptions: { module: ts.ModuleKind.ESNext, target: ts.ScriptTarget.ES2022 },
  fileName: exportSource,
});
fs.writeFileSync(exportOutput, exportCompiled.outputText);
const exportLogic = await import(pathToFileURL(exportOutput).href + `?t=${Date.now()}`);

assert.equal(exportLogic.EXPORT_FORMATS.length, 5);
assert.deepEqual(exportLogic.EXPORT_FORMATS.map((f) => f.value), ['kmz', 'kml', 'shp', 'gdb', 'geojson']);
assert.equal(exportLogic.exportExtension('shp'), 'zip');
assert.equal(exportLogic.exportExtension('gdb'), 'zip');
assert.equal(exportLogic.exportExtension('kmz'), 'kmz');
assert.equal(exportLogic.exportFilename('towers', 'kmz'), 'towers.kmz');
assert.equal(exportLogic.exportFilename('towers', 'shp'), 'towers_shp.zip');
assert.equal(exportLogic.exportFilename('network', 'gdb'), 'network_gdb.zip');
assert.equal(exportLogic.exportFilename('network', 'geojson'), 'network.geojson');
assert.equal(exportLogic.exportFilename('network_selection', 'kml'), 'network_selection.kml');

assert.equal(exportLogic.filenameFromContentDisposition('attachment; filename=network.geojson; filename*=UTF-8\'\'network.geojson'), 'network.geojson');
assert.equal(exportLogic.filenameFromContentDisposition('attachment; filename="network_selection.kmz"'), 'network_selection.kmz');
assert.equal(exportLogic.filenameFromContentDisposition("attachment; filename*=UTF-8''%D8%AA%D8%AC%D9%87%DB%8C%D8%B2%D8%A7%D8%AA.geojson"), 'تجهیزات.geojson');
assert.equal(exportLogic.filenameFromContentDisposition(null), null);
assert.equal(exportLogic.filenameFromContentDisposition(''), null);

const polygon = { type: 'Polygon', coordinates: [[[51.39, 35.70], [51.41, 35.70], [51.41, 35.72], [51.39, 35.72], [51.39, 35.70]]] };
assert.equal(exportLogic.isExportablePolygon(polygon), true);
assert.equal(exportLogic.isExportablePolygon({ type: 'Point', coordinates: [51.4, 35.7] }), false);
assert.equal(exportLogic.isExportablePolygon({ type: 'Polygon', coordinates: [[[51.39, 35.70], [51.41, 35.70], [51.39, 35.70]]] }), false);
assert.equal(exportLogic.isExportablePolygon(null), false);

assert.deepEqual(exportLogic.exportRequestBody(polygon), { geometry: polygon });
assert.deepEqual(exportLogic.exportRequestBody(polygon, []), { geometry: polygon });
assert.deepEqual(exportLogic.exportRequestBody(polygon, ['layer-1']), { geometry: polygon, layerIds: ['layer-1'] });

assert.equal(exportLogic.previewTotal({ total: 7, layers: [] }), 7);
assert.equal(exportLogic.previewTotal({ layers: [{ count: 2 }, { count: 5 }] }), 7);
assert.equal(exportLogic.previewTotal(null), 0);
assert.equal(exportLogic.EXPORT_SCOPE_HINTS.network.includes('همه لایه‌ها'), true);

console.log('exportLogic: all assertions passed');
