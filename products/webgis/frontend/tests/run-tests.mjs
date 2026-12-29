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

// Personal maps: each user only sees own maps + system default, and saving by an own map name updates that map.
const othersMap = { id: 'other', name: 'mine', description: '', isSystem: false, isDefault: true, isOwner: false, createdAtUtc: '', updatedAtUtc: '' };
const allProfiles = [...profiles, othersMap];
const selectable = logic.selectableProfiles(allProfiles);
assert.deepEqual(selectable.own.map((p) => p.id), ['p1', 'p2']);
assert.equal(selectable.system.id, 'sys');
assert.equal(logic.findOwnProfileByName(allProfiles, '  MINE ').id, 'p1');
assert.equal(logic.findOwnProfileByName(allProfiles, 'default').id, 'p2');
assert.equal(logic.findOwnProfileByName(allProfiles, '   '), null);
assert.equal(logic.findOwnProfileByName([profiles[0], othersMap], 'mine'), null);
assert.equal(logic.normalizeProfileName('  نقشه من  '), 'نقشه من');

// Personal symbology: profile overrides sit on top of catalog styles and stored JSON is whitelisted.
const baseStyle = { color: '#0b6272', strokeColor: '#084b58', strokeWidth: 2, radius: 6, markerShape: 'circle', lineDash: 'solid', hatchPattern: 'none' };
const storedStyles = logic.normalizeProfileStyles({
  l1: { color: '#ff0000', radius: 11, markerImage: 'data:image/png;base64,AAAA', bogus: 1 },
  l2: { color: 'url(javascript:alert(1))', strokeWidth: 'wide', markerImage: 'https://evil.example/x.png', markerShape: 'nope' },
  l3: 'not-an-object',
});
assert.deepEqual(storedStyles.l1, { color: '#ff0000', radius: 11, markerImage: 'data:image/png;base64,AAAA' });
assert.ok(!('l2' in storedStyles));
assert.ok(!('l3' in storedStyles));
assert.deepEqual(logic.resolveLayerStyle('l1', baseStyle, storedStyles), { ...baseStyle, color: '#ff0000', radius: 11, markerImage: 'data:image/png;base64,AAAA' });
assert.deepEqual(logic.resolveLayerStyle('l2', baseStyle, storedStyles), baseStyle);
assert.deepEqual(logic.resolveLayerStyle('missing', baseStyle, storedStyles), baseStyle);
assert.deepEqual(logic.resolveLayerStyle('l1', baseStyle, null), baseStyle);
assert.deepEqual(logic.mergeLayerStyle(baseStyle, { color: '#fff' }), { ...baseStyle, color: '#fff' });
assert.equal(logic.MAX_PROFILE_CONTENT_LENGTH, 2 * 1024 * 1024);
assert.deepEqual(logic.normalizeProfileStyles({ l1: { markerImage: 'data:image/png;base64,' + 'A'.repeat(logic.MAX_MARKER_IMAGE_LENGTH) } }), {});
assert.deepEqual(logic.normalizeProfileStyles(null), {});
assert.deepEqual(logic.normalizeProfileStyles([]), {});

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

// ---- searchLogic (simple layer/field/value search + SQL-like attribute query) ----
const searchSource = path.join(root, 'src', 'searchLogic.ts');
const searchOutput = path.join(outputDir, 'searchLogic.mjs');
const searchCompiled = ts.transpileModule(fs.readFileSync(searchSource, 'utf8'), {
  compilerOptions: { module: ts.ModuleKind.ESNext, target: ts.ScriptTarget.ES2022 },
  fileName: searchSource,
});
fs.writeFileSync(searchOutput, searchCompiled.outputText);
const search = await import(pathToFileURL(searchOutput).href + `?t=${Date.now()}`);

const types = {
  tower: {
    id: 't-tower', title: 'دکل انتقال',
    schema: {
      id: 's-tower', number: 1, fields: [
        { key: 'height_m', title: 'ارتفاع دکل', type: 'decimal', required: true },
        { key: 'material', title: 'جنس دکل', type: 'enum', required: true, enumValues: [{ code: 'steel', title: 'فولادی' }, { code: 'concrete', title: 'بتنی' }] },
        { key: 'voltage_kv', title: 'سطح ولتاژ', type: 'integer', required: true },
        { key: 'energized', title: 'برقدار', type: 'boolean', required: false },
      ],
    },
  },
  line: {
    id: 't-line', title: 'خط انتقال',
    schema: {
      id: 's-line', number: 2, fields: [
        { key: 'voltage_kv', title: 'سطح ولتاژ', type: 'integer', required: true },
        { key: 'length_km', title: 'طول خط', type: 'decimal', required: true },
        { key: 'conductor', title: 'نوع هادی', type: 'string', required: true },
      ],
    },
  },
  substation: {
    id: 't-sub', title: 'پست انتقال',
    schema: {
      id: 's-sub', number: 3, fields: [
        { key: 'voltage_kv', title: 'سطح ولتاژ', type: 'integer', required: true },
        { key: 'capacity_mva', title: 'ظرفیت پست', type: 'decimal', required: true },
        { key: 'ownership', title: 'نوع مالکیت', type: 'enum', required: true, enumValues: [{ code: 'regional', title: 'شرکت برق منطقه‌ای' }, { code: 'private', title: 'بخش خصوصی' }] },
      ],
    },
  },
};
const layers = {
  'l-towers': { id: 'l-towers', title: 'دکل‌های انتقال', typeId: 'tower' },
  'l-lines': { id: 'l-lines', title: 'خطوط انتقال هوایی', typeId: 'line' },
  'l-subs': { id: 'l-subs', title: 'پست‌های انتقال', typeId: 'substation' },
};
const searchCtx = { layerById: new Map(Object.entries(layers)), typeById: new Map(Object.entries(types)) };
const makeFeature = (id, layerId, businessCode, attrs, extra = {}) => {
  const layer = layers[layerId];
  const type = types[layer.typeId];
  return {
    type: 'Feature', id, geometry: null,
    properties: {
      id, typeId: type.id, typeCode: type.id, layerId, layerCode: layer.id,
      areaId: 'a1', areaCode: 'AM-01', areaTitle: 'امور مرکزی تهران',
      businessCode, state: 'Active', attrs, revision: 3, isLocal: false, ...extra,
    },
  };
};
const t1 = makeFeature('f1', 'l-towers', 'T-001', { height_m: 45, material: 'steel', voltage_kv: 230, energized: true });
const t2 = makeFeature('f2', 'l-towers', 'T-002', { height_m: 60.5, material: 'concrete', voltage_kv: 400, energized: false });
const l1 = makeFeature('f3', 'l-lines', 'L-001', { voltage_kv: 230, length_km: 12.5, conductor: 'ACSR 400' });
const l2 = makeFeature('f4', 'l-lines', 'L-002', { voltage_kv: 400, length_km: 80, conductor: 'ACSR 240' });
const s1 = makeFeature('f5', 'l-subs', 'S-001', { voltage_kv: 400, capacity_mva: 500, ownership: 'regional' });
const s2 = makeFeature('f6', 'l-subs', 'S-002', { voltage_kv: 230, capacity_mva: 160, ownership: 'private' });
const allFeatures = [t1, t2, l1, l2, s1, s2];
const ids = (list) => list.map((item) => item.id);

assert.deepEqual(search.getSearchFields(layers['l-towers'], types.tower).map((f) => f.key), ['businessCode', 'areaTitle', 'typeTitle', 'layerTitle', 'state', 'height_m', 'material', 'voltage_kv', 'energized']);
assert.deepEqual(search.operatorsForField('enum'), ['equals', 'notEquals']);
assert.ok(search.operatorsForField('integer').includes('gte'));
assert.ok(search.operatorsForField('string').includes('contains'));
assert.ok(!search.operatorsForField('boolean').includes('contains'));
assert.ok(search.getKnownFieldKeys(searchCtx).includes('conductor'));

// Simple mode: one layer/field/value, enum title or code, numeric comparison, text operators.
assert.deepEqual(ids(search.runSimpleSearch(allFeatures, { layerId: 'l-towers', fieldKey: 'material', operator: 'equals', value: 'فولادی' }, searchCtx)), ['f1']);
assert.deepEqual(ids(search.runSimpleSearch(allFeatures, { layerId: 'l-towers', fieldKey: 'material', operator: 'equals', value: 'steel' }, searchCtx)), ['f1']);
assert.deepEqual(ids(search.runSimpleSearch(allFeatures, { layerId: 'l-towers', fieldKey: 'voltage_kv', operator: 'gte', value: '400' }, searchCtx)), ['f2']);
assert.deepEqual(ids(search.runSimpleSearch(allFeatures, { layerId: 'l-towers', fieldKey: 'businessCode', operator: 'contains', value: 't-00' }, searchCtx)), ['f1', 'f2']);
assert.deepEqual(ids(search.runSimpleSearch(allFeatures, { layerId: 'l-towers', fieldKey: 'businessCode', operator: 'startsWith', value: 'T-00' }, searchCtx)), ['f1', 'f2']);
assert.deepEqual(ids(search.runSimpleSearch(allFeatures, { layerId: 'l-towers', fieldKey: 'energized', operator: 'equals', value: 'بله' }, searchCtx)), ['f1']);
assert.deepEqual(ids(search.runSimpleSearch(allFeatures, { layerId: 'l-towers', fieldKey: 'areaTitle', operator: 'contains', value: 'مرکزی' }, searchCtx)), ['f1', 'f2']);
assert.deepEqual(ids(search.runSimpleSearch(allFeatures, { layerId: 'l-lines', fieldKey: 'conductor', operator: 'endsWith', value: '240' }, searchCtx)), ['f4']);
assert.deepEqual(search.runSimpleSearch(allFeatures, { layerId: 'l-towers', fieldKey: 'material', operator: 'equals', value: 'wood' }, searchCtx), []);
assert.throws(() => search.runSimpleSearch(allFeatures, { layerId: 'l-towers', fieldKey: 'conductor', operator: 'equals', value: 'x' }, searchCtx), /وجود ندارد/);
assert.throws(() => search.runSimpleSearch(allFeatures, { layerId: 'l-towers', fieldKey: 'businessCode', operator: 'contains', value: '   ' }, searchCtx), /مقدار/);
assert.throws(() => search.runSimpleSearch(allFeatures, { layerId: 'l-towers', fieldKey: 'voltage_kv', operator: 'gt', value: 'abc' }, searchCtx), /عددی/);
assert.throws(() => search.runSimpleSearch(allFeatures, { layerId: 'l-towers', fieldKey: 'businessCode', operator: 'contains', value: 'x' }, { ...searchCtx, layerById: new Map() }), /لایه/);

// Advanced mode: comparisons, boolean logic/precedence, parentheses, LIKE/IN/BETWEEN/NULL/NOT.
const adv = (query, layerId) => ids(search.runAdvancedSearch(allFeatures, query, layerId, searchCtx));
assert.deepEqual(adv('voltage_kv >= 230 AND voltage_kv < 400'), ['f1', 'f3', 'f6']);
assert.deepEqual(adv('voltage_kv >= 230 AND voltage_kv < 400', 'l-towers'), ['f1']);
assert.deepEqual(adv("material = 'steel' OR capacity_mva BETWEEN 400 AND 600"), ['f1', 'f5']);
assert.deepEqual(adv('material = فولادی'), ['f1']);
assert.deepEqual(adv("ownership IN ('regional', 'private') AND voltage_kv = 400"), ['f5']);
assert.deepEqual(adv("conductor LIKE 'ACSR%' AND length_km > 70"), ['f4']);
assert.deepEqual(adv("conductor NOT LIKE 'ACSR%'"), []);
assert.deepEqual(adv("conductor NOT LIKE 'ACSR 2%'", 'l-lines'), ['f3']);
assert.deepEqual(adv('height_m IS NOT NULL'), ['f1', 'f2']);
assert.deepEqual(adv('height_m IS NULL'), ['f3', 'f4', 'f5', 'f6']);
assert.deepEqual(adv("NOT material = 'steel' AND height_m IS NOT NULL"), ['f2']);
assert.deepEqual(adv("material = 'concrete' AND (voltage_kv = 230 OR voltage_kv = 400)"), ['f2']);
assert.deepEqual(adv("voltage_kv = 400 OR voltage_kv = 230 AND material = 'concrete'"), ['f2', 'f4', 'f5']);
assert.deepEqual(adv("state != 'Inactive' AND businessCode LIKE 'S-%'"), ['f5', 'f6']);
assert.deepEqual(adv("voltage_kv IN (230, 400) AND layerTitle = 'پست‌های انتقال'"), ['f5', 'f6']);
assert.deepEqual(adv('energized = true'), ['f1']);
assert.deepEqual(adv("energized = 'خیر'"), ['f2']);
assert.deepEqual(adv('height_m BETWEEN 45 AND 61'), ['f1', 'f2']);
assert.deepEqual(adv("material NOT IN ('steel')"), ['f2']);
assert.deepEqual(adv('voltage_kv <> 400', 'l-towers'), ['f1']);
assert.deepEqual(adv("voltage_kv != 400 AND state = 'Active'"), ['f1', 'f3', 'f6']);
for (const bad of ['', '   ', 'voltage_kv', 'voltage_kv =', 'nope = 1', 'voltage_kv = 230 AND', '(voltage_kv = 230', "material = 'steel", 'voltage_kv = 230; DROP TABLE features', 'voltage_kv IN ()', 'voltage_kv = 230 extra']) {
  assert.throws(() => search.runAdvancedSearch(allFeatures, bad, null, searchCtx), search.SearchQueryError, bad);
}
assert.equal(new search.SearchQueryError('x').name, 'SearchQueryError');

// ---- advanced attribute table: per-column filters on every field + row grouping ----
const tableColumns = [
  { key: 'businessCode', title: 'کد شناسایی', type: 'string' },
  { key: 'areaTitle', title: 'امور', type: 'string' },
  { key: 'layerTitle', title: 'لایه', type: 'string' },
  { key: 'field-height_m', valueKey: 'height_m', title: 'ارتفاع دکل (متر)', type: 'decimal' },
  { key: 'field-material', valueKey: 'material', title: 'جنس دکل', type: 'enum', enumValues: [{ code: 'steel', title: 'فولادی' }, { code: 'concrete', title: 'بتنی' }] },
  { key: 'field-energized', valueKey: 'energized', title: 'برقدار', type: 'boolean' },
  { key: 'extra-note', valueKey: 'note', title: 'note', type: 'string' },
];
const tableRows = [
  { key: 'r1', id: 'r1', businessCode: 'T-001', areaTitle: 'امور مرکزی تهران', layerTitle: 'دکل‌های انتقال', attrs: { height_m: 45, material: 'steel', energized: true, note: 'A' } },
  { key: 'r2', id: 'r2', businessCode: 'T-002', areaTitle: 'امور مرکزی تهران', layerTitle: 'دکل‌های انتقال', attrs: { height_m: 60.5, material: 'concrete', energized: false } },
  { key: 'r3', id: 'r3', businessCode: 'S-001', areaTitle: 'امور شرق تهران', layerTitle: 'پست‌های انتقال', attrs: { height_m: 45, material: 'steel' } },
];
const rowKeys = (list) => list.map((item) => item.key);
const tableFilter = (filters) => rowKeys(search.filterTableRows(tableRows, filters, tableColumns));

assert.ok(search.operatorsForColumn('string').includes('contains'));
assert.ok(search.operatorsForColumn('string').includes('isEmpty'));
assert.ok(!search.operatorsForColumn('string').includes('gt'));
assert.ok(search.operatorsForColumn('integer').includes('gte'));
assert.ok(search.operatorsForColumn('decimal').includes('isEmpty'));
assert.deepEqual(search.operatorsForColumn('enum'), ['equals', 'notEquals', 'isEmpty', 'isNotEmpty']);
assert.deepEqual(search.operatorsForColumn('boolean'), ['equals', 'notEquals', 'isEmpty', 'isNotEmpty']);
assert.equal(search.columnValue(tableRows[0], 'businessCode'), 'T-001');
assert.equal(search.columnValue(tableRows[0], 'height_m'), 45);
assert.equal(search.columnValue(tableRows[1], 'note'), undefined);
assert.equal(search.displayColumnValue(tableColumns[4], 'steel'), 'فولادی');
assert.equal(search.displayColumnValue(tableColumns[5], false), 'خیر');
assert.equal(search.displayColumnValue(tableColumns[0], '  '), '—');

assert.deepEqual(tableFilter([{ key: 'businessCode', operator: 'contains', value: 't-00' }]), ['r1', 'r2']);
assert.deepEqual(tableFilter([{ key: 'businessCode', operator: 'startsWith', value: 'S-' }]), ['r3']);
assert.deepEqual(tableFilter([{ key: 'field-height_m', operator: 'gte', value: '50' }]), ['r2']);
assert.deepEqual(tableFilter([{ key: 'field-material', operator: 'equals', value: 'فولادی' }]), ['r1', 'r3']);
assert.deepEqual(tableFilter([{ key: 'field-energized', operator: 'equals', value: 'خیر' }]), ['r2']);
assert.deepEqual(tableFilter([{ key: 'field-energized', operator: 'isEmpty' }]), ['r3']);
assert.deepEqual(tableFilter([{ key: 'extra-note', operator: 'isNotEmpty' }]), ['r1']);
assert.deepEqual(tableFilter([{ key: 'extra-note', operator: 'notEquals', value: 'A' }]), ['r2', 'r3']);
assert.deepEqual(tableFilter([
  { key: 'areaTitle', operator: 'contains', value: 'تهران' },
  { key: 'field-height_m', operator: 'equals', value: '45' },
]), ['r1', 'r3']);
assert.deepEqual(tableFilter([{ key: 'businessCode', operator: 'contains', value: '   ' }]), ['r1', 'r2', 'r3']);
assert.deepEqual(tableFilter([{ key: 'no-such-column', operator: 'equals', value: 'x' }]), ['r1', 'r2', 'r3']);
assert.deepEqual(search.distinctTableValues(tableRows, tableColumns[4]), [
  { value: 'concrete', label: 'بتنی', count: 1 },
  { value: 'steel', label: 'فولادی', count: 2 },
]);
assert.ok(search.compareColumnValues(tableColumns[0], 'T-001', 'T-002') < 0);
assert.ok(search.compareColumnValues(tableColumns[3], 45, 60.5) < 0);
assert.ok(search.compareColumnValues(tableColumns[3], undefined, 45) > 0);

const byArea = search.groupTableRows(tableRows, ['areaTitle'], tableColumns);
assert.equal(byArea.length, 2);
assert.equal(search.isTableGroupRow(byArea[0]), true);
assert.equal(search.isTableGroupRow(byArea[0].children[0]), false);
assert.deepEqual(byArea.map((group) => [group.valueLabel, group.count]), [['امور شرق تهران', 1], ['امور مرکزی تهران', 2]]);
assert.deepEqual(rowKeys(byArea[1].children), ['r1', 'r2']);
assert.equal(byArea[1].fieldTitle, 'امور');

const nested = search.groupTableRows(tableRows, ['areaTitle', 'field-material'], tableColumns);
const central = nested[1];
assert.equal(central.children.length, 2);
assert.deepEqual(central.children.map((group) => [search.isTableGroupRow(group), group.valueLabel, group.count]), [
  [true, 'بتنی', 1], [true, 'فولادی', 1],
]);
assert.deepEqual(rowKeys(central.children[0].children), ['r2']);
assert.deepEqual(rowKeys(central.children[1].children), ['r1']);
assert.notEqual(central.children[0].key, central.children[1].key);
assert.deepEqual(search.groupTableRows(tableRows, [], tableColumns), tableRows);
assert.deepEqual(search.groupTableRows(tableRows, ['missing'], tableColumns), tableRows);
console.log('searchLogic: all assertions passed');

// ---- pdfExport (current-view PDF wrapper) ----
const pdfSource = path.join(root, 'src', 'pdfExport.ts');
const pdfOutput = path.join(outputDir, 'pdfExport.mjs');
const pdfCompiled = ts.transpileModule(fs.readFileSync(pdfSource, 'utf8'), {
  compilerOptions: { module: ts.ModuleKind.ESNext, target: ts.ScriptTarget.ES2022 },
  fileName: pdfSource,
});
fs.writeFileSync(pdfOutput, pdfCompiled.outputText);
const pdf = await import(pathToFileURL(pdfOutput).href + `?t=${Date.now()}`);

const jpeg = new Uint8Array([0xff, 0xd8, 0xff, 0xe0, 1, 2, 3, 4, 0xff, 0xd9]);
const pdfBytes = pdf.buildMapPdf({ jpeg, width: 800, height: 600 });
const pdfText = Buffer.from(pdfBytes).toString('latin1');
assert.equal(pdfText.slice(0, 8), '%PDF-1.4');
assert.ok(pdfText.includes('/Type /Catalog'));
assert.ok(pdfText.includes('/Type /Pages /Kids [3 0 R] /Count 1'));
assert.ok(pdfText.includes('/MediaBox [0 0 841.89 631.42]'));
assert.ok(pdfText.includes('/Width 800 /Height 600'));
assert.ok(pdfText.includes('/Filter /DCTDecode /Length 10 >>'));
assert.ok(pdfText.includes('/Length ' + 'q\n841.89 0 0 631.42 0 0 cm\n/Im0 Do\nQ\n'.length + ' >>'));
assert.ok(pdfText.includes('stream\n' + Buffer.from(jpeg).toString('latin1') + '\nendstream'));
const startxref = Number(/startxref\n(\d+)\n%%EOF\n$/.exec(pdfText)[1]);
assert.equal(pdfText.slice(startxref, startxref + 4), 'xref');
const xrefEntries = pdfText.slice(startxref).split('\n').filter((line) => /^\d{10} \d{5} n $/.test(line));
assert.equal(xrefEntries.length, 5);
xrefEntries.forEach((entry, index) => {
  const offset = Number(entry.slice(0, 10));
  assert.ok(pdfText.startsWith(`${index + 1} 0 obj\n`, offset), `xref offset for object ${index + 1}`);
});
assert.ok(pdfText.includes('trailer\n<< /Size 6 /Root 1 0 R >>'));
const portraitText = Buffer.from(pdf.buildMapPdf({ jpeg, width: 600, height: 800 })).toString('latin1');
assert.ok(portraitText.includes('/MediaBox [0 0 595.28 793.71]'));
assert.deepEqual(pdf.jpegBytesFromDataUrl(`data:image/jpeg;base64,${Buffer.from(jpeg).toString('base64')}`), jpeg);
assert.throws(() => pdf.jpegBytesFromDataUrl('data:image/png;base64,' + Buffer.from(jpeg).toString('base64')));
assert.throws(() => pdf.jpegBytesFromDataUrl('data:image/jpeg;base64,' + Buffer.from([1, 2, 3, 4]).toString('base64')));
assert.throws(() => pdf.buildMapPdf({ jpeg: new Uint8Array(), width: 10, height: 10 }));
assert.throws(() => pdf.buildMapPdf({ jpeg, width: 0, height: 10 }));
assert.equal(pdf.pdfFilename(new Date(2026, 11, 29, 10, 45, 5)), 'map-view-20261229-104505.pdf');
console.log('pdfExport: all assertions passed');

// ---- clientLogic (map client tools: basemaps, coordinates, geometry, ZIP/KML, monitoring) ----
const clientSource = path.join(root, 'src', 'map', 'clientLogic.ts');
const clientOutput = path.join(outputDir, 'clientLogic.mjs');
const clientCompiled = ts.transpileModule(fs.readFileSync(clientSource, 'utf8'), {
  compilerOptions: { module: ts.ModuleKind.ESNext, target: ts.ScriptTarget.ES2022 },
  fileName: clientSource,
});
fs.writeFileSync(clientOutput, clientCompiled.outputText);
const client = await import(pathToFileURL(clientOutput).href + `?t=${Date.now()}`);

// Basemap presets: all requested public providers are present and user-removed maps stay hidden until reset.
assert.deepEqual(client.PUBLIC_BASEMAP_PRESETS.map((b) => b.key), [
  'public:osm', 'public:google-road', 'public:google-standard', 'public:google-satellite',
  'public:google-terrain', 'public:google-hybrid', 'public:wikimedia',
]);
assert.ok(client.PUBLIC_BASEMAP_PRESETS.some((b) => b.titleEn === 'Google Road' && b.url.includes('lyrs=h')));
assert.ok(client.PUBLIC_BASEMAP_PRESETS.some((b) => b.titleEn === 'Google Hybrid' && b.url.includes('lyrs=y')));
assert.equal(client.visibleBasemapPresets(['public:wikimedia'], []).some((b) => b.key === 'public:wikimedia'), false);
assert.equal(client.visibleBasemapPresets(['public:wikimedia'], []).length, 6);
assert.equal(client.visibleBasemapPresets(undefined, ['org:x']).length, 7);
assert.equal(client.basemapTitle(client.PUBLIC_BASEMAP_PRESETS[0], 'en'), 'OpenStreetMap');

// View history: duplicate views ignored, forward history truncated, previous/next bounded.
const v1 = { center: [51.4, 35.7], zoom: 12, rotation: 0 };
const v2 = { center: [51.5, 35.7], zoom: 13, rotation: 0 };
const v3 = { center: [51.6, 35.7], zoom: 14, rotation: 0 };
let vh = client.pushViewHistory({ items: [], index: -1 }, v1);
assert.equal(client.pushViewHistory(vh, { ...v1 }).index, 0);
vh = client.pushViewHistory(vh, v2);
vh = client.pushViewHistory(vh, v3);
assert.equal(vh.items.length, 3);
let stepped = client.stepViewHistory(vh, -1);
assert.deepEqual(stepped.view, v2);
assert.equal(stepped.history.index, 1);
assert.equal(client.stepViewHistory(stepped.history, 1).view.zoom, 14);
assert.equal(client.stepViewHistory(vh, 1).view, null);
assert.equal(client.stepViewHistory({ items: [v1], index: 0 }, -1).view, null);
const branched = client.pushViewHistory(stepped.history, v3);
assert.equal(branched.items.length, 3);
assert.deepEqual(branched.items.map((item) => item.zoom), [12, 13, 14]);
assert.deepEqual(client.sanitizeViewSnapshot({ center: [51.4, 35.7], zoom: 99 }), { center: [51.4, 35.7], zoom: 21, rotation: 0 });
assert.equal(client.sanitizeViewSnapshot({ center: ['x', 35.7], zoom: 10 }), null);
assert.equal(client.sanitizeViewSnapshot(null), null);
assert.equal(client.replaceLastView({ items: [v1, v2], index: 1 }, v3).items[1].zoom, 14);

// Idle logout timers.
assert.equal(client.idleDeadline(1_000, 15), 1_000 + 900_000);
assert.equal(client.shouldWarnIdle(0, 14 * 60_000 - 1, 15), false);
assert.equal(client.shouldWarnIdle(0, 14 * 60_000, 15), true);
assert.equal(client.shouldWarnIdle(0, 15 * 60_000, 15), false);
assert.equal(client.shouldLogoutIdle(0, 15 * 60_000 - 1, 15), false);
assert.equal(client.shouldLogoutIdle(0, 15 * 60_000, 15), true);

// Coordinate conversions: WebMercator and UTM 39N round trips.
const [mx, my] = client.wgs84ToWebMercator(51.389, 35.6892);
assert.ok(Math.abs(mx - 5720586) < 1500);
assert.ok(Math.abs(my - 4258600) < 1500);
const [lonBack, latBack] = client.webMercatorToWgs84(mx, my);
assert.ok(Math.abs(lonBack - 51.389) < 1e-9 && Math.abs(latBack - 35.6892) < 1e-9);
const [ue, un, zone] = client.wgs84ToUtm(51.389, 35.6892);
assert.equal(zone, 39);
assert.ok(ue > 526000 && ue < 536000, `easting ${ue}`);
assert.ok(un > 3_949_000 && un < 3_951_000, `northing ${un}`);
const [ulon, ulat] = client.utmToWgs84(ue, un, 39, true);
assert.ok(Math.abs(ulon - 51.389) < 1e-6 && Math.abs(ulat - 35.6892) < 1e-6);
const [se, sn] = client.wgs84ToUtm(-58.3816, -34.6037);
assert.equal(se > 0 && sn > 0 && sn < 7_000_000, true);
const rows = client.coordinateRows(51.389, 35.6892);
assert.equal(rows.length, 4);
assert.equal(rows[0].system, 'wgs84');
assert.ok(rows[2].titleEn.includes('UTM zone 39N'));
assert.ok(rows[3].x.includes('E') && rows[3].y.includes('N'));
assert.equal(client.formatDms(51.5, 'E', 'W'), `51°30'00.00"E`);
assert.equal(client.formatDms(-0.25, 'N', 'S'), `0°15'00.00"S`);
assert.deepEqual(client.convertToWgs84('wgs84', 51.389, 35.6892), [51.389, 35.6892]);
assert.equal(client.convertToWgs84('wgs84', 200, 35), null);
assert.equal(client.convertToWgs84('webmercator', 9e9, 0), null);
assert.ok(Math.abs(client.convertToWgs84('utm39n', 535000, 3950000)[1] - client.utmToWgs84(535000, 3950000)[1]) < 1e-9);
assert.equal(client.convertToWgs84('webmercator', Number.NaN, 0), null);
const excel = client.excelTableHtml('مختصات', [{ key: 'system', title: 'سامانه' }, { key: 'x', title: 'X' }], rows);
assert.ok(excel.includes('<meta charset="utf-8">') && excel.includes('utm39n') && excel.includes('webmercator'));
assert.ok(client.excelTableHtml('t', [{ key: 'a', title: 'A' }], [{ a: '<script>' }]).includes('&lt;script&gt;'));

// Geometry tools.
const square = { type: 'Polygon', coordinates: [[[51.39, 35.70], [51.41, 35.70], [51.41, 35.72], [51.39, 35.72], [51.39, 35.70]]] };
assert.deepEqual(client.rectanglePolygon([51.39, 35.70], [51.41, 35.72]), square);
assert.equal(client.circlePolygon([51.4, 35.7], 1000, 16).coordinates[0].length, 17);
const translated = client.translateGeometryMeters(square, 111.32, 111.32);
assert.ok(Math.abs(translated.coordinates[0][0][0] - square.coordinates[0][0][0]) < 0.002);
assert.ok(Math.abs(translated.coordinates[0][0][1] - 35.701) < 0.00005);
const rotated = client.rotateGeometry(square, 90);
const origCenter = client.geometryCenter(square);
const rotCenter = client.geometryCenter(rotated);
assert.ok(Math.abs(origCenter[0] - rotCenter[0]) < 1e-9 && Math.abs(origCenter[1] - rotCenter[1]) < 1e-9);
const alphaAtCenter = Math.cos(origCenter[1] * Math.PI / 180);
assert.ok(Math.abs((rotated.coordinates[0][0][0] - origCenter[0]) - 0.01 / alphaAtCenter) < 1e-6);
const ortho = client.constrainOrtho({ type: 'LineString', coordinates: [[0, 0], [2, 1]] }, 'horizontal');
assert.deepEqual(ortho.coordinates, [[0, 0], [2, 0]]);
assert.deepEqual(client.constrainOrtho({ type: 'LineString', coordinates: [[0, 0], [2, 1]] }, 'vertical').coordinates, [[0, 0], [0, 1]]);
const offsetLine = client.offsetLine([[51.40, 35.70], [51.42, 35.70]], 100);
assert.ok(offsetLine[0][1] > 35.7008 && offsetLine[1][1] > 35.7008);
const rightLine = client.offsetLine([[51.40, 35.70], [51.42, 35.70]], -100);
assert.ok(rightLine[0][1] < 35.6992);
assert.equal(client.pointInPolygon(51.4, 35.71, square), true);
assert.equal(client.pointInPolygon(51.42, 35.71, square), false);
assert.equal(client.pointInPolygon(51.4, 35.71, null), false);
let draftSeq = 0;
const idFactory = () => `draft-${++draftSeq}`;
const drafts = [
  { id: 'a', name: 'A', geometry: square, changeType: 'new', color: '#0f766e', symbolAngle: 0, createdAt: 1 },
  { id: 'b', name: 'B', geometry: client.translateGeometryMeters(square, 4000, 0), changeType: 'new', color: '#0f766e', symbolAngle: 0, createdAt: 1 },
  { id: 'p', name: 'P', geometry: { type: 'Point', coordinates: [51.4, 35.7] }, changeType: 'new', color: '#0f766e', symbolAngle: 0, createdAt: 1 },
];
assert.equal(client.mergePolygonDrafts([drafts[0]], idFactory), null);
const mergedDrafts = client.mergePolygonDrafts(drafts, idFactory);
assert.equal(mergedDrafts.merged.geometry.type, 'MultiPolygon');
assert.equal(mergedDrafts.merged.geometry.coordinates.length, 2);
assert.equal(mergedDrafts.merged.changeType, 'merged');
assert.deepEqual(mergedDrafts.drafts.map((d) => d.id), ['p', mergedDrafts.merged.id]);
const pattern = client.patternDrafts([drafts[2]], 2, 3, 100, 100, idFactory);
assert.equal(pattern.length, 5);
assert.equal(pattern[0].name, 'P 1-2');
assert.ok(Math.abs(pattern[0].geometry.coordinates[0] - 51.4) < 0.002);
assert.equal(client.isScaleLocked({ enabled: false, minZoom: 12, maxZoom: 19 }, 8), false);
assert.equal(client.isScaleLocked({ enabled: true, minZoom: 12, maxZoom: 19 }, 8), true);
assert.equal(client.isScaleLocked({ enabled: true, minZoom: 12, maxZoom: 19 }, 15), false);

// Thematic maps by one/two fields with legend and overflow bucket.
const tf = (id, layerId, attrs) => ({ type: 'Feature', id, geometry: null, properties: { id, typeId: 't', typeCode: 't', layerId, layerCode: layerId, businessCode: `C-${id}`, state: 'Active', attrs, revision: 1, isLocal: false } });
const themeFeatures = [tf('f1', 'l1', { voltage_kv: 230, material: 'steel' }), tf('f2', 'l1', { voltage_kv: 400, material: 'steel' }), tf('f3', 'l2', { voltage_kv: 230, material: 'concrete' })];
const theme = client.buildThematic(themeFeatures, 'l1', { field1: 'voltage_kv' });
assert.equal(theme.legend.length, 2);
assert.ok(typeof theme.colors.f1 === 'string' && theme.colors.f1.startsWith('#'));
assert.notEqual(theme.colors.f1, theme.colors.f2);
assert.equal(theme.colors.f3, undefined);
const theme2 = client.buildThematic(themeFeatures, null, { field1: 'voltage_kv', field2: 'material' });
assert.equal(theme2.legend.length, 3);
assert.ok(theme2.legend.some((l) => l.label === '230 | steel'));
assert.equal(client.buildThematic(themeFeatures, null, { field1: '' }).legend.length, 0);
assert.deepEqual(client.uniqueFieldValues(themeFeatures, 'l1', 'voltage_kv'), [{ value: '230', count: 1 }, { value: '400', count: 1 }]);
assert.deepEqual(client.combineMatchSets([[themeFeatures[0], themeFeatures[1]], [themeFeatures[1], themeFeatures[2]]], 'AND').map((f) => f.id), ['f2']);
assert.deepEqual(client.combineMatchSets([[themeFeatures[0], themeFeatures[1]], [themeFeatures[1], themeFeatures[2]]], 'OR').map((f) => f.id), ['f1', 'f2', 'f3']);
assert.deepEqual(client.combineMatchSets([], 'AND'), []);

// ZIP writer: signatures, central directory and CRC are present.
const enc = new TextEncoder();
const zip = client.createZip([{ name: 'folder/hello.txt', data: enc.encode('hello') }, { name: 'doc.kml', data: enc.encode('<kml/>') }]);
const zview = new DataView(zip.buffer, zip.byteOffset, zip.byteLength);
assert.equal(zview.getUint32(0, true), 0x04034b50);
assert.equal(zip[zip.length - 12] | (zip[zip.length - 11] << 8), 2);
assert.ok(Buffer.from(zip).includes(Buffer.from('folder/hello.txt')));
assert.equal(client.crc32(enc.encode('123456789')), 0xcbf43926);

// KML / KMZ for mobile export: escaping, geometry types and metadata bundle.
const kml = client.buildKml([
  { id: 'towers', title: 'Towers & <test>', color: '#0f766e', features: [{ geometry: { type: 'Point', coordinates: [51.4, 35.7] }, properties: { businessCode: 'T-1', note: '<b>x</b>' } }] },
  { id: 'lines', title: 'Lines', color: '#dc2626', features: [{ geometry: { type: 'LineString', coordinates: [[51.4, 35.7], [51.41, 35.71]] }, properties: { businessCode: 'L-1' } }] },
]);
assert.ok(kml.includes('<kml xmlns="http://www.opengis.net/kml/2.2">'));
assert.ok(kml.includes('Towers &amp; &lt;test&gt;'));
assert.ok(kml.includes('&lt;b&gt;x&lt;/b&gt;'));
assert.ok(kml.includes('<Point><coordinates>51.4,35.7,0</coordinates></Point>'));
assert.ok(kml.includes('ff6e760f')); // KML alpha+BBGGRR for #0f766e
const kmz = client.buildMobileKmz([{ id: 'x', title: 'X', color: '#123456', features: [] }], { view: v1 });
assert.ok(Buffer.from(kmz).includes(Buffer.from('webgis-map.json')));
assert.ok(Buffer.from(kmz).includes(Buffer.from('doc.kml')));

// Monitoring logic: polygon filter, demo data integrity, escaped incident report.
assert.ok(client.DEFAULT_MONITORING.defects.length >= 10);
assert.ok(client.DEFAULT_MONITORING.incidents.length >= 6);
assert.ok(client.DEFAULT_MONITORING.gpsRoute.every(([lon, lat]) => lon > 50 && lon < 52 && lat > 35 && lat < 36));
const defectInCenter = client.DEFAULT_MONITORING.defects[0];
const aroundDefect = { type: 'Polygon', coordinates: [[[defectInCenter.lon - 0.001, defectInCenter.lat - 0.001], [defectInCenter.lon + 0.001, defectInCenter.lat - 0.001], [defectInCenter.lon + 0.001, defectInCenter.lat + 0.001], [defectInCenter.lon - 0.001, defectInCenter.lat + 0.001], [defectInCenter.lon - 0.001, defectInCenter.lat - 0.001]]] };
const filteredDefects = client.filterDefects({ ...client.DEFAULT_MONITORING, visitPolygon: aroundDefect }, true);
assert.equal(filteredDefects.some((d) => d.id === defectInCenter.id), true);
assert.ok(filteredDefects.every((d) => client.pointInPolygon(d.lon, d.lat, aroundDefect)));
assert.equal(client.filterDefects({ ...client.DEFAULT_MONITORING, visitPolygon: aroundDefect }, false).length, client.DEFAULT_MONITORING.defects.length);
assert.equal(client.monitoringReportRows(client.DEFAULT_MONITORING).length, 3);
const incidentHtml = client.buildIncidentReportHtml({ ...client.DEFAULT_MONITORING.incidents[0], titleEn: '<script>x</script>', descriptionEn: 'A & B' }, 'en');
assert.ok(incidentHtml.includes('&lt;script&gt;x&lt;/script&gt;'));
assert.ok(incidentHtml.includes('A &amp; B'));
assert.ok(incidentHtml.includes('dir="ltr"'));
assert.ok(client.buildIncidentReportHtml(client.DEFAULT_MONITORING.incidents[0], 'fa').includes('dir="rtl"'));
assert.equal(client.monitorSelectionId({ kind: 'defect', id: 'x' }), 'x');
assert.equal(client.monitorSelectionId(null), null);
assert.equal(client.safeFileStem('  نامه/تست:۱  '), 'نامه-تست-۱');
console.log('clientLogic: all assertions passed');
