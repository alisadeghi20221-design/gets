import { useMemo, useState } from 'react';
import { Button, Card, DatePicker, Empty, Input, Progress, Segmented, Select, Space, Table, Tabs, Tag, Tooltip, message } from 'antd';
import { AreaChartOutlined, DownloadOutlined, EyeOutlined, FilterOutlined, SaveOutlined, ThunderboltOutlined } from '@ant-design/icons';
import { AREAS, CONTRACTORS, UNITS, USERS, usePmStore, type Defect } from '../../workspace/pmStore';
import { Kpi, PriorityTag, StatusTag, downloadCsv, formatJalali, formatNumber } from '../../workspace/ui';
import { sendMapCommand } from '../../workspace/mapBus';

const REPORTS = [
  { value: 'existing_disa', label: 'عیوب موجود' }, { value: 'serviced_disa', label: 'عیوب سرویس‌شده' },
  { value: 'existing_ops', label: 'عملیات موجود' }, { value: 'serviced_ops', label: 'عملیات سرویس‌شده' },
];
const DISPLAY = [{ value: 'list', label: 'لیستی' }, { value: 'cluster', label: 'خوشه‌ای' }, { value: 'heatmap', label: 'حرارتی' }, { value: 'single', label: 'موردی' }];

interface Props { domain: 'line' | 'post' }
interface SavedTab { id: string; name: string; filters: any }

export default function DisaReportModule({ domain }: Props) {
  const { defects, addLog } = usePmStore();
  const storageKey = `webgis.disa.tabs.${domain}`;
  const [filters, setFilters] = useState<any>({ areaCode: undefined, status: undefined, priority: undefined, head: undefined, query: '', fromDate: undefined, toDate: undefined });
  const [reportType, setReportType] = useState('existing_disa');
  const [displayMode, setDisplayMode] = useState('list');
  const [selectedKeys, setSelectedKeys] = useState<string[]>([]);
  const [savedTabs, setSavedTabs] = useState<SavedTab[]>(() => { try { return JSON.parse(localStorage.getItem(storageKey) || '[]'); } catch { return []; } });
  const [activeTab, setActiveTab] = useState('current');
  const [showMapPreview, setShowMapPreview] = useState(false);
  const rows = useMemo(() => defects.filter((d) => d.domain === domain), [defects, domain]);
  const heads = useMemo(() => [...new Set(rows.map((r) => r.head))], [rows]);

  const filtered = useMemo(() => rows.filter((r) => {
    if (reportType === 'serviced_disa' || reportType === 'serviced_ops') { if (!['serviced', 'closed'].includes(r.status)) return false; }
    if (filters.areaCode && r.areaCode !== filters.areaCode) return false;
    if (filters.status && r.status !== filters.status) return false;
    if (filters.priority && r.priority !== filters.priority) return false;
    if (filters.head && r.head !== filters.head) return false;
    if (filters.query) { const q = String(filters.query).toLowerCase(); if (![r.code, r.title, r.equipmentName, r.equipmentCode, r.visitUser, r.serviceUser].some((v) => String(v).toLowerCase().includes(q))) return false; }
    if (filters.fromDate && r.visitDate.slice(0, 10) < filters.fromDate) return false;
    if (filters.toDate && r.visitDate.slice(0, 10) > filters.toDate) return false;
    return true;
  }), [rows, filters, reportType]);

  const totals = { count: filtered.length, open: filtered.filter((r) => r.status === 'open').length, critical: filtered.filter((r) => r.priority === 1).length, cost: filtered.reduce((s, r) => s + r.operationsCost + r.goodsCost, 0), ops: filtered.reduce((s, r) => s + (reportType.includes('serviced') ? r.servicedOperationsCount : r.operationsCount), 0) };

  const saveTab = () => {
    const name = `گزارش ${new Date().toLocaleTimeString('fa-IR', { hour: '2-digit', minute: '2-digit' })}`;
    const next = [...savedTabs, { id: `tab-${Date.now()}`, name, filters }]; setSavedTabs(next); localStorage.setItem(storageKey, JSON.stringify(next)); setActiveTab(`tab-${Date.now()}`); message.success('تب گزارش ذخیره شد');
  };
  const pickTab = (key: string) => { setActiveTab(key); if (key === 'current') return; const tab = savedTabs.find((t) => t.id === key); if (tab) setFilters(tab.filters); };
  const closeTab = (key: string) => { const next = savedTabs.filter((t) => t.id !== key); setSavedTabs(next); localStorage.setItem(storageKey, JSON.stringify(next)); if (activeTab === key) setActiveTab('current'); };

  const showOnMap = (items: Defect[]) => {
    if (items.length === 0) { message.info('موردی برای نمایش وجود ندارد'); return; }
    sendMapCommand({ type: 'draw-track', color: '#d97706', points: items.map((r) => ({ lon: r.lon, lat: r.lat, time: r.code, speed: r.priority })) });
    setShowMapPreview(true); message.success(`${items.length} عیب روی نقشه نمایش داده شد`);
  };

  const exportRows = () => downloadCsv(`disa-report-${domain}.csv`, [
    { title: 'کد عیب', value: (r) => r.code }, { title: 'نام عیب', value: (r) => r.title }, { title: 'اولویت', value: (r) => r.priority }, { title: 'سرشاخه', value: (r) => r.head },
    { title: 'تجهیز', value: (r) => r.equipmentName }, { title: 'امور', value: (r) => r.areaTitle }, { title: 'وضعیت', value: (r) => r.status }, { title: 'تعداد عملیات', value: (r) => r.operationsCount },
    { title: 'هزینه عملیات', value: (r) => r.operationsCost }, { title: 'هزینه کالا', value: (r) => r.goodsCost }, { title: 'بازدیدکننده', value: (r) => r.visitUser }, { title: 'اکیپ بازدید', value: (r) => r.visitUnit },
  ], filtered);

  const isOps = reportType.includes('ops');
  const baseColumns: any[] = [
    { title: 'کد عیب', dataIndex: 'code', width: 115, fixed: 'right', render: (v: string) => <span dir="ltr" className="mono pm-code">{v}</span> },
    { title: isOps ? 'شرح عملیات / عیب' : 'نام عیب', dataIndex: 'title', width: 220, ellipsis: true },
    { title: 'اولویت', dataIndex: 'priority', width: 80, render: (v: number) => <PriorityTag level={v} />, sorter: (a: Defect, b: Defect) => a.priority - b.priority },
    { title: 'سرشاخه عیب', dataIndex: 'head', width: 170, ellipsis: true },
    { title: 'تجهیز', dataIndex: 'equipmentName', width: 200, ellipsis: true, render: (v: string, r: Defect) => <div className="pm-two-line"><strong>{v}</strong><small dir="ltr">{r.equipmentCode}</small></div> },
    { title: 'امور', dataIndex: 'areaCode', width: 90, render: (v: string) => <span dir="ltr">{v}</span> },
    { title: 'وضعیت', dataIndex: 'status', width: 100, render: (v: string) => <StatusTag status={v} /> },
  ];
  const opColumns: any[] = isOps ? [
    { title: 'تعداد عملیات', dataIndex: reportType === 'serviced_ops' ? 'servicedOperationsCount' : 'operationsCount', width: 110, align: 'center', sorter: (a: Defect, b: Defect) => a.operationsCount - b.operationsCount },
    { title: 'هزینه عملیات (ریال)', dataIndex: 'operationsCost', width: 155, render: (v: number) => <span dir="ltr">{formatNumber(v)}</span>, sorter: (a: Defect, b: Defect) => a.operationsCost - b.operationsCost },
    { title: 'تعداد کالا', dataIndex: 'goodsCount', width: 90, align: 'center' },
    { title: 'هزینه کالا (ریال)', dataIndex: 'goodsCost', width: 145, render: (v: number) => <span dir="ltr">{formatNumber(v)}</span>, sorter: (a: Defect, b: Defect) => a.goodsCost - b.goodsCost },
  ] : [
    { title: 'استان / امور', dataIndex: 'areaTitle', width: 140 },
    { title: 'تاریخ بازدید', dataIndex: 'visitDate', width: 120, render: (v: string) => formatJalali(v) },
    { title: 'بازدیدکننده', dataIndex: 'visitUser', width: 140, ellipsis: true },
    { title: 'اکیپ بازدید', dataIndex: 'visitUnit', width: 130, ellipsis: true },
    { title: 'پیمانکار بازدید', dataIndex: 'visitContractor', width: 130, ellipsis: true },
    { title: 'تعداد عملیات', dataIndex: 'operationsCount', width: 100, align: 'center' },
    { title: 'تاریخ سرویس', dataIndex: 'serviceDate', width: 120, render: (v: string) => v ? formatJalali(v) : '—' },
    { title: 'سرویس‌کننده', dataIndex: 'serviceUser', width: 140, ellipsis: true },
    { title: 'اکیپ سرویس', dataIndex: 'serviceUnit', width: 130, ellipsis: true },
  ];

  const previewItems = filtered.slice(0, 30);
  const bounds = previewItems.reduce((acc, r) => ({ minLon: Math.min(acc.minLon, r.lon), maxLon: Math.max(acc.maxLon, r.lon), minLat: Math.min(acc.minLat, r.lat), maxLat: Math.max(acc.maxLat, r.lat) }), { minLon: 51.2, maxLon: 51.55, minLat: 35.58, maxLat: 35.86 });

  return (
    <div className="pm-module disa-report-module">
      <div className="pm-kpis">
        <Kpi label="تعداد معایب" value={totals.count} hint={`${rows.length} رکورد در ${domain === 'line' ? 'خطوط' : 'پست‌ها'}`} tone="ink" icon={<ThunderboltOutlined />} />
        <Kpi label="معایب باز" value={totals.open} hint="نیازمند اقدام سرویس" tone="coral" />
        <Kpi label="اولویت بحرانی" value={totals.critical} hint="نیازمند رسیدگی فوری" tone="amber" />
        <Kpi label="هزینه عملیات و کالا" value={`${formatNumber(Math.round(totals.cost / 1_000_000))} م.ر`} hint={`${totals.ops} عملیات ثبت‌شده`} tone="teal" />
      </div>
      <div className="pm-tabs-bar">
        <Tabs activeKey={activeTab} onChange={pickTab} type="editable-card" hideAdd onEdit={(key, action) => { if (action === 'remove' && key !== 'current') closeTab(String(key)); }}
          items={[{ key: 'current', label: 'گزارش جاری', closable: false }, ...savedTabs.map((t) => ({ key: t.id, label: t.name }))]} />
        <Button size="small" icon={<SaveOutlined />} onClick={saveTab}>ذخیره تب گزارش</Button>
      </div>
      <Card size="small" className="pm-filter-card" title={<span><FilterOutlined /> فیلترهای گزارش</span>} extra={<Button size="small" type="text" onClick={() => setFilters({ areaCode: undefined, status: undefined, priority: undefined, head: undefined, query: '', fromDate: undefined, toDate: undefined })}>پاک کردن فیلترها</Button>}>
        <div className="pm-filter-grid">
          <label>نوع گزارش<Select value={reportType} onChange={setReportType} options={REPORTS} style={{ width: '100%' }} /></label>
          <label>نوع نمایش<Select value={displayMode} onChange={setDisplayMode} options={DISPLAY} style={{ width: '100%' }} /></label>
          <label>امور<Select allowClear placeholder="همه امور" value={filters.areaCode} onChange={(v) => setFilters((f: any) => ({ ...f, areaCode: v }))} options={AREAS.map((a) => ({ value: a.code, label: a.title }))} style={{ width: '100%' }} /></label>
          <label>وضعیت عیب<Select allowClear placeholder="همه" value={filters.status} onChange={(v) => setFilters((f: any) => ({ ...f, status: v }))} options={['open', 'in_service', 'serviced', 'closed', 'canceled'].map((s) => ({ value: s, label: { open: 'باز', in_service: 'در سرویس', serviced: 'سرویس‌شده', closed: 'بسته', canceled: 'لغو' }[s] }))} style={{ width: '100%' }} /></label>
          <label>اولویت<Select allowClear placeholder="همه" value={filters.priority} onChange={(v) => setFilters((f: any) => ({ ...f, priority: v }))} options={[1, 2, 3].map((p) => ({ value: p, label: p === 1 ? 'بحرانی' : p === 2 ? 'متوسط' : 'کم' }))} style={{ width: '100%' }} /></label>
          <label>سرشاخه عیب<Select allowClear placeholder="همه سرشاخه‌ها" value={filters.head} onChange={(v) => setFilters((f: any) => ({ ...f, head: v }))} options={heads.map((h) => ({ value: h, label: h }))} style={{ width: '100%' }} /></label>
          <label>از تاریخ<input type="date" value={filters.fromDate ?? ''} onChange={(e) => setFilters((f: any) => ({ ...f, fromDate: e.target.value || undefined }))} /></label>
          <label>تا تاریخ<input type="date" value={filters.toDate ?? ''} onChange={(e) => setFilters((f: any) => ({ ...f, toDate: e.target.value || undefined }))} /></label>
          <label className="span-2">جستجو در کد، نام عیب، تجهیز، کاربران<Input allowClear placeholder="مثلاً D-L-1401 یا ترانسفورماتور" value={filters.query} onChange={(e) => setFilters((f: any) => ({ ...f, query: e.target.value }))} /></label>
        </div>
      </Card>
      <div className="pm-toolbar">
        <span className="pm-toolbar-caption">{displayMode === 'list' ? 'نمایش لیستی' : displayMode === 'cluster' ? 'نمایش خوشه‌ای' : displayMode === 'heatmap' ? 'نمایش حرارتی' : 'نمایش موردی'}</span>
        {displayMode !== 'list' ? <Segmented value="preview" options={[{ value: 'preview', label: 'پیش‌نمایش فضایی' }]} /> : null}
        <span className="pm-toolbar-spacer" />
        <Button icon={<EyeOutlined />} onClick={() => showOnMap(selectedKeys.length ? filtered.filter((r) => selectedKeys.includes(r.id)) : filtered)}>نمایش روی نقشه</Button>
        <Tooltip title="خروجی سازگار با اکسل"><Button icon={<DownloadOutlined />} onClick={exportRows}>خروجی Excel</Button></Tooltip>
      </div>
      {displayMode !== 'list' ? (
        <Card size="small" className="pm-spatial-preview">
          <div className="pm-spatial-head"><strong><AreaChartOutlined /> {domain === 'line' ? 'پراکندگی معایب خطوط' : 'پراکندگی معایب پست'}</strong><span>{previewItems.length} عیب · {displayMode === 'heatmap' ? 'شدت حرارتی بر اساس اولویت' : displayMode === 'cluster' ? 'خوشه‌بندی خودکار' : 'نمایش نقطه‌ای'}</span></div>
          <svg viewBox="0 0 640 160" className="pm-spatial-svg" role="img" aria-label="پراکندگی مکانی معایب">
            <defs><pattern id="mapgrid" width="32" height="32" patternUnits="userSpaceOnUse"><path d="M32 0H0V32" fill="none" stroke="#dbe9e4" strokeWidth="0.7" /></pattern><radialGradient id="heat"><stop offset="0%" stopColor="#dc2626" stopOpacity="0.55" /><stop offset="100%" stopColor="#dc2626" stopOpacity="0" /></radialGradient></defs>
            <rect width="640" height="160" fill="#f4faf8" /><rect width="640" height="160" fill="url(#mapgrid)" />
            {previewItems.map((r) => { const x = 20 + ((r.lon - bounds.minLon) / Math.max(0.02, bounds.maxLon - bounds.minLon || 0.2)) * 600; const y = 145 - ((r.lat - bounds.minLat) / Math.max(0.02, bounds.maxLat - bounds.minLat || 0.2)) * 130; const col = r.priority === 1 ? '#dc2626' : r.priority === 2 ? '#d97706' : '#0f766e'; if (displayMode === 'heatmap') return <circle key={r.id} cx={x} cy={y} r={r.priority === 1 ? 22 : 15} fill="url(#heat)" />; if (displayMode === 'cluster') return <g key={r.id}><circle cx={x} cy={y} r="7" fill={col} opacity="0.16" /><circle cx={x} cy={y} r="2.2" fill={col} /></g>; return <circle key={r.id} cx={x} cy={y} r={r.priority === 1 ? 4 : 3} fill={col} stroke="#fff" strokeWidth="1" />; })}
            <text x="12" y="16" className="pm-map-caption">{domain === 'line' ? 'خطوط انتقال' : 'تجهیزات پست'} · محدوده نمایش تقریبی</text>
          </svg>
        </Card>
      ) : null}
      <div className="pm-table-wrap pm-table-tall">
        <Table<Defect> rowKey="id" size="middle" columns={[...baseColumns, ...opColumns] as any} dataSource={filtered} rowSelection={{ selectedRowKeys: selectedKeys, onChange: (keys) => setSelectedKeys(keys as string[]) }} scroll={{ x: isOps ? 1180 : 1580, y: 390 }} pagination={{ pageSize: 10, showSizeChanger: true, pageSizeOptions: [10, 20, 50], showTotal: (total) => `${formatNumber(total)} ردیف` }}
          locale={{ emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="عیبی با این فیلترها یافت نشد" /> }}
          expandable={{ expandedRowRender: (r) => (
            <div className="pm-expand-grid">
              <div><span>توضیحات</span><strong>{r.description}</strong></div><div><span>قرارداد</span><strong>{r.contract}</strong></div><div><span>برنامه بازدید</span><strong dir="ltr">{r.sourceProgram}</strong></div><div><span>برنامه سرویس</span><strong dir="ltr">{r.serviceProgram}</strong></div>
              <div><span>پیمانکار سرویس</span><strong>{r.serviceContractor}</strong></div><div><span>روش درج عیب</span><strong>{r.insertionMethod}</strong></div><div><span>اکیپ سرویس</span><strong>{r.serviceUnit}</strong></div><div><span>سرویس‌کننده</span><strong>{r.serviceUser}</strong></div>
              <div><span>هزینه عملیات</span><strong dir="ltr">{formatNumber(r.operationsCost)} ریال</strong></div><div><span>هزینه کالا</span><strong dir="ltr">{formatNumber(r.goodsCost)} ریال</strong></div>
            </div>
          ) }} />
      </div>
      {showMapPreview ? <div className="pm-map-footnote"><Tag color="cyan">روی نقشه</Tag> موارد انتخابی با نشانگر نارنجی روی نقشه اصلی نمایش داده شدند. <button type="button" className="pm-link" onClick={() => { setShowMapPreview(false); sendMapCommand({ type: 'clear-temp' }); }}>پاک کردن از نقشه</button></div> : null}
    </div>
  );
}
