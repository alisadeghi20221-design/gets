import { useMemo, useState } from 'react';
import { Button, Card, Empty, Input, Modal, Select, Segmented, Space, Table, Tag, message } from 'antd';
import { CheckOutlined, CloseOutlined, DiffOutlined, EnvironmentOutlined, ReloadOutlined } from '@ant-design/icons';
import { usePmStore, type GisChange } from '../../workspace/pmStore';
import { Kpi, StatusTag, formatJalali } from '../../workspace/ui';
import { sendMapCommand } from '../../workspace/mapBus';

const OP_LABEL: Record<string, string> = { insert: 'درج', update: 'به‌روزرسانی', delete: 'حذف' };

export default function UpdateGisModule() {
  const { gisChanges, updateItem, addLog } = usePmStore();
  const [tab, setTab] = useState<'all' | 'visit' | 'service' | 'tree'>('all'); const [status, setStatus] = useState<string>(); const [op, setOp] = useState<string>(); const [search, setSearch] = useState(''); const [selectedKeys, setSelectedKeys] = useState<string[]>([]);
  const list = useMemo(() => gisChanges.filter((c) => (tab === 'all' || c.programType === tab) && (!status || c.status === status) && (!op || c.operation === op) && (!search || `${c.layer} ${c.entity} ${c.edsId} ${c.attrFa} ${c.attrEn} ${c.uploadBy}`.toLowerCase().includes(search.toLowerCase()))), [gisChanges, tab, status, op, search]);
  const pending = gisChanges.filter((c) => c.status === 'pending');
  const apply = (ids: string[], statusValue: 'approved' | 'rejected') => {
    if (ids.length === 0) { message.warning('رکوردی انتخاب نشده است'); return; }
    Modal.confirm({ title: statusValue === 'approved' ? 'تایید تغییرات GIS' : 'عدم تایید تغییرات GIS', content: 'آیا از تایید / عدم تایید این اطلاعات اطمینان دارید؟ پس از تایید یا عدم تایید، رکورد از لیست بررسی حذف خواهد شد.', okText: 'تایید', cancelText: 'انصراف', onOk: () => { ids.forEach((id) => updateItem('gisChanges', id, { status: statusValue })); addLog(statusValue === 'approved' ? 'تایید تغییرات اطلاعات پایه' : 'عدم تایید تغییرات اطلاعات پایه', `${ids.length} رکورد`); setSelectedKeys([]); message.success(statusValue === 'approved' ? 'تغییرات تایید شد' : 'تغییرات رد شد'); } });
  };
  const cols: any[] = [
    { title: 'کد GIS', dataIndex: 'edsId', width: 95, render: (v: string) => <span dir="ltr" className="mono pm-code">{v}</span> },
    { title: 'لایه / موجودیت', width: 175, render: (_: any, r: GisChange) => <div className="pm-two-line"><strong>{r.layer}</strong><small dir="ltr">{r.entity} · {r.entityEn}</small></div> },
    { title: 'عملیات', dataIndex: 'operation', width: 90, render: (v: string) => <Tag color={v === 'insert' ? 'green' : v === 'update' ? 'blue' : 'red'}>{OP_LABEL[v]}</Tag> },
    { title: 'نام ستون', width: 135, render: (_: any, r: GisChange) => <div className="pm-two-line"><strong>{r.attrFa}</strong><small dir="ltr">{r.attrEn}</small></div> },
    { title: 'مقدار قبلی ← مقدار جدید', width: 190, render: (_: any, r: GisChange) => <div className="pm-diff"><span>{r.lastValue}</span><b>←</b><strong>{r.newValue}</strong></div> },
    { title: 'برنامه / منبع', width: 135, render: (_: any, r: GisChange) => <div className="pm-two-line"><strong>{r.programType === 'visit' ? 'برنامه بازدید' : r.programType === 'service' ? 'برنامه سرویس' : 'ساختار درختی'}</strong><small>موبایل · {r.uploadBy}</small></div> },
    { title: 'مختصات', width: 130, render: (_: any, r: GisChange) => <span dir="ltr" className="pm-coord">{r.x.toFixed(3)}, {r.y.toFixed(3)}</span> },
    { title: 'تاریخ تغییر', dataIndex: 'date', width: 110, render: (v: string) => formatJalali(v) },
    { title: 'وضعیت', dataIndex: 'status', width: 100, render: (v: string) => <StatusTag status={v} /> },
    { title: '', width: 80, fixed: 'left', render: (_: any, r: GisChange) => <Button size="small" type="text" icon={<EnvironmentOutlined />} onClick={() => { sendMapCommand({ type: 'draw-track', color: '#d97706', points: [{ lon: r.x, lat: r.y, time: r.edsId, speed: 1 }] }); message.success('موقعیت تغییر روی نقشه نمایش داده شد'); }} /> },
  ];
  return (
    <div className="pm-module">
      <div className="pm-kpis">
        <Kpi label="تغییرات در انتظار بررسی" value={pending.length} hint="ثبت‌شده از موبایل و وب" tone="amber" icon={<DiffOutlined />} />
        <Kpi label="درج" value={gisChanges.filter((c) => c.operation === 'insert').length} tone="teal" />
        <Kpi label="به‌روزرسانی" value={gisChanges.filter((c) => c.operation === 'update').length} tone="ink" />
        <Kpi label="حذف" value={gisChanges.filter((c) => c.operation === 'delete').length} tone="coral" />
      </div>
      <div className="pm-toolbar">
        <Segmented value={tab} onChange={(v) => setTab(v as any)} options={[{ value: 'all', label: 'همه' }, { value: 'visit', label: 'برنامه بازدید' }, { value: 'service', label: 'برنامه سرویس' }, { value: 'tree', label: 'ساختار درختی' }]} />
        <Input.Search allowClear placeholder="کد GIS، لایه، ستون یا بارگذاری‌کننده" value={search} onChange={(e) => setSearch(e.target.value)} className="pm-search" />
        <Select allowClear placeholder="عملیات" value={op} onChange={setOp} style={{ width: 125 }} options={Object.entries(OP_LABEL).map(([value, label]) => ({ value, label }))} />
        <Select allowClear placeholder="وضعیت" value={status} onChange={setStatus} style={{ width: 120 }} options={[{ value: 'pending', label: 'در انتظار بررسی' }, { value: 'approved', label: 'تایید شده' }, { value: 'rejected', label: 'رد شده' }]} />
        <span className="pm-toolbar-spacer" />
        <Button icon={<ReloadOutlined />} onClick={() => message.success('داده از سرور دریافت و جدول تازه‌سازی شد')}>دریافت مجدد</Button>
        <Button type="primary" icon={<CheckOutlined />} disabled={selectedKeys.length === 0} onClick={() => apply(selectedKeys, 'approved')}>تایید موارد انتخابی</Button>
        <Button danger icon={<CloseOutlined />} disabled={selectedKeys.length === 0} onClick={() => apply(selectedKeys, 'rejected')}>عدم تایید</Button>
      </div>
      <div className="pm-table-wrap"><Table<GisChange> rowKey="id" size="middle" dataSource={list} columns={cols} rowSelection={{ selectedRowKeys: selectedKeys, onChange: (keys) => setSelectedKeys(keys as string[]) }} scroll={{ x: 1350, y: 390 }} pagination={{ pageSize: 10, showSizeChanger: false }} locale={{ emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="تغییر اطلاعات پایه‌ای یافت نشد" /> }} /></div>
      <div className="pm-note-box" style={{ marginTop: 10 }}><strong>نکته:</strong> تغییرات تاییدشده در لایه‌های اصلی اعمال و در گزارش‌گیری قابل استفاده می‌شوند؛ تغییرات ردشده از چرخه اعمال خارج می‌شوند.</div>
    </div>
  );
}
