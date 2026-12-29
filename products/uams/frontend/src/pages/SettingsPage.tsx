import { useEffect, useState } from 'react';
import {
  Alert, Button, Card, Col, Form, Input, InputNumber, Modal, Popconfirm, Row, Select, Space, Switch, Table, Tag, message,
} from 'antd';
import { DeleteOutlined, PlusOutlined, ReloadOutlined, SaveOutlined } from '@ant-design/icons';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api';
import type { Me } from '../types';
import { showApiError } from '../utils';

const featureLabels: Record<string, string> = {
  enableOrganizationalAccounts: 'استفاده از حساب‌های سازمانی (نیازمند اتصال به سرویس حساب سازمانی)',
  enableEditorWorkspace: 'ماژول GIS: ایجاد نسخه/فضای کاری GIS هنگام ایجاد کاربر ویرایشگر در زیرسامانه نیازمند ویرایشگر',
  enableActivityStructureTransfer: 'انتقال ساختار فعالیت‌ها (ورود و خروجی)',
  enableUserActivityLogging: 'ثبت جزئیات فعالیت کاربران',
  showErrorReports: 'نمایش گزارش خطاهای سامانه',
  useGenericLoginErrors: 'نمایش پیام عمومی برای خطاهای مرحله اول ورود',
};

export default function SettingsPage() {
  const queryClient = useQueryClient();
  const [form] = Form.useForm();
  const [saving, setSaving] = useState(false);
  const [ranges, setRanges] = useState<any[]>([]);
  const [rangeOpen, setRangeOpen] = useState(false);
  const [startIp, setStartIp] = useState(''); const [endIp, setEndIp] = useState('');
  const [rangeBusy, setRangeBusy] = useState(false);
  const meQuery = useQuery({ queryKey: ['me'], queryFn: () => api<Me>('/api/v1/me') });
  const isSuper = !!meQuery.data?.isSuperAdmin;
  const query = useQuery({ queryKey: ['settings'], queryFn: () => api<{ settings: any; allowedIpRanges: any[] }>('/api/v1/settings'), enabled: isSuper });

  useEffect(() => {
    if (!query.data) return;
    form.setFieldsValue(query.data.settings);
    setRanges(query.data.allowedIpRanges ?? []);
  }, [query.data, form]);

  if (!meQuery.isLoading && !isSuper) {
    return <Card className="page-card"><Alert type="error" showIcon message="خطا در دسترسی" description="مشاهده و تغییر محتوای تنظیمات در اختیار مدیر ارشد است." /></Card>;
  }

  const save = async (values: any) => {
    setSaving(true);
    try {
      const result = await api<any>('/api/v1/settings', { method: 'PUT', body: { ...values, adminMobile: values.adminMobile || null } });
      message.success(result.message || 'تنظیمات ثبت شد');
      await Promise.all([queryClient.invalidateQueries({ queryKey: ['settings'] }), queryClient.invalidateQueries({ queryKey: ['meta'] }), queryClient.invalidateQueries({ queryKey: ['me'] }), queryClient.invalidateQueries({ queryKey: ['menu'] })]);
    } catch (error) { showApiError(error); } finally { setSaving(false); }
  };
  const addRange = async () => {
    if (!startIp.trim() || !endIp.trim()) { message.warning('ابتدا و انتهای بازه را وارد کنید'); return; }
    setRangeBusy(true);
    try {
      await api('/api/v1/settings/ip-ranges', { method: 'POST', body: { startIp: startIp.trim(), endIp: endIp.trim() } });
      message.success('بازه مجاز ورود ثبت شد'); setRangeOpen(false); setStartIp(''); setEndIp('');
      await query.refetch();
    } catch (error) { showApiError(error); } finally { setRangeBusy(false); }
  };
  const removeRange = async (id: string) => {
    try { await api(`/api/v1/settings/ip-ranges/${id}`, { method: 'DELETE' }); message.success('بازه مجاز حذف شد'); await query.refetch(); await queryClient.invalidateQueries({ queryKey: ['settings'] }); }
    catch (error) { showApiError(error); }
  };
  const refreshAccess = async () => {
    try { const r = await api<any>('/api/v1/access/refresh', { method: 'POST', body: {} }); message.success(`${r.message} (${r.refreshed} ترکیب کاربر و زیرسامانه)`); }
    catch (error) { showApiError(error); }
  };

  return (
    <div>
      <div className="page-head">
        <div><h1 className="page-title">تنظیمات سازمان و سیاست‌های امنیتی</h1><p className="page-sub">این تنظیمات فقط در اختیار مدیر ارشد است. تغییرات و سیاست‌های ذخیره‌شده در گزارش تغییرات قابل پیگیری‌اند و پس از ذخیره موفق پیام «تنظیمات ثبت شد» نمایش داده می‌شود.</p></div>
        <div className="page-actions">
          <Button icon={<ReloadOutlined />} onClick={() => { void refreshAccess(); }}>به‌روزرسانی دسترسی کاربران</Button>
          <Button type="primary" icon={<SaveOutlined />} loading={saving} onClick={() => form.submit()}>ذخیره تنظیمات</Button>
        </div>
      </div>
      <Form form={form} layout="vertical" onFinish={save} disabled={query.isLoading}>
        <Card className="page-card" loading={query.isLoading}>
          <h3 className="settings-section-title">هویت سازمان و مدیر ارشد</h3>
          <Row gutter={16}>
            <Col xs={24} md={10}><Form.Item name="organizationName" label="نام سازمان" rules={[{ required: true, message: 'نام سازمان اجباری است' }]}><Input maxLength={200} /></Form.Item></Col>
            <Col xs={24} md={7}><Form.Item name="adminMobile" label="شماره همراه مدیر ارشد" extra="برای ورود دومرحله‌ای مدیر ارشد و هشدارهای پیامکی حجم سوابق استفاده می‌شود."><Input dir="ltr" placeholder="09xxxxxxxxx" /></Form.Item></Col>
            <Col xs={24} md={7}><Form.Item label="سیاست عمومی"><Button onClick={() => { void refreshAccess(); }}>به‌روزرسانی دسترسی کاربران</Button></Form.Item></Col>
          </Row>
          <Form.Item name="versionNotes" label="توضیحات نسخه (با کلیک روی شماره نسخه در نوار بالا نمایش داده می‌شود)"><Input.TextArea rows={2} maxLength={2000} /></Form.Item>
        </Card>

        <Card className="page-card" title="سیاست‌های ورود، نشست و امنیت">
          <Row gutter={16}>
            <Col xs={24} sm={12} lg={6}><Form.Item name="sessionValidityHours" label="اعتبار نشست (ساعت)" rules={[{ required: true }]} extra="بازه مجاز: ۱ تا ۱۶۸"><InputNumber min={1} max={168} style={{ width: '100%' }} /></Form.Item></Col>
            <Col xs={24} sm={12} lg={6}><Form.Item name="tokenValidityMinutes" label="اعتبار توکن JWT (دقیقه)" rules={[{ required: true }]} extra="بازه مجاز: ۱ تا ۱۴۴۰؛ توکن هرگز از نشست بیشتر اعتبار ندارد"><InputNumber min={1} max={1440} style={{ width: '100%' }} /></Form.Item></Col>
            <Col xs={24} sm={12} lg={6}><Form.Item name="idleTimeoutMinutes" label="مهلت بی‌فعالیتی (دقیقه)" rules={[{ required: true }]} extra="بازه مجاز: ۱ تا ۱۴۴۰؛ پیش‌فرض ۳۰"><InputNumber min={1} max={1440} style={{ width: '100%' }} /></Form.Item></Col>
            <Col xs={24} sm={12} lg={6}><Form.Item name="otpValidityMinutes" label="اعتبار کد پیامکی (دقیقه)" rules={[{ required: true }]} extra="بازه مجاز: ۲ تا ۵"><InputNumber min={2} max={5} style={{ width: '100%' }} /></Form.Item></Col>
            <Col xs={24} sm={12} lg={6}><Form.Item name="captchaThreshold" label="آستانه نمایش کد تصویری" rules={[{ required: true }]} extra="۱ تا ۱۰؛ مقدار ۱ یعنی نمایش همیشگی"><InputNumber min={1} max={10} style={{ width: '100%' }} /></Form.Item></Col>
            <Col xs={24} sm={12} lg={6}><Form.Item name="lockoutThreshold" label="آستانه قفل حساب و محدودیت مبدأ" rules={[{ required: true }]} extra="بازه مجاز: ۵ تا ۱۵ تلاش ناموفق"><InputNumber min={5} max={15} style={{ width: '100%' }} /></Form.Item></Col>
            <Col xs={24} sm={12} lg={6}><Form.Item name="originWaitMinutes" label="انتظار ورود مجدد از مبدأ محدودشده (دقیقه)" rules={[{ required: true }]} extra="بازه مجاز: ۵ تا ۶۰ دقیقه"><InputNumber min={5} max={60} style={{ width: '100%' }} /></Form.Item></Col>
            <Col xs={24} sm={12} lg={6}><Form.Item name="requireComplexPassword" valuePropName="checked" label="الزام رمز پیچیده"><Switch checkedChildren="الزامی" unCheckedChildren="ساده" /></Form.Item></Col>
            <Col xs={24} sm={12} lg={6}><Form.Item name="requireTwoFactor" valuePropName="checked" label="الزام ورود دومرحله‌ای پیامکی"><Switch checkedChildren="فعال" unCheckedChildren="غیرفعال" /></Form.Item></Col>
            <Col xs={24} sm={12} lg={6}><Form.Item name="manualAccessUpdate" valuePropName="checked" label="به‌روزرسانی دستی دسترسی‌ها"><Switch checkedChildren="دستی" unCheckedChildren="خودکار" /></Form.Item></Col>
            <Col xs={24} sm={12} lg={6}><Form.Item name="useGenericLoginErrors" valuePropName="checked" label="پیام عمومی خطاهای مرحله اول ورود"><Switch checkedChildren="عمومی" unCheckedChildren="دقیق" /></Form.Item></Col>
          </Row>
          <div className="form-hint">رمز عبور داخلی حداقل ۸ نویسه است، نباید حروف فارسی یا خالی داشته باشد و در حالت پیچیده باید حروف بزرگ و کوچک انگلیسی، رقم و نشانه ویژه داشته باشد. منع و ابطال دسترسی از نظر امنیتی بلافاصله اعمال می‌شود؛ حالت دستی فقط اعطای دسترسی‌های جدید را تا به‌روزرسانی دستی یا روزانه به تأخیر می‌اندازد.</div>
          <Row gutter={16}>
            <Col xs={24} md={8}><Form.Item name="smsSenderNumber" label="شماره فرستنده پیامک" rules={[{ required: true, message: 'شماره فرستنده اجباری است' }]}><Input dir="ltr" /></Form.Item></Col>
            <Col xs={24} md={8}><Form.Item name="loginSmsTemplate" label="متن پیامک کد ورود" rules={[{ required: true, message: 'متن پیامک ورود اجباری است' }]} extra="متغیرها: {code} و {minutes}"><Input.TextArea rows={2} /></Form.Item></Col>
            <Col xs={24} md={8}><Form.Item name="alertSmsTemplate" label="متن پیامک هشدار نظارتی" rules={[{ required: true, message: 'متن پیامک هشدار اجباری است' }]} extra="متغیر: {count}"><Input.TextArea rows={2} /></Form.Item></Col>
          </Row>
          <div className="notice-box">پیامک‌های کد ورود و هشدار حجم سوابق در صف پایدار ثبت می‌شوند و در صورت پیکربندی درگاه پیامک (Sms:ProviderUrl) به‌صورت خودکار ارسال می‌شوند.</div>
        </Card>

        <Card className="page-card" title="امکانات وابسته به نیاز سازمان">
          <Row gutter={16}>
            {Object.keys(featureLabels).map((key) => (
              <Col xs={24} md={12} key={key}><Form.Item name={key} valuePropName="checked" label={featureLabels[key]}><Switch checkedChildren="فعال" unCheckedChildren="غیرفعال" /></Form.Item></Col>
            ))}
          </Row>
        </Card>
      </Form>

      <Card className="page-card section-gap" title="محدودیت محل ورود (بازه‌های مجاز نشانی شبکه)"
        extra={<Button type="primary" icon={<PlusOutlined />} onClick={() => setRangeOpen(true)}>افزودن بازه</Button>}>
        <p className="soft-text">اگر هیچ بازه‌ای تعریف نشده باشد محدودیتی از این بابت وجود ندارد. در غیر این صورت ورود فقط از بازه‌های مجاز ممکن است؛ ورود محلی از محل میزبانی سامانه استثناست.</p>
        <Table size="small" rowKey="id" dataSource={ranges} pagination={false} locale={{ emptyText: 'هیچ بازه مجازی تعریف نشده است' }}
          columns={[
            { title: 'ابتدا', dataIndex: 'startIp', render: (v: string) => <span dir="ltr"><Tag color="blue">{v}</Tag></span> },
            { title: 'انتها', dataIndex: 'endIp', render: (v: string) => <span dir="ltr"><Tag color="geekblue">{v}</Tag></span> },
            { title: 'عملیات', key: 'actions', width: 100, render: (_: any, r: any) => (
              <Popconfirm title="حذف بازه مجاز" description="ورود از این بازه دیگر مجاز نخواهد بود. ادامه می‌دهید؟" okText="حذف" cancelText="انصراف" okButtonProps={{ danger: true }} onConfirm={() => removeRange(r.id)}>
                <Button size="small" danger icon={<DeleteOutlined />}>حذف</Button>
              </Popconfirm>
            ) },
          ]} />
      </Card>

      <Modal open={rangeOpen} onCancel={() => setRangeOpen(false)} title="افزودن بازه مجاز ورود" onOk={() => { void addRange(); }} confirmLoading={rangeBusy} okText="افزودن بازه" cancelText="انصراف" destroyOnHidden>
        <Form layout="vertical">
          <Form.Item label="نشانی شروع بازه" required><Input dir="ltr" value={startIp} onChange={(e) => setStartIp(e.target.value)} placeholder="مثلاً 192.168.10.1" /></Form.Item>
          <Form.Item label="نشانی پایان بازه" required><Input dir="ltr" value={endIp} onChange={(e) => setEndIp(e.target.value)} placeholder="مثلاً 192.168.10.254" /></Form.Item>
        </Form>
        <div className="form-hint">ابتدا و انتهای بازه باید نشانی شبکه معتبر و از یک خانواده باشند و شروع بازه نباید از پایان آن بزرگ‌تر باشد.</div>
      </Modal>
    </div>
  );
}
