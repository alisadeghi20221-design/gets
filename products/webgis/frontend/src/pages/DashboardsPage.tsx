import { useMemo, useState } from 'react';
import { Alert, Button, Card, Empty, Input, Modal, Space, Spin, Tag, message } from 'antd';
import { AppstoreOutlined, CalendarOutlined, ExportOutlined, EyeOutlined, ReloadOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { toGregorian, toJalaali } from 'jalaali-js';
import { api } from '../api';
import type { DashboardCategory, DashboardItem, DisplayLink } from '../types';
import { apiErrorMessage, faNum, formatDateTime, showApiError } from '../utils';

function parseJalali(value: string): [number, number, number] | null {
  const normalized = value.trim().replace(/[۰-۹]/g, (d) => String('۰۱۲۳۴۵۶۷۸۹'.indexOf(d))).replace(/-/g, '/');
  const match = /^(\d{4})\/(\d{1,2})\/(\d{1,2})$/.exec(normalized);
  if (!match) return null;
  const jy = Number(match[1]), jm = Number(match[2]), jd = Number(match[3]);
  if (jm < 1 || jm > 12 || jd < 1 || jd > 31 || jy < 1200 || jy > 1700) return null;
  const g = toGregorian(jy, jm, jd);
  const back = toJalaali(g.gy, g.gm, g.gd);
  if (back.jy !== jy || back.jm !== jm || back.jd !== jd) return null;
  return [g.gy, g.gm, g.gd];
}
function isoDate(parts: [number, number, number] | null): string | undefined {
  return parts ? `${parts[0]}-${String(parts[1]).padStart(2, '0')}-${String(parts[2]).padStart(2, '0')}` : undefined;
}

export default function DashboardsPage() {
  const { t, i18n } = useTranslation();
  const language = i18n.language === 'en' ? 'en' : 'fa';
  const query = useQuery({ queryKey: ['dashboards'], queryFn: () => api<{ categories: DashboardCategory[] }>('/api/v1/dashboards') });
  const today = useMemo(() => { const now = new Date(); return toJalaali(now.getFullYear(), now.getMonth() + 1, now.getDate()); }, []);
  const [dateFrom, setDateFrom] = useState(`${today.jy}/${String(today.jm).padStart(2, '0')}/01`);
  const [dateTo, setDateTo] = useState(`${today.jy}/${String(today.jm).padStart(2, '0')}/${String(today.jd).padStart(2, '0')}`);
  const [dateError, setDateError] = useState<string | null>(null);
  const [opening, setOpening] = useState<string | null>(null);
  const [preview, setPreview] = useState<{ item: DashboardItem; url: string; expiresAtUtc: string; filterText: string } | null>(null);
  const categories = query.data?.categories ?? [];
  const withItems = categories.filter((category) => (category.dashboards ?? []).length > 0);

  const show = async (item: DashboardItem) => {
    setDateError(null);
    const fromParts = dateFrom.trim() ? parseJalali(dateFrom) : null;
    const toParts = dateTo.trim() ? parseJalali(dateTo) : null;
    if (dateFrom.trim() && !fromParts) { setDateError(language === 'en' ? 'Invalid Jalali start date. Use YYYY/MM/DD.' : 'تاریخ شروع شمسی نامعتبر است؛ قالب YYYY/MM/DD وارد کنید.'); return; }
    if (dateTo.trim() && !toParts) { setDateError(language === 'en' ? 'Invalid Jalali end date. Use YYYY/MM/DD.' : 'تاریخ پایان شمسی نامعتبر است؛ قالب YYYY/MM/DD وارد کنید.'); return; }
    if (fromParts && toParts && new Date(isoDate(fromParts)!).getTime() > new Date(isoDate(toParts)!).getTime()) { setDateError(language === 'en' ? 'Start date must be before end date.' : 'تاریخ شروع باید پیش از تاریخ پایان باشد.'); return; }
    setOpening(item.key);
    try {
      const link = await api<DisplayLink>(`/api/v1/dashboards/${encodeURIComponent(item.key)}/display-link`, { method: 'POST', body: { dateFrom: isoDate(fromParts) ?? null, dateTo: isoDate(toParts) ?? null } });
      if (!link?.url) { message.error(language === 'en' ? 'The server did not return a display URL.' : 'نشانی نمایش داشبورد از سوی سرور بازگردانده نشد'); return; }
      setPreview({ item, url: link.url, expiresAtUtc: link.expiresAtUtc, filterText: fromParts || toParts ? `${dateFrom} → ${dateTo}` : '' });
      message.success(t('dashboards.filterson'));
    } catch (error) { showApiError(error); } finally { setOpening(null); }
  };

  return (
    <div className="page-wrap dashboards-page">
      <header className="page-head">
        <div>
          <span className="eyebrow">Metabase · {t('nav.dashboards')}</span>
          <h1 className="page-title">{t('dashboards.title')}</h1>
          <p className="page-sub">{t('dashboards.subtitle')}</p>
        </div>
      </header>

      <Card className="page-card dash-date-card" styles={{ body: { padding: 16 } }}>
        <div className="dash-date-row">
          <span className="dash-date-title"><CalendarOutlined /> {t('dashboards.dateFrom')} / {t('dashboards.dateTo')} <Tag color="cyan">{language === 'en' ? 'Jalali' : 'شمسی'}</Tag></span>
          <label>{t('dashboards.dateFrom')}<Input value={dateFrom} onChange={(e) => setDateFrom(e.target.value)} placeholder="1405/10/01" dir="ltr" aria-label={t('dashboards.dateFrom')} /></label>
          <label>{t('dashboards.dateTo')}<Input value={dateTo} onChange={(e) => setDateTo(e.target.value)} placeholder="1405/10/10" dir="ltr" aria-label={t('dashboards.dateTo')} /></label>
          <Button onClick={() => { setDateFrom(''); setDateTo(''); setDateError(null); }}>{t('dashboards.clearFilter')}</Button>
        </div>
        {dateError ? <Alert type="error" showIcon title={dateError} className="dash-date-error" /> : null}
      </Card>

      {query.isError ? <Alert type="error" showIcon title={apiErrorMessage(query.error)} action={<Button size="small" onClick={() => { void query.refetch(); }}>{t('common.retry')}</Button>} /> : query.isLoading ? (
        <div className="center-pad"><Spin size="large" tip={t('common.loading')}><div style={{ height: 60, width: 180 }} /></Spin></div>
      ) : withItems.length === 0 ? <Card className="page-card"><Empty description={t('dashboards.empty')} /></Card> : withItems.map((category) => (
        <section key={category.id || category.key} className="dash-category" aria-label={category.title}>
          <h2 className="dash-category-title"><AppstoreOutlined /> {category.title}</h2>
          <div className="dash-grid">
            {(category.dashboards ?? []).map((item) => (
              <Card key={item.key} className="page-card dash-card" styles={{ body: { padding: 20 } }}>
                <div className="dash-card-head"><h3>{item.title}</h3>{item.refreshSeconds ? <Tag icon={<ReloadOutlined />} color="cyan">{language === 'en' ? `every ${item.refreshSeconds}s` : `هر ${faNum(item.refreshSeconds)} ثانیه`}</Tag> : null}</div>
                {item.description ? <p className="dash-card-desc">{item.description}</p> : null}
                <div className="dash-card-tags">{item.showManualDateFilter ? <Tag icon={<CalendarOutlined />} color="blue">{language === 'en' ? 'Manual date filter' : 'فیلتر تاریخ دستی'}</Tag> : null}{item.showNativeDateFilter ? <Tag color="geekblue">{language === 'en' ? 'Native date filter' : 'فیلتر تاریخ بومی'}</Tag> : null}</div>
                <div className="dash-card-foot"><Button type="primary" icon={<EyeOutlined />} loading={opening === item.key} onClick={() => { void show(item); }}>{t('dashboards.preview')}</Button></div>
              </Card>
            ))}
          </div>
        </section>
      ))}

      <Modal open={!!preview} onCancel={() => setPreview(null)} width={1120} title={preview ? `${t('dashboards.preview')} · ${preview.item.title}` : ''} footer={preview ? [
        <Button key="close" onClick={() => setPreview(null)}>{t('common.close')}</Button>,
        <a key="new" href={preview.url} target="_blank" rel="noreferrer"><Button icon={<ExportOutlined />}>{t('dashboards.openNew')}</Button></a>,
      ] : null}>
        {preview ? (
          <>
            <div className="dash-preview-meta"><Tag color="cyan">{preview.filterText || t('dashboards.noDate')}</Tag><span>{language === 'en' ? 'Secure link valid until' : 'اعتبار پیوند امن تا'} {formatDateTime(preview.expiresAtUtc, language)}</span></div>
            <iframe className="dash-preview-frame" src={preview.url} title={t('dashboards.iframeTitle')} />
          </>
        ) : null}
      </Modal>
    </div>
  );
}
