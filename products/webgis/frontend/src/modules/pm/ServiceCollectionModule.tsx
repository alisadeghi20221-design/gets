import { useMemo, useState } from 'react';
import { Button, Card, Checkbox, Drawer, Empty, Form, Input, Modal, Select, Space, Switch, Table, Tag, message } from 'antd';
import { ApartmentOutlined, DeleteOutlined, EditOutlined, PlusOutlined, ProjectOutlined, TeamOutlined, ToolOutlined, ClockCircleOutlined } from '@ant-design/icons';
import { CONTRACTORS, UNITS, USERS, newId, usePmStore, type PmProgram, type ServiceCollection } from '../../workspace/pmStore';
import { Kpi, StatusTag, formatJalali } from '../../workspace/ui';

const TYPE_OPTIONS = ['سرویس دوره‌ای', 'تست و راه‌اندازی', 'بازدید', 'تعمیرات'].map((v) => ({ value: v, label: v }));
const NATURE_OPTIONS = ['برنامه‌ریزی‌شده', 'موردی', 'فوق‌برنامه'].map((v) => ({ value: v, label: v }));
const STATUS_OPTIONS = [{ value: 'draft', label: 'پیش‌نویس' }, { value: 'monthly_approval', label: 'در انتظار تایید ماهیانه' }, { value: 'approved', label: 'تایید سالیانه' }, { value: 'completed', label: 'انجام‌شده' }, { value: 'canceled', label: 'لغو‌شده' }];
const MACHINES = ['دوربین حرارتی FLIR', 'تستر عایق ۵ کیلوولت', 'مولتی‌متر دیجیتال', 'تراز لیزری', 'هیدرومتر هیدرولیک', 'ون تست سیار'];

export default function ServiceCollectionModule() {
  const { serviceCollections, programs, addItem, updateItem, removeItem, addLog } = usePmStore();
  const [search, setSearch] = useState(''); const [status, setStatus] = useState<string>(); const [type, setType] = useState<string>();
  const [edit, setEdit] = useState<{ open: boolean; record?: ServiceCollection }>({ open: false });
  const [programsFor, setProgramsFor] = useState<ServiceCollection | null>(null);
  const [resource, setResource] = useState<{ open: boolean; mode: 'hr' | 'machines' | 'time'; record?: ServiceCollection }>({ open: false, mode: 'hr' });
  const [form] = Form.useForm();
  const [addProgramId, setAddProgramId] = useState<string>();
  const [hrSelection, setHrSelection] = useState<string[]>([]); const [machineSelection, setMachineSelection] = useState<string[]>([]); const [timeFields, setTimeFields] = useState<any>({});

  const list = useMemo(() => serviceCollections.filter((c) => {
    if (status && c.status !== status) return false; if (type && c.type !== type) return false;
    if (search && !`${c.name} ${c.code} ${c.type} ${c.comment}`.toLowerCase().includes(search.toLowerCase())) return false; return true;
  }), [serviceCollections, status, type, search]);

  const openEdit = (record?: ServiceCollection) => { setEdit({ open: true, record }); form.setFieldsValue(record ?? { type: TYPE_OPTIONS[0].value, nature: NATURE_OPTIONS[0].value, status: 'draft', startDate: '2026-12-20', endDate: '2026-12-30', startDailyHour: '08:00', endDailyHour: '16:00', irregularWorkHours: false, requirePowerOff: false, transmissionDistribution: false, comment: '' }); };
  const save = async () => {
    try { const v = await form.validateFields(); if (edit.record) { updateItem('serviceCollections', edit.record.id, v); addLog('ویرایش مجموعه برنامه', edit.record.code); } else { const item: ServiceCollection = { id: newId('col'), code: `SPC-1405-${String(Math.floor(Math.random() * 900) + 100)}`, name: v.name, type: v.type, nature: v.nature, status: v.status, startDate: v.startDate, endDate: v.endDate, startDailyHour: v.startDailyHour, endDailyHour: v.endDailyHour, irregularWorkHours: !!v.irregularWorkHours, requirePowerOff: !!v.requirePowerOff, transmissionDistribution: !!v.transmissionDistribution, comment: v.comment ?? '', programIds: [] }; addItem('serviceCollections', item); addLog('ثبت مجموعه برنامه', item.code); } message.success('مجموعه برنامه ذخیره شد'); setEdit({ open: false }); } catch { /* validation */ }
  };
  const remove = (c: ServiceCollection) => Modal.confirm({ title: 'حذف مجموعه برنامه', content: 'این مجموعه برنامه دارای برنامه است و با حذف آن برنامه‌ها نیز حذف می‌گردند. آیا مطمئن هستید؟', okText: 'حذف', cancelText: 'انصراف', okButtonProps: { danger: true }, onOk: () => { removeItem('serviceCollections', c.id); addLog('حذف مجموعه برنامه', c.code); message.success('مجموعه برنامه حذف شد'); } });
  const addProgram = () => { if (!programsFor || !addProgramId || programsFor.programIds.includes(addProgramId)) return; updateItem('serviceCollections', programsFor.id, { programIds: [...programsFor.programIds, addProgramId] }); setProgramsFor({ ...programsFor, programIds: [...programsFor.programIds, addProgramId] }); setAddProgramId(undefined); };
  const removeProgram = (pid: string) => { if (!programsFor) return; const ids = programsFor.programIds.filter((x) => x !== pid); updateItem('serviceCollections', programsFor.id, { programIds: ids }); setProgramsFor({ ...programsFor, programIds: ids }); };
  const openResource = (mode: 'hr' | 'machines' | 'time', record: ServiceCollection) => {
    setResource({ open: true, mode, record });
    setHrSelection(((record as any).hrTeam as string[] | undefined) ?? [USERS[0], USERS[2]]);
    setMachineSelection(((record as any).machines as string[] | undefined) ?? [MACHINES[0]]);
    setTimeFields({ slots: ((record as any).intermittentSlots as string[] | undefined) ?? ['شنبه ۱۶:۰۰ تا ۲۰:۰۰'] });
  };
  const saveResource = () => {
    if (!resource.record) return;
    if (resource.mode === 'hr') updateItem('serviceCollections', resource.record.id, { hrTeam: hrSelection });
    if (resource.mode === 'machines') updateItem('serviceCollections', resource.record.id, { machines: machineSelection });
    if (resource.mode === 'time') updateItem('serviceCollections', resource.record.id, { intermittentSlots: timeFields.slots ?? [] });
    setResource({ open: false, mode: 'hr' }); message.success('اطلاعات منابع ذخیره شد');
  };

  const statusLabel = (s: string) => STATUS_OPTIONS.find((o) => o.value === s)?.label ?? s;

  return (
    <div className="pm-module">
      <div className="pm-kpis">
        <Kpi label="کل مجموعه‌ها" value={serviceCollections.length} tone="ink" icon={<ProjectOutlined />} />
        <Kpi label="تایید سالیانه" value={serviceCollections.filter((c) => c.status === 'approved').length} tone="teal" />
        <Kpi label="در انتظار تایید" value={serviceCollections.filter((c) => c.status === 'monthly_approval' || c.status === 'draft').length} tone="amber" />
        <Kpi label="برنامه‌های عضو" value={serviceCollections.reduce((s, c) => s + c.programIds.length, 0)} hint={`${programs.length} برنامه در سامانه`} tone="coral" icon={<ApartmentOutlined />} />
      </div>
      <div className="pm-toolbar">
        <Input.Search allowClear placeholder="جستجوی نام، کد یا نوع مجموعه" value={search} onChange={(e) => setSearch(e.target.value)} className="pm-search" />
        <Select allowClear placeholder="وضعیت" value={status} onChange={setStatus} options={STATUS_OPTIONS} style={{ width: 180 }} />
        <Select allowClear placeholder="نوع برنامه" value={type} onChange={setType} options={TYPE_OPTIONS} style={{ width: 160 }} />
        <span className="pm-toolbar-spacer" />
        <Button type="primary" icon={<PlusOutlined />} onClick={() => openEdit()}>افزودن مجموعه برنامه</Button>
      </div>
      <div className="pm-table-wrap">
        <Table<ServiceCollection> rowKey="id" size="middle" dataSource={list} pagination={{ pageSize: 6, showSizeChanger: false }} scroll={{ x: 1080 }} locale={{ emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="مجموعه‌ای یافت نشد" /> }}
          columns={[
            { title: 'کد', dataIndex: 'code', width: 130, render: (v: string) => <span dir="ltr" className="mono pm-code">{v}</span> },
            { title: 'نام مجموعه برنامه', dataIndex: 'name', width: 260, ellipsis: true, render: (v: string, r: any) => <button type="button" className="pm-link" onClick={() => setProgramsFor(r)}>{v}</button> },
            { title: 'نوع / ماهیت', width: 175, render: (_: any, r: any) => <div className="pm-two-line"><strong>{r.type}</strong><small>{r.nature}</small></div> },
            { title: 'بازه اجرا', width: 170, render: (_: any, r: any) => <div className="pm-two-line"><strong>{formatJalali(r.startDate)} تا {formatJalali(r.endDate)}</strong><small dir="ltr">{r.startDailyHour} - {r.endDailyHour}</small></div> },
            { title: 'شرایط', width: 185, render: (_: any, r: any) => <Space size={3} wrap>{r.requirePowerOff ? <Tag color="red">نیاز به خروج</Tag> : <Tag color="default">بدون خروج</Tag>}{r.irregularWorkHours ? <Tag color="gold">نامتناوب</Tag> : null}{r.transmissionDistribution ? <Tag color="cyan">انتقال و توزیع</Tag> : null}</Space> },
            { title: 'برنامه‌ها', dataIndex: 'programIds', width: 85, align: 'center', render: (ids: string[]) => <Tag color={ids.length ? 'teal' : 'default'}>{ids.length}</Tag> },
            { title: 'وضعیت', dataIndex: 'status', width: 150, render: (v: string) => <Tag color={v === 'approved' || v === 'completed' ? 'green' : v === 'canceled' ? 'default' : 'gold'}>{statusLabel(v)}</Tag> },
            { title: 'عملیات', width: 210, fixed: 'left', render: (_: any, r: any) => <Space size={2} wrap><Button size="small" type="text" icon={<EditOutlined />} onClick={() => openEdit(r)}>ویرایش</Button><Button size="small" type="text" danger icon={<DeleteOutlined />} onClick={() => remove(r)}>حذف</Button></Space> },
          ] as any}
          expandable={{ expandedRowRender: (r) => <div className="pm-expand-grid"><div><span>توضیحات</span><strong>{r.comment || '—'}</strong></div><div><span>تیم انسانی</span><strong>{(((r as any).hrTeam as string[]) ?? [USERS[0], USERS[2]]).join('، ')}</strong></div><div><span>ماشین‌آلات</span><strong>{(((r as any).machines as string[]) ?? [MACHINES[0]]).join('، ')}</strong></div><div><span>ساعات نامتناوب</span><strong>{(((r as any).intermittentSlots as string[]) ?? ['شنبه ۱۶:۰۰ تا ۲۰:۰۰']).join('، ')}</strong></div></div> }}
        />
      </div>
      <div className="pm-toolbar pm-toolbar-soft"><span className="pm-toolbar-caption">مدیریت منابع مجموعه‌های برنامه</span><Button size="small" icon={<TeamOutlined />} onClick={() => openResource('hr', serviceCollections[0])}>تیم انسانی</Button><Button size="small" icon={<ToolOutlined />} onClick={() => openResource('machines', serviceCollections[0])}>تجهیزات و ماشین‌آلات</Button><Button size="small" icon={<ClockCircleOutlined />} onClick={() => openResource('time', serviceCollections[0])}>زمان کار نامتناوب</Button></div>

      <Modal open={edit.open} title={edit.record ? 'ویرایش مجموعه برنامه' : 'افزودن مجموعه برنامه'} onCancel={() => setEdit({ open: false })} onOk={() => { void save(); }} okText="ذخیره" cancelText="انصراف" width={680} destroyOnHidden>
        <Form form={form} layout="vertical" className="pm-form-grid">
          <Form.Item name="name" label="نام مجموعه برنامه" rules={[{ required: true, message: 'نام مجموعه را وارد کنید' }]} className="span-2"><Input /></Form.Item>
          <Form.Item name="type" label="نوع برنامه" rules={[{ required: true }]}><Select options={TYPE_OPTIONS} /></Form.Item>
          <Form.Item name="nature" label="ماهیت برنامه" rules={[{ required: true }]}><Select options={NATURE_OPTIONS} /></Form.Item>
          <Form.Item name="status" label="وضعیت" rules={[{ required: true }]}><Select options={STATUS_OPTIONS} /></Form.Item>
          <Form.Item name="startDate" label="تاریخ شروع" rules={[{ required: true }]}><Input type="date" /></Form.Item>
          <Form.Item name="endDate" label="تاریخ پایان" rules={[{ required: true }]}><Input type="date" /></Form.Item>
          <Form.Item name="startDailyHour" label="ساعت شروع روزانه"><Input dir="ltr" placeholder="08:00" /></Form.Item>
          <Form.Item name="endDailyHour" label="ساعت پایان روزانه"><Input dir="ltr" placeholder="16:00" /></Form.Item>
          <Form.Item name="irregularWorkHours" label="زمان کار نامتناوب" valuePropName="checked"><Switch /></Form.Item>
          <Form.Item name="requirePowerOff" label="نیاز به خروج" valuePropName="checked"><Switch /></Form.Item>
          <Form.Item name="transmissionDistribution" label="اشتراک انتقال و فوق‌توزیع" valuePropName="checked"><Switch /></Form.Item>
          <Form.Item name="comment" label="توضیحات" className="span-2"><Input.TextArea rows={2} /></Form.Item>
        </Form>
      </Modal>

      <Drawer open={!!programsFor} onClose={() => setProgramsFor(null)} width={540} title={programsFor ? `برنامه‌های مجموعه «${programsFor.name}»` : ''} rootClassName="ws-drawer-root">
        {programsFor ? <div className="pm-detail">
          <div className="collection-add-row"><Select showSearch optionFilterProp="label" placeholder="انتخاب برنامه برای افزودن" value={addProgramId} onChange={setAddProgramId} style={{ flex: 1 }} options={programs.filter((p) => !programsFor.programIds.includes(p.id)).map((p) => ({ value: p.id, label: `${p.code} — ${p.title}` }))} /><Button type="primary" icon={<PlusOutlined />} onClick={addProgram} disabled={!addProgramId}>افزودن</Button></div>
          {programsFor.programIds.length === 0 ? <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="برنامه‌ای به این مجموعه متصل نشده است" /> : programsFor.programIds.map((pid) => { const p = programs.find((x) => x.id === pid); if (!p) return null; return <div key={pid} className="collection-program-row"><div className="pm-two-line"><strong>{p.title}</strong><small dir="ltr">{p.code} · {p.contractor}</small></div><StatusTag status={p.status} /><Button size="small" type="text" danger icon={<DeleteOutlined />} onClick={() => removeProgram(pid)} aria-label="حذف برنامه از مجموعه" /></div>; })}
          <Space wrap style={{ marginTop: 14 }}><Button icon={<TeamOutlined />} onClick={() => openResource('hr', programsFor)}>تیم انسانی</Button><Button icon={<ToolOutlined />} onClick={() => openResource('machines', programsFor)}>ماشین‌آلات</Button><Button icon={<ClockCircleOutlined />} onClick={() => openResource('time', programsFor)}>زمان نامتناوب</Button></Space>
        </div> : null}
      </Drawer>

      <Modal open={resource.open} title={resource.mode === 'hr' ? 'تیم انسانی مجموعه' : resource.mode === 'machines' ? 'تجهیزات و ماشین‌آلات' : 'زمان کار نامتناوب'} onCancel={() => setResource({ open: false, mode: 'hr' })} onOk={saveResource} okText="ذخیره" cancelText="انصراف" destroyOnHidden>
        <div className="pm-resource-form">
          {resource.mode === 'hr' ? <><p className="pm-muted">اعضای تیم انسانی مجموعه «{resource.record?.name}» را انتخاب کنید.</p><Checkbox.Group value={hrSelection} onChange={(v) => setHrSelection(v as string[])} options={USERS.map((u) => ({ value: u, label: `${u} — ${UNITS[USERS.indexOf(u) % UNITS.length]}` }))} className="pm-checkbox-col" /></> : null}
          {resource.mode === 'machines' ? <><p className="pm-muted">ماشین‌آلات و تجهیزات مورد نیاز را انتخاب کنید.</p><Checkbox.Group value={machineSelection} onChange={(v) => setMachineSelection(v as string[])} options={MACHINES.map((m) => ({ value: m, label: m }))} className="pm-checkbox-col" /></> : null}
          {resource.mode === 'time' ? <><p className="pm-muted">بازه‌های کاری نامتناوب (هر بازه در یک خط).</p><Input.TextArea rows={4} value={(timeFields.slots ?? []).join('\n')} onChange={(e) => setTimeFields({ ...timeFields, slots: e.target.value.split('\n').filter(Boolean) })} placeholder="شنبه ۱۶:۰۰ تا ۲۰:۰۰" /></> : null}
        </div>
      </Modal>
    </div>
  );
}
