import { useState } from 'react';
import { Alert, Button, Card, Drawer, Form, Input, Modal, Popconfirm, Select, Space, Table, Tag, message } from 'antd';
import { DownloadOutlined, EyeOutlined, PlusOutlined } from '@ant-design/icons';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api, buildQuery, downloadFile } from '../api';
import { useLookup } from '../hooks';
import type { PageResult } from '../types';
import { AccessTreeDrawer } from '../components';
import { showApiError } from '../utils';

export default function RolesPage() {
  const queryClient = useQueryClient();
  const [page, setPage] = useState(1); const [pageSize, setPageSize] = useState(20);
  const [searchInput, setSearchInput] = useState(''); const [search, setSearch] = useState('');
  const [subsystemId, setSubsystemId] = useState<string | undefined>();
  const [modalOpen, setModalOpen] = useState(false); const [editing, setEditing] = useState<any | null>(null);
  const [saving, setSaving] = useState(false); const [detailId, setDetailId] = useState<string | null>(null);
  const [form] = Form.useForm();
  const subsystems = useLookup('subsystems').data?.items ?? [];
  const params = { search, subsystemId, page, pageSize, sortBy: 'nameFa', sortDir: 'asc' };
  const query = useQuery({ queryKey: ['roles', params], queryFn: () => api<PageResult>(`/api/v1/roles${buildQuery(params)}`) });
  const invalidate = async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: ['roles'] }), queryClient.invalidateQueries({ queryKey: ['lookup', 'roles'] }),
      queryClient.invalidateQueries({ queryKey: ['role-detail'] }), queryClient.invalidateQueries({ queryKey: ['activity-roles'] }),
      queryClient.invalidateQueries({ queryKey: ['lookup', 'users'] }), queryClient.invalidateQueries({ queryKey: ['user-detail'] }),
    ]);
  };
  const openCreate = () => { setEditing(null); form.resetFields(); form.setFieldsValue({ subsystemId: subsystems[0]?.id }); setModalOpen(true); };
  const openEdit = (row: any) => { setEditing(row); form.resetFields(); form.setFieldsValue({ subsystemId: row.subsystemId, nameFa: row.nameFa, nameEn: row.nameEn }); setModalOpen(true); };
  const submit = async (values: any) => {
    setSaving(true);
    try {
      if (editing) await api(`/api/v1/roles/${editing.id}`, { method: 'PUT', body: { subsystemId: editing.subsystemId, nameFa: values.nameFa, nameEn: values.nameEn } });
      else await api('/api/v1/roles', { method: 'POST', body: { subsystemId: values.subsystemId, nameFa: values.nameFa, nameEn: values.nameEn } });
      message.success(editing ? 'نقش ویرایش شد' : 'نقش با موفقیت ایجاد شد'); setModalOpen(false); await invalidate();
    } catch (error) { showApiError(error); } finally { setSaving(false); }
  };
  const remove = async (row: any) => {
    try { await api(`/api/v1/roles/${row.id}`, { method: 'DELETE' }); message.success('نقش و همه واگذاری‌های وابسته حذف شدند'); if (detailId === row.id) setDetailId(null); await invalidate(); }
    catch (error) { showApiError(error); }
  };
  const exportExcel = async () => { try { await downloadFile(`/api/v1/roles/export${buildQuery({ search, subsystemId })}`); } catch (error) { showApiError(error); } };

  return (
    <div>
      <div className="page-head">
        <div><h1 className="page-title">نقش‌ها</h1><p className="page-sub">نقش مجموعه‌ای از مجوزهای فعالیت است و به کاربران یا گروه‌ها واگذار می‌شود. مدیریت کاربران و گروه‌های هر نقش در اختیار مدیر زیرسامانه همان نقش است.</p></div>
        <div className="page-actions"><Button icon={<DownloadOutlined />} onClick={() => { void exportExcel(); }}>خروجی اکسل</Button><Button type="primary" icon={<PlusOutlined />} onClick={openCreate}>ایجاد نقش</Button></div>
      </div>
      <Card className="page-card">
        <div className="toolbar">
          <Input.Search className="search-wide" allowClear placeholder="جست‌وجوی نام فارسی یا انگلیسی" value={searchInput} onChange={(e) => setSearchInput(e.target.value)} onSearch={(v) => { setPage(1); setSearch(v.trim()); }} />
          <Select allowClear placeholder="همه زیرسامانه‌ها" style={{ minWidth: 190 }} value={subsystemId} onChange={(v) => { setPage(1); setSubsystemId(v); }} options={subsystems.map((s) => ({ value: s.id, label: s.title }))} />
          {(search || subsystemId) ? <Button type="link" onClick={() => { setSearch(''); setSearchInput(''); setSubsystemId(undefined); setPage(1); }}>حذف فیلترها</Button> : null}
        </div>
        <Table rowKey="id" loading={query.isLoading} dataSource={query.data?.items ?? []} scroll={{ x: 850 }} locale={{ emptyText: 'نقشی یافت نشد' }}
          pagination={{ current: page, pageSize, total: query.data?.total ?? 0, showSizeChanger: true, pageSizeOptions: [10, 20, 50, 100], showTotal: (t) => `${t} نقش` }}
          onChange={(p) => { setPage(p.current ?? 1); setPageSize(p.pageSize ?? 20); }}
          columns={[
            { title: 'نام فارسی', dataIndex: 'nameFa', render: (v: string, r: any) => <Button type="link" style={{ padding: 0, fontWeight: 700 }} onClick={() => setDetailId(r.id)}>{v}</Button> },
            { title: 'نام انگلیسی', dataIndex: 'nameEn', render: (v: string) => <span dir="ltr">{v}</span> },
            { title: 'زیرسامانه', dataIndex: 'subsystemTitle' },
            { title: 'کاربران', dataIndex: 'userCount', align: 'center', render: (v: number) => <Tag color="blue">{v}</Tag> },
            { title: 'گروه‌ها', dataIndex: 'groupCount', align: 'center', render: (v: number) => <Tag color="cyan">{v}</Tag> },
            { title: 'فعالیت‌ها', dataIndex: 'activityCount', align: 'center', render: (v: number) => <Tag color="purple">{v}</Tag> },
            { title: 'عملیات', key: 'actions', width: 220, render: (_: any, r: any) => (
              <Space size={4} wrap>
                <Button size="small" icon={<EyeOutlined />} onClick={() => setDetailId(r.id)}>جزئیات</Button>
                <Button size="small" onClick={() => openEdit(r)}>ویرایش</Button>
                <Popconfirm title="حذف نقش" description={`نقش «${r.nameFa}» و همه واگذاری‌های کاربر، گروه و مجوزهای آن حذف می‌شوند. ادامه می‌دهید؟`} okText="حذف" cancelText="انصراف" okButtonProps={{ danger: true }} onConfirm={() => remove(r)}>
                  <Button size="small" danger>حذف</Button>
                </Popconfirm>
              </Space>
            ) },
          ]} />
      </Card>
      <Modal open={modalOpen} onCancel={() => setModalOpen(false)} title={editing ? `ویرایش نقش «${editing.nameFa}»` : 'ایجاد نقش'} onOk={() => form.submit()} confirmLoading={saving} okText={editing ? 'ذخیره تغییرات' : 'ایجاد نقش'} cancelText="انصراف" destroyOnHidden>
        <Form form={form} layout="vertical" onFinish={submit} requiredMark={false}>
          <Form.Item name="subsystemId" label="زیرسامانه" rules={[{ required: true, message: 'زیرسامانه اجباری است' }]}><Select disabled={!!editing} options={subsystems.map((s) => ({ value: s.id, label: s.title }))} /></Form.Item>
          <Form.Item name="nameFa" label="نام فارسی" rules={[{ required: true, message: 'نام فارسی نقش اجباری است' }, { max: 50, message: 'حداکثر ۵۰ نویسه' }]}><Input maxLength={50} showCount /></Form.Item>
          <Form.Item name="nameEn" label="نام انگلیسی" rules={[{ required: true, message: 'نام انگلیسی نقش اجباری است' }, { max: 50, message: 'حداکثر ۵۰ نویسه' }]}><Input dir="ltr" maxLength={50} showCount /></Form.Item>
          <div className="form-hint">نام انگلیسی پس از ایجاد نیز قابل ویرایش است. نقش منع مستقل ندارد و مجوزهای آن همواره شامل فعالیت و همه زیرمجموعه‌هاست.</div>
        </Form>
      </Modal>
      <RoleDetailDrawer roleId={detailId} onClose={() => setDetailId(null)} onChanged={invalidate} />
    </div>
  );
}

function RoleDetailDrawer({ roleId, onClose, onChanged }: { roleId: string | null; onClose: () => void; onChanged: () => Promise<void> }) {
  const [treeOpen, setTreeOpen] = useState(false); const [userId, setUserId] = useState<string | undefined>(); const [groupId, setGroupId] = useState<string | undefined>();
  const query = useQuery({ queryKey: ['role-detail', roleId], queryFn: () => api<any>(`/api/v1/roles/${roleId}`), enabled: !!roleId });
  const users = useLookup('users', {}, !!roleId).data?.items ?? [];
  const groups = useLookup('groups', {}, !!roleId).data?.items ?? [];
  const detail = query.data;
  const mutate = async (path: string, method: string, body?: unknown) => {
    try { await api(path, { method, body }); await onChanged(); await query.refetch(); }
    catch (error) { showApiError(error); }
  };
  return (
    <>
      <Drawer open={!!roleId} onClose={onClose} title={detail ? `جزئیات نقش «${detail.nameFa}»` : 'جزئیات نقش'} width={620} destroyOnHidden>
        {query.isLoading ? <div className="center-pad">در حال بارگذاری…</div> : detail ? (
          <>
            <Alert type="info" showIcon message={<span>زیرسامانه: <strong>{detail.subsystemTitle}</strong> · نام انگلیسی: <span dir="ltr">{detail.nameEn}</span></span>} />
            <div className="summary-bar" style={{ marginTop: 14 }}><Button icon={<EyeOutlined />} onClick={() => setTreeOpen(true)}>مشاهده فعالیت‌های مجاز نقش</Button></div>
            <h3 className="settings-section-title">کاربران دارای نقش</h3>
            <Table size="small" rowKey="id" dataSource={detail.users} pagination={false} locale={{ emptyText: 'این نقش به کاربری واگذار نشده است' }} scroll={{ x: 420 }}
              columns={[
                { title: 'نام نمایشی', dataIndex: 'displayName' }, { title: 'نام کاربری', dataIndex: 'username', render: (v: string) => <span dir="ltr">{v}</span> },
                { title: 'عملیات', key: 'actions', width: 100, render: (_: any, u: any) => (
                  <Popconfirm title="پس گرفتن نقش" description={`نقش از کاربر «${u.displayName}» پس گرفته شود؟`} okText="پس گرفتن" cancelText="انصراف" onConfirm={() => mutate(`/api/v1/roles/${detail.id}/users/${u.id}`, 'DELETE')}>
                    <Button size="small" danger>پس گرفتن</Button>
                  </Popconfirm>
                ) },
              ]} />
            <Space.Compact style={{ width: '100%', marginTop: 12 }}>
              <Select style={{ flex: 1 }} showSearch optionFilterProp="label" placeholder="واگذاری به کاربر" value={userId} onChange={setUserId}
                options={users.map((u) => ({ value: u.id, label: `${u.displayName} (${u.username})` }))} />
              <Button disabled={!userId} onClick={() => { if (userId) { void mutate(`/api/v1/roles/${detail.id}/users`, 'POST', { userId }); setUserId(undefined); } }}>واگذاری</Button>
            </Space.Compact>
            <h3 className="settings-section-title" style={{ marginTop: 22 }}>گروه‌های دارای نقش</h3>
            <Space wrap>{detail.groups.length === 0 ? <span className="muted">این نقش به گروهی واگذار نشده است</span> : detail.groups.map((g: any) => (
              <Tag key={g.id} color="cyan" closable onClose={(e) => { e.preventDefault(); void mutate(`/api/v1/roles/${detail.id}/groups/${g.id}`, 'DELETE'); }}>{g.nameFa}</Tag>
            ))}</Space>
            <Space.Compact style={{ width: '100%', marginTop: 12 }}>
              <Select style={{ flex: 1 }} showSearch optionFilterProp="label" placeholder="واگذاری به گروه" value={groupId} onChange={setGroupId}
                options={groups.map((g) => ({ value: g.id, label: `${g.nameFa} (${g.nameEn})` }))} />
              <Button disabled={!groupId} onClick={() => { if (groupId) { void mutate(`/api/v1/roles/${detail.id}/groups`, 'POST', { groupId }); setGroupId(undefined); } }}>واگذاری به گروه</Button>
            </Space.Compact>
          </>
        ) : <Alert type="error" message="اطلاعات نقش دریافت نشد" />}
      </Drawer>
      <AccessTreeDrawer open={treeOpen} onClose={() => setTreeOpen(false)} subjectType="role" subjectId={roleId} title="درخت فعالیت‌های مجاز نقش" />
    </>
  );
}
