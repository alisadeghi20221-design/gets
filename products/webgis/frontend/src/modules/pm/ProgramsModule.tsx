import { useMemo, useState } from 'react';
import { Badge, Button, Card, Drawer, Empty, Form, Input, InputNumber, Modal, Progress, Segmented, Select, Space, Table, Tag, Timeline, Tooltip, message } from 'antd';
import { CalendarOutlined, CheckCircleOutlined, DownloadOutlined, EditOutlined, EyeOutlined, PlusOutlined, ReloadOutlined, UndoOutlined } from '@ant-design/icons';
import { AREAS, CONTRACTORS, UNITS, USERS, newId, usePmStore, type PmProgram, type ProgramType } from '../../workspace/pmStore';
import { Kpi, PriorityTag, StatusTag, downloadBlob, downloadCsv, formatJalali, printHtml } from '../../workspace/ui';
import { sendMapCommand } from '../../workspace/mapBus';

const fmt = formatJalali;
const TYPE_LABEL: Record<string, string> = { visit: 'برنامه بازدید', service: 'برنامه سرویس' };
const FOLDERS = [{ value: 'all', label: 'همه برنامه‌ها' }, { value: 'current', label: 'نیازمند اقدام من' }, { value: 'sent', label: 'در انتظار دیگران' }];

export default function ProgramsModule() {
  const { programs, updateItem, addItem, removeItem, addLog } = usePmStore();
  const [view, setView] = useState<'workbench' | 'visit' | 'service'>('workbench');
  const [folder, setFolder] = useState('all');
  const [search, setSearch] = useState('');
  const [status, setStatus] = useState<string>();
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [edit, setEdit] = useState<{ open: boolean; record?: PmProgram }>({ open: false });
  const [form] = Form.useForm();
  const [actionComment, setActionComment] = useState('');

  const selected = programs.find((p) => p.id === selectedId) ?? null;
  const list = useMemo(() => programs.filter((p) => {
    if (view === 'visit' && p.type !== 'visit') return false;
    if (view === 'service' && p.type !== 'service') return false;
    if (view === 'workbench') {
      const currentStep = p.workflow.find((s) => s.status === 'current');
      if (folder === 'current' && !(currentStep && ['سرپرست امور', 'مدیر بهره‌برداری', 'کارشناس برنامه‌ریزی'].includes(currentStep.role))) return false;
      if (folder === 'sent' && !(p.status === 'pending' || p.status === 'returned')) return false;
    }
    if (status && p.status !== status) return false;
    if (search) { const q = search.toLowerCase(); if (![p.title, p.code, p.contractor, p.unit, p.areaCode].some((v) => String(v).toLowerCase().includes(q))) return false; }
    return true;
  }), [programs, view, folder, status, search]);

  const stats = {
    total: programs.length, active: programs.filter((p) => p.status === 'in_progress').length, pending: programs.filter((p) => p.status === 'pending' || p.status === 'returned').length,
    done: programs.filter((p) => p.status === 'done').length, defects: programs.reduce((s, p) => s + p.defectCount, 0),
  };

  const openEdit = (record?: PmProgram) => {
    setEdit({ open: true, record });
    form.setFieldsValue(record ?? { type: 'visit', areaCode: 'AM-01', contractor: CONTRACTORS[0], unit: UNITS[0], startDate: '2026-12-20', endDate: '2026-12-28', description: '' });
  };
  const saveEdit = async () => {
    try {
      const values = await form.validateFields();
      const area = AREAS.find((a) => a.code === values.areaCode);
      if (edit.record) {
        updateItem('programs', edit.record.id, { ...values, region: 'تهران' });
        addLog('ویرایش برنامه', edit.record.code);
      } else {
        const item: PmProgram = {
          id: newId('prg'), code: `${values.type === 'visit' ? 'VP' : 'SP'}-1405-${String(Math.floor(Math.random() * 900) + 100)}`, title: values.title, type: values.type as ProgramType,
          status: 'draft', region: 'تهران', areaCode: values.areaCode, contractor: values.contractor, unit: values.unit, startDate: values.startDate, endDate: values.endDate,
          progress: 0, defectCount: 0, score: 0, description: values.description ?? '', workflow: [
            { title: values.type === 'visit' ? 'ثبت برنامه بازدید' : 'ثبت برنامه سرویس', role: 'کارشناس برنامه‌ریزی', user: USERS[0], status: 'done', date: new Date().toISOString() },
            { title: 'تایید سرپرست امور', role: 'سرپرست امور', user: USERS[1], status: 'current' },
            { title: 'اجرا و ثبت نتایج', role: 'اکیپ اجرایی', user: USERS[2], status: 'pending' },
            { title: 'بازبینی و تایید نهایی', role: 'مدیر بهره‌برداری', user: USERS[4], status: 'pending' },
          ],
        };
        addItem('programs', item); addLog('ثبت برنامه', item.code);
      }
      message.success('برنامه با موفقیت ذخیره شد'); setEdit({ open: false });
    } catch { /* validation */ }
  };

  const advance = (p: PmProgram) => {
    const workflow = p.workflow.map((s) => ({ ...s }));
    const idx = workflow.findIndex((s) => s.status === 'current' || s.status === 'rejected');
    if (idx < 0) { message.info('مرحله فعالی برای ارسال وجود ندارد.'); return; }
    workflow[idx] = { ...workflow[idx], status: 'done', date: new Date().toISOString(), comment: actionComment || 'تایید شد' };
    const next = workflow.findIndex((s, i) => i > idx && s.status === 'pending');
    let newStatus = p.status; let progress = p.progress;
    if (next >= 0) { workflow[next] = { ...workflow[next], status: 'current' }; newStatus = workflow[next].title.includes('اجرای') ? 'in_progress' : 'pending'; progress = workflow[next].title.includes('اجرای') ? Math.max(progress, 45) : progress; }
    else { newStatus = 'done'; progress = 100; }
    updateItem('programs', p.id, { workflow, status: newStatus, progress, score: newStatus === 'done' ? Math.max(p.score, 88) : p.score });
    addLog('ارسال به مرحله بعد', p.code); setActionComment(''); message.success('برنامه به مرحله بعد ارسال شد');
  };
  const returnProgram = (p: PmProgram) => {
    const workflow = p.workflow.map((s) => ({ ...s }));
    const idx = workflow.findIndex((s) => s.status === 'current' || s.status === 'rejected');
    if (idx >= 0) workflow[idx] = { ...workflow[idx], status: 'rejected', date: new Date().toISOString(), comment: actionComment || 'نواقص اجرا و مستندات نیازمند اصلاح است.' };
    updateItem('programs', p.id, { workflow, status: 'returned' }); addLog('اعلام نواقص و بازگشت', p.code); setActionComment(''); message.warning('برنامه با ذکر نواقص بازگردانده شد');
  };
  const sendToWorkflow = (p: PmProgram) => { updateItem('programs', p.id, { status: 'pending' }); addLog('ارسال به گردش کار', p.code); message.success('برنامه وارد گردش کار شد'); };
  const printOrder = (p: PmProgram) => {
    printHtml('دستور کار ' + p.code, `<div class="brand">شرکت انتقال دانش صنعت انرژی برق</div><h1>${p.title}</h1><div class="meta"><span>کد: ${p.code}</span><span>نوع: ${TYPE_LABEL[p.type]}</span><span>امور: ${AREAS.find((a) => a.code === p.areaCode)?.title ?? p.areaCode}</span><span>تاریخ: ${fmt(p.startDate)}</span></div><table><tr><th>پیمانکار</th><td>${p.contractor}</td><th>اکیپ</th><td>${p.unit}</td></tr><tr><th>پیشرفت</th><td>${p.progress}٪</td><th>تعداد معایب</th><td>${p.defectCount}</td></tr></table><p>${p.description}</p><h3>مسیر گردش کار</h3><table><tr><th>مرحله</th><th>نقش</th><th>کاربر</th><th>وضعیت</th></tr>${p.workflow.map((s) => `<tr><td>${s.title}</td><td>${s.role}</td><td>${s.user}</td><td>${s.status === 'done' ? 'انجام شده' : s.status === 'rejected' ? 'برگشتی' : s.status === 'current' ? 'جاری' : 'در انتظار'}</td></tr>`).join('')}</table>`);
  };

  const columns = [
    { title: 'کد', dataIndex: 'code', width: 125, render: (v: string) => <span dir="ltr" className="mono pm-code">{v}</span> },
    { title: 'عنوان برنامه', dataIndex: 'title', ellipsis: true, render: (v: string, r: PmProgram) => <button type="button" className="pm-link" onClick={() => setSelectedId(r.id)}>{v}</button> },
    { title: 'نوع', dataIndex: 'type', width: 105, render: (v: string) => <Tag color={v === 'visit' ? 'blue' : 'cyan'}>{TYPE_LABEL[v]}</Tag> },
    { title: 'امور', dataIndex: 'areaCode', width: 85, render: (v: string) => <span dir="ltr">{v}</span> },
    { title: 'پیمانکار / اکیپ', dataIndex: 'contractor', width: 190, ellipsis: true, render: (_: string, r: PmProgram) => <div className="pm-two-line"><strong>{r.contractor}</strong><small>{r.unit}</small></div> },
    { title: 'بازه زمانی', width: 150, render: (_: any, r: PmProgram) => <div className="pm-two-line"><strong>{fmt(r.startDate)}</strong><small>تا {fmt(r.endDate)}</small></div> },
    { title: 'پیشرفت', dataIndex: 'progress', width: 115, sorter: (a: PmProgram, b: PmProgram) => a.progress - b.progress, render: (v: number, r: PmProgram) => <div className="pm-progress-cell"><Progress percent={v} size="small" showInfo={false} strokeColor={v === 100 ? '#1b8a5a' : '#0f766e'} /><span>{v}٪</span>{r.defectCount > 0 ? <Badge count={r.defectCount} size="small" color="#d97706" /> : null}</div> },
    { title: 'وضعیت', dataIndex: 'status', width: 105, render: (v: string) => <StatusTag status={v} /> },
    { title: 'امتیاز', dataIndex: 'score', width: 70, sorter: (a: PmProgram, b: PmProgram) => a.score - b.score, render: (v: number) => v ? <strong>{v}</strong> : <span className="pm-muted">—</span> },
  ];

  return (
    <div className="pm-module">
      <div className="pm-kpis">
        <Kpi label="کل برنامه‌ها" value={stats.total} hint="بازدید و سرویس" tone="ink" icon={<CalendarOutlined />} />
        <Kpi label="در حال اجرا" value={stats.active} hint="اکیپ‌های میدانی فعال" tone="teal" icon={<ReloadOutlined />} />
        <Kpi label="نیازمند اقدام" value={stats.pending} hint="تایید یا رفع نقص" tone="amber" icon={<UndoOutlined />} />
        <Kpi label="انجام‌شده" value={stats.done} hint={`${stats.defects} عیب ثبت‌شده`} tone="teal" icon={<CheckCircleOutlined />} />
      </div>
      <div className="pm-toolbar">
        <Segmented value={view} onChange={(v) => setView(v as any)} options={[{ value: 'workbench', label: 'کارتابل بازدید آزمایشی' }, { value: 'visit', label: 'برنامه‌های بازدید' }, { value: 'service', label: 'برنامه‌های سرویس' }]} />
        {view === 'workbench' ? <Segmented value={folder} onChange={(v) => setFolder(String(v))} options={FOLDERS} /> : null}
        <Input.Search allowClear placeholder="جستجوی عنوان، کد، پیمانکار یا اکیپ" value={search} onChange={(e) => setSearch(e.target.value)} className="pm-search" />
        <Select allowClear placeholder="وضعیت" value={status} onChange={setStatus} style={{ width: 145 }} options={Object.entries({ draft: 'پیش‌نویس', pending: 'در انتظار تایید', in_progress: 'در حال اجرا', done: 'انجام شده', returned: 'برگشتی', canceled: 'لغو شده' }).map(([value, label]) => ({ value, label }))} />
        <span className="pm-toolbar-spacer" />
        <Button icon={<DownloadOutlined />} onClick={() => downloadCsv('programs.csv', [{ title: 'کد', value: (r) => r.code }, { title: 'عنوان', value: (r) => r.title }, { title: 'نوع', value: (r) => TYPE_LABEL[r.type] }, { title: 'امور', value: (r) => r.areaCode }, { title: 'پیمانکار', value: (r) => r.contractor }, { title: 'اکیپ', value: (r) => r.unit }, { title: 'پیشرفت', value: (r) => r.progress }, { title: 'وضعیت', value: (r) => r.status }], list)}>خروجی CSV</Button>
        <Button type="primary" icon={<PlusOutlined />} onClick={() => openEdit()}>برنامه جدید</Button>
      </div>
      <div className="pm-table-wrap">
        <Table<PmProgram> rowKey="id" size="middle" columns={columns as any} dataSource={list} pagination={{ pageSize: 8, showSizeChanger: false }} scroll={{ x: 1120 }} locale={{ emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="برنامه‌ای با این فیلترها یافت نشد" /> }}
          onRow={(r) => ({ onDoubleClick: () => setSelectedId(r.id) })} />
      </div>

      <Drawer open={!!selected} onClose={() => setSelectedId(null)} width={560} title={selected ? `جزئیات برنامه ${selected.code}` : ''} className="pm-detail-drawer" rootClassName="ws-drawer-root"
        extra={selected ? <Space><Button icon={<PrinterIcon />} onClick={() => printOrder(selected)}>چاپ دستور کار</Button><Button icon={<EditOutlined />} onClick={() => openEdit(selected)}>ویرایش</Button></Space> : null}>
        {selected ? (
          <div className="pm-detail">
            <div className="pm-detail-hero">
              <div><span className="pm-eyebrow">{TYPE_LABEL[selected.type]}</span><h3>{selected.title}</h3><p>{selected.description}</p></div>
              <StatusTag status={selected.status} />
            </div>
            <div className="pm-detail-grid">
              <div><span>امور</span><strong>{AREAS.find((a) => a.code === selected.areaCode)?.title ?? selected.areaCode}</strong></div>
              <div><span>پیمانکار</span><strong>{selected.contractor}</strong></div>
              <div><span>اکیپ اجرایی</span><strong>{selected.unit}</strong></div>
              <div><span>بازه اجرا</span><strong>{fmt(selected.startDate)} تا {fmt(selected.endDate)}</strong></div>
              <div><span>پیشرفت</span><strong>{selected.progress}٪</strong></div>
              <div><span>امتیاز ارزیابی</span><strong>{selected.score || '—'}</strong></div>
            </div>
            <div className="pm-progress-wide"><Progress percent={selected.progress} strokeColor={{ '0%': '#0f766e', '100%': '#36b58d' }} /></div>
            <div className="pm-section-head"><h4>مسیر گردش کار</h4><span className="pm-muted">{selected.workflow.filter((s) => s.status === 'done').length} از {selected.workflow.length} مرحله</span></div>
            <Timeline items={selected.workflow.map((s) => ({
              color: s.status === 'done' ? 'green' : s.status === 'rejected' ? 'red' : s.status === 'current' ? '#d97706' : 'gray',
              children: <div className={`pm-flow-step ${s.status}`}><div><strong>{s.title}</strong><StatusTag status={s.status === 'done' ? 'done' : s.status === 'rejected' ? 'returned' : s.status === 'current' ? 'pending' : 'draft'} /></div><small>{s.role} · {s.user}{s.date ? ` · ${fmt(s.date)}` : ''}</small>{s.comment ? <p>{s.comment}</p> : null}</div>,
            }))} />
            {(selected.status === 'pending' || selected.status === 'in_progress' || selected.status === 'returned') ? (
              <Card size="small" className="pm-action-card" title="اقدام کارتابل">
                <Input.TextArea rows={2} placeholder="توضیح اقدام (اختیاری)" value={actionComment} onChange={(e) => setActionComment(e.target.value)} />
                <Space wrap style={{ marginTop: 10 }}>
                  <Button type="primary" icon={<CheckCircleOutlined />} onClick={() => advance(selected)}>تایید و ارسال به مرحله بعد</Button>
                  <Button danger icon={<UndoOutlined />} onClick={() => returnProgram(selected)}>اعلام نواقص و بازگشت</Button>
                </Space>
              </Card>
            ) : null}
            {selected.status === 'draft' ? <Space wrap><Button type="primary" onClick={() => sendToWorkflow(selected)}>ارسال به گردش کار</Button><Button danger onClick={() => { Modal.confirm({ title: 'حذف برنامه', content: 'آیا از حذف این برنامه اطمینان دارید؟', okText: 'حذف', cancelText: 'انصراف', onOk: () => { removeItem('programs', selected.id); setSelectedId(null); addLog('حذف برنامه', selected.code); } }); }}>حذف</Button></Space> : null}
            <Space style={{ marginTop: 14 }}><Button icon={<EyeOutlined />} onClick={() => { sendMapCommand({ type: 'home' }); message.info('نمای کلی محدوده عملیاتی روی نقشه نمایش داده شد'); }}>نمایش محدوده روی نقشه</Button><Button icon={<DownloadOutlined />} onClick={() => downloadBlob(`${selected.code}.json`, JSON.stringify(selected, null, 2), 'application/json')}>دانلود فایل برنامه</Button></Space>
          </div>
        ) : null}
      </Drawer>

      <Modal open={edit.open} title={edit.record ? 'ویرایش برنامه' : 'ثبت برنامه جدید'} onCancel={() => setEdit({ open: false })} onOk={() => { void saveEdit(); }} okText="ذخیره" cancelText="انصراف" width={640} destroyOnHidden>
        <Form form={form} layout="vertical" className="pm-form-grid">
          <Form.Item name="title" label="عنوان برنامه" rules={[{ required: true, message: 'عنوان را وارد کنید' }]} className="span-2"><Input placeholder="مثلاً بازدید دوره‌ای خط ۴۰۰ کیلوولت" /></Form.Item>
          <Form.Item name="type" label="نوع برنامه" rules={[{ required: true }]}><Select options={[{ value: 'visit', label: 'برنامه بازدید' }, { value: 'service', label: 'برنامه سرویس' }]} /></Form.Item>
          <Form.Item name="areaCode" label="امور" rules={[{ required: true }]}><Select options={AREAS.map((a) => ({ value: a.code, label: a.title }))} /></Form.Item>
          <Form.Item name="contractor" label="پیمانکار" rules={[{ required: true }]}><Select showSearch options={CONTRACTORS.map((x) => ({ value: x, label: x }))} /></Form.Item>
          <Form.Item name="unit" label="اکیپ" rules={[{ required: true }]}><Select options={UNITS.map((x) => ({ value: x, label: x }))} /></Form.Item>
          <Form.Item name="startDate" label="تاریخ شروع" rules={[{ required: true }]}><Input type="date" /></Form.Item>
          <Form.Item name="endDate" label="تاریخ پایان" rules={[{ required: true }]}><Input type="date" /></Form.Item>
          <Form.Item name="description" label="توضیحات" className="span-2"><Input.TextArea rows={3} /></Form.Item>
        </Form>
      </Modal>
    </div>
  );
}

function PrinterIcon() { return <span className="anticon"><svg viewBox="0 0 24 24" width="14" height="14" fill="none" stroke="currentColor" strokeWidth="1.8"><path d="M6 9V3h12v6M6 18H4a2 2 0 0 1-2-2v-5a2 2 0 0 1 2-2h16a2 2 0 0 1 2 2v5a2 2 0 0 1-2 2h-2M6 14h12v7H6z" /></svg></span>; }
