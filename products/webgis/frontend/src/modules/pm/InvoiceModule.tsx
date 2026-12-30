import { useMemo, useState } from 'react';
import { Button, Card, Drawer, Empty, Form, Input, InputNumber, Modal, Select, Space, Table, Tag, Timeline, Tooltip, message } from 'antd';
import { AccountBookOutlined, CheckCircleOutlined, DeleteOutlined, DownloadOutlined, EditOutlined, FilePdfOutlined, HistoryOutlined, PlusOutlined, PrinterOutlined, SendOutlined, UndoOutlined } from '@ant-design/icons';
import { AREAS, CONTRACTS, newId, usePmStore, type Invoice } from '../../workspace/pmStore';
import { Kpi, StatusTag, downloadCsv, formatJalali, formatNumber, printHtml } from '../../workspace/ui';

const AREA_TITLE = (code: string) => AREAS.find((a) => a.code === code)?.title ?? code;
const moneyText = (n: number) => formatNumber(Math.round(n));

export default function InvoiceModule() {
  const { invoices, programs, addItem, updateItem, removeItem, addLog } = usePmStore();
  const [tab, setTab] = useState<'all' | 'invoice' | 'aggregate'>('all'); const [status, setStatus] = useState<string>(); const [search, setSearch] = useState('');
  const [selectedKeys, setSelectedKeys] = useState<string[]>([]);
  const [edit, setEdit] = useState<{ open: boolean; record?: Invoice }>({ open: false }); const [form] = Form.useForm();
  const [history, setHistory] = useState<Invoice | null>(null);
  const [comment, setComment] = useState('');
  const list = useMemo(() => invoices.filter((i) => {
    if (tab !== 'all' && i.type !== tab) return false; if (status && i.status !== status) return false;
    if (search && !`${i.number} ${i.title} ${i.contract}`.toLowerCase().includes(search.toLowerCase())) return false; return true;
  }), [invoices, tab, status, search]);
  const totals = { all: invoices.reduce((s, i) => s + i.totalAmount, 0), approved: invoices.filter((i) => i.status === 'approved').reduce((s, i) => s + i.totalAmount, 0), pending: invoices.filter((i) => i.status === 'submitted' || i.status === 'draft').length, aggregate: invoices.filter((i) => i.type === 'aggregate').length };

  const openEdit = (record?: Invoice) => {
    setEdit({ open: true, record });
    form.setFieldsValue(record ?? { contract: CONTRACTS[0], region: 'تهران', areaCode: 'AM-01', status: 'draft', startDate: '2026-12-01', endDate: '2026-12-20', baseAmount: 500000000, nightAmount: 0, overtimeAmount: 0, programIds: [], description: '' });
  };
  const save = async () => {
    try {
      const v = await form.validateFields();
      const base = Number(v.baseAmount ?? 0), night = Number(v.nightAmount ?? 0), overtime = Number(v.overtimeAmount ?? 0);
      if (edit.record) { updateItem('invoices', edit.record.id, { ...v, totalAmount: base + night + overtime, history: [...edit.record.history, { action: 'ویرایش', user: 'مدیر ارشد', date: new Date().toISOString(), comment: 'اطلاعات صورت وضعیت ویرایش شد.' }] }); addLog('ویرایش صورت وضعیت', edit.record.number); }
      else { const item: Invoice = { id: newId('inv'), number: `INV-1405-${String(Math.floor(Math.random() * 900) + 100)}`, title: v.title, type: 'invoice', contract: v.contract, region: v.region ?? 'تهران', areaCode: v.areaCode, status: v.status ?? 'draft', startDate: v.startDate, endDate: v.endDate, baseAmount: base, nightAmount: night, overtimeAmount: overtime, totalAmount: base + night + overtime, score: 0, programIds: v.programIds ?? [], description: v.description ?? '', history: [{ action: 'ایجاد', user: 'مدیر ارشد', date: new Date().toISOString(), comment: 'ثبت اولیه صورت وضعیت' }] }; addItem('invoices', item); addLog('ایجاد صورت وضعیت', item.number); }
      message.success('صورت وضعیت ذخیره شد'); setEdit({ open: false });
    } catch { /* validation */ }
  };
  const transition = (inv: Invoice, action: 'submit' | 'approve' | 'return') => {
    const patch: Partial<Invoice> = action === 'submit' ? { status: 'submitted' } : action === 'approve' ? { status: 'approved', score: inv.score || 88 } : { status: 'returned' };
    const hist = { action: action === 'submit' ? 'ارسال به گردش کار' : action === 'approve' ? 'تایید و ارسال به مرحله بعد' : 'اعلام نواقص و بازگشت', user: 'مدیر ارشد', date: new Date().toISOString(), comment: comment || (action === 'return' ? 'نواقص مدارک و محاسبات نیازمند اصلاح است.' : 'بررسی شد.') };
    updateItem('invoices', inv.id, { ...patch, history: [...inv.history, hist] }); addLog(hist.action, inv.number); setComment(''); message.success('گردش کار صورت وضعیت به‌روزرسانی شد');
  };
  const createAggregate = () => {
    const chosen = invoices.filter((i) => selectedKeys.includes(i.id));
    if (chosen.length < 2) { message.warning('برای ایجاد صورت وضعیت تجمعی حداقل دو ردیف را انتخاب کنید'); return; }
    const base = chosen.reduce((s, i) => s + i.baseAmount, 0), night = chosen.reduce((s, i) => s + i.nightAmount, 0), overtime = chosen.reduce((s, i) => s + i.overtimeAmount, 0);
    const item: Invoice = { id: newId('agg'), number: `AGG-1405-${String(Math.floor(Math.random() * 900) + 100)}`, title: `صورت وضعیت تجمعی ${chosen.map((c) => c.number).join(' + ')}`, type: 'aggregate', contract: chosen[0].contract, region: 'تهران', areaCode: chosen[0].areaCode, status: 'draft', startDate: chosen.map((c) => c.startDate).sort()[0], endDate: chosen.map((c) => c.endDate).sort().reverse()[0], baseAmount: base, nightAmount: night, overtimeAmount: overtime, totalAmount: base + night + overtime, score: 0, programIds: [...new Set(chosen.flatMap((c) => c.programIds))], description: `تجمیع ${chosen.length} صورت وضعیت`, history: [{ action: 'تجمیع', user: 'مدیر ارشد', date: new Date().toISOString(), comment: chosen.map((c) => c.number).join('، ') }] };
    addItem('invoices', item); addLog('ایجاد صورت وضعیت تجمعی', item.number); setSelectedKeys([]); setTab('aggregate'); message.success('صورت وضعیت تجمعی ایجاد شد');
  };
  const printInvoice = (inv: Invoice) => {
    const ps = programs.filter((p) => inv.programIds.includes(p.id));
    printHtml('صورت وضعیت ' + inv.number, `<div class="brand">شرکت انتقال دانش صنعت انرژی برق</div><h1>${inv.title}</h1><div class="meta"><span>شماره: ${inv.number}</span><span>قرارداد: ${inv.contract}</span><span>امور: ${AREA_TITLE(inv.areaCode)}</span><span>دوره: ${formatJalali(inv.startDate)} تا ${formatJalali(inv.endDate)}</span><span>وضعیت: ${inv.status}</span></div><table><tr><th>شرح برنامه‌ها</th><th>پیشرفت</th><th>امتیاز</th></tr>${ps.map((p) => `<tr><td>${p.title} (${p.code})</td><td>${p.progress}٪</td><td>${p.score}</td></tr>`).join('')}</table><table><tr><th>مبلغ با ضرایب و جرایم بدون شب‌کاری و تعطیل‌کاری</th><td>${moneyText(inv.baseAmount)} ریال</td></tr><tr><th>مبلغ شب‌کاری</th><td>${moneyText(inv.nightAmount)} ریال</td></tr><tr><th>مبلغ تعطیل‌کاری</th><td>${moneyText(inv.overtimeAmount)} ریال</td></tr><tr><th>مبلغ کل</th><td><b>${moneyText(inv.totalAmount)} ریال</b></td></tr></table><p>${inv.description}</p><p>امتیاز صورت وضعیت: ${inv.score || '—'} از ۱۰۰</p>`);
  };
  const columns: any[] = [
    { title: 'شماره', dataIndex: 'number', width: 135, fixed: 'right', render: (v: string, r: Invoice) => <div className="pm-two-line"><span dir="ltr" className="mono pm-code">{v}</span>{r.type === 'aggregate' ? <Tag color="purple">تجمعی</Tag> : null}</div> },
    { title: 'عنوان صورت وضعیت', dataIndex: 'title', width: 280, ellipsis: true, render: (v: string, r: Invoice) => <button type="button" className="pm-link" onClick={() => setHistory(r)}>{v}</button> },
    { title: 'قرارداد / امور', width: 230, ellipsis: true, render: (_: any, r: Invoice) => <div className="pm-two-line"><strong>{r.contract}</strong><small>{AREA_TITLE(r.areaCode)}</small></div> },
    { title: 'بازه', width: 145, render: (_: any, r: Invoice) => <div className="pm-two-line"><strong>{formatJalali(r.startDate)}</strong><small>تا {formatJalali(r.endDate)}</small></div> },
    { title: 'مبلغ کل (ریال)', dataIndex: 'totalAmount', width: 160, sorter: (a: Invoice, b: Invoice) => a.totalAmount - b.totalAmount, render: (v: number) => <span dir="ltr" className="pm-amount">{moneyText(v)}</span> },
    { title: 'امتیاز', dataIndex: 'score', width: 80, sorter: (a: Invoice, b: Invoice) => a.score - b.score, render: (v: number) => v ? <strong>{v}</strong> : <span className="pm-muted">—</span> },
    { title: 'وضعیت', dataIndex: 'status', width: 110, render: (v: string) => <StatusTag status={v} /> },
    { title: 'عملیات', width: 160, fixed: 'left', render: (_: any, r: Invoice) => <Space size={0}><Tooltip title="ویرایش"><Button size="small" type="text" icon={<EditOutlined />} onClick={() => openEdit(r)} /></Tooltip><Tooltip title="تاریخچه"><Button size="small" type="text" icon={<HistoryOutlined />} onClick={() => setHistory(r)} /></Tooltip><Tooltip title="چاپ PDF"><Button size="small" type="text" icon={<FilePdfOutlined />} onClick={() => printInvoice(r)} /></Tooltip><Tooltip title="حذف"><Button size="small" type="text" danger icon={<DeleteOutlined />} onClick={() => Modal.confirm({ title: 'حذف صورت وضعیت', content: 'صورت وضعیت انتخاب‌شده حذف شود؟', okText: 'حذف', cancelText: 'انصراف', okButtonProps: { danger: true }, onOk: () => { removeItem('invoices', r.id); addLog('حذف صورت وضعیت', r.number); } })} /></Tooltip></Space> },
  ];

  return (
    <div className="pm-module">
      <div className="pm-kpis">
        <Kpi label="کل صورت وضعیت‌ها" value={invoices.length} hint={`${totals.aggregate} تجمعی`} tone="ink" icon={<AccountBookOutlined />} />
        <Kpi label="مبلغ کل (میلیارد ریال)" value={formatNumber(Math.round(totals.all / 1_000_000_000), 1)} tone="teal" />
        <Kpi label="تاییدشده (میلیارد ریال)" value={formatNumber(Math.round(totals.approved / 1_000_000_000), 1)} hint={`${invoices.filter((i) => i.status === 'approved').length} صورت وضعیت`} tone="amber" />
        <Kpi label="در جریان / برگشتی" value={totals.pending + invoices.filter((i) => i.status === 'returned').length} hint="نیازمند اقدام کارتابل" tone="coral" />
      </div>
      <div className="pm-toolbar">
        <Button.Group><Button type={tab === 'all' ? 'primary' : 'default'} onClick={() => setTab('all')}>همه</Button><Button type={tab === 'invoice' ? 'primary' : 'default'} onClick={() => setTab('invoice')}>صورت وضعیت‌ها</Button><Button type={tab === 'aggregate' ? 'primary' : 'default'} onClick={() => setTab('aggregate')}>صورت وضعیت تجمعی</Button></Button.Group>
        <Input.Search allowClear placeholder="شماره، عنوان یا قرارداد" value={search} onChange={(e) => setSearch(e.target.value)} className="pm-search" />
        <Select allowClear placeholder="وضعیت" value={status} onChange={setStatus} style={{ width: 135 }} options={[{ value: 'draft', label: 'پیش‌نویس' }, { value: 'submitted', label: 'ارسال شده' }, { value: 'approved', label: 'تایید شده' }, { value: 'returned', label: 'برگشتی' }]} />
        <span className="pm-toolbar-spacer" />
        <Button icon={<DownloadOutlined />} onClick={() => downloadCsv('invoices.csv', [{ title: 'شماره', value: (r) => r.number }, { title: 'عنوان', value: (r) => r.title }, { title: 'قرارداد', value: (r) => r.contract }, { title: 'مبلغ کل', value: (r) => r.totalAmount }, { title: 'وضعیت', value: (r) => r.status }], list)}>خروجی CSV</Button>
        <Button icon={<AccountBookOutlined />} onClick={createAggregate}>تجمیع انتخاب‌شده‌ها</Button>
        <Button type="primary" icon={<PlusOutlined />} onClick={() => openEdit()}>ایجاد صورت وضعیت</Button>
      </div>
      <div className="pm-table-wrap">
        <Table<Invoice> rowKey="id" size="middle" dataSource={list} columns={columns} rowSelection={{ selectedRowKeys: selectedKeys, onChange: (keys) => setSelectedKeys(keys as string[]) }} scroll={{ x: 1300 }} pagination={{ pageSize: 7, showSizeChanger: false }} locale={{ emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="صورت وضعیتی یافت نشد" /> }} />
      </div>

      <Drawer open={!!history} onClose={() => setHistory(null)} width={600} title={history ? `تاریخچه و گردش کار ${history.number}` : ''} rootClassName="ws-drawer-root" extra={history ? <Space><Button icon={<PrinterOutlined />} onClick={() => printInvoice(history)}>چاپ</Button></Space> : null}>
        {history ? (() => { const current = invoices.find((i) => i.id === history.id) ?? history; const ps = programs.filter((p) => current.programIds.includes(p.id)); return <div className="pm-detail">
          <div className="pm-detail-hero"><div><span className="pm-eyebrow">{current.type === 'aggregate' ? 'صورت وضعیت تجمعی' : 'صورت وضعیت'}</span><h3>{current.title}</h3><p>{current.description}</p></div><StatusTag status={current.status} /></div>
          <div className="pm-detail-grid"><div><span>قرارداد</span><strong>{current.contract}</strong></div><div><span>امور</span><strong>{AREA_TITLE(current.areaCode)}</strong></div><div><span>مبلغ پایه</span><strong dir="ltr">{moneyText(current.baseAmount)}</strong></div><div><span>شب‌کاری</span><strong dir="ltr">{moneyText(current.nightAmount)}</strong></div><div><span>تعطیل‌کاری</span><strong dir="ltr">{moneyText(current.overtimeAmount)}</strong></div><div><span>مبلغ کل</span><strong dir="ltr">{moneyText(current.totalAmount)} ریال</strong></div><div><span>امتیاز</span><strong>{current.score || '—'}</strong></div><div><span>تعداد برنامه‌ها</span><strong>{ps.length}</strong></div></div>
          {ps.length ? <div className="pm-program-chip-list">{ps.map((p) => <div key={p.id} className="pm-program-chip"><strong>{p.title}</strong><small>{p.code} · پیشرفت {p.progress}٪ · امتیاز {p.score}</small></div>)}</div> : null}
          <Card size="small" className="pm-action-card" title="گردش کار و امتیازدهی">
            <Input.TextArea rows={2} placeholder="توضیح اقدام" value={comment} onChange={(e) => setComment(e.target.value)} />
            <Space wrap style={{ marginTop: 10 }}>
              {current.status === 'draft' ? <Button type="primary" icon={<SendOutlined />} onClick={() => transition(current, 'submit')}>ارسال به گردش کار</Button> : null}
              {current.status === 'submitted' || current.status === 'returned' ? <><Button type="primary" icon={<CheckCircleOutlined />} onClick={() => transition(current, 'approve')}>تایید و ارسال به مرحله بعد</Button><Button danger icon={<UndoOutlined />} onClick={() => transition(current, 'return')}>اعلام نواقص و بازگشت</Button></> : null}
              {current.status === 'approved' ? <Tag color="green">صورت وضعیت در مرحله نهایی تایید شده است.</Tag> : null}
            </Space>
          </Card>
          <div className="pm-section-head"><h4>تاریخچه کارتابل</h4></div>
          <Timeline items={current.history.map((h) => ({ color: 'green', children: <div className="pm-flow-step done"><strong>{h.action}</strong><small>{h.user} · {formatJalali(h.date)}</small><p>{h.comment}</p></div> }))} />
        </div>; })() : null}
      </Drawer>

      <Modal open={edit.open} title={edit.record ? 'ویرایش صورت وضعیت' : 'ایجاد صورت وضعیت جدید'} onCancel={() => setEdit({ open: false })} onOk={() => { void save(); }} okText="ذخیره" cancelText="انصراف" width={680} destroyOnHidden>
        <Form form={form} layout="vertical" className="pm-form-grid">
          <Form.Item name="title" label="عنوان صورت وضعیت" rules={[{ required: true, message: 'عنوان اجباری است' }]} className="span-2"><Input /></Form.Item>
          <Form.Item name="contract" label="قرارداد" rules={[{ required: true, message: 'قرارداد اجباری است' }]}><Select options={CONTRACTS.map((c) => ({ value: c, label: c }))} /></Form.Item>
          <Form.Item name="areaCode" label="امور" rules={[{ required: true }]}><Select options={AREAS.map((a) => ({ value: a.code, label: a.title }))} /></Form.Item>
          <Form.Item name="startDate" label="تاریخ شروع" rules={[{ required: true }]}><Input type="date" /></Form.Item>
          <Form.Item name="endDate" label="تاریخ پایان" rules={[{ required: true }]}><Input type="date" /></Form.Item>
          <Form.Item name="baseAmount" label="مبلغ پایه (ریال)" rules={[{ required: true }]}><InputNumber style={{ width: '100%' }} min={0} step={100000000} /></Form.Item>
          <Form.Item name="nightAmount" label="شب‌کاری (ریال)"><InputNumber style={{ width: '100%' }} min={0} /></Form.Item>
          <Form.Item name="overtimeAmount" label="تعطیل‌کاری (ریال)"><InputNumber style={{ width: '100%' }} min={0} /></Form.Item>
          <Form.Item name="programIds" label="برنامه‌های مرتبط" className="span-2"><Select mode="multiple" allowClear options={programs.map((p) => ({ value: p.id, label: `${p.code} — ${p.title}` }))} optionFilterProp="label" /></Form.Item>
          <Form.Item name="description" label="توضیحات" className="span-2"><Input.TextArea rows={2} /></Form.Item>
        </Form>
      </Modal>
    </div>
  );
}
