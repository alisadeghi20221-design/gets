import { useState } from 'react';
import {
  Alert, Button, Card, Descriptions, Drawer, Form, Input, Modal, Popconfirm, Select, Space, Switch, Table, Tag, message,
} from 'antd';
import { DownloadOutlined, EyeOutlined, KeyOutlined, PlusOutlined, UserOutlined } from '@ant-design/icons';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api, buildQuery, downloadFile } from '../api';
import { useLookup } from '../hooks';
import type { Me, Meta, PageResult } from '../types';
import { AccessTreeDrawer, ActiveTag, JalaliDate, JalaliDateInput } from '../components';
import { expiryDateToUtc, formatJalali, showApiError, utcToTehranDate } from '../utils';

export default function UsersPage() {
  const queryClient = useQueryClient();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [search, setSearch] = useState('');
  const [searchInput, setSearchInput] = useState('');
  const [subsystemId, setSubsystemId] = useState<string | undefined>();
  const [active, setActive] = useState<string | undefined>();
  const [editor, setEditor] = useState<string | undefined>();
  const [sortBy, setSortBy] = useState('username');
  const [sortDir, setSortDir] = useState('asc');
  const [editOpen, setEditOpen] = useState(false);
  const [editing, setEditing] = useState<any | null>(null);
  const [saving, setSaving] = useState(false);
  const [resetTarget, setResetTarget] = useState<any | null>(null);
  const [detailId, setDetailId] = useState<string | null>(null);
  const [form] = Form.useForm();
  const [resetForm] = Form.useForm();
  const meQuery = useQuery({ queryKey: ['me'], queryFn: () => api<Me>('/api/v1/me') });
  const metaQuery = useQuery({ queryKey: ['meta'], queryFn: () => api<Meta>('/api/v1/meta') });
  const meta = metaQuery.data;

  const params = { search, subsystemId, active, editor, page, pageSize, sortBy, sortDir };
  const usersQuery = useQuery({ queryKey: ['users', params], queryFn: () => api<PageResult>(`/api/v1/users${buildQuery(params)}`) });
  const subsystemsLookup = useLookup('subsystems');
  const subsystems = subsystemsLookup.data?.items ?? [];

  const modalSubsystemId = Form.useWatch('subsystemId', form);
  const accountType = Form.useWatch('accountType', form);
  const chosenSubsystem = subsystems.find((s) => s.id === modalSubsystemId);

  const invalidate = async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: ['users'] }),
      queryClient.invalidateQueries({ queryKey: ['lookup', 'users'] }),
      queryClient.invalidateQueries({ queryKey: ['activity-eligible-users'] }),
      queryClient.invalidateQueries({ queryKey: ['activity-users'] }),
      queryClient.invalidateQueries({ queryKey: ['user-detail'] }),
    ]);
  };

  const openCreate = () => {
    setEditing(null);
    form.resetFields();
    form.setFieldsValue({
      accountType: meta?.enableOrganizationalAccounts ? 'Organizational' : 'Internal',
      subsystemId: subsystems[0]?.id, isEditor: false, isActive: true, createWindowsAccount: false,
    });
    setEditOpen(true);
  };
  const openEdit = (user: any) => {
    setEditing(user);
    form.resetFields();
    form.setFieldsValue({
      username: user.username, displayName: user.displayName, accountType: user.accountType,
      subsystemId: user.subsystemId, phoneNumber: user.phoneNumber, expiresDate: utcToTehranDate(user.expiresAtUtc),
      isEditor: user.isEditor, isActive: user.isActive,
    });
    setEditOpen(true);
  };

  const submitUser = async (values: any) => {
    setSaving(true);
    try {
      const base = {
        displayName: values.displayName, phoneNumber: values.phoneNumber || null,
        expiresAtUtc: expiryDateToUtc(values.expiresDate), subsystemId: values.subsystemId,
        isEditor: !!chosenSubsystem?.requiresEditor && !!values.isEditor,
      };
      if (editing) {
        await api(`/api/v1/users/${editing.id}`, { method: 'PUT', body: { ...base, isActive: values.isActive } });
        message.success('اطلاعات کاربر ویرایش شد و نشست‌های او خاتمه یافت');
      } else {
        const result = await api<any>('/api/v1/users', {
          method: 'POST',
          body: {
            ...base, username: values.username, accountType: values.accountType,
            password: values.accountType === 'Internal' ? values.password : undefined,
            confirmPassword: values.accountType === 'Internal' ? values.confirmPassword : undefined,
            createWindowsAccount: meta?.enableWindowsWorkstationAccountOption ? !!values.createWindowsAccount : false,
          },
        });
        message.success(result.workspaceRequested ? 'حساب ایجاد شد و درخواست فضای کاری ویرایشگر در صف قرار گرفت' : 'حساب کاربری با موفقیت ایجاد شد');
      }
      setEditOpen(false); setEditing(null);
      await invalidate();
    } catch (error) { showApiError(error); } finally { setSaving(false); }
  };

  const deleteUser = async (user: any) => {
    try {
      await api(`/api/v1/users/${user.id}`, { method: 'DELETE' });
      message.success('حساب کاربری حذف شد');
      if (detailId === user.id) setDetailId(null);
      await invalidate();
    } catch (error) { showApiError(error); }
  };

  const submitReset = async (values: any) => {
    if (!resetTarget) return;
    setSaving(true);
    try {
      await api(`/api/v1/users/${resetTarget.id}/reset-password`, { method: 'POST', body: values });
      message.success('رمز عبور تغییر کرد، قفل حساب برداشته شد و همه نشست‌های کاربر خاتمه یافت');
      setResetTarget(null); resetForm.resetFields();
    } catch (error) { showApiError(error); } finally { setSaving(false); }
  };

  const exportExcel = async () => {
    try { await downloadFile(`/api/v1/users/export${buildQuery({ search, subsystemId, active, editor, sortBy, sortDir })}`); }
    catch (error) { showApiError(error); }
  };

  return (
    <div>
      <div className="page-head">
        <div>
          <h1 className="page-title">کاربران</h1>
          <p className="page-sub">مدیریت چرخه عمر حساب‌ها، عضویت گروه‌ها، نقش‌ها و وضعیت ویرایشگری در زیرسامانه‌های تحت مسئولیت شما.</p>
        </div>
        <div className="page-actions">
          <Button icon={<DownloadOutlined />} onClick={() => { void exportExcel(); }}>خروجی اکسل</Button>
          <Button type="primary" icon={<PlusOutlined />} onClick={openCreate}>ایجاد کاربر</Button>
        </div>
      </div>
      <Card className="page-card">
        <div className="toolbar">
          <Input.Search className="search-wide" allowClear placeholder="جست‌وجوی نام کاربری، نام نمایشی یا همراه" value={searchInput}
            onChange={(e) => setSearchInput(e.target.value)} onSearch={(value) => { setPage(1); setSearch(value.trim()); }} />
          <Select allowClear placeholder="همه زیرسامانه‌ها" style={{ minWidth: 190 }} value={subsystemId} onChange={(value) => { setPage(1); setSubsystemId(value); }}
            options={subsystems.map((s) => ({ value: s.id, label: s.title }))} />
          <Select allowClear placeholder="وضعیت حساب" style={{ minWidth: 130 }} value={active} onChange={(value) => { setPage(1); setActive(value); }}
            options={[{ value: 'true', label: 'فعال' }, { value: 'false', label: 'غیرفعال' }]} />
          <Select allowClear placeholder="ویرایشگر" style={{ minWidth: 130 }} value={editor} onChange={(value) => { setPage(1); setEditor(value); }}
            options={[{ value: 'true', label: 'ویرایشگر' }, { value: 'false', label: 'غیرویرایشگر' }]} />
          {(search || subsystemId || active || editor) ? <Button type="link" onClick={() => { setSearch(''); setSearchInput(''); setSubsystemId(undefined); setActive(undefined); setEditor(undefined); setPage(1); }}>حذف فیلترها</Button> : null}
        </div>
        <Table rowKey="id" loading={usersQuery.isLoading} dataSource={usersQuery.data?.items ?? []} scroll={{ x: 1020 }}
          locale={{ emptyText: 'کاربری یافت نشد' }}
          pagination={{ current: page, pageSize, total: usersQuery.data?.total ?? 0, showSizeChanger: true, pageSizeOptions: [10, 20, 50, 100], showTotal: (total) => `${total} کاربر` }}
          onChange={(pagination, _filters, sorter: any) => {
            setPage(pagination.current ?? 1); setPageSize(pagination.pageSize ?? 20);
            if (sorter?.field) {
              const map: Record<string, string> = { displayName: 'displayName', expiresAtUtc: 'expiresAt', isActive: 'isActive', isEditor: 'isEditor', subsystemTitle: 'subsystem', username: 'username' };
              setSortBy(map[String(sorter.field)] ?? 'username'); setSortDir(sorter.order === 'descend' ? 'desc' : 'asc');
            }
          }}
          columns={[
            { title: 'نام کاربری', dataIndex: 'username', sorter: true, render: (v: string) => <span dir="ltr" style={{ fontWeight: 650 }}>{v}</span> },
            { title: 'نام نمایشی', dataIndex: 'displayName', sorter: true },
            { title: 'شماره همراه', dataIndex: 'phoneNumber', render: (v: string) => v ? <span dir="ltr">{v}</span> : <span className="muted">—</span> },
            { title: 'تاریخ انقضا', dataIndex: 'expiresAtUtc', sorter: true, render: (v: string) => v ? <JalaliDate value={v} withTime={false} /> : <span className="muted">بدون انقضا</span> },
            { title: 'زیرسامانه', dataIndex: 'subsystemTitle', sorter: true, render: (v: string, r: any) => <Space direction="vertical" size={0}><span>{v}</span>{r.isManager ? <Tag color="gold" style={{ marginInlineEnd: 0 }}>مدیر زیرسامانه</Tag> : null}</Space> },
            { title: 'نوع حساب', dataIndex: 'accountType', render: (v: string) => v === 'Organizational' ? <Tag color="cyan">سازمانی</Tag> : <Tag>داخلی</Tag> },
            { title: 'وضعیت حساب', dataIndex: 'isActive', sorter: true, render: (v: boolean) => <ActiveTag active={v} /> },
            { title: 'ویرایشگر', dataIndex: 'isEditor', sorter: true, align: 'center', render: (v: boolean) => v ? <Tag color="purple">ویرایشگر</Tag> : <span className="muted">—</span> },
            { title: 'عملیات', key: 'actions', fixed: 'left', width: 235, render: (_: any, row: any) => (
              <Space size={4} wrap>
                <Button size="small" icon={<EyeOutlined />} onClick={() => setDetailId(row.id)}>جزئیات</Button>
                <Button size="small" onClick={() => openEdit(row)}>ویرایش</Button>
                <Button size="small" icon={<KeyOutlined />} onClick={() => { setResetTarget(row); resetForm.resetFields(); }}>تغییر رمز</Button>
                <Popconfirm title="حذف حساب کاربری" description={<span>حساب «<strong>{row.username}</strong>» و همه عضویت‌ها و نقش‌های آن برگشت‌ناپذیر حذف و نشست‌هایش خاتمه می‌یابد. ادامه می‌دهید؟</span>} okText="حذف حساب" cancelText="انصراف" okButtonProps={{ danger: true }} onConfirm={() => deleteUser(row)}>
                  <Button size="small" danger>حذف</Button>
                </Popconfirm>
              </Space>
            ) },
          ]} />
      </Card>

      <Modal open={editOpen} onCancel={() => { setEditOpen(false); setEditing(null); }} title={editing ? `ویرایش «${editing.username}»` : 'ایجاد حساب کاربری'} onOk={() => form.submit()} confirmLoading={saving} okText={editing ? 'ذخیره تغییرات' : 'ایجاد حساب'} cancelText="انصراف" width={620} destroyOnHidden>
        <Form form={form} layout="vertical" onFinish={submitUser} requiredMark={false}>
          {!editing ? (
            <div className="form-hint">نام کاربری و نوع حساب پس از ایجاد قابل تغییر نیستند. نام کاربری باید با حرف انگلیسی یا رقم شروع شود و فقط شامل حروف انگلیسی، رقم، خط تیره، زیرخط و نقطه باشد.</div>
          ) : <Alert type="warning" showIcon message="با ذخیره ویرایش، همه نشست‌های فعال این کاربر خاتمه می‌یابد." style={{ marginBottom: 12 }} />}
          <div className="two-col">
            <Form.Item name="username" label="نام کاربری" rules={[{ required: true, message: 'نام کاربری اجباری است' }, { pattern: /^[A-Za-z0-9][A-Za-z0-9_.-]*$/, message: 'قالب نام کاربری معتبر نیست' }]}>
              <Input dir="ltr" disabled={!!editing} maxLength={100} autoComplete="off" />
            </Form.Item>
            <Form.Item name="displayName" label="نام نمایشی" rules={[{ required: true, message: 'نام نمایشی اجباری است' }]}><Input maxLength={200} /></Form.Item>
          </div>
          <div className="two-col">
            <Form.Item name="accountType" label="نوع حساب" rules={[{ required: true }]}>
              <Select disabled={!!editing || !meta?.enableOrganizationalAccounts} options={[{ value: 'Internal', label: 'داخلی' }, { value: 'Organizational', label: 'سازمانی' }]} />
            </Form.Item>
            <Form.Item name="subsystemId" label="زیرسامانه" rules={[{ required: true, message: 'زیرسامانه را انتخاب کنید' }]}>
              <Select showSearch optionFilterProp="label" options={subsystems.map((s) => ({ value: s.id, label: s.title }))} />
            </Form.Item>
          </div>
          {!editing && accountType === 'Internal' ? (
            <div className="two-col">
              <Form.Item name="password" label="رمز عبور" rules={[{ required: accountType === 'Internal', message: 'رمز عبور اجباری است' }, { min: 8, message: 'رمز عبور باید حداقل ۸ نویسه باشد' }]}>
                <Input.Password autoComplete="new-password" />
              </Form.Item>
              <Form.Item name="confirmPassword" label="تکرار رمز عبور" dependencies={['password']} rules={[
                { required: accountType === 'Internal', message: 'تکرار رمز عبور اجباری است' },
                ({ getFieldValue }) => ({ validator(_, value) { return !value || value === getFieldValue('password') ? Promise.resolve() : Promise.reject(new Error('تکرار رمز با رمز جدید مطابقت ندارد')); } }),
              ]}>
                <Input.Password autoComplete="new-password" />
              </Form.Item>
            </div>
          ) : null}
          {!editing && accountType === 'Organizational' ? <div className="form-hint">حساب باید در فهرست سازمان وجود داشته باشد، فعال باشد و اعتبارش پایان نیافته باشد. ورود با رمز سازمانی انجام می‌شود و رمز داخلی برای آن تعیین نمی‌شود.</div> : null}
          <div className="two-col">
            <Form.Item name="phoneNumber" label="شماره همراه" rules={[
              { required: !!meta?.requireTwoFactor, message: 'در صورت فعال بودن ورود دومرحله‌ای، شماره همراه الزامی است' },
              { validator(_, value) { if (!value || /^(?:\+98|0098|98|0)?9\d{9}$/.test(String(value).replace(/[\s-]/g, ''))) return Promise.resolve(); return Promise.reject(new Error('شماره همراه معتبر نیست')); } },
            ]}>
              <Input dir="ltr" placeholder="09xxxxxxxxx" autoComplete="off" />
            </Form.Item>
            <Form.Item name="expiresDate" label="تاریخ انقضا (شمسی، اختیاری)"><JalaliDateInput style={{ width: '100%' }} /></Form.Item>
          </div>
          <div className="two-col">
            {chosenSubsystem?.requiresEditor ? <Form.Item name="isEditor" valuePropName="checked" label="ویرایشگر"><Switch checkedChildren="بله" unCheckedChildren="خیر" /></Form.Item> : <div />}
            {editing ? <Form.Item name="isActive" valuePropName="checked" label="وضعیت حساب"><Switch checkedChildren="فعال" unCheckedChildren="غیرفعال" /></Form.Item> : null}
            {!editing && meta?.enableWindowsWorkstationAccountOption ? <Form.Item name="createWindowsAccount" valuePropName="checked" label="حساب کاری رایانه"><Switch checkedChildren="بله" unCheckedChildren="خیر" /></Form.Item> : null}
          </div>
          {!editing && meta?.enableEditorWorkspace ? <div className="form-hint">در صورت انتخاب ویرایشگر برای زیرسامانه‌ای که به ویرایشگر نیاز دارد، درخواست ایجاد فضای کاری در صف یکپارچه‌سازی ثبت می‌شود؛ ناموفق بودن تحویل، حساب را حذف نمی‌کند.</div> : null}
          {!editing && meta?.enableWindowsWorkstationAccountOption ? <div className="form-hint">انتخاب ایجاد حساب کاری رایانه در کنار حساب محصول، به‌تنهایی به معنی ایجاد آن حساب سیستمی نیست؛ این یکپارچه‌سازی در این نسخه انجام نمی‌شود.</div> : null}
        </Form>
      </Modal>

      <Modal open={!!resetTarget} onCancel={() => { setResetTarget(null); resetForm.resetFields(); }} title={`تعیین رمز جدید برای «${resetTarget?.username ?? ''}»`} onOk={() => resetForm.submit()} confirmLoading={saving} okText="تغییر رمز" cancelText="انصراف" destroyOnHidden>
        <Alert type="info" showIcon message="رمز جدید را بدون نیاز به رمز قبلی وارد کنید. با تغییر موفق، قفل حساب برداشته و همه نشست‌های کاربر خاتمه می‌یابد." style={{ marginBottom: 12 }} />
        <Form form={resetForm} layout="vertical" onFinish={submitReset} requiredMark={false}>
          <Form.Item name="newPassword" label="رمز عبور جدید" rules={[{ required: true, message: 'رمز عبور جدید اجباری است' }, { min: 8, message: 'رمز عبور باید حداقل ۸ نویسه باشد' }]}><Input.Password autoComplete="new-password" /></Form.Item>
          <Form.Item name="confirmPassword" label="تکرار رمز عبور جدید" dependencies={['newPassword']} rules={[
            { required: true, message: 'تکرار رمز عبور جدید اجباری است' },
            ({ getFieldValue }) => ({ validator(_, value) { return !value || value === getFieldValue('newPassword') ? Promise.resolve() : Promise.reject(new Error('تکرار رمز با رمز جدید مطابقت ندارد')); } }),
          ]}><Input.Password autoComplete="new-password" /></Form.Item>
        </Form>
      </Modal>

      <UserDetailDrawer userId={detailId} onClose={() => setDetailId(null)} onChanged={invalidate} />
    </div>
  );
}

function UserDetailDrawer({ userId, onClose, onChanged }: { userId: string | null; onClose: () => void; onChanged: () => Promise<void> }) {
  const [treeOpen, setTreeOpen] = useState(false);
  const [groupId, setGroupId] = useState<string | undefined>();
  const [roleId, setRoleId] = useState<string | undefined>();
  const detailQuery = useQuery({ queryKey: ['user-detail', userId], queryFn: () => api<any>(`/api/v1/users/${userId}`), enabled: !!userId });
  const groupsLookup = useLookup('groups', {}, !!userId);
  const rolesLookup = useLookup('roles', {}, !!userId);
  const detail = detailQuery.data;

  const mutate = async (path: string, method: string, body?: unknown) => {
    try { await api(path, { method, body }); await onChanged(); await detailQuery.refetch(); }
    catch (error) { showApiError(error); }
  };
  return (
    <>
      <Drawer open={!!userId} onClose={onClose} title={detail ? `جزئیات کاربر «${detail.username}»` : 'جزئیات کاربر'} width={620} destroyOnHidden>
        {detailQuery.isLoading ? <div className="center-pad">در حال بارگذاری…</div> : detail ? (
          <>
            <Descriptions column={2} size="small" bordered items={[
              { key: 'name', label: 'نام نمایشی', children: detail.displayName },
              { key: 'username', label: 'نام کاربری', children: <span dir="ltr">{detail.username}</span> },
              { key: 'sub', label: 'زیرسامانه', children: detail.subsystemTitle },
              { key: 'type', label: 'نوع حساب', children: detail.accountType === 'Organizational' ? 'سازمانی' : 'داخلی' },
              { key: 'active', label: 'وضعیت حساب', children: <ActiveTag active={detail.isActive} /> },
              { key: 'editor', label: 'ویرایشگر', children: detail.isEditor ? 'بله' : 'خیر' },
              { key: 'phone', label: 'شماره همراه', children: detail.phoneNumber ? <span dir="ltr">{detail.phoneNumber}</span> : '—' },
              { key: 'expiry', label: 'تاریخ انقضا', children: detail.expiresAtUtc ? formatJalali(detail.expiresAtUtc, false) : 'بدون انقضا' },
            ]} />
            {detail.isManager || detail.managedSubsystems?.length > 0 ? <Alert style={{ marginTop: 12 }} type="warning" showIcon message="این کاربر مدیر زیرسامانه است. ویرایش و حذف حساب مدیران فقط در اختیار مدیر ارشد است." /> : null}
            <div className="summary-bar" style={{ marginTop: 16 }}>
              <Button icon={<EyeOutlined />} onClick={() => setTreeOpen(true)}>مشاهده درخت دسترسی مؤثر</Button>
            </div>
            <h3 className="settings-section-title">گروه‌ها</h3>
            <Space direction="vertical" style={{ width: '100%' }}>
              <Space wrap>
                {detail.groups.length === 0 ? <span className="muted">عضو هیچ گروهی نیست</span> : detail.groups.map((g: any) => (
                  <Tag key={g.id} color="blue" closable onClose={(e) => { e.preventDefault(); void mutate(`/api/v1/users/${detail.id}/groups/${g.id}`, 'DELETE'); }}>{g.nameFa}</Tag>
                ))}
              </Space>
              <Space.Compact style={{ width: '100%' }}>
                <Select style={{ flex: 1 }} showSearch optionFilterProp="label" placeholder="افزودن به گروه" value={groupId} onChange={setGroupId}
                  options={(groupsLookup.data?.items ?? []).map((g) => ({ value: g.id, label: `${g.nameFa} (${g.nameEn})` }))} />
                <Button disabled={!groupId} onClick={() => { if (groupId) { void mutate(`/api/v1/users/${detail.id}/groups`, 'POST', { groupId }); setGroupId(undefined); } }}>افزودن</Button>
              </Space.Compact>
            </Space>
            <h3 className="settings-section-title" style={{ marginTop: 20 }}>نقش‌ها</h3>
            <Space direction="vertical" style={{ width: '100%' }}>
              <Space wrap>
                {detail.roles.length === 0 ? <span className="muted">نقشی ندارد</span> : detail.roles.map((r: any) => (
                  <Tag key={r.id} color="purple" closable onClose={(e) => { e.preventDefault(); void mutate(`/api/v1/users/${detail.id}/roles/${r.id}`, 'DELETE'); }}>{r.nameFa}</Tag>
                ))}
              </Space>
              <Space.Compact style={{ width: '100%' }}>
                <Select style={{ flex: 1 }} showSearch optionFilterProp="label" placeholder="واگذاری نقش" value={roleId} onChange={setRoleId}
                  options={(rolesLookup.data?.items ?? []).map((r) => ({ value: r.id, label: `${r.nameFa} (${r.nameEn})` }))} />
                <Button disabled={!roleId} onClick={() => { if (roleId) { void mutate(`/api/v1/users/${detail.id}/roles`, 'POST', { roleId }); setRoleId(undefined); } }}>واگذاری</Button>
              </Space.Compact>
            </Space>
          </>
        ) : <Alert type="error" message="اطلاعات کاربر دریافت نشد" />}
      </Drawer>
      <AccessTreeDrawer open={treeOpen} onClose={() => setTreeOpen(false)} subjectType="user" subjectId={userId} title="درخت دسترسی مؤثر کاربر" />
    </>
  );
}
