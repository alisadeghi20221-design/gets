import { useMemo, useState } from 'react';
import { Alert, Button, Card, Empty, Progress, Segmented, Select, Space, Table, Tag, Upload, message } from 'antd';
import type { UploadFile } from 'antd';
import { CloudDownloadOutlined, CloudUploadOutlined, FileZipOutlined, MobileOutlined, ReloadOutlined, StopOutlined, UploadOutlined } from '@ant-design/icons';
import { CONTRACTORS, UNITS, USERS, newId, usePmStore, type GisChange, type MobileRecord } from '../../workspace/pmStore';
import { Kpi, StatusTag, downloadBlob, formatJalali, formatNumber } from '../../workspace/ui';
import { useWorkspaceStore } from '../../workspace/workspaceStore';

export default function MobileModule({ initialTab = 'import' }: { initialTab?: 'import' | 'importHistory' | 'exportHistory' }) {
  const { mobileRecords, programs, addItem, updateItem, addLog } = usePmStore();
  const openTool = useWorkspaceStore((s) => s.openTool);
  const [tab, setTab] = useState(initialTab);
  const [status, setStatus] = useState<string>(); const [programType, setProgramType] = useState<string>(); const [from, setFrom] = useState(''); const [to, setTo] = useState('');
  const [fileList, setFileList] = useState<UploadFile[]>([]); const [staged, setStaged] = useState<any | null>(null); const [busy, setBusy] = useState(false);
  const [selectedFiles, setSelectedFiles] = useState({ vis: 0, disa: 0, op: 0, features: 0 });

  const history = useMemo(() => mobileRecords.filter((m) => (tab === 'importHistory' ? m.direction === 'import' : tab === 'exportHistory' ? m.direction === 'export' : true))
    .filter((m) => !status || m.status === status).filter((m) => !programType || m.programType === programType)
    .filter((m) => !from || m.startDate.slice(0, 10) >= from).filter((m) => !to || m.startDate.slice(0, 10) <= to), [mobileRecords, tab, status, programType, from, to]);

  const beforeUpload = (file: File) => {
    const okExt = /\.(zip|json|geojson|csv)$/i.test(file.name);
    if (!okExt) { message.error('فرمت فایل انتخابی معتبر نیست. فایل ZIP، JSON، GeoJSON یا CSV مجاز است.'); return Upload.LIST_IGNORE; }
    if (file.size > 20 * 1024 * 1024) { message.error('حداکثر حجم مجاز برای فایل، ۲۰ مگابایت است.'); return Upload.LIST_IGNORE; }
    const reader = new FileReader();
    reader.onload = () => {
      let parsed: any = null;
      try { if (file.name.endsWith('.json') || file.name.endsWith('.geojson')) parsed = JSON.parse(String(reader.result)); } catch { parsed = null; }
      const features = parsed?.features ?? [];
      const program = programs[0];
      const preview = { programType: file.name.includes('service') ? 'service' : 'visit', programName: program?.title ?? 'برنامه بازدید میدانی', programId: program?.code ?? 'VP-1405-101', courseName: 'دوره بازدید پاییز ۱۴۰۵', contractor: program?.contractor ?? CONTRACTORS[0], unit: program?.unit ?? UNITS[0], userName: USERS[0], mobileVersion: '2.8.4', visits: Math.max(2, features.length), disaCount: Math.min(12, features.length + 2), opCount: 3, featuresCount: features.length, filesCount: fileList.length + 1, parsed };
      setStaged(preview); setSelectedFiles({ vis: preview.visits, disa: preview.disaCount, op: preview.opCount, features: preview.featuresCount });
    };
    reader.readAsText(file);
    return false;
  };

  const apply = () => {
    if (!staged) { message.warning('ابتدا فایل موبایل را بارگذاری نمایید'); return; }
    setBusy(true);
    const rec: MobileRecord = { id: newId('mob'), fileId: `FILE-${Date.now().toString().slice(-5)}`, username: 'مدیر ارشد', androidUser: staged.userName, fileName: fileList[0]?.name ?? 'mobile-import.zip', programName: staged.programName, programType: staged.programType, direction: 'import', startDate: new Date().toISOString(), endDate: new Date().toISOString(), status: 'done', progress: 100, count: 1, visits: staged.visits, disaCount: staged.disaCount, opCount: staged.opCount, featuresCount: staged.featuresCount, mobileVersion: staged.mobileVersion };
    addItem('mobileRecords', rec);
    const newChanges: GisChange[] = Array.from({ length: Math.max(2, staged.featuresCount) }, (_, i) => ({ id: newId('chg'), rowGuid: `{MOB-${Date.now()}-${i + 1}}`, operation: i % 2 === 0 ? 'insert' : 'update', layer: i % 2 === 0 ? 'دکل‌های انتقال' : 'خطوط انتقال هوایی', entity: i % 2 === 0 ? 'دکل انتقال' : 'خط هوایی', entityEn: i % 2 === 0 ? 'Tower' : 'OverheadLine', edsId: `MOB-${300 + i}`, attrEn: 'state', attrFa: 'وضعیت', lastValue: '—', newValue: 'Active', date: new Date().toISOString(), x: 51.35 + i * 0.02, y: 35.7 + (i % 3) * 0.02, status: 'pending', createBy: staged.userName, uploadBy: 'مدیر ارشد', programType: staged.programType }));
    newChanges.forEach((c) => addItem('gisChanges', c)); addLog('اعمال داده موبایل در سیستم', rec.fileName);
    setBusy(false); setStaged(null); setFileList([]); setTab('importHistory'); message.success('فایل در صف بارگذاری اعمال شد و تغییرات جهت بررسی به داشبورد تغییرات اطلاعات پایه ارسال شد');
  };
  const refresh = () => { history.forEach((r) => { if (r.status === 'queued') updateItem('mobileRecords', r.id, { status: 'in_progress', progress: 35 }); else if (r.status === 'in_progress') updateItem('mobileRecords', r.id, { status: 'done', progress: 100 }); }); message.success('وضعیت تبادل داده‌ها تازه‌سازی شد'); };
  const retry = (r: MobileRecord) => { updateItem('mobileRecords', r.id, { status: 'queued', progress: 0 }); addLog('بارگذاری مجدد فایل موبایل', r.fileName); message.info('فایل در صف بارگذاری مجدد قرار گرفت'); };
  const cancel = (r: MobileRecord) => { updateItem('mobileRecords', r.id, { status: 'failed', progress: r.progress }); message.warning('بارگذاری موبایل لغو شد'); };

  const columns: any[] = [
    { title: 'شناسه فایل', dataIndex: 'fileId', width: 105, render: (v: string) => <span dir="ltr" className="mono pm-code">{v}</span> },
    { title: 'نام فایل', dataIndex: 'fileName', width: 175, ellipsis: true, render: (v: string) => <span dir="ltr">{v}</span> },
    { title: 'کاربر بارگذاری / برداشت', width: 165, render: (_: any, r: MobileRecord) => <div className="pm-two-line"><strong>{r.username}</strong><small>{r.androidUser}</small></div> },
    { title: 'برنامه', width: 230, ellipsis: true, render: (_: any, r: MobileRecord) => <div className="pm-two-line"><strong>{r.programName}</strong><small>{r.programType === 'visit' ? 'بازدید' : 'سرویس'} · نسخه {r.mobileVersion}</small></div> },
    { title: 'تاریخ', width: 125, render: (_: any, r: MobileRecord) => <div className="pm-two-line"><strong>{formatJalali(r.startDate)}</strong><small>{new Date(r.startDate).toLocaleTimeString('fa-IR', { hour: '2-digit', minute: '2-digit' })}</small></div> },
    { title: 'آمار داده', width: 170, render: (_: any, r: MobileRecord) => <Space size={3} wrap><Tag>{formatNumber(r.visits)} بازدید</Tag><Tag color="orange">{formatNumber(r.disaCount)} عیب</Tag><Tag color="cyan">{formatNumber(r.opCount)} عملیات</Tag></Space> },
    { title: 'وضعیت / پیشرفت', width: 165, render: (_: any, r: MobileRecord) => <div className="pm-progress-cell"><StatusTag status={r.status} /><Progress percent={r.progress} size="small" showInfo={false} style={{ width: 80 }} /><span>{r.progress}٪</span></div> },
    { title: '', width: 95, render: (_: any, r: MobileRecord) => r.status === 'failed' ? <Button size="small" icon={<ReloadOutlined />} onClick={() => retry(r)}>بارگذاری مجدد</Button> : r.status === 'queued' || r.status === 'in_progress' ? <Button size="small" danger type="text" icon={<StopOutlined />} onClick={() => cancel(r)}>لغو</Button> : null },
  ];

  return (
    <div className="pm-module">
      <div className="pm-kpis">
        <Kpi label="تبادل داده موبایل" value={mobileRecords.length} hint={`${mobileRecords.filter((m) => m.direction === 'import').length} ورود · ${mobileRecords.filter((m) => m.direction === 'export').length} خروجی`} tone="ink" icon={<MobileOutlined />} />
        <Kpi label="در حال بارگذاری" value={mobileRecords.filter((m) => m.status === 'in_progress' || m.status === 'queued').length} tone="amber" icon={<CloudUploadOutlined />} />
        <Kpi label="موفق" value={mobileRecords.filter((m) => m.status === 'done').length} tone="teal" />
        <Kpi label="ناموفق" value={mobileRecords.filter((m) => m.status === 'failed').length} tone="coral" />
      </div>
      <div className="pm-toolbar">
        <Segmented value={tab} onChange={(v) => setTab(v as any)} options={[{ value: 'import', label: 'ورود اطلاعات از موبایل' }, { value: 'importHistory', label: 'تاریخچه ورود اطلاعات' }, { value: 'exportHistory', label: 'تاریخچه خروجی به موبایل' }]} />
        <span className="pm-toolbar-spacer" />
        {tab === 'exportHistory' ? <Button type="primary" icon={<CloudDownloadOutlined />} onClick={() => openTool('exportMobile')}>خروجی جدید به موبایل</Button> : null}
      </div>
      {tab === 'import' ? (
        <div className="mobile-import-layout">
          <Card size="small" className="mobile-drop-card" title={<span><CloudUploadOutlined /> بارگذاری فایل موبایل</span>}>
            <Upload.Dragger multiple={false} fileList={fileList} beforeUpload={beforeUpload} onChange={({ fileList: fl }) => setFileList(fl)} onRemove={() => { setStaged(null); return true; }} accept=".zip,.json,.geojson,.csv" maxCount={1}>
              <p className="ant-upload-drag-icon"><FileZipOutlined /></p>
              <p className="ant-upload-text">فایل خروجی موبایل را اینجا رها کنید یا کلیک نمایید</p>
              <p className="ant-upload-hint">فرمت ZIP، JSON، GeoJSON یا CSV · حداکثر ۲۰ مگابایت · نسخه موبایل ۲.۸.۴</p>
            </Upload.Dragger>
            {staged ? <div className="mobile-preview">
              <div className="mobile-preview-head"><strong><MobileOutlined /> پیش‌نمایش بارگذاری</strong><Tag color="cyan">{staged.programType === 'visit' ? 'برنامه بازدید' : 'برنامه سرویس'}</Tag></div>
              <div className="pm-detail-grid">
                <div><span>کد برنامه</span><strong dir="ltr">{staged.programId}</strong></div><div><span>نام برنامه</span><strong>{staged.programName}</strong></div>
                <div><span>دوره</span><strong>{staged.courseName}</strong></div><div><span>پیمانکار</span><strong>{staged.contractor}</strong></div>
                <div><span>اکیپ</span><strong>{staged.unit}</strong></div><div><span>کاربر برداشت‌کننده</span><strong>{staged.userName}</strong></div>
              </div>
              <Alert type="warning" showIcon message="تجهیزات درج‌شده در موبایل" description="کاربر گرامی با توجه به درج تجهیز در سمت موبایل، تا زمانی که این تجهیزات در داشبورد بررسی تغییرات اطلاعات پایه تایید نشوند، عیوب، عملیات‌ها و گزارش‌گیری برای آن‌ها امکان‌پذیر نخواهد بود." />
              <Space wrap><Button type="primary" loading={busy} onClick={apply} icon={<CloudUploadOutlined />}>اعمال در سیستم</Button><Button onClick={() => { setStaged(null); setFileList([]); }}>انصراف</Button></Space>
            </div> : null}
          </Card>
          <Card size="small" className="mobile-info-card" title="راهنمای ورود اطلاعات">
            <ol className="pm-help-list"><li>فایل خروجی از دستگاه موبایل (پکیج ZIP یا GeoJSON/CSV) را بارگذاری کنید.</li><li>اطلاعات برنامه، دوره، اکیپ و تعداد بازدیدها را بررسی نمایید.</li><li>با انتخاب «اعمال در سیستم»، داده‌ها در تاریخچه ثبت و تغییرات GIS برای تایید ارسال می‌شوند.</li><li>وضعیت پردازش فایل را در تاریخچه ورود اطلاعات پیگیری کنید؛ امکان بارگذاری مجدد فایل ناموفق وجود دارد.</li></ol>
            <div className="pm-note-box"><strong>یادآوری:</strong> فایل‌های صوتی، تصویری و ZIP تا ۲۰ مگابایت پشتیبانی می‌شوند. داده‌های مکانی بدون تایید در لایه‌های اصلی نمایش داده نمی‌شوند.</div>
          </Card>
        </div>
      ) : (
        <>
          <Card size="small" className="pm-filter-card" title="فیلترهای تاریخچه">
            <div className="pm-filter-grid">
              <label>نوع برنامه<Select allowClear placeholder="همه" value={programType} onChange={setProgramType} options={[{ value: 'visit', label: 'بازدید' }, { value: 'service', label: 'سرویس' }]} style={{ width: '100%' }} /></label>
              <label>وضعیت<Select allowClear placeholder="همه وضعیت‌ها" value={status} onChange={setStatus} options={[{ value: 'queued', label: 'در صف انتظار' }, { value: 'in_progress', label: 'در حال بارگذاری' }, { value: 'done', label: 'موفق' }, { value: 'failed', label: 'ناموفق' }]} style={{ width: '100%' }} /></label>
              <label>از تاریخ<input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></label>
              <label>تا تاریخ<input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></label>
            </div>
          </Card>
          <div className="pm-toolbar"><Button icon={<ReloadOutlined />} onClick={refresh}>تازه‌سازی وضعیت‌ها</Button><span className="pm-toolbar-spacer" /><Button icon={<CloudDownloadOutlined />} onClick={() => downloadBlob('mobile-history.csv', 'fileId,program,status,progress\n' + history.map((h) => `${h.fileId},${h.programName},${h.status},${h.progress}`).join('\n'), 'text/csv')}>خروجی CSV</Button></div>
          <div className="pm-table-wrap"><Table<MobileRecord> rowKey="id" size="middle" dataSource={history} columns={columns} pagination={{ pageSize: 8 }} scroll={{ x: 1180 }} loading={false} locale={{ emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="رکوردی در تاریخچه یافت نشد" /> }} /></div>
        </>
      )}
    </div>
  );
}
