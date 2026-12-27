import { useState } from 'react';
import { Alert, Button, Card, Drawer, Form, Input, Modal, Popconfirm, Select, Space, Table, Tag, message } from 'antd';
import { DownloadOutlined, EyeOutlined, PlusOutlined } from '@ant-design/icons';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api, buildQuery, downloadFile } from '../api';
import { useLookup } from '../hooks';
import type { PageResult } from '../types';
import { AccessTreeDrawer } from '../components';
import { showApiError } from '../utils';

export default function GroupsPage() {
  const queryClient = useQueryClient();
  const [page, setPage] = useState(1); const [pageSize, setPageSize] = useState(20);
  const [searchInput, setSearchInput] = useState(''); const [search, setSearch] = useState('');
  const [subsystemId, setSubsystemId] = useState<string | undefined>();
  const [modalOpen, setModalOpen] = useState(false); const [editing, setEditing] = useState<any | null>(null);
  const [saving, setSaving] = useState(false); const [detailId, setDetailId] = useState<string | null>(null);
  const [form] = Form.useForm();
  const subsystemsQuery = useLookup('subsystems');
  const subsystems = subsystemsQuery.data?.items ?? [];
  const params = { search, subsystemId, page, pageSize, sortBy: 'nameFa', sortDir: 'asc' };
  const query = useQuery({ queryKey: ['groups', params], queryFn: () => api<PageResult>(`/api/v1/groups${buildQuery(params)}`) });
  const invalidate = async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: ['groups'] }), queryClient.invalidateQueries({ queryKey: ['lookup', 'groups'] }),
      queryClient.invalidateQueries({ queryKey: ['group-detail'] }), queryClient.invalidateQueries({ queryKey: ['activity-groups'] }),
      queryClient.invalidateQueries({ queryKey: ['activity-eligible-users'] }),
    ]);
  };
  const openCreate = () => { setEditing(null); form.resetFields(); form.setFieldsValue({ subsystemId: subsystems[0]?.id }); setModalOpen(true); };
  const openEdit = (row: any) => { setEditing(row); form.resetFields(); form.setFieldsValue({ subsystemId: row.subsystemId, nameFa: row.nameFa, nameEn: row.nameEn }); setModalOpen(true); };
  const submit = async (values: any) => {
    setSaving(true);
    try {
      if (editing) await api(`/api/v1/groups/${editing.id}`, { method: 'PUT', body: { subsystemId: editing.subsystemId, nameFa: values.nameFa, nameEn: values.nameEn } });
      else await api('/api/v1/groups', { method: 'POST', body: { subsystemId: values.subsystemId, nameFa: values.nameFa, nameEn: values.nameEn } });
      message.success(editing ? 'گروه ویرایش شد' : 'گروه با موفقیت ایجاد شد'); setModalOpen(false); await invalidate();
    } catch (error) { showApiError(error); } finally { setSaving(false); }
  };
  const remove = async (row: any) => {
    try { await api(`/api/v1/groups/${row.id}`, { method: 'DELETE' }); message.success('گروه و عضویت‌های وابسته حذف شدند'); if (detailId === row.id) setDetailId(null); await invalidate(); }
    catch (error) { showApiError(error); }
  };
  const exportExcel = async () => { try { await downloadFile(`/api/v1/groups/export${buildQuery({ search, subsystemId })}`); } catch (error) { showApiError(error); } };

  return (
    <div>
      <div className="page-head">
        <div><h1 className="page-title">گروه‌ها</h1><p className="page-sub">هر گروه متعلق به یک زیرسامانه است و اعضای آن از مجوزهای گروه و نقش‌های واگذارشده به گروه بهره می‌برند. عضویت گروهی نیازمند اختیار مدیریت بر زیرسامانه کاربر و زیرسامانه گروه است.</p></div>
        <div className="page-actions"><Button icon={<DownloadOutlined />} onClick={() => { void exportExcel(); }}>خروجی اکسل</Button><Button type="primary" icon={<PlusOutlined />} onClick={openCreate}>ایجاد گروه</Button></div>
      </div>
      <Card className="page-card">
        <div className="toolbar">
          <Input.Search className="search-wide" allowClear placeholder="جست‌وجوی نام فارسی یا انگلیسی" value={searchInput} onChange={(e) => setSearchInput(e.target.value)} onSearch={(v) => { setPage(1); setSearch(v.trim()); }} />
          <Select allowClear placeholder="همه زیرسامانه‌ها" style={{ minWidth: 190 }} value={subsystemId} onChange={(v) => { setPage(1); setSubsystemId(v); }} options={subsystems.map((s) => ({ value: s.id, label: s.title }))} />
          {(search || subsystemId) ? <Button type="link" onClick={() => { setSearch(''); setSearchInput(''); setSubsystemId(undefined); setPage(1); }}>حذف فیلترها</Button> : null}
        </div>
        <Table rowKey="id" loading={query.isLoading} dataSource={query.data?.items ?? []} scroll={{ x: 760 }} locale={{ emptyText: 'گروهی یافت نشد' }}
          pagination={{ current: page, pageSize, total: query.data?.total ?? 0, showSizeChanger: true, pageSizeOptions: [10, 20, 50, 100], showTotal: (t) => `${t} گروه` }}
          onChange={(p) => { setPage(p.current ?? 1); setPageSize(p.pageSize ?? 20); }}
          columns={[
            { title: 'نام فارسی', dataIndex: 'nameFa', render: (v: string, r: any) => <Button type="link" style={{ padding: 0, fontWeight: 700 }} onClick={() => setDetailId(r.id)}>{v}</Button> },
            { title: 'نام انگلیسی', dataIndex: 'nameEn', render: (v: string) => <span dir="ltr">{v}</span> },
            { title: 'زیرسامانه', dataIndex: 'subsystemTitle' },
            { title: 'اعضا', dataIndex: 'memberCount', align: 'center', render: (v: number) => <Tag color="blue">{v}</Tag> },
            { title: 'نقش‌ها', dataIndex: 'roleCount', align: 'center', render: (v: number) => <Tag color="purple">{v}</Tag> },
            { title: 'عملیات', key: 'actions', width: 220, render: (_: any, r: any) => (
              <Space size={4} wrap>
                <Button size="small" icon={<EyeOutlined />} onClick={() => setDetailId(r.id)}>جزئیات</Button>
                <Button size="small" onClick={() => openEdit(r)}>ویرایش</Button>
                <Popconfirm title="حذف گروه" description={`گروه «${r.nameFa}» و همه عضویت‌ها و تخصیص‌های وابسته به آن حذف می‌شوند. ادامه می‌دهید؟`} okText="حذف" cancelText="انصراف" okButtonProps={{ danger: true }} onConfirm={() => remove(r)}>
                  <Button size="small" danger>حذف</Button>
                </Popconfirm>
              </Space>
            ) },
          ]} />
      </Card>
      <Modal open={modalOpen} onCancel={() => setModalOpen(false)} title={editing ? `ویرایش گروه «${editing.nameFa}»` : 'ایجاد گروه'} onOk={() => form.submit()} confirmLoading={saving} okText={editing ? 'ذخیره تغییرات' : 'ایجاد گروه'} cancelText="انصراف" destroyOnHidden>
        <Form form={form} layout="vertical" onFinish={submit} requiredMark={false}>
          <Form.Item name="subsystemId" label="زیرسامانه" rules={[{ required: true, message: 'زیرسامانه اجباری است' }]}><Select disabled={!!editing} options={subsystems.map((s) => ({ value: s.id, label: s.title }))} /></Form.Item>
          <Form.Item name="nameFa" label="نام فارسی" rules={[{ required: true, message: 'نام فارسی گروه اجباری است' }, { max: 50, message: 'حداکثر ۵۰ نویسه' }]}><Input maxLength={50} showCount /></Form.Item>
          <Form.Item name="nameEn" label="نام انگلیسی" rules={[{ required: true, message: 'نام انگلیسی گروه اجباری است' }, { max: 50, message: 'حداکثر ۵۰ نویسه' }]}><Input dir="ltr" maxLength={50} showCount /></Form.Item>
          <div className="form-hint">نام انگلیسی پس از ایجاد نیز قابل ویرایش است. نام فارسی و انگلیسی در فهرست گروه‌ها باید یکتا باشند.</div>
        </Form>
      </Modal>
      <GroupDetailDrawer groupId={detailId} onClose={() => setDetailId(null)} onChanged={invalidate} />
    </div>
  );
}

function GroupDetailDrawer({ groupId, onClose, onChanged }: { groupId: string | null; onClose: () => void; onChanged: () => Promise<void> }) {
  const [treeOpen, setTreeOpen] = useState(false); const [memberId, setMemberId] = useState<string | undefined>(); const [roleId, setRoleId] = useState<string | undefined>();
  const query = useQuery({ queryKey: ['group-detail', groupId], queryFn: () => api<any>(`/api/v1/groups/${groupId}`), enabled: !!groupId });
  const eligible = useQuery({ queryKey: ['group-eligible', groupId], queryFn: () => api<{ users: any[] }>(`/api/v1/groups/${groupId}/eligible-users`), enabled: !!groupId });
  const rolesLookup = useLookup('roles', {}, !!groupId);
  const detail = query.data;
  const mutate = async (path: string, method: string, body?: unknown) => {
    try { await api(path, { method, body }); await onChanged(); await Promise.all([query.refetch(), eligible.refetch()]); }
    catch (error) { showApiError(error); }
  };
  return (
    <>
      <Drawer open={!!groupId} onClose={onClose} title={detail ? `جزئیات گروه «${detail.nameFa}»` : 'جزئیات گروه'} width={620} destroyOnHidden>
        {query.isLoading ? <div className="center-pad">در حال بارگذاری…</div> : detail ? (
          <>
            <Alert type="info" showIcon message={<span>زیرسامانه: <strong>{detail.subsystemTitle}</strong> · نام انگلیسی: <span dir="ltr">{detail.nameEn}</span></span>} />
            <div className="summary-bar" style={{ marginTop: 14 }}><Button icon={<EyeOutlined />} onClick={() => setTreeOpen(true)}>مشاهده درخت دسترسی گروه</Button></div>
            <h3 className="settings-section-title">اعضای گروه</h3>
            <Table size="small" rowKey="id" dataSource={detail.members} pagination={false} locale={{ emptyText: 'این گروه عضو ندارد' }} scroll={{ x: 420 }}
              columns={[
                { title: 'نام نمایشی', dataIndex: 'displayName' }, { title: 'نام کاربری', dataIndex: 'username', render: (v: string) => <span dir="ltr">{v}</span> },
                { title: 'عملیات', key: 'actions', width: 100, render: (_: any, u: any) => (
                  <Popconfirm title="حذف عضو از گروه" description={`«${u.displayName}» از گروه حذف شود؟`} okText="حذف" cancelText="انصراف" okButtonProps={{ danger: true }} onConfirm={() => mutate(`/api/v1/groups/${detail.id}/members/${u.id}`, 'DELETE')}>
                    <Button size="small" danger>حذف عضو</Button>
                  </Popconfirm>
                ) },
              ]} />
            <Space.Compact style={{ width: '100%', marginTop: 12 }}>
              <Select style={{ flex: 1 }} showSearch optionFilterProp="label" placeholder="افزودن عضو" value={memberId} onChange={setMemberId} loading={eligible.isLoading}
                options={(eligible.data?.users ?? []).map((u: any) => ({ value: u.id, label: `${u.displayName} (${u.username})` }))} />
              <Button disabled={!memberId} onClick={() => { if (memberId) { void mutate(`/api/v1/groups/${detail.id}/members`, 'POST', { userId: memberId }); setMemberId(undefined); } }}>افزودن عضو</Button>
            </Space.Compact>
            <h3 className="settings-section-title" style={{ marginTop: 22 }}>نقش‌های گروه</h3>
            <Space wrap>{detail.roles.length === 0 ? <span className="muted">این گروه نقشی ندارد</span> : detail.roles.map((r: any) => (
              <Tag key={r.id} color="purple" closable onClose={(e) => { e.preventDefault(); void mutate(`/api/v1/groups/${detail.id}/roles/${r.id}`, 'DELETE'); }}>{r.nameFa}</Tag>
            ))}</Space>
            <Space.Compact style={{ width: '100%', marginTop: 12 }}>
              <Select style={{ flex: 1 }} showSearch optionFilterProp="label" placeholder="واگذاری نقش به گروه" value={roleId} onChange={setRoleId}
                options={(rolesLookup.data?.items ?? []).map((r) => ({ value: r.id, label: `${r.nameFa} (${r.nameEn})` }))} />
              <Button disabled={!roleId} onClick={() => { if (roleId) { void mutate(`/api/v1/groups/${detail.id}/roles`, 'POST', { roleId }); setRoleId(undefined); } }}>واگذاری نقش</Button>
            </Space.Compact>
          </>
        ) : <Alert type="error" message="اطلاعات گروه دریافت نشد" />}
      </Drawer>
      <AccessTreeDrawer open={treeOpen} onClose={() => setTreeOpen(false)} subjectType="group" subjectId={groupId} title="درخت دسترسی گروه" />
    </>
  );
}
