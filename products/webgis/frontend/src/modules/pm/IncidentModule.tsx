import { useMemo, useState } from 'react';
import { Button, Card, Empty, Form, Input, InputNumber, Modal, Select, Space, Table, Tag, message } from 'antd';
import { AlertOutlined, DeleteOutlined, EditOutlined, EnvironmentOutlined, FileImageOutlined, PlusOutlined, PrinterOutlined, ThunderboltOutlined } from '@ant-design/icons';
import { AREAS, USERS, newId, usePmStore, type Incident } from '../../workspace/pmStore';
import { Kpi, SEVERITY, StatusTag, downloadCsv, formatJalali, printHtml } from '../../workspace/ui';
import { sendMapCommand } from '../../workspace/mapBus';

const TYPES = ['قطع خط انتقال', 'آتش‌سوزی تجهیز', 'صدمه مکانیکی', 'ناهنجاری جوی', 'خطای حفاظتی', 'نقص تجهیز پست'];
const UNITS = ['اکیپ خط ۱', 'اکیپ پست مرکزی', 'اکیپ تعمیرات اضطراری', 'HSE'];
const EQUIP = ['دکل انتقال ۲۳۰ کیلوولت', 'خط انتقال ۴۰۰ کیلوولت', 'ترانسفورماتور قدرت ۲۳۰/۶۳ کیلوولت', 'کلید قدرت GIS', 'راکتور خط'];

export default function IncidentModule() {
  const { incidents, addItem, updateItem, removeItem, addLog } = usePmStore();
  const [search, setSearch] = useState(''); const [status, setStatus] = useState<string>(); const [severity, setSeverity] = useState<string>();
  const [edit, setEdit] = useState<{ open: boolean; record?: Incident }>({ open: false }); const [form] = Form.useForm(); const [view, setView] = useState<Incident | null>(null);
  const list = useMemo(() => incidents.filter((i) => (!status || i.status === status) && (!severity || i.severity === severity) && (!search || `${i.code} ${i.title} ${i.equipment} ${i.location}`.toLowerCase().includes(search.toLowerCase()))), [incidents, status, severity, search]);
  const openEdit = (record?: Incident) => { setEdit({ open: true, record }); form.setFieldsValue(record ?? { type: TYPES[0], severity: 'medium', status: 'open', date: new Date().toISOString().slice(0, 10), time: '09:30', areaCode: 'AM-01', unit: UNITS[0], reporter: USERS[0], equipment: EQUIP[0], location: '', description: '', lat: 35.7, lon: 51.38 }); };
  const save = async () => {
    try { const v = await form.validateFields(); const area = AREAS.find((a) => a.code === v.areaCode); if (edit.record) { updateItem('incidents', edit.record.id, { ...v, region: 'تهران' }); addLog('ویرایش گزارش حادثه', edit.record.code); } else { const item: Incident = { id: newId('inc'), code: `INC-1405-${String(Math.floor(Math.random() * 900) + 100)}`, title: v.title, type: v.type, severity: v.severity, status: v.status, date: v.date, time: v.time, region: 'تهران', areaCode: v.areaCode, equipment: v.equipment, location: v.location ?? '', description: v.description ?? '', reporter: v.reporter, unit: v.unit, attachment: v.attachment ?? '', lat: Number(v.lat ?? 35.7), lon: Number(v.lon ?? 51.38) }; addItem('incidents', item); addLog('ثبت گزارش حادثه', item.code); } message.success('گزارش حادثه ذخیره شد'); setEdit({ open: false }); } catch { /* validation */ }
  };
  const showMap = (inc: Incident) => { sendMapCommand({ type: 'draw-track', color: '#d97706', points: [{ lon: inc.lon, lat: inc.lat, time: inc.code, speed: 1 }] }); message.success('موقعیت حادثه روی نقشه نمایش داده شد'); };
  const printInc = (inc: Incident) => printHtml(`گزارش حادثه ${inc.code}`, `<div class="brand">شرکت انتقال دانش صنعت انرژی برق</div><h1>${inc.title}</h1><div class="meta"><span>کد: ${inc.code}</span><span>نوع: ${inc.type}</span><span>شدت: ${SEVERITY[inc.severity]?.label}</span><span>وضعیت: ${inc.status}</span><span>تاریخ: ${formatJalali(inc.date)} ${inc.time}</span></div><table><tr><th>امور</th><td>${AREAS.find((a) => a.code === inc.areaCode)?.title}</td><th>تجهیز</th><td>${inc.equipment}</td></tr><tr><th>موقعیت</th><td colspan="3">${inc.location}</td></tr><tr><th>گزارش‌دهنده</th><td>${inc.reporter}</td><th>تیم حاضر</th><td>${inc.unit}</td></tr></table><h3>شرح حادثه</h3><p>${inc.description}</p><p>پیوست: ${inc.attachment || '—'}</p>`);

  const cols: any[] = [
    { title: 'کد حادثه', dataIndex: 'code', width: 125, render: (v: string) => <span dir="ltr" className="mono pm-code">{v}</span> },
    { title: 'عنوان حادثه', dataIndex: 'title', width: 270, ellipsis: true, render: (v: string, r: Incident) => <button type="button" className="pm-link" onClick={() => setView(r)}>{v}</button> },
    { title: 'نوع', dataIndex: 'type', width: 145 }, { title: 'شدت', dataIndex: 'severity', width: 80, render: (v: string) => <Tag color={SEVERITY[v]?.color}>{SEVERITY[v]?.label}</Tag> },
    { title: 'تجهیز / موقعیت', width: 225, render: (_: any, r: Incident) => <div className="pm-two-line"><strong>{r.equipment}</strong><small>{r.location}</small></div> },
    { title: 'امور', dataIndex: 'areaCode', width: 80, render: (v: string) => AREAS.find((a) => a.code === v)?.title.replace('امور تهران', '') ?? v },
    { title: 'تاریخ', dataIndex: 'date', width: 105, render: (v: string, r: Incident) => <div className="pm-two-line"><strong>{formatJalali(v)}</strong><small dir="ltr">{r.time}</small></div> },
    { title: 'وضعیت', dataIndex: 'status', width: 105, render: (v: string) => <StatusTag status={v} /> },
    { title: '', width: 120, fixed: 'left', render: (_: any, r: Incident) => <Space size={0}><Button size="small" type="text" icon={<EditOutlined />} onClick={() => openEdit(r)} /><Button size="small" type="text" icon={<PrinterOutlined />} onClick={() => printInc(r)} /><Button size="small" type="text" danger icon={<DeleteOutlined />} onClick={() => Modal.confirm({ title: 'حذف گزارش حادثه', content: 'گزارش حادثه حذف شود؟', okText: 'حذف', cancelText: 'انصراف', okButtonProps: { danger: true }, onOk: () => { removeItem('incidents', r.id); addLog('حذف گزارش حادثه', r.code); } })} /></Space> },
  ];
  return (
    <div className="pm-module">
      <div className="pm-kpis">
        <Kpi label="کل گزارش‌های حادثه" value={incidents.length} tone="ink" icon={<ThunderboltOutlined />} />
        <Kpi label="حادثه باز" value={incidents.filter((i) => i.status === 'open').length} hint="نیازمند بررسی تیم فنی" tone="coral" icon={<AlertOutlined />} />
        <Kpi label="در حال بررسی" value={incidents.filter((i) => i.status === 'investigating').length} tone="amber" />
        <Kpi label="شدت بحرانی / زیاد" value={incidents.filter((i) => i.severity === 'critical' || i.severity === 'high').length} tone="teal" />
      </div>
      <div className="pm-toolbar">
        <Input.Search allowClear placeholder="کد، عنوان، تجهیز یا موقعیت" value={search} onChange={(e) => setSearch(e.target.value)} className="pm-search" />
        <Select allowClear placeholder="وضعیت" value={status} onChange={setStatus} style={{ width: 130 }} options={[{ value: 'open', label: 'باز' }, { value: 'investigating', label: 'در حال بررسی' }, { value: 'closed', label: 'بسته شده' }]} />
        <Select allowClear placeholder="شدت" value={severity} onChange={setSeverity} style={{ width: 120 }} options={Object.entries(SEVERITY).map(([value, v]) => ({ value, label: v.label }))} />
        <span className="pm-toolbar-spacer" />
        <Button icon={<FileImageOutlined />} onClick={() => downloadCsv('incidents.csv', [{ title: 'کد', value: (r) => r.code }, { title: 'عنوان', value: (r) => r.title }, { title: 'نوع', value: (r) => r.type }, { title: 'شدت', value: (r) => r.severity }, { title: 'وضعیت', value: (r) => r.status }, { title: 'تاریخ', value: (r) => r.date }], list)}>خروجی CSV</Button>
        <Button type="primary" icon={<PlusOutlined />} onClick={() => openEdit()}>ثبت گزارش حادثه</Button>
      </div>
      <div className="pm-table-wrap"><Table<Incident> rowKey="id" size="middle" dataSource={list} columns={cols} pagination={{ pageSize: 7, showSizeChanger: false }} scroll={{ x: 1250 }} locale={{ emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="حادثه‌ای یافت نشد" /> }} /></div>

      <Modal open={edit.open} title={edit.record ? 'ویرایش گزارش حادثه' : 'ثبت گزارش حادثه جدید'} onCancel={() => setEdit({ open: false })} onOk={() => { void save(); }} okText="ذخیره" cancelText="انصراف" width={720} destroyOnHidden>
        <Form form={form} layout="vertical" className="pm-form-grid">
          <Form.Item name="title" label="عنوان حادثه" rules={[{ required: true, message: 'عنوان را وارد کنید' }]} className="span-2"><Input /></Form.Item>
          <Form.Item name="type" label="نوع حادثه"><Select options={TYPES.map((v) => ({ value: v, label: v }))} /></Form.Item>
          <Form.Item name="severity" label="شدت"><Select options={Object.entries(SEVERITY).map(([value, v]) => ({ value, label: v.label }))} /></Form.Item>
          <Form.Item name="status" label="وضعیت"><Select options={[{ value: 'open', label: 'باز' }, { value: 'investigating', label: 'در حال بررسی' }, { value: 'closed', label: 'بسته شده' }]} /></Form.Item>
          <Form.Item name="areaCode" label="امور"><Select options={AREAS.map((a) => ({ value: a.code, label: a.title }))} /></Form.Item>
          <Form.Item name="date" label="تاریخ" rules={[{ required: true }]}><Input type="date" /></Form.Item>
          <Form.Item name="time" label="ساعت"><Input dir="ltr" placeholder="09:30" /></Form.Item>
          <Form.Item name="equipment" label="تجهیز حادثه‌دیده" rules={[{ required: true }]}><Select showSearch options={EQUIP.map((e) => ({ value: e, label: e }))} /></Form.Item>
          <Form.Item name="location" label="موقعیت مکانی" rules={[{ required: true, message: 'موقعیت را وارد کنید' }]}><Input placeholder="مثلاً جاده دماوند، محدوده پست شرق" /></Form.Item>
          <Form.Item name="unit" label="تیم حاضر در محل"><Select options={UNITS.map((u) => ({ value: u, label: u }))} /></Form.Item>
          <Form.Item name="reporter" label="گزارش‌دهنده"><Select options={USERS.map((u) => ({ value: u, label: u }))} /></Form.Item>
          <Form.Item name="lat" label="عرض جغرافیایی"><InputNumber style={{ width: '100%' }} step={0.01} /></Form.Item>
          <Form.Item name="lon" label="طول جغرافیایی"><InputNumber style={{ width: '100%' }} step={0.01} /></Form.Item>
          <Form.Item name="attachment" label="نام فایل پیوست" className="span-2"><Input placeholder="incident-photo.jpg" /></Form.Item>
          <Form.Item name="description" label="شرح حادثه" className="span-2"><Input.TextArea rows={3} /></Form.Item>
        </Form>
      </Modal>

      <Modal open={!!view} onCancel={() => setView(null)} footer={null} width={700} title={view ? `گزارش حادثه ${view.code}` : ''} rootClassName="ws-modal-root">
        {view ? <div className="pm-detail">
          <div className="pm-detail-hero"><div><span className="pm-eyebrow">{view.type}</span><h3>{view.title}</h3><p>{view.description}</p></div><Space direction="vertical" size={4}><Tag color={SEVERITY[view.severity]?.color}>شدت {SEVERITY[view.severity]?.label}</Tag><StatusTag status={view.status} /></Space></div>
          <div className="pm-detail-grid"><div><span>تجهیز</span><strong>{view.equipment}</strong></div><div><span>موقعیت</span><strong>{view.location}</strong></div><div><span>تاریخ و ساعت</span><strong>{formatJalali(view.date)} · {view.time}</strong></div><div><span>امور</span><strong>{AREAS.find((a) => a.code === view.areaCode)?.title}</strong></div><div><span>گزارش‌دهنده</span><strong>{view.reporter}</strong></div><div><span>تیم حاضر</span><strong>{view.unit}</strong></div><div><span>مختصات</span><strong dir="ltr">{view.lat.toFixed(5)}, {view.lon.toFixed(5)}</strong></div><div><span>پیوست</span><strong>{view.attachment || '—'}</strong></div></div>
          <Space wrap><Button type="primary" icon={<EnvironmentOutlined />} onClick={() => showMap(view)}>نمایش موقعیت روی نقشه</Button><Button icon={<PrinterOutlined />} onClick={() => printInc(view)}>چاپ گزارش</Button><Button icon={<EditOutlined />} onClick={() => { setView(null); openEdit(view); }}>ویرایش</Button></Space>
        </div> : null}
      </Modal>
    </div>
  );
}
