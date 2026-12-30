import { useMemo, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { Button, Card, Empty, Form, Input, Modal, Select, Space, Switch, Table, Tag, message } from 'antd';
import { ArrowLeftOutlined, DeleteOutlined, EditOutlined, ExportOutlined, PlusOutlined, ReloadOutlined, SearchOutlined, SettingOutlined, UploadOutlined } from '@ant-design/icons';
import { ALL_SETTINGS_SECTIONS, SETTINGS_GROUPS, sectionLabel } from '../workspace/settingsCatalog';
import { newId, usePmStore, type SettingRow } from '../workspace/pmStore';
import { downloadCsv, formatJalali } from '../workspace/ui';

export default function SettingsPage() {
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const section = params.get('section') || 'contractors';
  const { settings, logs, addSettingRow, updateSettingRow, removeSettingRow, resetAll } = usePmStore();
  const rows = settings[section] ?? [];
  const meta = ALL_SETTINGS_SECTIONS.find((s) => s.key === section) ?? ALL_SETTINGS_SECTIONS[0];
  const [search, setSearch] = useState('');
  const [edit, setEdit] = useState<{ open: boolean; row?: SettingRow }>({ open: false });
  const [form] = Form.useForm();

  const columns = useMemo(() => {
    const keys = rows.length ? Object.keys(rows[0]).filter((k) => !['id', '_status'].includes(k)) : ['عنوان', 'کد'];
    return keys;
  }, [rows]);
  const filtered = useMemo(() => rows.filter((r) => !search || Object.values(r).some((v) => String(v ?? '').toLowerCase().includes(search.toLowerCase()))), [rows, search]);

  const selectSection = (key: string) => { setSearch(''); setParams({ section: key }); };
  const openEdit = (row?: SettingRow) => { setEdit({ open: true, row }); const values: any = { _status: 'active' }; columns.forEach((c) => { values[c] = row?.[c] ?? ''; }); form.setFieldsValue(values); };
  const save = async () => {
    try {
      const v = await form.validateFields();
      if (edit.row) { updateSettingRow(section, edit.row.id, v); message.success('رکورد ویرایش شد'); }
      else { addSettingRow(section, { id: newId(section), ...v }); message.success('رکورد جدید اضافه شد'); }
      setEdit({ open: false });
    } catch { /* validation */ }
  };
  const remove = (row: SettingRow) => Modal.confirm({ title: 'حذف رکورد', content: 'آیا از حذف این رکورد اطمینان دارید؟', okText: 'حذف', cancelText: 'انصراف', okButtonProps: { danger: true }, onOk: () => { removeSettingRow(section, row.id); message.success('رکورد حذف شد'); } });
  const resetDemo = () => Modal.confirm({ title: 'بازیابی داده‌های نمونه', content: 'تمام تغییرات محلی تمام ماژول‌ها به داده‌های اولیه بازگردانده می‌شود. ادامه می‌دهید؟', okText: 'بازیابی', cancelText: 'انصراف', onOk: () => { resetAll(); message.success('داده‌های نمونه بازیابی شد'); } });

  return (
    <div className="settings-page">
      <div className="settings-topbar">
        <Button icon={<ArrowLeftOutlined />} onClick={() => navigate('/app/map')}>بازگشت به میز کار</Button>
        <div className="settings-title"><SettingOutlined /><div><h1>تنظیمات سامانه پایش</h1><p>مدیریت اطلاعات پایه، منابع، قراردادها، تجهیزات و پارامترهای سامانه</p></div></div>
      </div>
      <div className="settings-layout">
        <aside className="settings-sidebar">
          {SETTINGS_GROUPS.map((group) => (
            <div key={group.key} className="settings-group">
              <h4>{group.label}</h4>
              {group.sections.map((s) => <button key={s.key} type="button" className={`settings-nav-item${section === s.key ? ' active' : ''}`} onClick={() => selectSection(s.key)}><span>{s.label}</span>{settings[s.key]?.length ? <small>{settings[s.key].length}</small> : null}</button>)}
            </div>
          ))}
        </aside>
        <main className="settings-main">
          <Card size="small" className="settings-card" title={<div className="settings-card-title"><h2>{meta?.label ?? sectionLabel(section)}</h2><p>{meta?.description}</p></div>}
            extra={<Space wrap><Button icon={<UploadOutlined />} onClick={() => message.info('بارگذاری اکسل: قالب فایل در حالت نمونه شبیه‌سازی شده است.')}>بارگذاری اکسل</Button><Button icon={<ExportOutlined />} onClick={() => downloadCsv(`${section}.csv`, columns.map((c) => ({ title: c, value: (r: any) => r[c] })), filtered)}>خروجی اکسل/CSV</Button><Button icon={<ReloadOutlined />} onClick={resetDemo}>بازیابی داده نمونه</Button><Button type="primary" icon={<PlusOutlined />} onClick={() => openEdit()}>افزودن رکورد</Button></Space>}>
            <div className="pm-toolbar">
              <Input.Search allowClear prefix={<SearchOutlined />} placeholder={`جستجو در ${meta?.label ?? 'رکوردها'}…`} value={search} onChange={(e) => setSearch(e.target.value)} className="pm-search" />
              <span className="pm-toolbar-spacer" /><span className="pm-muted">{filtered.length} رکورد از {rows.length}</span>
            </div>
            <Table<SettingRow> rowKey="id" size="middle" dataSource={filtered} pagination={{ pageSize: 10, showSizeChanger: true, pageSizeOptions: [10, 20, 50], showTotal: (t) => `${t} ردیف` }} scroll={{ x: Math.max(760, columns.length * 180) }} locale={{ emptyText: <Empty image={Empty.PRESENTED_IMAGE_SIMPLE} description="رکوردی یافت نشد؛ می‌توانید رکورد جدید اضافه یا داده نمونه را بازیابی کنید." /> }}
              columns={[
                ...columns.map((c) => ({ title: c, dataIndex: c, ellipsis: true, width: 190, render: (v: any) => c === 'وضعیت' ? <Tag color={v === 'انجام شده' || v === 'فعال' ? 'green' : 'gold'}>{String(v)}</Tag> : <span>{String(v ?? '—')}</span> })),
                { title: 'وضعیت رکورد', dataIndex: '_status', width: 130, render: (v: string, r: SettingRow) => <Switch size="small" checked={v !== 'inactive'} checkedChildren="فعال" unCheckedChildren="غیرفعال" onChange={(checked) => updateSettingRow(section, r.id, { _status: checked ? 'active' : 'inactive' })} /> },
                { title: 'عملیات', width: 130, fixed: 'left', render: (_: any, r: SettingRow) => <Space size={0}><Button size="small" type="text" icon={<EditOutlined />} onClick={() => openEdit(r)} aria-label="ویرایش" /><Button size="small" type="text" danger icon={<DeleteOutlined />} onClick={() => remove(r)} aria-label="حذف" /></Space> },
              ] as any} />
            {section === 'restoreRecords' ? <div className="pm-note-box"><strong>بازیابی رکوردها:</strong> فایل اکسل بازیابی را بارگذاری کنید یا با «بازیابی داده نمونه» وضعیت اولیه سامانه را برگردانید. در محیط عملیاتی، بازیابی تنها برای رکوردهای مجاز و پس از تایید مدیر انجام می‌شود.</div> : null}
            {section === 'logs' ? <Card size="small" className="settings-live-logs" title="لاگ رویدادهای جاری (نشست فعلی)"><Table size="small" pagination={false} rowKey="id" dataSource={logs.slice(0, 12)} columns={[{ title: 'کاربر', dataIndex: 'user', width: 140 }, { title: 'عملیات', dataIndex: 'action', width: 220 }, { title: 'موجودیت', dataIndex: 'entity' }, { title: 'تاریخ', dataIndex: 'date', width: 115, render: (v: string) => formatJalali(v) }, { title: 'IP', dataIndex: 'ip', width: 110, render: (v: string) => <span dir="ltr">{v}</span> }] as any} /></Card> : null}
          </Card>
        </main>
      </div>

      <Modal open={edit.open} title={edit.row ? `ویرایش رکورد ${meta?.label ?? ''}` : `افزودن رکورد جدید ${meta?.label ?? ''}`} onCancel={() => setEdit({ open: false })} onOk={() => { void save(); }} okText="ذخیره" cancelText="انصراف" width={620} destroyOnHidden>
        <Form form={form} layout="vertical" className="pm-form-grid">
          {columns.map((c) => <Form.Item key={c} name={c} label={c} rules={[{ required: true, message: `${c} را وارد کنید` }]} className={columns.length > 3 ? '' : 'span-2'}><Input placeholder={`مقدار ${c}`} /></Form.Item>)}
          <Form.Item name="_status" label="وضعیت رکورد"><Select options={[{ value: 'active', label: 'فعال' }, { value: 'inactive', label: 'غیرفعال' }]} /></Form.Item>
        </Form>
      </Modal>
    </div>
  );
}
