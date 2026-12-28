import { useState } from 'react';
import { Alert, Button, Card, Form, Input, Modal, Popconfirm, Space, Switch, Table, Tag, Tooltip, message } from 'antd';
import type { TableProps } from 'antd';
import { CopyOutlined, DeleteOutlined, EditOutlined, GlobalOutlined, PlusOutlined, SaveOutlined } from '@ant-design/icons';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { api } from '../api';
import type { MapProfile, Me } from '../types';
import { PERM } from '../types';
import { apiErrorMessage, formatJalali, showApiError } from '../utils';

type MetaEditor = { profile: MapProfile | null };
type CopySource = MapProfile | 'system';

export default function ProfilesPage() {
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const meQuery = useQuery({ queryKey: ['me'], queryFn: () => api<Me>('/api/v1/me') });
  const profilesQuery = useQuery({ queryKey: ['profiles'], queryFn: () => api<{ items: MapProfile[] }>('/api/v1/profiles') });
  const profiles = profilesQuery.data?.items ?? [];
  const canViewMap = !!meQuery.data?.permissions?.[PERM.MAP_VIEW];

  const [selected, setSelected] = useState<string[]>([]);
  const [metaEditor, setMetaEditor] = useState<MetaEditor | null>(null);
  const [copySource, setCopySource] = useState<CopySource | null>(null);
  const [saving, setSaving] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const [metaForm] = Form.useForm();
  const [copyForm] = Form.useForm();

  const canDelete = (profile: MapProfile) => profile.isOwner && !profile.isSystem;
  const deletableSelected = selected.filter((id) => profiles.some((p) => p.id === id && canDelete(p)));

  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['profiles'] });

  const openMeta = (profile: MapProfile | null) => {
    metaForm.resetFields();
    metaForm.setFieldsValue(profile ? { name: profile.name, description: profile.description ?? '', isDefault: !!profile.isDefault } : { name: '', description: '', isDefault: false });
    setMetaEditor({ profile });
  };

  const openCopy = (source: CopySource) => {
    copyForm.resetFields();
    copyForm.setFieldsValue({ name: source === 'system' ? '' : `${source.name} - کپی`, makeDefault: false });
    setCopySource(source);
  };

  const submitMeta = async (values: { name: string; description?: string; isDefault?: boolean }) => {
    if (!metaEditor) return;
    setSaving(true);
    try {
      const body = { name: values.name.trim(), description: (values.description ?? '').trim(), isDefault: !!values.isDefault };
      if (metaEditor.profile) {
        await api(`/api/v1/profiles/${metaEditor.profile.id}`, { method: 'PUT', body });
        message.success('اطلاعات پروفایل ویرایش شد');
      } else {
        await api('/api/v1/profiles', { method: 'POST', body: { name: body.name, description: body.description } });
        message.success('پروفایل جدید ایجاد شد');
      }
      setMetaEditor(null);
      await invalidate();
    } catch (error) { showApiError(error); } finally { setSaving(false); }
  };

  const submitCopy = async (values: { name?: string; makeDefault?: boolean }) => {
    if (!copySource) return;
    setSaving(true);
    try {
      const name = values.name?.trim() || undefined;
      if (copySource === 'system') {
        await api('/api/v1/profiles/copy-system', { method: 'POST', body: { name, makeDefault: !!values.makeDefault } });
        message.success('پروفایل شخصی از پروفایل سیستم ذخیره شد');
      } else {
        await api(`/api/v1/profiles/${copySource.id}/copy`, { method: 'POST', body: { name } });
        message.success('پروفایل به فهرست پروفایل‌های شما کپی شد');
      }
      setCopySource(null);
      await invalidate();
    } catch (error) { showApiError(error); } finally { setSaving(false); }
  };

  const removeSelected = async () => {
    if (deletableSelected.length === 0) return;
    setDeleting(true);
    try {
      await api('/api/v1/profiles', { method: 'DELETE', body: { ids: deletableSelected } });
      message.success('پروفایل‌های انتخاب‌شده حذف شدند');
      setSelected([]);
      await invalidate();
    } catch (error) { showApiError(error); } finally { setDeleting(false); }
  };

  const openOnMap = (profile: MapProfile) => {
    try { localStorage.setItem('webgis.lastProfileId', profile.id); } catch { /* storage can be unavailable in private mode */ }
    navigate(`/app/map?profile=${encodeURIComponent(profile.id)}`);
  };

  const columns: TableProps<MapProfile>['columns'] = [
    {
      title: 'نام پروفایل', dataIndex: 'name', key: 'name', width: 240,
      render: (name: string, row) => (
        <div className="profile-name-cell">
          <strong>{name}</strong>
          <div className="tag-row">
            {row.isSystem ? <Tag color="blue">سیستمی</Tag> : row.isOwner ? <Tag color="green">مال من</Tag> : <Tag>اشتراکی</Tag>}
            {row.isDefault ? <Tag color="gold">پیش‌فرض</Tag> : null}
          </div>
        </div>
      ),
    },
    { title: 'توضیحات', dataIndex: 'description', key: 'description', render: (v: string) => v?.trim() ? v : <span className="muted">—</span> },
    { title: 'آخرین به‌روزرسانی', dataIndex: 'updatedAtUtc', key: 'updatedAtUtc', width: 190, render: (v: string) => formatJalali(v, false) },
    {
      title: 'عملیات', key: 'actions', width: 340,
      render: (_, row) => (
        <Space size={6} wrap>
          {canViewMap ? (
            <Button size="small" type="primary" ghost icon={<GlobalOutlined />} onClick={() => openOnMap(row)}>باز کردن در نقشه</Button>
          ) : null}
          {row.isOwner && !row.isSystem ? (
            <Button size="small" icon={<EditOutlined />} onClick={() => openMeta(row)}>ویرایش</Button>
          ) : null}
          <Tooltip title={row.isSystem ? 'ذخیره یک نسخه شخصی از این پروفایل سیستمی' : 'کپی این پروفایل به فهرست پروفایل‌های من'}>
            <Button size="small" icon={<CopyOutlined />} onClick={() => openCopy(row)}>{row.isSystem ? 'ذخیره شخصی' : 'کپی به من'}</Button>
          </Tooltip>
        </Space>
      ),
    },
  ];

  return (
    <div>
      <div className="page-head">
        <div>
          <h1 className="page-title">پروفایل‌های نقشه</h1>
          <p className="page-sub">نماهای ذخیره‌شده نقشه (محدوده، زوم، نقشه پایه و لایه‌های نمایش‌داده‌شده) را مدیریت کنید. پروفایل‌های سیستمی و پروفایل‌های کاربران دیگر قابل ویرایش یا حذف نیستند و می‌توانید از آن‌ها نسخه شخصی بسازید.</p>
        </div>
        <div className="page-actions">
          <Tooltip title="ایجاد نسخه شخصی از پروفایل پیش‌فرض سیستم">
            <Button icon={<SaveOutlined />} onClick={() => openCopy('system')}>ذخیره از پروفایل سیستم</Button>
          </Tooltip>
          <Popconfirm
            title="حذف پروفایل‌های انتخاب‌شده"
            description={`آیا از حذف ${deletableSelected.length} پروفایل انتخاب‌شده مطمئن هستید؟ این عملیات برگشت‌پذیر نیست.`}
            okText="حذف" cancelText="انصراف" okButtonProps={{ danger: true, loading: deleting }}
            disabled={deletableSelected.length === 0}
            onConfirm={removeSelected}
          >
            <Button danger icon={<DeleteOutlined />} disabled={deletableSelected.length === 0}>حذف انتخاب‌شده‌ها ({deletableSelected.length})</Button>
          </Popconfirm>
          <Button type="primary" icon={<PlusOutlined />} onClick={() => openMeta(null)}>ایجاد پروفایل</Button>
        </div>
      </div>

      <Card className="page-card">
        {profilesQuery.isError ? (
          <Alert type="error" showIcon title="دریافت فهرست پروفایل‌ها ناموفق بود" description={apiErrorMessage(profilesQuery.error)}
            action={<Button size="small" onClick={() => { void profilesQuery.refetch(); }}>تلاش دوباره</Button>} style={{ marginBottom: 12 }} />
        ) : null}
        <Table<MapProfile>
          rowKey="id"
          loading={profilesQuery.isLoading}
          dataSource={profiles}
          columns={columns}
          scroll={{ x: 900 }}
          locale={{ emptyText: 'هنوز پروفایلی ثبت نشده است' }}
          pagination={{ pageSize: 10, hideOnSinglePage: true, showTotal: (total) => `${total} پروفایل` }}
          rowSelection={{
            selectedRowKeys: deletableSelected,
            onChange: (keys) => setSelected(keys.map(String)),
            getCheckboxProps: (record) => ({ disabled: !canDelete(record), 'aria-label': `انتخاب پروفایل ${record.name}` }),
          }}
        />
        <div className="soft-text" style={{ marginTop: 10 }}>فقط پروفایل‌های شخصی خودتان قابل ویرایش، انتخاب برای حذف و کپی‌گرفتن هستند؛ پروفایل‌های سیستمی و اشتراکی فقط قابل مشاهده و باز کردن در نقشه‌اند.</div>
      </Card>

      <Modal
        open={!!metaEditor}
        title={metaEditor?.profile ? `ویرایش پروفایل «${metaEditor.profile.name}»` : 'ایجاد پروفایل نقشه'}
        okText={metaEditor?.profile ? 'ذخیره تغییرات' : 'ایجاد پروفایل'}
        cancelText="انصراف"
        confirmLoading={saving}
        onOk={() => metaForm.submit()}
        onCancel={() => setMetaEditor(null)}
        forceRender
      >
        <Form form={metaForm} layout="vertical" requiredMark={false} onFinish={submitMeta} autoComplete="off">
          <Form.Item name="name" label="نام پروفایل" rules={[{ required: true, whitespace: true, message: 'نام پروفایل را وارد کنید' }, { max: 200, message: 'نام پروفایل حداکثر ۲۰۰ نویسه است' }]}>
            <Input maxLength={200} placeholder="مثلاً محدوده شبکه آب منطقه شرق" />
          </Form.Item>
          <Form.Item name="description" label="توضیحات (اختیاری)" rules={[{ max: 1000, message: 'توضیحات حداکثر ۱۰۰۰ نویسه است' }]}>
            <Input.TextArea rows={3} maxLength={1000} showCount placeholder="توضیح کوتاهی درباره کاربرد این پروفایل" />
          </Form.Item>
          {metaEditor?.profile ? (
            <Form.Item name="isDefault" valuePropName="checked" label="پروفایل پیش‌فرض من">
              <Switch checkedChildren="بله" unCheckedChildren="خیر" />
            </Form.Item>
          ) : (
            <div className="form-hint">پس از ایجاد، می‌توانید از صفحه نقشه نمای فعلی را در این پروفایل ذخیره کنید یا از دکمه «باز کردن در نقشه» برای اعمال آن استفاده کنید.</div>
          )}
        </Form>
      </Modal>

      <Modal
        open={!!copySource}
        title={copySource === 'system' ? 'ذخیره از پروفایل سیستم' : copySource ? `کپی پروفایل «${copySource.name}»` : 'کپی پروفایل'}
        okText="ایجاد نسخه شخصی"
        cancelText="انصراف"
        confirmLoading={saving}
        onOk={() => copyForm.submit()}
        onCancel={() => setCopySource(null)}
        forceRender
      >
        <Form form={copyForm} layout="vertical" requiredMark={false} onFinish={submitCopy} autoComplete="off">
          <div className="form-hint">
            {copySource === 'system'
              ? 'یک نسخه شخصی از پروفایل پیش‌فرض سیستم برای شما ساخته می‌شود که می‌توانید آزادانه ویرایش و در نقشه استفاده کنید.'
              : 'یک نسخه شخصی از این پروفایل در فهرست پروفایل‌های شما ساخته می‌شود؛ پروفایل اصلی تغییری نمی‌کند.'}
          </div>
          <Form.Item name="name" label="نام پروفایل جدید (اختیاری)" rules={[{ max: 200, message: 'نام پروفایل حداکثر ۲۰۰ نویسه است' }]}>
            <Input maxLength={200} placeholder="در صورت خالی بودن، نام پیش‌فرض انتخاب می‌شود" />
          </Form.Item>
          {copySource === 'system' ? (
            <Form.Item name="makeDefault" valuePropName="checked" label="به‌عنوان پروفایل پیش‌فرض من">
              <Switch checkedChildren="بله" unCheckedChildren="خیر" />
            </Form.Item>
          ) : null}
        </Form>
      </Modal>
    </div>
  );
}
