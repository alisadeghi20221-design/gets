import { useMemo, useState } from 'react';
import { Alert, Button, Card, Checkbox, Input, InputNumber, Progress, Select, Space, Steps, Switch, Tag, message } from 'antd';
import { CheckCircleOutlined, DownloadOutlined, FileZipOutlined, InfoCircleOutlined, LineChartOutlined, MobileOutlined, SaveOutlined, TagOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { api } from '../../api';
import type { Catalog, EntityType, LayerDef, LayerStyle, FeatureCollection } from '../../types';
import { sendMapCommand } from '../../workspace/mapBus';
import { AREAS, CONTRACTORS, newId, usePmStore } from '../../workspace/pmStore';
import { downloadBlob } from '../../workspace/ui';

function useCatalogData() {
  const catalogQuery = useQuery({ queryKey: ['catalog'], queryFn: () => api<Catalog>('/api/v1/catalog') });
  const catalog = catalogQuery.data;
  const typeById = useMemo(() => new Map((catalog?.entityTypes ?? []).map((t) => [t.id, t])), [catalog]);
  const layers = catalog?.layers ?? [];
  const fieldsFor = (layer?: LayerDef | null) => layer ? (typeById.get(layer.typeId)?.schema?.fields ?? []) : [];
  return { layers, typeById, fieldsFor };
}

export function MeasurementTool() {
  const [mode, setMode] = useState<'location' | 'distance' | 'area' | null>(null);
  const start = (next: 'location' | 'distance' | 'area') => { sendMapCommand({ type: 'clear-temp' }); sendMapCommand({ type: 'set-measure', mode: next }); setMode(next); };
  const stop = () => { sendMapCommand({ type: 'set-measure', mode: null }); sendMapCommand({ type: 'clear-temp' }); setMode(null); };
  return (
    <div className="pm-module gis-tool">
      <div className="pm-kpis">
        <KpiMini active={mode === 'location'} icon={<InfoCircleOutlined />} title="مکان" desc="نمایش مختصات جغرافیایی نقطه انتخاب‌شده" onClick={() => start('location')} />
        <KpiMini active={mode === 'distance'} icon={<LineChartOutlined />} title="فاصله" desc="اندازه‌گیری فاصله بین نقاط با خط‌چین" onClick={() => start('distance')} />
        <KpiMini active={mode === 'area'} icon={<TagOutlined />} title="مساحت" desc="ترسیم چندضلعی و محاسبه مساحت" onClick={() => start('area')} />
      </div>
      <Card size="small" className="pm-help-card" title="راهنمای اندازه‌گیری">
        <ol className="pm-help-list">
          <li>یکی از ابزارهای «مکان»، «فاصله» یا «مساحت» را انتخاب کنید.</li><li>روی نقشه کلیک کنید؛ برای فاصله/مساحت نقاط را متوالی اضافه و در پایان دوبار کلیک نمایید تا اندازه‌گیری تکمیل شود.</li><li>نتیجه اندازه‌گیری به‌صورت پیام و برچسب روی نقشه نمایش داده می‌شود.</li><li>با دکمه «پایان و پاک کردن» می‌توانید گرافیک‌های اندازه‌گیری را حذف کنید.</li>
        </ol>
        <Alert type="info" showIcon message="طول و مساحت بر اساس سیستم تصویر Web Mercator محاسبه می‌شود و برچسب‌ها با واحد مناسب (متر/کیلومتر و مترمربع/کیلومترمربع) نمایش داده می‌شوند." />
        {mode ? <Space wrap style={{ marginTop: 12 }}><Tag color="cyan">ابزار فعال: {{ location: 'مکان', distance: 'فاصله', area: 'مساحت' }[mode]}</Tag><Button danger onClick={stop}>پایان و پاک کردن اندازه‌گیری</Button></Space> : null}
      </Card>
    </div>
  );
}

function KpiMini({ active, icon, title, desc, onClick }: { active: boolean; icon: React.ReactNode; title: string; desc: string; onClick: () => void }) {
  return <button type="button" className={`measure-mode-card${active ? ' active' : ''}`} onClick={onClick}><span className="measure-mode-icon">{icon}</span><strong>{title}</strong><small>{desc}</small></button>;
}

export function LabelingTool() {
  const { layers, fieldsFor } = useCatalogData();
  const [layerId, setLayerId] = useState<string | undefined>(undefined); const [field, setField] = useState<string | undefined>(undefined); const [color, setColor] = useState('#142622'); const [fontSize, setFontSize] = useState(12); const [minZoom, setMinZoom] = useState(10); const [maxZoom, setMaxZoom] = useState(19);
  const layer = layers.find((l) => l.id === layerId) ?? layers[0]; const fields = fieldsFor(layer);
  const apply = () => { const target = layer; if (!target) return; if (!field) { message.warning('فیلد برچسب را انتخاب کنید'); return; } sendMapCommand({ type: 'update-layer-pref', layerId: target.id, patch: { label: { field, color, fontSize, minZoom, maxZoom } } }); message.success(`برچسب‌گذاری برای لایه «${target.title}» اعمال شد`); };
  const clear = () => { if (!layer) return; sendMapCommand({ type: 'update-layer-pref', layerId: layer.id, patch: { label: null } }); message.info('برچسب از لایه حذف شد'); };
  return (
    <div className="pm-module gis-tool">
      <div className="gis-tool-head"><span className="gis-tool-icon"><TagOutlined /></span><div><h3>ابزار برچسب‌گذاری</h3><p>نمایش مقدار یک فیلد در کنار عارضه‌های هر لایه با کنترل رنگ، اندازه و مقیاس نمایش.</p></div></div>
      <Card size="small" className="pm-help-card">
        <div className="pm-form-grid">
          <label className="pm-field span-2">لایه<Select showSearch optionFilterProp="label" value={layer?.id} onChange={(v) => { setLayerId(String(v)); setField(undefined); }} options={layers.map((l) => ({ value: l.id, label: l.title }))} /></label>
          <label className="pm-field span-2">فیلد برچسب<Select showSearch optionFilterProp="label" placeholder="فیلدی را انتخاب کنید" value={field} onChange={(v) => setField(String(v))} options={fields.map((f) => ({ value: f.key, label: `${f.title}${f.unit ? ` (${f.unit})` : ''}` }))} /></label>
          <label className="pm-field">رنگ برچسب<input type="color" value={color} onChange={(e) => setColor(e.target.value)} /></label>
          <label className="pm-field">اندازه فونت (px)<InputNumber min={8} max={28} value={fontSize} onChange={(v) => setFontSize(Number(v ?? 12))} style={{ width: '100%' }} /></label>
          <label className="pm-field">حداقل زوم نمایش<InputNumber min={2} max={22} value={minZoom} onChange={(v) => setMinZoom(Number(v ?? 10))} style={{ width: '100%' }} /></label>
          <label className="pm-field">حداکثر زوم نمایش<InputNumber min={2} max={22} value={maxZoom} onChange={(v) => setMaxZoom(Number(v ?? 19))} style={{ width: '100%' }} /></label>
        </div>
        <div className="label-preview" style={{ color }}><span style={{ fontSize }}>{fields.find((f) => f.key === field)?.title ?? 'نمونه برچسب عارضه'}</span><small>پیش‌نمایش برچسب</small></div>
        <Space wrap><Button type="primary" icon={<SaveOutlined />} onClick={apply}>ذخیره و اعمال برچسب</Button><Button onClick={clear}>حذف برچسب از لایه</Button></Space>
      </Card>
      <div className="pm-note-box">تنظیمات برچسب در پروفایل نقشه ذخیره می‌شود؛ با ذخیره پروفایل، برای بارگذاری‌های بعدی نیز قابل بازیابی است.</div>
    </div>
  );
}

export function TooltipTool() {
  const { layers, fieldsFor } = useCatalogData();
  const [layerId, setLayerId] = useState<string | undefined>(undefined); const [fieldKeys, setFieldKeys] = useState<string[]>([]);
  const layer = layers.find((l) => l.id === layerId) ?? layers[0]; const fields = fieldsFor(layer);
  const toggle = (key: string, checked: boolean) => setFieldKeys((prev) => checked ? [...new Set([...prev, key])] : prev.filter((k) => k !== key));
  const apply = () => { if (!layer) return; if (fieldKeys.length === 0) { message.warning('حداقل یک فیلد برای تولتیپ انتخاب کنید'); return; } sendMapCommand({ type: 'update-layer-pref', layerId: layer.id, patch: { tooltipFields: fieldKeys } }); message.success('فیلدهای تولتیپ ذخیره و اعمال شد'); };
  const clear = () => { if (!layer) return; sendMapCommand({ type: 'update-layer-pref', layerId: layer.id, patch: { tooltipFields: [] } }); setFieldKeys([]); message.info('تولتیپ لایه پاک شد'); };
  return (
    <div className="pm-module gis-tool">
      <div className="gis-tool-head"><span className="gis-tool-icon"><InfoCircleOutlined /></span><div><h3>ابزار تولتیپ</h3><p>فیلدهایی که هنگام نگه‌داشتن نشانگر روی عارضه به‌صورت شناور نمایش داده می‌شوند را انتخاب کنید.</p></div></div>
      <Card size="small" className="pm-help-card">
        <div className="pm-form-grid">
          <label className="pm-field span-2">لایه<Select showSearch optionFilterProp="label" value={layer?.id} onChange={(v) => { setLayerId(String(v)); setFieldKeys([]); }} options={layers.map((l) => ({ value: l.id, label: l.title }))} /></label>
        </div>
        <div className="pm-section-head"><h4>فیلدهای تولتیپ</h4><Tag>{fieldKeys.length} انتخاب‌شده</Tag></div>
        <Checkbox.Group value={fieldKeys} className="tooltip-field-grid" onChange={(vals) => setFieldKeys(vals as string[])}>
          {fields.map((f) => <Checkbox key={f.key} value={f.key} onChange={(e) => toggle(f.key, e.target.checked)}><span>{f.title}{f.unit ? <small> ({f.unit})</small> : null}</span><small dir="ltr">{f.key}</small></Checkbox>)}
        </Checkbox.Group>
        <Space wrap><Button type="primary" icon={<SaveOutlined />} onClick={apply}>ذخیره تولتیپ جدید</Button><Button onClick={clear}>حذف تولتیپ</Button></Space>
      </Card>
      <div className="pm-note-box">در صورت خالی بودن فیلدها، تولتیپ پیش‌فرض (کد، نام لایه و وضعیت) نمایش داده می‌شود.</div>
    </div>
  );
}

const ATTR_LAYERS = ['لایه‌های مکانی و هندسی', 'عیوب و عملیات سرویس', 'برنامه‌های بازدید و سرویس', 'حوادث و گزارش‌ها', 'مستندات و پیوست‌ها', 'مسیرهای ردیابی اکیپ'];

export function ExportMobileTool() {
  const { layers } = useCatalogData();
  const { defects, programs, incidents, tracks, invoices, addItem, addLog } = usePmStore();
  const featuresQuery = useQuery({ queryKey: ['features', 'default'], queryFn: () => api<FeatureCollection>('/api/v1/features?bbox=-180,-90,180,90') });
  const [step, setStep] = useState(0); const [selectedLayers, setSelectedLayers] = useState<string[]>(layers.map((l) => l.id)); const [attrLayers, setAttrLayers] = useState<string[]>([ATTR_LAYERS[0], ATTR_LAYERS[1], ATTR_LAYERS[2]]);
  const [security, setSecurity] = useState({ imei: '358912345678901', deviceName: 'تبلت بازدید ۱', userName: 'mobile.user', password: '', repeat: '' });
  const [mapInfo, setMapInfo] = useState({ mapName: 'نقشه عملیاتی انتقال تهران', distributor: 'شرکت انتقال دانش صنعت انرژی برق', organization: 'معاونت بهره‌برداری', year: '۱۴۰۵', webAddress: 'https://gets.local', email: 'gis@gets.local', toleranceRequired: true, tolerance: 15 });
  const [settings, setSettings] = useState({ offlineBase: true, attachments: true, gpsTrack: true, compress: true, comment: '' });
  const [fileInfo, setFileInfo] = useState({ fileName: 'gets-mobile-1405', conversion: 'JSON', expireAt: '1405/12/29' });
  const [progress, setProgress] = useState(0); const [generating, setGenerating] = useState(false); const [done, setDone] = useState(false);
  const selectedFeatures = (featuresQuery.data?.features ?? []).filter((f) => selectedLayers.includes(f.properties.layerId));
  const validate = () => {
    if (selectedLayers.length === 0) { message.warning('حداقل یک لایه مکانی انتخاب کنید'); return false; }
    if (!fileInfo.fileName.trim()) { message.warning('نام فایل را وارد کنید'); return false; }
    if (!security.password) { message.warning('رمز فایل را وارد کنید'); return false; }
    if (security.password !== security.repeat) { message.warning('رمز فایل با تکرار رمز یکسان نیست'); return false; }
    if (!fileInfo.expireAt) { message.warning('تاریخ انقضای نقشه را وارد نمایید'); return false; }
    return true;
  };
  const generate = () => {
    if (!validate()) return;
    setGenerating(true); setProgress(5); setDone(false);
    const timer = window.setInterval(() => { setProgress((p) => { if (p >= 100) { window.clearInterval(timer); return 100; } return Math.min(100, p + Math.random() * 18 + 8); }); }, 180);
    window.setTimeout(() => {
      window.clearInterval(timer); setProgress(100); setGenerating(false); setDone(true);
      const pkg = { meta: { ...mapInfo, ...fileInfo, imei: security.imei, device: security.deviceName, user: security.userName, createdAt: new Date().toISOString() }, options: settings, layers: layers.filter((l) => selectedLayers.includes(l.id)).map((l) => ({ id: l.id, code: l.code, title: l.title })), attributes: attrLayers, features: selectedFeatures, defects: attrLayers.includes(ATTR_LAYERS[1]) ? defects : [], programs: attrLayers.includes(ATTR_LAYERS[2]) ? programs : [], incidents: attrLayers.includes(ATTR_LAYERS[3]) ? incidents : [], tracks: attrLayers.includes(ATTR_LAYERS[5]) ? tracks : [] };
      const fileName = `${fileInfo.fileName}.${fileInfo.conversion === 'JSON' ? 'json' : fileInfo.conversion === 'KML' ? 'kml' : 'csv'}`;
      if (fileInfo.conversion === 'JSON') downloadBlob(fileName, JSON.stringify(pkg, null, 2), 'application/json');
      else if (fileInfo.conversion === 'CSV') { const fs = selectedFeatures.map((f) => `${f.id},${f.properties.businessCode},${f.properties.layerCode},${f.properties.areaCode},${f.geometry?.type ?? ''}`).join('\n'); downloadBlob(fileName, '\uFEFFid,businessCode,layer,area,geometry\n' + fs, 'text/csv;charset=utf-8'); }
      else downloadBlob(fileName, `<?xml version="1.0" encoding="UTF-8"?><kml xmlns="http://www.opengis.net/kml/2.2"><Document><name>${mapInfo.mapName}</name>${selectedFeatures.filter((f) => f.geometry?.type === 'Point').map((f) => `<Placemark><name>${f.properties.businessCode}</name><Point><coordinates>${(f.geometry as any).coordinates.join(',')},0</coordinates></Point></Placemark>`).join('')}</Document></kml>`, 'application/vnd.google-earth.kml+xml');
      addItem('mobileRecords', { id: newId('mob'), fileId: `FILE-${Date.now().toString().slice(-5)}`, username: 'مدیر ارشد', androidUser: security.userName, fileName, programName: mapInfo.mapName, programType: 'visit', direction: 'export', startDate: new Date().toISOString(), endDate: new Date().toISOString(), status: 'done', progress: 100, count: 1, visits: 0, disaCount: attrLayers.includes(ATTR_LAYERS[1]) ? defects.length : 0, opCount: 0, featuresCount: selectedFeatures.length, mobileVersion: '2.8.4' });
      addLog('خروجی اطلاعات به موبایل', fileName);
      message.success('فایل خروجی موبایل با موفقیت دریافت شد');
    }, 1200);
  };
  const steps = [
    { title: 'انتخاب لایه‌ها' }, { title: 'امنیت و دستگاه' }, { title: 'اطلاعات نقشه' }, { title: 'تنظیمات' }, { title: 'فایل خروجی' },
  ];
  return (
    <div className="pm-module export-mobile">
      <div className="gis-tool-head"><span className="gis-tool-icon"><MobileOutlined /></span><div><h3>خروجی اطلاعات به موبایل</h3><p>بسته داده میدانی شامل لایه‌های مکانی و توصیفی را برای بارگذاری در اپلیکیشن موبایل (بدون سرویس‌های پولی) ایجاد کنید.</p></div></div>
      <Steps current={step} items={steps} size="small" onChange={setStep} className="pm-steps" />
      <Card size="small" className="pm-filter-card">
        {step === 0 ? <div className="export-step-grid"><div><div className="pm-section-head"><h4>انتخاب لایه‌های مکانی</h4><Button size="small" type="link" onClick={() => setSelectedLayers(selectedLayers.length ? [] : layers.map((l) => l.id))}>{selectedLayers.length ? 'حذف همه' : 'انتخاب همه'}</Button></div><Checkbox.Group value={selectedLayers} onChange={(v) => setSelectedLayers(v as string[])} className="pm-checkbox-col">{layers.map((l) => <Checkbox key={l.id} value={l.id}><span>{l.title}</span><small>{((featuresQuery.data?.features ?? []).filter((f) => f.properties.layerId === l.id).length)} عارضه</small></Checkbox>)}</Checkbox.Group></div><div><div className="pm-section-head"><h4>انتخاب لایه‌های توصیفی</h4></div><Checkbox.Group value={attrLayers} onChange={(v) => setAttrLayers(v as string[])} className="pm-checkbox-col">{ATTR_LAYERS.map((a) => <Checkbox key={a} value={a}>{a}</Checkbox>)}</Checkbox.Group></div></div> : null}
        {step === 1 ? <div className="pm-form-grid"><label className="pm-field">کد IMEI دستگاه<Input dir="ltr" value={security.imei} onChange={(e) => setSecurity({ ...security, imei: e.target.value })} /></label><label className="pm-field">نام مالک دستگاه<Input value={security.deviceName} onChange={(e) => setSecurity({ ...security, deviceName: e.target.value })} /></label><label className="pm-field">نام کاربری موبایل<Input dir="ltr" value={security.userName} onChange={(e) => setSecurity({ ...security, userName: e.target.value })} /></label><label className="pm-field">رمز فایل<Input.Password value={security.password} onChange={(e) => setSecurity({ ...security, password: e.target.value })} /></label><label className="pm-field">تکرار رمز<Input.Password value={security.repeat} onChange={(e) => setSecurity({ ...security, repeat: e.target.value })} /></label></div> : null}
        {step === 2 ? <div className="pm-form-grid"><label className="pm-field">نام نقشه<Input value={mapInfo.mapName} onChange={(e) => setMapInfo({ ...mapInfo, mapName: e.target.value })} /></label><label className="pm-field">انتشار دهنده<Input value={mapInfo.distributor} onChange={(e) => setMapInfo({ ...mapInfo, distributor: e.target.value })} /></label><label className="pm-field">سازمان<Input value={mapInfo.organization} onChange={(e) => setMapInfo({ ...mapInfo, organization: e.target.value })} /></label><label className="pm-field">سال انتشار<Input value={mapInfo.year} onChange={(e) => setMapInfo({ ...mapInfo, year: e.target.value })} /></label><label className="pm-field">آدرس وب<Input dir="ltr" value={mapInfo.webAddress} onChange={(e) => setMapInfo({ ...mapInfo, webAddress: e.target.value })} /></label><label className="pm-field">ایمیل<Input dir="ltr" value={mapInfo.email} onChange={(e) => setMapInfo({ ...mapInfo, email: e.target.value })} /></label><div className="pm-field span-2 export-switch-row"><span>الزام نزدیکی به تجهیز برای ثبت داده میدانی</span><Switch checked={mapInfo.toleranceRequired} onChange={(v) => setMapInfo({ ...mapInfo, toleranceRequired: v })} /></div><label className="pm-field">فاصله از تجهیز (متر)<InputNumber style={{ width: '100%' }} min={1} max={200} value={mapInfo.tolerance} disabled={!mapInfo.toleranceRequired} onChange={(v) => setMapInfo({ ...mapInfo, tolerance: Number(v ?? 15) })} /></label></div> : null}
        {step === 3 ? <div className="pm-form-grid"><label className="pm-field span-2 export-switch-row"><span>درج نقشه‌های پایه آفلاین</span><Switch checked={settings.offlineBase} onChange={(v) => setSettings({ ...settings, offlineBase: v })} /></label><label className="pm-field span-2 export-switch-row"><span>درج پیوست‌ها و تصاویر</span><Switch checked={settings.attachments} onChange={(v) => setSettings({ ...settings, attachments: v })} /></label><label className="pm-field span-2 export-switch-row"><span>فعال‌سازی ثبت مسیر GPS</span><Switch checked={settings.gpsTrack} onChange={(v) => setSettings({ ...settings, gpsTrack: v })} /></label><label className="pm-field span-2 export-switch-row"><span>فشرده‌سازی بسته خروجی</span><Switch checked={settings.compress} onChange={(v) => setSettings({ ...settings, compress: v })} /></label><label className="pm-field span-2">توضیحات<Input.TextArea rows={2} value={settings.comment} onChange={(e) => setSettings({ ...settings, comment: e.target.value })} /></label></div> : null}
        {step === 4 ? <div className="export-final"><div className="pm-detail-grid"><div><span>لایه‌های مکانی</span><strong>{selectedLayers.length} لایه ({selectedFeatures.length} عارضه)</strong></div><div><span>لایه‌های توصیفی</span><strong>{attrLayers.length} گروه</strong></div><div><span>دستگاه / کاربر</span><strong>{security.deviceName} / {security.userName}</strong></div><div><span>IMEI</span><strong dir="ltr">{security.imei}</strong></div><div><span>نام نقشه</span><strong>{mapInfo.mapName}</strong></div><div><span>نام فایل</span><strong dir="ltr">{fileInfo.fileName}</strong></div></div><div className="pm-form-grid"><label className="pm-field">نام فایل<Input dir="ltr" value={fileInfo.fileName} onChange={(e) => setFileInfo({ ...fileInfo, fileName: e.target.value })} /></label><label className="pm-field">نوع تبدیل<Select value={fileInfo.conversion} onChange={(v) => setFileInfo({ ...fileInfo, conversion: v })} options={[{ value: 'JSON', label: 'بسته داده JSON (کامل)' }, { value: 'KML', label: 'KML (نقاط)' }, { value: 'CSV', label: 'CSV (جدول عوارض)' }]} /></label><label className="pm-field">تاریخ انقضای نقشه<Input value={fileInfo.expireAt} onChange={(e) => setFileInfo({ ...fileInfo, expireAt: e.target.value })} placeholder="1405/12/29" /></label></div>
          {generating || progress > 0 ? <div className="export-progress"><Progress percent={Math.round(progress)} status={done ? 'success' : 'active'} strokeColor="#0f766e" /><small>{done ? 'فایل با موفقیت آماده و دریافت شد.' : 'در حال دریافت اطلاعات خروجی به موبایل؛ لطفاً منتظر بمانید…'}</small></div> : null}
          <Space wrap style={{ marginTop: 12 }}><Button type="primary" size="large" icon={<DownloadOutlined />} loading={generating} onClick={generate}>{done ? 'دریافت مجدد فایل' : 'دریافت فایل خروجی'}</Button>{done ? <Tag color="green" icon={<CheckCircleOutlined />}>آماده • {selectedFeatures.length} عارضه</Tag> : null}</Space></div> : null}
        <div className="export-step-foot"><Button disabled={step === 0 || generating} onClick={() => setStep((s) => Math.max(0, s - 1))}>مرحله قبل</Button><span>مرحله {step + 1} از {steps.length}</span><Button type="primary" disabled={step === steps.length - 1 || generating || (step === 0 && selectedLayers.length === 0)} onClick={() => setStep((s) => Math.min(steps.length - 1, s + 1))}>مرحله بعد</Button></div>
      </Card>
      <div className="pm-note-box"><FileZipOutlined /> داده‌های خروجی مستقیماً در مرورگر شما تولید می‌شوند و هیچ وابستگی به سرویس‌های تجاری یا ابری پولی وجود ندارد.</div>
    </div>
  );
}
