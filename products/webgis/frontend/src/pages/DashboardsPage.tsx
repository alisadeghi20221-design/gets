import { useState } from 'react';
import { Alert, Button, Card, Empty, Spin, Tag, message } from 'antd';
import { AppstoreOutlined, ExportOutlined, ReloadOutlined, FieldTimeOutlined, CalendarOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { api } from '../api';
import type { DashboardCategory, DashboardItem, DisplayLink } from '../types';
import { apiErrorMessage, faNum, formatJalali, showApiError } from '../utils';

export default function DashboardsPage() {
  const query = useQuery({ queryKey: ['dashboards'], queryFn: () => api<{ categories: DashboardCategory[] }>('/api/v1/dashboards') });
  const [opening, setOpening] = useState<string | null>(null);
  const [lastLink, setLastLink] = useState<{ title: string; expiresAtUtc: string } | null>(null);
  const categories = query.data?.categories ?? [];
  const withItems = categories.filter((c) => (c.dashboards ?? []).length > 0);

  const show = async (item: DashboardItem) => {
    // Open the tab synchronously inside the click so popup blockers allow it; navigate it once the link arrives.
    const win = window.open('about:blank', '_blank');
    if (!win) {
      message.warning('مرورگر اجازه باز کردن زبانه جدید را نداد؛ لطفاً جلوگیری از پنجره‌های بازشو را برای این سایت غیرفعال کنید و دوباره تلاش کنید.');
      return;
    }
    try { win.opener = null; } catch { /* ignore */ }
    setOpening(item.key);
    try {
      const link = await api<DisplayLink>(`/api/v1/dashboards/${encodeURIComponent(item.key)}/display-link`, { method: 'POST', body: {} });
      if (!link?.url) {
        win.close();
        message.error('نشانی نمایش داشبورد از سوی سرور بازگردانده نشد');
        return;
      }
      win.location.href = link.url;
      message.success('داشبورد در زبانه جدید باز شد');
      setLastLink({ title: item.title, expiresAtUtc: link.expiresAtUtc });
    } catch (error) {
      try { win.close(); } catch { /* ignore */ }
      showApiError(error);
    } finally {
      setOpening(null);
    }
  };

  return (
    <div>
      <div className="page-head">
        <div>
          <h1 className="page-title">داشبوردها</h1>
          <p className="page-sub">داشبوردهای تحلیلی فعال را بر اساس دسته‌بندی مشاهده کنید. با انتخاب «نمایش»، پیوند امن و زمان‌دار داشبورد در یک زبانه جدید باز می‌شود.</p>
        </div>
      </div>

      {lastLink ? (
        <Alert
          className="no-print" type="info" showIcon closable onClose={() => setLastLink(null)} style={{ marginBottom: 14 }}
          title={`پیوند نمایش داشبورد «${lastLink.title}» ایجاد شد`}
          description={lastLink.expiresAtUtc ? `این پیوند تا ${formatJalali(lastLink.expiresAtUtc)} (به وقت تهران) معتبر است.` : undefined}
        />
      ) : null}

      {query.isError ? (
        <Alert type="error" showIcon title="دریافت فهرست داشبوردها ناموفق بود" description={apiErrorMessage(query.error)}
          action={<Button size="small" onClick={() => { void query.refetch(); }}>تلاش دوباره</Button>} />
      ) : query.isLoading ? (
        <div className="center-pad"><Spin size="large" tip="در حال بارگذاری داشبوردها…"><div style={{ height: 60, width: 180 }} /></Spin></div>
      ) : withItems.length === 0 ? (
        <Card className="page-card"><Empty description="داشبورد فعالی برای نمایش وجود ندارد" /></Card>
      ) : (
        withItems.map((category) => (
          <section key={category.id || category.key} className="dash-category" aria-label={category.title}>
            <h2 className="dash-category-title"><AppstoreOutlined /> {category.title}</h2>
            <div className="dash-grid">
              {(category.dashboards ?? []).map((item) => (
                <Card key={item.key} className={`page-card dash-card${item.showBorder === false ? ' dash-card--borderless' : ''}`}>
                  <div className="dash-card-head">
                    <h3>{item.title}</h3>
                    {item.refreshSeconds ? <Tag icon={<ReloadOutlined />} color="cyan">به‌روزرسانی هر {faNum(item.refreshSeconds)} ثانیه</Tag> : null}
                  </div>
                  {item.description ? <p className="dash-card-desc">{item.description}</p> : null}
                  <div className="dash-card-tags">
                    {item.showManualDateFilter ? <Tag icon={<CalendarOutlined />} color="blue">فیلتر تاریخ دستی</Tag> : null}
                    {item.showNativeDateFilter ? <Tag icon={<FieldTimeOutlined />} color="geekblue">فیلتر تاریخ بومی</Tag> : null}
                  </div>
                  <div className="dash-card-foot">
                    <Button type="primary" icon={<ExportOutlined />} loading={opening === item.key} onClick={() => { void show(item); }}>
                      نمایش
                    </Button>
                  </div>
                </Card>
              ))}
            </div>
          </section>
        ))
      )}
    </div>
  );
}
