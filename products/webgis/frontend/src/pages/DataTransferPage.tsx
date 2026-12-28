import { useEffect, useMemo, useRef, useState } from 'react';
import { Alert, Button, Card, Input, Segmented, Select, Tag, message } from 'antd';
import { AimOutlined, CloudDownloadOutlined, CloudUploadOutlined, DatabaseOutlined, SwapOutlined } from '@ant-design/icons';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { api, ApiError, CSRF_HEADER, downloadApiFile, ensureCsrf, getCookie } from '../api';
import type { AreaInfo, Catalog, Me } from '../types';
import { PERM } from '../types';
import { faNum, showApiError } from '../utils';
import { EXPORT_FORMATS, exportFilename, type ExportFormat, type ExportScope } from '../exportLogic';

type ImportResult = {
  layerId: string;
  code: string;
  title: string;
  typeId: string;
  geometryKind: string;
  featureCount: number;
  revision: number;
  areaTitle: string;
  sourceLayer: string;
  fields: { key: string; title: string; type: string }[];
};

function geometryLabel(kind: string): string {
  return kind === 'Point' ? 'نقطه' : kind === 'LineString' ? 'خط' : kind === 'Polygon' ? 'چندضلعی' : kind;
}

export default function DataTransferPage() {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const meQuery = useQuery({ queryKey: ['me'], queryFn: () => api<Me>('/api/v1/me') });
  const catalogQuery = useQuery({ queryKey: ['catalog'], queryFn: () => api<Catalog>('/api/v1/catalog') });
  const areasQuery = useQuery({ queryKey: ['areas'], queryFn: () => api<{ items: AreaInfo[] }>('/api/v1/areas') });
  const layers = useMemo(() => [...(catalogQuery.data?.layers ?? [])].sort((a, b) => (a.sortOrder ?? 0) - (b.sortOrder ?? 0)), [catalogQuery.data]);
  const areas = useMemo(() => areasQuery.data?.items ?? [], [areasQuery.data]);
  const canImport = !!meQuery.data?.permissions?.[PERM.FIELD_IMPORT];

  const [exportScope, setExportScope] = useState<ExportScope>('layer');
  const [exportLayerId, setExportLayerId] = useState<string | undefined>(undefined);
  const [exportFormat, setExportFormat] = useState<ExportFormat>('kmz');
  const [exporting, setExporting] = useState(false);
  const [importFile, setImportFile] = useState<File | null>(null);
  const [fileInputKey, setFileInputKey] = useState(0);
  const [importTitle, setImportTitle] = useState('');
  const [importAreaId, setImportAreaId] = useState<string | undefined>(undefined);
  const [sourceLayer, setSourceLayer] = useState('');
  const [importing, setImporting] = useState(false);
  const [importResult, setImportResult] = useState<ImportResult | null>(null);
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  useEffect(() => {
    if (!exportLayerId && layers.length > 0) setExportLayerId(layers[0].id);
  }, [layers, exportLayerId]);
  useEffect(() => {
    if (!importAreaId && areas.length > 0) setImportAreaId(areas[0].id);
  }, [areas, importAreaId]);

  const selectedExportLayer = layers.find((layer) => layer.id === exportLayerId);

  const downloadExport = async () => {
    if (exportScope === 'layer' && (!exportLayerId || !selectedExportLayer)) { message.warning('لایه موردنظر برای خروجی را انتخاب کنید'); return; }
    setExporting(true);
    try {
      const filename = exportScope === 'network'
        ? await downloadApiFile(`/api/v1/export/network?format=${encodeURIComponent(exportFormat)}`, {
          fallbackFilename: exportFilename('network', exportFormat),
        })
        : await downloadApiFile(`/api/v1/export/layers/${exportLayerId}?format=${encodeURIComponent(exportFormat)}`, {
          fallbackFilename: exportFilename(selectedExportLayer!.code, exportFormat),
        });
      message.success(`فایل خروجی «${filename}» آماده شد`);
    } catch (error) { showApiError(error); } finally { setExporting(false); }
  };

  const submitImport = async () => {
    if (!canImport) return;
    if (!importFile) { message.warning('ابتدا فایل ورودی را انتخاب کنید'); return; }
    if (!importAreaId) { message.warning('امور مقصد تجهیزات واردشده را انتخاب کنید'); return; }
    setImporting(true);
    setImportResult(null);
    try {
      const form = new FormData();
      form.append('file', importFile);
      if (importTitle.trim()) form.append('title', importTitle.trim());
      form.append('areaId', importAreaId);
      if (sourceLayer.trim()) form.append('sourceLayer', sourceLayer.trim());
      const send = async (forceCsrf: boolean) => {
        const token = (await ensureCsrf(forceCsrf)) ?? getCookie('webgis_csrf');
        const headers: Record<string, string> = { Accept: 'application/json' };
        if (token) headers[CSRF_HEADER] = token;
        return fetch('/api/v1/import/layers', { method: 'POST', credentials: 'include', headers, body: form });
      };
      let response = await send(false);
      if (response.status === 403) response = await send(true);
      if (!response.ok) {
        let payload: any = null;
        try { payload = await response.json(); } catch { /* non-json error */ }
        throw new ApiError(response.status, payload?.code ?? 'import_failed', payload?.detail ?? payload?.title ?? 'ورود داده ناموفق بود');
      }
      const result = await response.json() as ImportResult;
      setImportResult(result);
      message.success(`لایه «${result.title}» با ${faNum(result.featureCount)} عارضه وارد شد`);
      setImportFile(null);
      setImportTitle('');
      setSourceLayer('');
      setFileInputKey((value) => value + 1);
      await queryClient.invalidateQueries({ queryKey: ['catalog'] });
      await queryClient.invalidateQueries({ queryKey: ['areas'] });
    } catch (error) { showApiError(error); } finally { setImporting(false); }
  };

  return (
    <div className="data-transfer-page">
      <div className="page-head">
        <div>
          <h1 className="page-title">ورود و خروج داده‌های مکانی</h1>
          <p className="page-sub">انتقال داده‌ها بین WebGIS و فایل‌های GIS: خروجی یک لایه، خروجی کل شبکه، خروجی تجهیزات داخل پلیگون ترسیم‌شده روی نقشه، و ورود فایل‌های Shapefile، KML، KMZ، File Geodatabase (GDB) و MDB به‌صورت لایه جدید.</p>
        </div>
        <Tag icon={<SwapOutlined />} color="cyan" className="data-transfer-badge">تبدیل با GDAL/OGR</Tag>
      </div>

      <div className="data-transfer-grid">
        <Card className="page-card data-transfer-card" title={<span><CloudDownloadOutlined /> خروجی داده (Export)</span>}>
          <div className="form-field">
            <span className="map-field-label" id="export-scope-label">دامنه خروجی</span>
            <Segmented
              block aria-labelledby="export-scope-label" value={exportScope} onChange={(value) => setExportScope(value as ExportScope)}
              options={[
                { label: 'یک لایه', value: 'layer' },
                { label: `کل شبکه (${faNum(layers.length)} لایه)`, value: 'network' },
              ]}
            />
          </div>
          {exportScope === 'layer' ? (
            <div className="form-field">
              <label className="map-field-label" htmlFor="export-layer-select">لایه موردنظر</label>
              <Select
                id="export-layer-select" aria-label="انتخاب لایه برای خروجی" style={{ width: '100%' }} value={exportLayerId}
                onChange={setExportLayerId} loading={catalogQuery.isLoading} placeholder="انتخاب لایه"
                options={layers.map((layer) => ({ value: layer.id, label: `${layer.title} (${layer.code}) — ${geometryLabel(layer.geometryKind)}` }))}
              />
            </div>
          ) : (
            <Alert
              type="info" showIcon className="data-transfer-note"
              title="همه تجهیزات همه لایه‌ها در یک خروجی"
              description="همه تجهیزات منتشرشده همه لایه‌ها در امور قابل دسترسی شما در یک فایل گرفته می‌شوند. GeoJSON/KML/KMZ همه لایه‌ها را در یک فایل می‌آورند؛ GDB یک پایگاه‌داده چندلایه و Shapefile یک ZIP شامل یک Shapefile برای هر لایه است. ستون‌های layer_code، layer_title، type_code و type_title برای تفکیک لایه‌ها اضافه می‌شوند."
            />
          )}
          <div className="form-field">
            <label className="map-field-label" htmlFor="export-format-select">فرمت خروجی</label>
            <Select id="export-format-select" aria-label="انتخاب فرمت خروجی" style={{ width: '100%' }} value={exportFormat} onChange={(value) => setExportFormat(value as ExportFormat)} options={EXPORT_FORMATS} />
          </div>
          <Alert
            type="info" showIcon className="data-transfer-note"
            title="خروجی از داده‌های منتشرشده (reference) و فقط شامل تجهیزات امور قابل دسترسی شماست."
            description="ویژگی‌ها با ستون‌های business_code، area_code، area_title، state، revision و همه فیلدهای Attrs خروجی گرفته می‌شوند؛ در خروجی کل شبکه و محدوده ترسیمی ستون‌های layer_code، layer_title، type_code و type_title نیز اضافه می‌شوند. KML/KMZ/GeoJSON نام فیلدها را کامل نگه می‌دارند؛ Shapefile نام فیلدها را طبق استاندارد DBF به ۱۰ نویسه کوتاه می‌کند. خروجی MDB پشتیبانی نمی‌شود؛ برای خروجی از GDB یا Shapefile استفاده کنید."
          />
          <Button type="primary" icon={<CloudDownloadOutlined />} loading={exporting} disabled={exportScope === 'layer' && !selectedExportLayer} onClick={() => { void downloadExport(); }} block>
            {exportScope === 'network' ? 'دانلود خروجی کل شبکه' : 'دانلود خروجی'}
          </Button>
          <Button icon={<AimOutlined />} onClick={() => navigate('/app/map')} block>
            رسم پلیگون روی نقشه و خروجی تجهیزات داخل آن
          </Button>
          <div className="soft-text data-transfer-file-hint">برای خروجی محدوده دلخواه، در صفحه نقشه دکمه «خروجی داده» را بزنید، «رسم پلیگون» را انتخاب کنید و پس از رسم محدوده، فرمت را انتخاب و فایل را دانلود کنید. خروجی محدوده شامل همه لایه‌ها و تجهیزات داخل (یا متقاطع با) پلیگون در امور قابل دسترسی شماست.</div>
        </Card>

        <Card className="page-card data-transfer-card" title={<span><CloudUploadOutlined /> ورود داده (Import)</span>}>
          {!canImport ? (
            <Alert type="warning" showIcon title="مجوز ورود داده ندارید" description="برای ورود داده به مجوز WebGIS.Field.Import نیاز است (نقش مدیر WebGIS این مجوز را دارد). خروجی‌گیری برای شما در دسترس است." />
          ) : (
            <>
              <div className="form-field">
                <label className="map-field-label" htmlFor="import-file">فایل ورودی</label>
                <input
                  key={fileInputKey} ref={fileInputRef} id="import-file" type="file" aria-label="فایل ورودی داده مکانی"
                  accept=".zip,.kml,.kmz,.mdb,.geojson,.json" className="data-transfer-file"
                  onChange={(event) => setImportFile(event.target.files?.[0] ?? null)}
                />
                <div className="soft-text data-transfer-file-hint">
                  {importFile ? <>فایل انتخاب‌شده: <strong dir="ltr">{importFile.name}</strong> ({faNum(Math.ceil(importFile.size / 1024))} کیلوبایت)</> : 'Shapefile و GDB را به‌صورت ZIP آپلود کنید (Shapefile: zip شامل shp/shx/dbf/prj؛ GDB: zip پوشه .gdb). KML، KMZ، MDB و GeoJSON را مستقیم انتخاب کنید.'}
                </div>
              </div>
              <div className="form-field">
                <label className="map-field-label" htmlFor="import-title">عنوان لایه جدید (اختیاری)</label>
                <Input id="import-title" value={importTitle} onChange={(event) => setImportTitle(event.target.value)} placeholder="در صورت خالی بودن از نام فایل استفاده می‌شود" maxLength={200} />
              </div>
              <div className="form-field">
                <label className="map-field-label" htmlFor="import-area-select">امور تجهیزات واردشده</label>
                <Select
                  id="import-area-select" aria-label="انتخاب امور برای داده واردشده" style={{ width: '100%' }} value={importAreaId}
                  onChange={setImportAreaId} loading={areasQuery.isLoading} placeholder="انتخاب امور"
                  options={areas.map((area) => ({ value: area.id, label: `${area.title} (${area.code})` }))}
                />
                <div className="soft-text data-transfer-file-hint">همه عارضه‌های واردشده به این امور تخصیص می‌یابند؛ فقط امور قابل دسترسی شما نمایش داده می‌شود.</div>
              </div>
              <div className="form-field">
                <label className="map-field-label" htmlFor="import-source-layer">نام لایه مبدأ (اختیاری — برای GDB/MDB چندلایه)</label>
                <Input id="import-source-layer" dir="ltr" value={sourceLayer} onChange={(event) => setSourceLayer(event.target.value)} placeholder="خالی = اولین لایه برداری فایل" />
              </div>
              <Alert
                type="info" showIcon className="data-transfer-note"
                title="ورود داده یک لایه جدید می‌سازد"
                description="لایه جدید در گروه «داده‌های واردشده» با طرح‌واره خودکار از فیلدهای فایل (عدد، متن، بولی) ساخته می‌شود و همه عارضه‌ها در یک بازنگری جدید به‌صورت منتشرشده ثبت می‌شوند. محدودیت‌ها: هندسه‌های Multi چندبخشی و هندسه‌های مختلط پشتیبانی نمی‌شوند؛ فرمت MDB فقط برای ورود پشتیبانی می‌شود (GDAL PGeo خواندنی است)."
              />
              <Button type="primary" icon={<CloudUploadOutlined />} loading={importing} disabled={!importFile || !importAreaId} onClick={() => { void submitImport(); }} block>
                شروع ورود داده
              </Button>
            </>
          )}
          {importResult ? (
            <div className="data-transfer-result">
              <Alert
                type="success" showIcon title={`لایه «${importResult.title}» با موفقیت وارد شد`}
                description={
                  <div className="data-transfer-result-body">
                    <div>کد لایه: <strong dir="ltr">{importResult.code}</strong> · نوع هندسه: <strong>{geometryLabel(importResult.geometryKind)}</strong> · تعداد عارضه: <strong>{faNum(importResult.featureCount)}</strong></div>
                    <div>امور: <strong>{importResult.areaTitle}</strong> · لایه مبدأ: <strong dir="ltr">{importResult.sourceLayer}</strong> · بازنگری جدید: <strong>{faNum(importResult.revision)}</strong></div>
                    {importResult.fields.length > 0 ? <div className="data-transfer-fields">فیلدها: {importResult.fields.map((field) => <Tag key={field.key}>{field.title} ({field.type})</Tag>)}</div> : null}
                  </div>
                }
                action={<Button size="small" icon={<DatabaseOutlined />} onClick={() => navigate('/app/map')}>مشاهده در نقشه</Button>}
              />
            </div>
          ) : null}
        </Card>
      </div>
    </div>
  );
}
