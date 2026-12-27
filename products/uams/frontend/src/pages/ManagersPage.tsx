import { useEffect, useState } from 'react';
import { Alert, Button, Card, List, Modal, Popconfirm, Select, Space, Table, Tabs, Tag, message } from 'antd';
import { CrownOutlined, DownloadOutlined, PlusOutlined } from '@ant-design/icons';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api, downloadFile } from '../api';
import { ActiveTag, JalaliDate } from '../components';
import { showApiError } from '../utils';

export default function ManagersPage() {
  const queryClient = useQueryClient();
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [assignOpen, setAssignOpen] = useState(false);
  const [userId, setUserId] = useState<string | undefined>();
  const [busy, setBusy] = useState(false);
  const subsystemsQuery = useQuery({ queryKey: ['manager-subsystems'], queryFn: () => api<{ subsystems: any[] }>('/api/v1/managers/subsystems') });
  const subsystems = subsystemsQuery.data?.subsystems ?? [];
  const selected = subsystems.find((s) => s.id === selectedId) ?? null;
  useEffect(() => { if (!selectedId && subsystems.length > 0) setSelectedId(subsystems[0].id); }, [subsystems, selectedId]);

  const managersQuery = useQuery({ queryKey: ['managers', selectedId], queryFn: () => api<any>(`/api/v1/managers/${selectedId}/managers`), enabled: !!selectedId });
  const usersQuery = useQuery({ queryKey: ['manager-users', selectedId], queryFn: () => api<{ users: any[] }>(`/api/v1/managers/${selectedId}/users`), enabled: !!selectedId });
  const groupsQuery = useQuery({ queryKey: ['manager-groups', selectedId], queryFn: () => api<{ groups: any[] }>(`/api/v1/managers/${selectedId}/groups`), enabled: !!selectedId });
  const managers = managersQuery.data?.managers ?? [];

  const invalidate = async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: ['manager-subsystems'] }),
      queryClient.invalidateQueries({ queryKey: ['managers', selectedId] }),
      queryClient.invalidateQueries({ queryKey: ['users'] }),
      queryClient.invalidateQueries({ queryKey: ['activity'] }),
    ]);
  };
  const assign = async () => {
    if (!selectedId || !userId) { message.warning('کاربر را انتخاب کنید'); return; }
    setBusy(true);
    try {
      await api(`/api/v1/managers/${selectedId}/managers`, { method: 'POST', body: { userId } });
      message.success('کاربر به عنوان مدیر زیرسامانه تعیین شد'); setAssignOpen(false); setUserId(undefined); await invalidate();
    } catch (error) { showApiError(error); } finally { setBusy(false); }
  };
  const remove = async (manager: any) => {
    try { await api(`/api/v1/managers/${selectedId}/managers/${manager.id}`, { method: 'DELETE' }); message.success('سمت مدیریتی لغو شد؛ حساب و سایر دسترسی‌ها حفظ شد'); await invalidate(); }
    catch (error) { showApiError(error); }
  };
  const exportExcel = async () => { try { await downloadFile('/api/v1/managers/export'); } catch (error) { showApiError(error); } };
  const candidates = (usersQuery.data?.users ?? []).filter((u: any) => !managers.some((m: any) => m.id === u.id));

  return (
    <div>
      <div className="page-head">
        <div><h1 className="page-title">مدیران زیرسامانه‌ها</h1><p className="page-sub">مدیر ارشد یا مدیر فعلی هر زیرسامانه می‌تواند مدیر دیگری برای همان زیرسامانه تعیین کند؛ لغو سمت مدیریتی فقط در اختیار مدیر ارشد است و با حذف حساب کاربری یکسان نیست.</p></div>
        <div className="page-actions"><Button icon={<DownloadOutlined />} onClick={() => { void exportExcel(); }}>خروجی اکسل مدیران</Button></div>
      </div>
      <div className="activity-layout">
        <Card className="page-card" title="زیرسامانه‌ها" loading={subsystemsQuery.isLoading}>
          <List dataSource={subsystems} locale={{ emptyText: 'زیرسامانه‌ای وجود ندارد' }} renderItem={(item: any) => (
            <List.Item onClick={() => setSelectedId(item.id)} className="manager-subsystem-item"
              style={{ cursor: 'pointer', borderRadius: 10, paddingInline: 10, background: item.id === selectedId ? '#eaf5f6' : undefined }}>
              <List.Item.Meta avatar={<CrownOutlined style={{ fontSize: 19, color: item.id === selectedId ? '#0b6272' : '#90a7ab', marginTop: 5 }} />}
                title={<span>{item.title}</span>} description={<span dir="ltr" style={{ fontSize: 11 }}>{item.code}</span>} />
              <Space direction="vertical" align="end" size={2}><Tag color="gold">{item.managerCount} مدیر</Tag>{!item.canManage ? <Tag>خارج از حوزه شما</Tag> : null}</Space>
            </List.Item>
          )} />
        </Card>
        <Card className="page-card" title={selected ? selected.title : 'یک زیرسامانه را انتخاب کنید'}>
          {selected && managersQuery.data ? (
            <Tabs items={[
              { key: 'managers', label: 'مدیران', children: (
                <div>
                  {managersQuery.data.canManage ? (
                    <div className="summary-bar"><Button type="primary" icon={<PlusOutlined />} onClick={() => { setUserId(undefined); setAssignOpen(true); }}>تعیین مدیر</Button><span className="soft-text">فقط کاربران فعال و غیرویژه همین زیرسامانه قابل انتخاب‌اند.</span></div>
                  ) : <Alert type="info" showIcon message="شما فقط امکان مشاهده فهرست مدیران این زیرسامانه را دارید." style={{ marginBottom: 12 }} />}
                  <Table size="small" rowKey="id" loading={managersQuery.isLoading} dataSource={managers} pagination={false} locale={{ emptyText: 'مدیری برای این زیرسامانه تعیین نشده است' }} scroll={{ x: 560 }}
                    columns={[
                      { title: 'نام نمایشی', dataIndex: 'displayName' }, { title: 'نام کاربری', dataIndex: 'username', render: (v: string) => <span dir="ltr">{v}</span> },
                      { title: 'تاریخ انتصاب', dataIndex: 'appointedAtUtc', render: (v: string) => <JalaliDate value={v} /> },
                      { title: 'وضعیت', dataIndex: 'isActive', render: (v: boolean) => <ActiveTag active={v} /> },
                      { title: 'عملیات', key: 'actions', width: 130, render: (_: any, m: any) => managersQuery.data.canRemove ? (
                        <Popconfirm title="لغو سمت مدیریتی" description={`سمت مدیریتی «${m.displayName}» در این زیرسامانه لغو شود؟ حساب کاربری و دسترسی‌های دیگر او حفظ می‌شوند.`} okText="لغو سمت" cancelText="انصراف" okButtonProps={{ danger: true }} onConfirm={() => remove(m)}>
                          <Button size="small" danger>لغو سمت مدیریتی</Button>
                        </Popconfirm>
                      ) : <span className="muted">فقط مدیر ارشد</span> },
                    ]} />
                </div>
              ) },
              { key: 'users', label: 'کاربران زیرسامانه', children: (
                <Table size="small" rowKey="id" loading={usersQuery.isLoading} dataSource={usersQuery.data?.users ?? []} pagination={{ pageSize: 10 }} scroll={{ x: 560 }} locale={{ emptyText: 'کاربری در این زیرسامانه نیست' }}
                  columns={[
                    { title: 'نام کاربری', dataIndex: 'username', render: (v: string) => <span dir="ltr">{v}</span> }, { title: 'نام نمایشی', dataIndex: 'displayName' },
                    { title: 'ویرایشگر', dataIndex: 'isEditor', render: (v: boolean) => v ? <Tag color="purple">ویرایشگر</Tag> : '—' },
                    { title: 'وضعیت', dataIndex: 'isActive', render: (v: boolean) => <ActiveTag active={v} /> },
                    { title: 'انقضا', dataIndex: 'expiresAtUtc', render: (v: string) => v ? <JalaliDate value={v} withTime={false} /> : 'بدون انقضا' },
                  ]} />
              ) },
              { key: 'groups', label: 'گروه‌های زیرسامانه', children: (
                <Table size="small" rowKey="id" loading={groupsQuery.isLoading} dataSource={groupsQuery.data?.groups ?? []} pagination={{ pageSize: 10 }} locale={{ emptyText: 'گروهی در این زیرسامانه نیست' }}
                  columns={[{ title: 'نام فارسی', dataIndex: 'nameFa' }, { title: 'نام انگلیسی', dataIndex: 'nameEn', render: (v: string) => <span dir="ltr">{v}</span> }]} />
              ) },
            ]} />
          ) : (!selected ? <Alert type="info" showIcon message="از فهرست سمت راست یک زیرسامانه انتخاب کنید." /> : <div className="center-pad">در حال بارگذاری…</div>)}
        </Card>
      </div>
      <Modal open={assignOpen} onCancel={() => setAssignOpen(false)} title={`تعیین مدیر برای «${selected?.title ?? ''}»`} onOk={() => { void assign(); }} confirmLoading={busy} okText="تعیین مدیر" cancelText="انصراف" destroyOnHidden>
        <Select style={{ width: '100%' }} showSearch optionFilterProp="label" placeholder="انتخاب کاربر" value={userId} onChange={setUserId}
          options={candidates.map((u: any) => ({ value: u.id, label: `${u.displayName} (${u.username})` }))} notFoundContent="کاربر واجد شرایطی وجود ندارد" />
        <div className="form-hint" style={{ marginTop: 12 }}>مدیر جدید باید از کاربران فعال و غیرویژه همین زیرسامانه باشد. تعیین مدیر، مجوزهای فعالیت او را به‌صورت خودکار تغییر نمی‌دهد.</div>
      </Modal>
    </div>
  );
}
