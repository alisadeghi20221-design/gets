import { useEffect, useMemo, useRef, useState } from 'react';
import {
  Alert, Button, Card, Checkbox, Empty, Form, Input, List, Modal, Popconfirm, Select, Space, Switch, Table, Tabs, Tag, Tree, message,
} from 'antd';
import {
  ApartmentOutlined, DeleteOutlined, DownloadOutlined, EditOutlined, FileAddOutlined, LoginOutlined,
  PlusOutlined, ReloadOutlined, SafetyOutlined, UploadOutlined, UserAddOutlined,
} from '@ant-design/icons';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import type { DataNode } from 'antd/es/tree';
import { api, downloadFile } from '../api';
import type { Me, MenuResponse, Meta } from '../types';
import { JalaliDate } from '../components';
import { showApiError } from '../utils';

function isDescendantMatch(activity: any, search: string, all: any[]): boolean {
  const term = search.trim().toLowerCase();
  if (!term) return true;
  if (String(activity.title).toLowerCase().includes(term) || String(activity.code).toLowerCase().includes(term)) return true;
  return all.some((child) => child.parentId === activity.id && isDescendantMatch(child, search, all));
}

export default function ActivitiesPage() {
  const queryClient = useQueryClient();
  const meQuery = useQuery({ queryKey: ['me'], queryFn: () => api<Me>('/api/v1/me') });
  const menuQuery = useQuery({ queryKey: ['menu'], queryFn: () => api<MenuResponse>('/api/v1/me/menu') });
  const metaQuery = useQuery({ queryKey: ['meta'], queryFn: () => api<Meta>('/api/v1/meta') });
  const me = meQuery.data;
  const menu = menuQuery.data;
  const meta = metaQuery.data;
  const canManage = !!me?.isSuperAdmin || !!menu?.visibleActivities.some((a) => a.code === 'Activities');
  const canEditTree = !!me?.isSuperAdmin;
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [search, setSearch] = useState('');
  const [createOpen, setCreateOpen] = useState(false);
  const [createRoot, setCreateRoot] = useState(true);
  const [editOpen, setEditOpen] = useState(false);
  const [saving, setSaving] = useState(false);
  const [createForm] = Form.useForm();
  const [editForm] = Form.useForm();
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  const treeQuery = useQuery({
    queryKey: ['activity-tree', 'root'],
    queryFn: () => api<{ activities: any[]; canManageStructure: boolean }>('/api/v1/activities/tree?lazy=true'),
    enabled: canManage,
  });
  const [treeNodes, setTreeNodes] = useState<Record<string, any>>({});
  const [loadedParents, setLoadedParents] = useState<Set<string>>(new Set(['__root__']));
  const activities: any[] = useMemo(() => Object.values(treeNodes), [treeNodes]);
  const selected = activities.find((a) => a.id === selectedId) ?? null;

  useEffect(() => {
    if (!treeQuery.data?.activities) return;
    setTreeNodes((prev) => {
      const next = { ...prev };
      for (const row of treeQuery.data!.activities) next[row.id] = row;
      return next;
    });
  }, [treeQuery.data]);

  useEffect(() => {
    if (!selectedId && treeQuery.data?.activities?.length) {
      const root = treeQuery.data.activities.find((a: any) => a.parentId == null);
      if (root) setSelectedId(root.id);
    }
  }, [treeQuery.data, selectedId]);

  const loadChildren = async (parentId: string | null, force = false) => {
    const key = parentId ?? '__root__';
    if (!force && loadedParents.has(key) && key !== '__root__') return;
    const query = parentId ? `/api/v1/activities/tree?lazy=true&parentId=${encodeURIComponent(parentId)}` : '/api/v1/activities/tree?lazy=true';
    const data = await api<{ activities: any[]; canManageStructure: boolean }>(query);
    setTreeNodes((prev) => {
      const next = { ...prev };
      for (const row of data.activities) next[row.id] = row;
      return next;
    });
    setLoadedParents((prev) => new Set(prev).add(key));
  };

  const onLoadData = async (node: { key: React.Key }) => {
    const id = String(node.key);
    if (loadedParents.has(id)) return;
    await loadChildren(id);
  };

  const visibleTreeItems = useMemo(() => {
    if (!search.trim()) return activities;
    const keep = new Set<string>();
    const visit = (activity: any): boolean => {
      let match = String(activity.title).toLowerCase().includes(search.trim().toLowerCase()) || String(activity.code).toLowerCase().includes(search.trim().toLowerCase());
      for (const child of activities.filter((a) => a.parentId === activity.id)) if (visit(child)) match = true;
      if (match) keep.add(activity.id);
      return match;
    };
    for (const root of activities.filter((a) => a.parentId == null || !activities.some((p) => p.id === a.parentId))) visit(root);
    return activities.filter((a) => keep.has(a.id));
  }, [activities, search]);

  const treeData = useMemo<DataNode[]>(() => {
    const byParent = new Map<string, any[]>();
    const rows = search.trim() ? visibleTreeItems : activities;
    const ids = new Set(rows.map((a) => a.id));
    for (const item of rows) {
      const key = item.parentId && ids.has(item.parentId) ? item.parentId : '__root__';
      if (!byParent.has(key)) byParent.set(key, []);
      byParent.get(key)!.push(item);
    }
    const build = (parent: string): DataNode[] => (byParent.get(parent) ?? [])
      .sort((a, b) => (a.sortOrder - b.sortOrder) || String(a.title).localeCompare(String(b.title), 'fa'))
      .map((activity) => {
        const children = build(activity.id);
        const isLeaf = search.trim() ? children.length === 0 : !activity.hasChildren;
        return {
          key: activity.id,
          isLeaf,
          title: (
            <span className={`activity-tree-title ${!activity.isEnabled ? 'disabled' : ''}`}>
              {activity.isLoginActivity ? <LoginOutlined /> : activity.hasChildren ? <ApartmentOutlined /> : <SafetyOutlined />}
              <span>{activity.title}</span>
              {activity.isLoginActivity ? <Tag color="cyan" className="tiny-tag">ورود</Tag> : null}
              {!activity.isEnabled ? <Tag className="tiny-tag">غیرفعال</Tag> : null}
            </span>
          ),
          children: children.length > 0 ? children : undefined,
        };
      });
    return build('__root__');
  }, [activities, visibleTreeItems, search]);

  const refreshAll = async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: ['activity-tree'] }),
      queryClient.invalidateQueries({ queryKey: ['menu'] }),
      queryClient.invalidateQueries({ queryKey: ['me'] }),
      queryClient.invalidateQueries({ queryKey: ['meta'] }),
      queryClient.invalidateQueries({ queryKey: ['activity-users', selectedId] }),
      queryClient.invalidateQueries({ queryKey: ['activity-eligible-users', selectedId] }),
      queryClient.invalidateQueries({ queryKey: ['activity-groups', selectedId] }),
      queryClient.invalidateQueries({ queryKey: ['activity-roles', selectedId] }),
      queryClient.invalidateQueries({ queryKey: ['activity-history', selectedId] }),
    ]);
  };

  const openCreate = (root: boolean) => {
    if (!root && !selected) { message.warning('ابتدا فعالیت والد را از درخت انتخاب کنید'); return; }
    setCreateRoot(root);
    createForm.resetFields();
    createForm.setFieldsValue({ isEnabled: true, requiresEditor: false });
    setCreateOpen(true);
  };

  const submitCreate = async (values: any) => {
    setSaving(true);
    try {
      const created = await api<any>('/api/v1/activities', {
        method: 'POST',
        body: {
          parentId: createRoot ? null : selected.id,
          code: values.code,
          title: values.title,
          category: values.category || null,
          isEnabled: values.isEnabled,
          requiresEditor: createRoot ? !!values.requiresEditor : false,
        },
      });
      message.success('فعالیت با موفقیت ایجاد شد');
      setCreateOpen(false);
      if (created?.parentId) await loadChildren(created.parentId, true);
      else await queryClient.invalidateQueries({ queryKey: ['activity-tree', 'root'] });
      if (created?.id) setSelectedId(created.id);
      await queryClient.invalidateQueries({ queryKey: ['menu'] });
    } catch (error) { showApiError(error); } finally { setSaving(false); }
  };

  const openEdit = () => {
    if (!selected) return;
    editForm.resetFields();
    editForm.setFieldsValue({
      title: selected.title, category: selected.category, isEnabled: selected.isEnabled,
      requiresEditor: selected.parentId == null ? selected.requiresEditor : false, isRegional: selected.isRegional,
    });
    setEditOpen(true);
  };

  const submitEdit = async (values: any) => {
    if (!selected) return;
    setSaving(true);
    try {
      await api(`/api/v1/activities/${selected.id}`, {
        method: 'PUT',
        body: {
          title: values.title, category: values.category || null, isEnabled: values.isEnabled,
          requiresEditor: selected.parentId == null ? !!values.requiresEditor : false,
          isRegional: !!values.isRegional, metadataJson: selected.metadataJson ?? null,
        },
      });
      message.success('فعالیت با موفقیت ویرایش شد');
      setEditOpen(false);
      await refreshAll();
    } catch (error) { showApiError(error); } finally { setSaving(false); }
  };

  const deleteSelected = async () => {
    if (!selected) return;
    const parentId = selected.parentId ?? null;
    try {
      await api(`/api/v1/activities/${selected.id}`, { method: 'DELETE' });
      message.success('فعالیت حذف شد');
      setSelectedId(null);
      setTreeNodes((prev) => {
        const next = { ...prev };
        delete next[selected.id];
        return next;
      });
      if (parentId) await loadChildren(parentId, true);
      else await queryClient.invalidateQueries({ queryKey: ['activity-tree', 'root'] });
      await queryClient.invalidateQueries({ queryKey: ['menu'] });
    } catch (error) { showApiError(error); }
  };

  const exportTree = async (single: boolean) => {
    try {
      await downloadFile('/api/v1/activities/export', { method: 'POST', body: { activityId: single ? selected?.id : null, includeDescendants: true } });
    } catch (error) { showApiError(error); }
  };

  const importFile = async (file: File) => {
    try {
      const text = await file.text();
      const payload = JSON.parse(text);
      const result = await api<any>('/api/v1/activities/import', { method: 'POST', body: payload });
      message.success(`ورود ساختار فعالیت‌ها انجام شد: ${result.created} ایجاد و ${result.updated} به‌روزرسانی`);
      await refreshAll();
    } catch (error) {
      if (error instanceof SyntaxError) message.error('فایل انتخاب‌شده محتوای JSON معتبر ندارد');
      else showApiError(error);
    }
  };

  return (
    <div>
      <div className="page-head">
        <div>
          <h1 className="page-title">فعالیت‌ها</h1>
          <p className="page-sub">فعالیت‌های مجاز و فعال شما در این زیرسامانه. مدیران می‌توانند از این صفحه ساختار فعالیت‌ها را ببینند و دسترسی کاربران، گروه‌ها و نقش‌ها را در حوزه مسئولیت خود مدیریت کنند.</p>
        </div>
        {me?.manualAccessUpdate ? (
          <div className="page-actions">
            <Button icon={<ReloadOutlined />} onClick={async () => {
              try { const r = await api<any>('/api/v1/access/refresh', { method: 'POST', body: {} }); message.success(`دسترسی کاربران به‌روزرسانی شد (${r.refreshed} ترکیب)`); await refreshAll(); }
              catch (error) { showApiError(error); }
            }}>به‌روزرسانی دسترسی کاربران</Button>
          </div>
        ) : null}
      </div>

      <Card className="page-card" title="فعالیت‌های من" extra={<Tag color="teal">{menu?.subsystem.title ?? '—'}</Tag>}>
        {menu && menu.visibleActivities.filter((a) => a.code.toLowerCase() !== 'login').length > 0 ? (
          <div className="my-activity-grid">
            {menu.visibleActivities.filter((a) => a.code.toLowerCase() !== 'login').map((activity) => (
              <div className="my-activity-card" key={activity.id}>
                <div className="title">{activity.title}</div>
                <div className="cat">{activity.category || 'بدون دسته'} · {activity.code}</div>
              </div>
            ))}
          </div>
        ) : <Alert type="info" showIcon message="هنوز فعالیت مجازی برای نمایش به شما تخصیص داده نشده است." />}
      </Card>

      {canManage ? (
        <Card className="page-card section-gap" title="مدیریت ساختار فعالیت‌ها و مجوزها"
          extra={(
            <Space wrap>
              {meta?.enableActivityStructureTransfer && canEditTree ? (
                <>
                  <Button icon={<DownloadOutlined />} onClick={() => { void exportTree(false); }}>خروجی درخت</Button>
                  <Button icon={<UploadOutlined />} onClick={() => fileInputRef.current?.click()}>ورود از فایل</Button>
                  <input ref={fileInputRef} type="file" accept=".json,application/json" style={{ display: 'none' }} onChange={(e) => {
                    const file = e.target.files?.[0]; e.target.value = '';
                    if (file) void importFile(file);
                  }} />
                </>
              ) : null}
              {canEditTree ? <Button type="primary" icon={<PlusOutlined />} onClick={() => openCreate(true)}>شاخه سطح اول (زیرسامانه)</Button> : null}
            </Space>
          )}>
          <div className="activity-layout">
            <Card size="small" className="tree-panel" title="درخت فعالیت‌ها">
              <Input.Search allowClear placeholder="جست‌وجوی عنوان یا نام انگلیسی" value={search} onChange={(e) => setSearch(e.target.value)} style={{ marginBottom: 10 }} />
              {treeQuery.isLoading ? <div className="center-pad">در حال بارگذاری…</div> : null}
              {treeData.length > 0 ? (
                <Tree blockNode showLine={{ showLeafIcon: false }} treeData={treeData} loadData={onLoadData} selectedKeys={selectedId ? [selectedId] : []}
                  onSelect={(keys) => { if (keys[0]) setSelectedId(String(keys[0])); }} />
              ) : (!treeQuery.isLoading ? <Empty description="فعالیتی یافت نشد" /> : null)}
            </Card>
            <Card size="small">
              {selected ? (
                <ActivityDetail activity={selected} canEditTree={canEditTree} canTransfer={!!meta?.enableActivityStructureTransfer}
                  onAddChild={() => openCreate(false)} onEdit={openEdit} onDelete={deleteSelected} onExport={() => { void exportTree(true); }} onRefresh={refreshAll} />
              ) : <Empty description="یک فعالیت را از درخت انتخاب کنید" />}
            </Card>
          </div>
        </Card>
      ) : null}

      <Modal open={createOpen} onCancel={() => setCreateOpen(false)} title={createRoot ? 'تعریف شاخه سطح اول (زیرسامانه)' : `افزودن زیرفعالیت برای «${selected?.title ?? ''}»`}
        onOk={() => createForm.submit()} confirmLoading={saving} okText="ایجاد فعالیت" cancelText="انصراف" destroyOnHidden>
        <Form form={createForm} layout="vertical" onFinish={submitCreate} requiredMark={false}>
          {!createRoot && selected ? <Alert type="info" showIcon message={`والد: ${selected.title}`} style={{ marginBottom: 12 }} /> : null}
          <Form.Item name="code" label="نام انگلیسی (کد پایدار)" rules={[{ required: true, message: 'نام انگلیسی فعالیت اجباری است' }, { pattern: /^[A-Za-z0-9][A-Za-z0-9_.-]*$/, message: 'فقط حروف لاتین، رقم، نقطه، خط تیره و زیرخط بدون فاصله مجاز است' }]}>
            <Input dir="ltr" placeholder={createRoot ? 'مثلاً GIS' : 'مثلاً ApproveRequest'} disabled={!createRoot && false} />
          </Form.Item>
          <Form.Item name="title" label="عنوان فارسی" rules={[{ required: true, message: 'عنوان فارسی فعالیت اجباری است' }]}>
            <Input maxLength={250} />
          </Form.Item>
          <Form.Item name="category" label="دسته (اختیاری)"><Input maxLength={150} /></Form.Item>
          {createRoot ? (
            <Form.Item name="requiresEditor" valuePropName="checked" label="نیاز به کاربر ویرایشگر"><Switch /></Form.Item>
          ) : null}
          <Form.Item name="isEnabled" valuePropName="checked" label="وضعیت"><Switch checkedChildren="فعال" unCheckedChildren="غیرفعال" /></Form.Item>
          <div className="form-hint">نام انگلیسی پس از ایجاد قابل تغییر نیست. غیرفعال‌سازی فعالیت، آن را از منوی کاربران حذف می‌کند ولی مجوزهای قبلی را از بین نمی‌برد.</div>
        </Form>
      </Modal>

      <Modal open={editOpen} onCancel={() => setEditOpen(false)} title={`ویرایش «${selected?.title ?? ''}»`} onOk={() => editForm.submit()} confirmLoading={saving} okText="ذخیره تغییرات" cancelText="انصراف" destroyOnHidden>
        <Form form={editForm} layout="vertical" onFinish={submitEdit} requiredMark={false}>
          <Form.Item label="نام انگلیسی"><Input dir="ltr" value={selected?.code} disabled /></Form.Item>
          <Form.Item name="title" label="عنوان فارسی" rules={[{ required: true, message: 'عنوان فارسی فعالیت اجباری است' }]}><Input maxLength={250} /></Form.Item>
          <Form.Item name="category" label="دسته (اختیاری)"><Input maxLength={150} /></Form.Item>
          {selected?.parentId == null ? <Form.Item name="requiresEditor" valuePropName="checked" label="نیاز به کاربر ویرایشگر"><Switch /></Form.Item> : null}
          <Form.Item name="isRegional" valuePropName="checked" label="فعالیت منطقه‌ای"><Switch /></Form.Item>
          <Form.Item name="isEnabled" valuePropName="checked" label="وضعیت"><Switch checkedChildren="فعال" unCheckedChildren="غیرفعال" /></Form.Item>
          {selected?.isLoginActivity ? <Alert type="warning" showIcon message="این فعالیت، فعالیت ورود به زیرسامانه است؛ غیرفعال‌سازی آن ورود کاربران به زیرسامانه را می‌بندد." style={{ marginBottom: 12 }} /> : null}
        </Form>
      </Modal>
    </div>
  );
}

function ActivityDetail(props: {
  activity: any; canEditTree: boolean; canTransfer: boolean;
  onAddChild: () => void; onEdit: () => void; onDelete: () => Promise<void>; onExport: () => void; onRefresh: () => Promise<void>;
}) {
  const { activity, canEditTree, canTransfer, onAddChild, onEdit, onDelete, onExport, onRefresh } = props;
  return (
    <div>
      <div className="activity-detail-top">
        <div>
          <h2 className="activity-detail-title">{activity.title}</h2>
          <div className="activity-detail-meta">
            <Tag dir="ltr">{activity.code}</Tag>
            <Tag color={activity.isEnabled ? 'success' : 'default'}>{activity.isEnabled ? 'فعال' : 'غیرفعال'}</Tag>
            {activity.category ? <Tag color="blue">{activity.category}</Tag> : null}
            <Tag>{activity.subsystemTitle}</Tag>
            {activity.isLoginActivity ? <Tag color="cyan">فعالیت ورود</Tag> : null}
            {activity.parentId == null ? <Tag color={activity.requiresEditor ? 'purple' : 'default'}>{activity.requiresEditor ? 'نیازمند ویرایشگر' : 'بدون تفکیک ویرایشگر'}</Tag> : null}
          </div>
        </div>
        {canEditTree ? (
          <Space wrap>
            <Button size="small" icon={<PlusOutlined />} onClick={onAddChild}>زیرفعالیت</Button>
            <Button size="small" icon={<EditOutlined />} onClick={onEdit}>ویرایش</Button>
            {canTransfer ? <Button size="small" icon={<DownloadOutlined />} onClick={onExport}>خروجی این شاخه</Button> : null}
            <Popconfirm title="حذف فعالیت" description={`آیا از حذف «${activity.title}» مطمئن هستید؟ این عملیات برگشت‌ناپذیر است.`} okText="حذف" cancelText="انصراف" okButtonProps={{ danger: true }} onConfirm={onDelete}>
              <Button size="small" danger icon={<DeleteOutlined />}>حذف</Button>
            </Popconfirm>
          </Space>
        ) : null}
      </div>
      {activity.isLoginActivity ? <Alert className="form-hint" type="info" showIcon message="دسترسی به این فعالیت، مجوز ورود به زیرسامانه را کنترل می‌کند." /> : null}
      <Tabs items={[
        { key: 'users', label: 'کاربران', children: <UsersTab activity={activity} onRefresh={onRefresh} /> },
        { key: 'groups', label: 'گروه‌ها', children: <GroupsTab activity={activity} onRefresh={onRefresh} /> },
        { key: 'roles', label: 'نقش‌ها', children: <RolesTab activity={activity} onRefresh={onRefresh} /> },
        { key: 'history', label: 'تاریخچه تغییرات', children: <HistoryTab activity={activity} /> },
      ]} />
    </div>
  );
}

function UsersTab({ activity, onRefresh }: { activity: any; onRefresh: () => Promise<void> }) {
  const [grantOpen, setGrantOpen] = useState(false);
  const [selectedUsers, setSelectedUsers] = useState<string[]>([]);
  const [includeDescendants, setIncludeDescendants] = useState(false);
  const [busy, setBusy] = useState(false);
  const usersQuery = useQuery({ queryKey: ['activity-users', activity.id], queryFn: () => api<{ users: any[] }>(`/api/v1/activities/${activity.id}/users`) });
  const eligibleQuery = useQuery({ queryKey: ['activity-eligible-users', activity.id], queryFn: () => api<{ users: any[] }>(`/api/v1/activities/${activity.id}/eligible-users`), enabled: grantOpen });

  const revoke = async (userId: string) => {
    try {
      await api(`/api/v1/activities/${activity.id}/users/revoke`, { method: 'POST', body: { userIds: [userId] } });
      message.success('دسترسی کاربر لغو شد');
      await onRefresh();
    } catch (error) { showApiError(error); }
  };
  const grant = async () => {
    if (selectedUsers.length === 0) { message.warning('حداقل یک کاربر را انتخاب کنید'); return; }
    setBusy(true);
    try {
      await api(`/api/v1/activities/${activity.id}/users/grant`, { method: 'POST', body: { userIds: selectedUsers, includeDescendants } });
      message.success('دسترسی با موفقیت اعطا شد');
      setGrantOpen(false); setSelectedUsers([]); setIncludeDescendants(false);
      await onRefresh();
    } catch (error) { showApiError(error); } finally { setBusy(false); }
  };
  return (
    <div>
      <div className="summary-bar">
        <Button type="primary" icon={<UserAddOutlined />} onClick={() => setGrantOpen(true)}>اعطای دسترسی</Button>
        <span className="soft-text">کاربران فعال و منقضی‌نشده‌ای که از مسیر مستقیم، گروه یا نقش به این فعالیت دسترسی مؤثر دارند.</span>
      </div>
      <Table size="small" rowKey="userId" loading={usersQuery.isLoading} dataSource={usersQuery.data?.users ?? []}
        locale={{ emptyText: 'کاربری با دسترسی مؤثر به این فعالیت وجود ندارد' }} pagination={false} scroll={{ x: 560 }}
        columns={[
          { title: 'نام نمایشی', dataIndex: 'displayName' },
          { title: 'نام کاربری', dataIndex: 'username', render: (v: string) => <span dir="ltr">{v}</span> },
          { title: 'انقضا', dataIndex: 'expiresAtUtc', render: (v: string) => v ? <JalaliDate value={v} withTime={false} /> : <span className="muted">بدون انقضا</span> },
          { title: 'وضعیت', key: 'manager', render: (_: any, row: any) => row.isManager ? <Tag color="gold">مدیر زیرسامانه</Tag> : row.isEditor ? <Tag color="purple">ویرایشگر</Tag> : null },
          { title: 'عملیات', key: 'actions', width: 110, render: (_: any, row: any) => (
            <Popconfirm title="لغو دسترسی کاربر" description={`دسترسی «${row.displayName}» به این فعالیت و زیرمجموعه‌هایش لغو می‌شود. ادامه می‌دهید؟`} okText="لغو دسترسی" cancelText="انصراف" okButtonProps={{ danger: true }} onConfirm={() => revoke(row.userId)}>
              <Button size="small" danger>لغو دسترسی</Button>
            </Popconfirm>
          ) },
        ]} />
      <Modal open={grantOpen} onCancel={() => { setGrantOpen(false); setSelectedUsers([]); }} title={`اعطای دسترسی «${activity.title}»`} onOk={() => { void grant(); }} confirmLoading={busy} okText="اعطا" cancelText="انصراف" destroyOnHidden>
        <p className="soft-text">فقط کاربران واجد شرایط (فعال، منقضی‌نشده، غیرویژه و بدون دسترسی مؤثر فعلی) نمایش داده می‌شوند.</p>
        <Select mode="multiple" showSearch optionFilterProp="label" style={{ width: '100%' }} placeholder="انتخاب یک یا چند کاربر"
          loading={eligibleQuery.isLoading} value={selectedUsers} onChange={setSelectedUsers} notFoundContent={eligibleQuery.isLoading ? 'در حال بارگذاری…' : 'کاربر واجد شرایطی وجود ندارد'}
          options={(eligibleQuery.data?.users ?? []).map((u: any) => ({ value: u.userId, label: `${u.displayName} (${u.username})` }))} />
        <Checkbox checked={includeDescendants} onChange={(e) => setIncludeDescendants(e.target.checked)} style={{ marginTop: 14 }}>
          این دسترسی شامل همه زیرمجموعه‌های فعالیت نیز باشد
        </Checkbox>
      </Modal>
    </div>
  );
}

function GroupsTab({ activity, onRefresh }: { activity: any; onRefresh: () => Promise<void> }) {
  const [modalOpen, setModalOpen] = useState(false);
  const [groupId, setGroupId] = useState<string | undefined>();
  const [includeDescendants, setIncludeDescendants] = useState(false);
  const [busy, setBusy] = useState(false);
  const query = useQuery({ queryKey: ['activity-groups', activity.id], queryFn: () => api<{ groups: any[] }>(`/api/v1/activities/${activity.id}/groups`) });
  const groups = query.data?.groups ?? [];
  const openGrant = (preselect?: string) => { setGroupId(preselect); setIncludeDescendants(false); setModalOpen(true); };
  const grant = async () => {
    if (!groupId) { message.warning('گروه را انتخاب کنید'); return; }
    setBusy(true);
    try {
      await api(`/api/v1/activities/${activity.id}/groups/grant`, { method: 'POST', body: { groupId, includeDescendants } });
      message.success('مجوز گروه ثبت شد'); setModalOpen(false); await onRefresh();
    } catch (error) { showApiError(error); } finally { setBusy(false); }
  };
  const revoke = async (selectedGroupId: string) => {
    try {
      await api(`/api/v1/activities/${activity.id}/groups/revoke`, { method: 'POST', body: { groupId: selectedGroupId } });
      message.success('مجوز گروه لغو شد'); await onRefresh();
    } catch (error) { showApiError(error); }
  };
  return (
    <div>
      <div className="summary-bar">
        <Button type="primary" icon={<PlusOutlined />} onClick={() => openGrant()}>اعطای دسترسی به گروه</Button>
        <span className="soft-text">لغو دسترسی گروه برای فعالیت و همه زیرمجموعه‌های آن منع صریح ایجاد می‌کند.</span>
      </div>
      <Table size="small" rowKey="groupId" loading={query.isLoading} dataSource={groups} pagination={false} scroll={{ x: 600 }}
        locale={{ emptyText: 'در این زیرسامانه گروهی تعریف نشده است' }}
        columns={[
          { title: 'گروه', key: 'name', render: (_: any, r: any) => <div><strong>{r.nameFa}</strong><div className="muted" dir="ltr" style={{ fontSize: 11 }}>{r.nameEn}</div></div> },
          { title: 'اعضا', dataIndex: 'memberCount', width: 70 },
          { title: 'وضعیت تخصیص', key: 'effect', render: (_: any, r: any) => r.effect === 'Grant' ? <Tag color="success">اعطا{r.includeDescendants ? ' با زیرمجموعه‌ها' : ' بدون زیرمجموعه‌ها'}</Tag> : r.effect === 'Deny' ? <Tag color="error">منع (فعالیت و زیرمجموعه‌ها)</Tag> : <Tag>بدون تخصیص مستقیم</Tag> },
          { title: 'عملیات', key: 'actions', width: 180, render: (_: any, r: any) => (
            <Space>
              {r.effect !== 'Grant' ? <Button size="small" onClick={() => openGrant(r.groupId)}>اعطا</Button> : null}
              {r.effect !== 'Deny' ? (
                <Popconfirm title="لغو دسترسی گروه" description={`دسترسی گروه «${r.nameFa}» به این فعالیت و زیرمجموعه‌هایش لغو می‌شود.`} okText="لغو دسترسی" cancelText="انصراف" okButtonProps={{ danger: true }} onConfirm={() => revoke(r.groupId)}>
                  <Button size="small" danger>لغو</Button>
                </Popconfirm>
              ) : null}
            </Space>
          ) },
        ]} />
      <Modal open={modalOpen} onCancel={() => setModalOpen(false)} title={`اعطای دسترسی «${activity.title}» به گروه`} onOk={() => { void grant(); }} confirmLoading={busy} okText="اعطا" cancelText="انصراف" destroyOnHidden>
        <Select style={{ width: '100%' }} showSearch optionFilterProp="label" placeholder="انتخاب گروه" value={groupId} onChange={setGroupId}
          options={groups.map((g: any) => ({ value: g.groupId, label: `${g.nameFa} (${g.nameEn})` }))} />
        <Checkbox checked={includeDescendants} onChange={(e) => setIncludeDescendants(e.target.checked)} style={{ marginTop: 14 }}>این دسترسی شامل همه زیرمجموعه‌های فعالیت نیز باشد</Checkbox>
      </Modal>
    </div>
  );
}

function RolesTab({ activity, onRefresh }: { activity: any; onRefresh: () => Promise<void> }) {
  const [busyId, setBusyId] = useState<string | null>(null);
  const query = useQuery({ queryKey: ['activity-roles', activity.id], queryFn: () => api<{ roles: any[] }>(`/api/v1/activities/${activity.id}/roles`) });
  const add = async (roleId: string) => {
    setBusyId(roleId);
    try { await api(`/api/v1/activities/${activity.id}/roles`, { method: 'POST', body: { roleId } }); message.success('نقش به فعالیت اضافه شد'); await onRefresh(); }
    catch (error) { showApiError(error); } finally { setBusyId(null); }
  };
  const remove = async (roleId: string) => {
    setBusyId(roleId);
    try { await api(`/api/v1/activities/${activity.id}/roles/${roleId}`, { method: 'DELETE' }); message.success('نقش از فعالیت جدا شد'); await onRefresh(); }
    catch (error) { showApiError(error); } finally { setBusyId(null); }
  };
  return (
    <div>
      <div className="notice-box" style={{ marginBottom: 12 }}>تخصیص نقش به فعالیت همیشه شامل همه زیرمجموعه‌های فعالیت است؛ شمول زیرمجموعه‌ها برای نقش اختیاری نیست. نقش منع مستقل ندارد.</div>
      <Table size="small" rowKey="roleId" loading={query.isLoading} dataSource={query.data?.roles ?? []} pagination={false} scroll={{ x: 520 }}
        locale={{ emptyText: 'در این زیرسامانه نقشی تعریف نشده است' }}
        columns={[
          { title: 'نقش', key: 'name', render: (_: any, r: any) => <div><strong>{r.nameFa}</strong><div className="muted" dir="ltr" style={{ fontSize: 11 }}>{r.nameEn}</div></div> },
          { title: 'وضعیت', key: 'status', render: (_: any, r: any) => r.directlyAssigned ? <Tag color="success">متصل به این فعالیت</Tag> : r.effectivelyCovers ? <Tag color="blue">پوشش از شاخه والد</Tag> : <Tag>بدون دسترسی</Tag> },
          { title: 'عملیات', key: 'actions', width: 160, render: (_: any, r: any) => (
            <Space>
              {!r.directlyAssigned ? <Button size="small" loading={busyId === r.roleId} onClick={() => { void add(r.roleId); }}>افزودن نقش</Button> : null}
              {r.directlyAssigned ? (
                <Popconfirm title="جدا کردن نقش از فعالیت" description="فقط مجوز ناشی از این نقش در این فعالیت حذف می‌شود؛ دسترسی‌های حاصل از شاخه والد یا راه‌های دیگر باقی می‌ماند." okText="جدا کردن" cancelText="انصراف" onConfirm={() => remove(r.roleId)}>
                  <Button size="small" danger loading={busyId === r.roleId}>جدا کردن نقش</Button>
                </Popconfirm>
              ) : null}
            </Space>
          ) },
        ]} />
    </div>
  );
}

function HistoryTab({ activity }: { activity: any }) {
  const query = useQuery({ queryKey: ['activity-history', activity.id], queryFn: () => api<{ history: any[] }>(`/api/v1/activities/${activity.id}/history`) });
  const rows = query.data?.history ?? [];
  return rows.length === 0 ? <Empty description="تغییری برای این فعالیت ثبت نشده است" /> : (
    <List loading={query.isLoading} dataSource={rows} renderItem={(item: any) => (
      <List.Item>
        <List.Item.Meta title={<span>{item.description}</span>} description={<span>{item.actorUsername} · <JalaliDate value={item.occurredAtUtc} /></span>} />
      </List.Item>
    )} />
  );
}
