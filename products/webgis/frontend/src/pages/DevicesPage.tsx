import { useMemo, useState } from 'react';
import { Alert, Button, Card, Form, Input, Modal, Popconfirm, Space, Table, Tag, Tooltip, message } from 'antd';
import type { TableProps } from 'antd';
import { CopyOutlined, DeleteOutlined, EditOutlined, KeyOutlined, PlusOutlined, SearchOutlined } from '@ant-design/icons';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api';
import type { Device, DeviceWithToken } from '../types';
import { apiErrorMessage, formatJalali, showApiError } from '../utils';

type Editor = { device: Device | null };
type TokenReveal = { deviceName: string; token: string };

function extractToken(result: any): string | undefined {
  const token = result?.credentialToken ?? result?.device?.credentialToken ?? result?.credential_token;
  return typeof token === 'string' && token.length > 0 ? token : undefined;
}

export default function DevicesPage() {
  const queryClient = useQueryClient();
  const devicesQuery = useQuery({ queryKey: ['devices'], queryFn: () => api<{ items: Device[] }>('/api/v1/devices') });
  const [search, setSearch] = useState('');
  const [editor, setEditor] = useState<Editor | null>(null);
  const [tokenReveal, setTokenReveal] = useState<TokenReveal | null>(null);
  const [saving, setSaving] = useState(false);
  const [deletingId, setDeletingId] = useState<string | null>(null);
  const [form] = Form.useForm();

  const devices = useMemo(() => {
    const list = [...(devicesQuery.data?.items ?? [])];
    list.sort((a, b) => new Date(b.createdAtUtc).getTime() - new Date(a.createdAtUtc).getTime());
    const term = search.trim().toLowerCase();
    if (!term) return list;
    return list.filter((d) => [d.name, d.username, d.hardwareId].some((v) => (v ?? '').toLowerCase().includes(term)));
  }, [devicesQuery.data, search]);

  const editing = editor?.device ?? null;
  const isEdit = !!editing;

  const openEditor = (device: Device | null) => {
    form.resetFields();
    form.setFieldsValue(device
      ? { name: device.name, username: device.username, hardwareId: device.hardwareId, credentialToken: '', password: '' }
      : { name: '', username: '', hardwareId: '', credentialToken: '', password: '' });
    setEditor({ device });
  };

  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['devices'] });

  const submit = async (values: { name: string; username: string; hardwareId: string; password?: string; credentialToken?: string }) => {
    const base = { name: values.name.trim(), username: values.username.trim(), hardwareId: values.hardwareId.trim() };
    const newToken = values.credentialToken?.trim() || undefined;
    setSaving(true);
    try {
      if (editing) {
        const body: Record<string, unknown> = { ...base };
        if (newToken) body.credentialToken = newToken;
        const result = await api<DeviceWithToken>(`/api/v1/devices/${editing.id}`, { method: 'PUT', body });
        const issued = extractToken(result) ?? newToken;
        setEditor(null);
        if (newToken) {
          message.success('اطلاعات دستگاه ویرایش شد');
          if (issued) setTokenReveal({ deviceName: base.name, token: issued });
        } else {
          message.success('اطلاعات دستگاه ویرایش شد');
        }
      } else {
        const body: Record<string, unknown> = { ...base };
        if (values.password) body.password = values.password;
        const result = await api<DeviceWithToken>('/api/v1/devices', { method: 'POST', body });
        setEditor(null);
        message.success('دستگاه جدید ثبت شد');
        const issued = extractToken(result);
        if (issued) setTokenReveal({ deviceName: result?.device?.name ?? base.name, token: issued });
        else message.warning('دستگاه ثبت شد اما توکن اعتبارنامه در پاسخ سرور بازگردانده نشد؛ برای دریافت توکن، اعتبارنامه دستگاه را بازنشانی کنید.');
      }
      await invalidate();
    } catch (error) {
      showApiError(error);
    } finally {
      setSaving(false);
    }
  };

  const remove = async (device: Device) => {
    setDeletingId(device.id);
    try {
      await api(`/api/v1/devices/${device.id}`, { method: 'DELETE' });
      message.success(`دستگاه «${device.name}» حذف شد`);
      await invalidate();
    } catch (error) {
      showApiError(error);
    } finally {
      setDeletingId(null);
    }
  };

  const copyToken = async () => {
    if (!tokenReveal) return;
    try {
      await navigator.clipboard.writeText(tokenReveal.token);
      message.success('توکن در حافظه موقت کپی شد');
    } catch {
      message.warning('کپی خودکار ممکن نشد؛ متن توکن را انتخاب و دستی کپی کنید.');
    }
  };

  const columns: TableProps<Device>['columns'] = [
    { title: 'نام دستگاه', dataIndex: 'name', key: 'name', render: (v: string) => <strong>{v}</strong> },
    { title: 'نام کاربری', dataIndex: 'username', key: 'username', render: (v: string) => <span dir="ltr" className="mono">{v}</span> },
    { title: 'شناسه سخت‌افزار', dataIndex: 'hardwareId', key: 'hardwareId', render: (v: string) => <span dir="ltr" className="mono">{v}</span> },
    { title: 'تاریخ ایجاد', dataIndex: 'createdAtUtc', key: 'createdAtUtc', width: 180, render: (v: string) => formatJalali(v, false) },
    { title: 'آخرین ویرایش', dataIndex: 'updatedAtUtc', key: 'updatedAtUtc', width: 180, render: (v: string) => formatJalali(v, false) },
    {
      title: 'عملیات', key: 'actions', width: 190,
      render: (_, row) => (
        <Space size={4}>
          <Button size="small" icon={<EditOutlined />} onClick={() => openEditor(row)}>ویرایش</Button>
          <Popconfirm
            title="حذف دستگاه سیار"
            description={<span>دستگاه «<strong>{row.name}</strong>» حذف شود؟ پس از حذف، این دستگاه دیگر امکان اتصال و ارسال داده نخواهد داشت.</span>}
            okText="حذف دستگاه" cancelText="انصراف" okButtonProps={{ danger: true, loading: deletingId === row.id }}
            onConfirm={() => remove(row)}
          >
            <Button size="small" danger icon={<DeleteOutlined />}>حذف</Button>
          </Popconfirm>
        </Space>
      ),
    },
  ];

  return (
    <div>
      <div className="page-head">
        <div>
          <h1 className="page-title">دستگاه‌های سیار</h1>
          <p className="page-sub">دستگاه‌های سیار متصل به WebGIS را ثبت، ویرایش و مدیریت کنید. توکن اعتبارنامه فقط در لحظه ایجاد یا بازنشانی یک‌بار نمایش داده می‌شود و در سامانه ذخیره نمی‌گردد؛ آن را در جای امن نگهداری کنید.</p>
        </div>
        <div className="page-actions">
          <Button type="primary" icon={<PlusOutlined />} onClick={() => openEditor(null)}>افزودن دستگاه</Button>
        </div>
      </div>

      <Card className="page-card">
        <div className="toolbar">
          <Input
            className="search-wide" allowClear prefix={<SearchOutlined />} placeholder="جست‌وجوی نام، نام کاربری یا شناسه سخت‌افزار"
            value={search} onChange={(e) => setSearch(e.target.value)} aria-label="جست‌وجوی دستگاه"
          />
          <span className="soft-text">مرتب‌سازی: جدیدترین دستگاه‌ها در ابتدا · {devices.length} دستگاه</span>
        </div>
        {devicesQuery.isError ? (
          <Alert type="error" showIcon title="دریافت فهرست دستگاه‌ها ناموفق بود" description={apiErrorMessage(devicesQuery.error)}
            action={<Button size="small" onClick={() => { void devicesQuery.refetch(); }}>تلاش دوباره</Button>} style={{ marginBottom: 12 }} />
        ) : null}
        <Table<Device>
          rowKey="id"
          loading={devicesQuery.isLoading}
          dataSource={devices}
          columns={columns}
          scroll={{ x: 920 }}
          locale={{ emptyText: search ? 'دستگاهی با این مشخصات یافت نشد' : 'هنوز دستگاهی ثبت نشده است' }}
          pagination={{ pageSize: 10, hideOnSinglePage: true, showTotal: (total) => `${total} دستگاه` }}
        />
      </Card>

      <Modal
        open={!!editor}
        title={isEdit ? `ویرایش دستگاه «${editing?.name ?? ''}»` : 'افزودن دستگاه سیار'}
        okText={isEdit ? 'ذخیره تغییرات' : 'ثبت دستگاه'}
        cancelText="انصراف"
        confirmLoading={saving}
        onOk={() => form.submit()}
        onCancel={() => setEditor(null)}
        width={580}
        forceRender
      >
        <Form form={form} layout="vertical" requiredMark={false} onFinish={submit} autoComplete="off">
          <Form.Item name="name" label="نام دستگاه" rules={[{ required: true, whitespace: true, message: 'نام دستگاه را وارد کنید' }, { max: 200, message: 'نام دستگاه حداکثر ۲۰۰ نویسه است' }]}>
            <Input maxLength={200} placeholder="مثلاً تبلت نقشه‌بردار اکیپ ۱" />
          </Form.Item>
          <div className="two-col">
            <Form.Item name="username" label="نام کاربری دستگاه" rules={[{ required: true, whitespace: true, message: 'نام کاربری دستگاه را وارد کنید' }, { max: 100, message: 'نام کاربری حداکثر ۱۰۰ نویسه است' }]}>
              <Input dir="ltr" maxLength={100} autoComplete="off" placeholder="device-user" />
            </Form.Item>
            <Form.Item name="hardwareId" label="شناسه سخت‌افزار" rules={[{ required: true, whitespace: true, message: 'شناسه سخت‌افزار را وارد کنید' }, { max: 200, message: 'شناسه سخت‌افزار حداکثر ۲۰۰ نویسه است' }]}>
              <Input dir="ltr" maxLength={200} autoComplete="off" placeholder="IMEI / Serial" />
            </Form.Item>
          </div>
          {isEdit ? (
            <>
              <div className="form-hint">برای حفظ توکن فعلی، کادر زیر را خالی بگذارید. با وارد کردن توکن جدید، اعتبارنامه دستگاه بازنشانی (Rotate) می‌شود و توکن قبلی از اعتبار می‌افتد.</div>
              <Form.Item name="credentialToken" label="توکن اعتبارنامه جدید (اختیاری)">
                <Input.Password dir="ltr" autoComplete="new-password" placeholder="خالی = بدون تغییر" aria-label="توکن اعتبارنامه جدید" />
              </Form.Item>
            </>
          ) : (
            <>
              <Form.Item name="password" label="رمز عبور دستگاه (اختیاری)">
                <Input.Password dir="ltr" autoComplete="new-password" placeholder="در صورت نیاز، رمز عبور دستگاه" aria-label="رمز عبور دستگاه" />
              </Form.Item>
              <div className="form-hint">پس از ثبت دستگاه، توکن اعتبارنامه یک‌بار در پنجره‌ای جداگانه نمایش داده می‌شود؛ آن را پیش از بستن پنجره در جای امن ذخیره کنید.</div>
            </>
          )}
        </Form>
      </Modal>

      <Modal
        open={!!tokenReveal}
        title={<span><KeyOutlined /> توکن اعتبارنامه دستگاه «{tokenReveal?.deviceName}»</span>}
        onCancel={() => setTokenReveal(null)}
        maskClosable={false}
        keyboard={false}
        width={580}
        footer={<Button type="primary" onClick={() => setTokenReveal(null)}>متوجه شدم، بستن</Button>}
      >
        <Alert
          type="warning" showIcon style={{ marginBottom: 14 }}
          title="این توکن فقط یک‌بار نمایش داده می‌شود"
          description="توکن را همین حالا در جای امن ذخیره کنید. پس از بستن این پنجره دیگر قابل مشاهده نیست و در صورت گم شدن باید توکن جدید بسازید."
        />
        <Input.TextArea
          className="token-box" readOnly value={tokenReveal?.token ?? ''} dir="ltr" autoSize={{ minRows: 2, maxRows: 5 }}
          aria-label="توکن اعتبارنامه دستگاه" spellCheck={false}
        />
        <div style={{ marginTop: 12 }}>
          <Button icon={<CopyOutlined />} onClick={() => { void copyToken(); }}>کپی توکن</Button>
          <Tag color="red" style={{ marginInlineStart: 10 }}>فقط یک‌بار نمایش</Tag>
        </div>
      </Modal>

      <Tooltip title="توکن‌های اعتبارنامه در پایگاه داده به‌صورت درهم‌ساخته نگهداری می‌شوند و بازیابی نمی‌شوند.">
        <div className="soft-text" style={{ marginTop: 12, paddingInlineStart: 4 }}>نکته امنیتی: توکن‌های اعتبارنامه پس از ایجاد قابل بازیابی نیستند و در گزارش‌ها یا وقایع نگاری ثبت نمی‌شوند.</div>
      </Tooltip>
    </div>
  );
}
