import { useState } from 'react';
import { Alert, Button, Card, Input, Modal, Select, Space, Table, Tabs, Tag, message } from 'antd';
import { FileProtectOutlined, SearchOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { api, ApiError, buildQuery } from '../api';
import { JalaliDate, JalaliDateInput } from '../components';
import { useLookup } from '../hooks';
import type { Me, MenuResponse, Meta } from '../types';
import { defaultReportRange, showApiError } from '../utils';

interface DateRange { startDate: string; endDate: string; }

function DateRangeBar({ draft, setDraft, onShow, loading }: { draft: DateRange; setDraft: (r: DateRange) => void; onShow: () => void; loading?: boolean }) {
  return (
    <div className="report-datebar">
      <Space wrap size={12} align="end">
        <div><div className="soft-text" style={{ marginBottom: 4 }}>از تاریخ (شمسی)</div><JalaliDateInput allowClear={false} value={draft.startDate} onChange={(v) => setDraft({ ...draft, startDate: v ?? draft.startDate })} /></div>
        <div><div className="soft-text" style={{ marginBottom: 4 }}>تا تاریخ (شمسی)</div><JalaliDateInput allowClear={false} value={draft.endDate} onChange={(v) => setDraft({ ...draft, endDate: v ?? draft.endDate })} /></div>
        <Button type="primary" icon={<SearchOutlined />} loading={loading} onClick={onShow}>نمایش گزارش</Button>
        <span className="soft-text">بازه پیش‌فرض هفت روز اخیر تا امروز است؛ حداکثر بازه هر گزارش ده روز است و همه تاریخ‌ها به وقت سازمان (Asia/Tehran) محاسبه می‌شوند.</span>
      </Space>
    </div>
  );
}

function useReportState() {
  const [submitted, setSubmitted] = useState(false);
  const [draft, setDraft] = useState<DateRange>(defaultReportRange());
  const [applied, setApplied] = useState<DateRange>(defaultReportRange());
  const [runId, setRunId] = useState(0);
  const [page, setPage] = useState(1); const [pageSize, setPageSize] = useState(20);
  const [sortBy, setSortBy] = useState('occurredAt'); const [sortDir, setSortDir] = useState('desc');
  const show = () => { setApplied(draft); setPage(1); setRunId((n) => n + 1); setSubmitted(true); };
  return { submitted, draft, setDraft, applied, runId, page, setPage, pageSize, setPageSize, sortBy, sortDir, show,
    onTableChange: (p: any, _f: any, s: any) => {
      setPage(p.current ?? 1); setPageSize(p.pageSize ?? 20);
      if (s?.order) { setSortDir(s.order === 'descend' ? 'desc' : 'asc'); }
    } };
}

function IntegrityButton({ ledger }: { ledger: string }) {
  const [busy, setBusy] = useState(false);
  const check = async () => {
    setBusy(true);
    try {
      const result = await api<any>(`/api/v1/reports/integrity/${ledger}`);
      if (result.valid) {
        Modal.success({ title: 'بررسی صحت سوابق', content: <div><p>{result.message}</p><p className="soft-text">{result.checkedCount} سابقه بررسی شد؛ زنجیره صحت و نقطه بازرسی محافظت‌شده معتبر است.</p></div>, okText: 'بستن' });
      } else {
        Modal.error({ title: 'مغایرت در صحت سوابق', content: <div><p>{result.message}</p><p className="soft-text">نخستین سابقه دارای اشکال برای پیگیری: شناسه {result.firstInvalidId ?? 'نامشخص'}</p></div>, okText: 'بستن' });
      }
    } catch (error) { showApiError(error); } finally { setBusy(false); }
  };
  return <Button icon={<FileProtectOutlined />} loading={busy} onClick={() => { void check(); }}>بررسی صحت تاریخچه</Button>;
}

function LoginPanel({ personalOnly }: { personalOnly: boolean }) {
  const st = useReportState();
  const [search, setSearch] = useState(''); const [result, setResult] = useState<string | undefined>(); const [exitType, setExitType] = useState<string | undefined>();
  const params = { ...st.applied, page: st.page, pageSize: st.pageSize, sortBy: st.sortBy === 'occurredAt' ? 'loginAt' : st.sortBy, sortDir: st.sortDir, search, result, exitType, run: st.runId };
  const query = useQuery({ queryKey: ['report-login', params], queryFn: () => api<any>(`/api/v1/reports/login${buildQuery(params)}`), enabled: st.submitted });
  const error = query.error instanceof ApiError ? query.error.message : query.error ? 'خطا در دریافت گزارش' : null;
  const sorter = (field: string) => ({ field, order: st.sortBy === field ? (st.sortDir === 'desc' ? 'descend' as const : 'ascend' as const) : null });
  return (
    <div>
      <DateRangeBar draft={st.draft} setDraft={st.setDraft} onShow={st.show} loading={query.isFetching} />
      <div className="toolbar">
        <Input.Search allowClear placeholder="جست‌وجوی کاربر، زیرسامانه یا نشانی شبکه" style={{ width: 300 }} onSearch={(v) => { setSearch(v.trim()); if (st.submitted) st.setPage(1); }} />
        <Select allowClear placeholder="نتیجه ورود" style={{ minWidth: 150 }} value={result} onChange={(v) => { setResult(v); if (st.submitted) st.setPage(1); }}
          options={[{ value: 'Success', label: 'ورود موفق' }, { value: 'Relogin', label: 'ورود مجدد' }, { value: 'Failed', label: 'تلاش ناموفق' }]} />
        <Select allowClear placeholder="نوع خروج" style={{ minWidth: 140 }} value={exitType} onChange={(v) => { setExitType(v); if (st.submitted) st.setPage(1); }}
          options={[{ value: 'عادی', label: 'عادی' }, { value: 'غیرعادی', label: 'غیرعادی' }, { value: 'اجباری', label: 'اجباری' }]} />
        <span style={{ flex: 1 }} />
        <IntegrityButton ledger="login" />
      </div>
      {!st.submitted ? <div className="notice-box">برای مشاهده گزارش، بازه تاریخ را انتخاب و «نمایش گزارش» را بزنید. تا پیش از آن فهرست نتایج خالی است.</div> : null}
      {error ? <Alert type="error" showIcon message={error} style={{ marginBottom: 12 }} /> : null}
      {st.submitted && query.data?.isPersonalOnly ? <Alert type="info" showIcon message="شما مجوز گزارش‌های پیشرفته را ندارید؛ فقط سوابق ورود و خروج خودتان نمایش داده می‌شود." style={{ marginBottom: 12 }} /> : null}
      <Table rowKey={(r: any) => `${r.id}`} loading={query.isFetching} dataSource={st.submitted ? (query.data?.items ?? []) : []} scroll={{ x: 1450 }} locale={{ emptyText: st.submitted ? 'در این بازه سابقه‌ای یافت نشد' : 'هنوز گزارشی اجرا نشده است' }}
        pagination={st.submitted ? { current: st.page, pageSize: st.pageSize, total: query.data?.total ?? 0, showSizeChanger: true, pageSizeOptions: [10, 20, 50, 100], showTotal: (t: number) => `${t} سابقه` } : false}
        onChange={(p, f, s: any) => { st.onTableChange(p, f, s); if (s?.field) { const map: Record<string, string> = { username: 'username', subsystemTitle: 'subsystem', result: 'result', loginAtUtc: 'loginAt' }; st.sortBy; } }}
        columns={[
          { title: 'نام کاربری', dataIndex: 'username', sorter: true, render: (v: string) => <span dir="ltr" style={{ fontWeight: 650 }}>{v}</span> },
          { title: 'زیرسامانه', dataIndex: 'subsystemTitle', sorter: true },
          { title: 'زمان ورود', dataIndex: 'loginAtUtc', sorter: true, render: (v: string) => <JalaliDate value={v} /> },
          { title: 'زمان خروج', dataIndex: 'logoutAtUtc', render: (v: string) => v ? <JalaliDate value={v} /> : <span className="muted">—</span> },
          { title: 'نتیجه ورود', dataIndex: 'resultText', sorter: true, render: (v: string, r: any) => <Tag color={r.result === 'Failed' ? 'error' : r.result === 'Relogin' ? 'gold' : 'success'}>{v}</Tag> },
          { title: 'علت ناموفق بودن', dataIndex: 'failureReasonText', render: (v: string, r: any) => r.result === 'Failed' && v ? v : <span className="muted">—</span> },
          { title: 'نوع خروج', dataIndex: 'exitType', render: (v: string) => v ? <Tag color={v === 'اجباری' ? 'orange' : v === 'غیرعادی' ? 'red' : 'default'}>{v}</Tag> : <span className="muted">—</span> },
          { title: 'علت خروج', dataIndex: 'exitReasonText', render: (v: string) => v || '—' },
          { title: 'نام رایانه', dataIndex: 'computerName', render: (v: string) => v || 'نامشخص' },
          { title: 'کاربر رایانه', dataIndex: 'computerUser', render: (v: string) => v || 'نامشخص' },
          { title: 'نشانی شبکه', dataIndex: 'ipAddress', render: (v: string) => <span dir="ltr">{v || 'نامشخص'}</span> },
          { title: 'سیستم‌عامل', key: 'os', render: (_: any, r: any) => `${r.osType || 'نامشخص'} ${r.osVersion === 'نامشخص' ? '' : (r.osVersion || '')}` },
        ]} />
    </div>
  );
}

function ActivityPanel() {
  const st = useReportState();
  const [search, setSearch] = useState(''); const [actionType, setActionType] = useState<string | undefined>();
  const params = { ...st.applied, page: st.page, pageSize: st.pageSize, sortBy: st.sortBy, sortDir: st.sortDir, search, actionType, run: st.runId };
  const query = useQuery({ queryKey: ['report-activity', params], queryFn: () => api<any>(`/api/v1/reports/activity${buildQuery(params)}`), enabled: st.submitted });
  const error = query.error instanceof ApiError ? query.error.message : query.error ? 'خطا در دریافت گزارش' : null;
  return (
    <div>
      <DateRangeBar draft={st.draft} setDraft={st.setDraft} onShow={st.show} loading={query.isFetching} />
      <div className="toolbar">
        <Input.Search allowClear placeholder="جست‌وجوی شرح، کاربر یا فرم" style={{ width: 300 }} onSearch={(v) => { setSearch(v.trim()); if (st.submitted) st.setPage(1); }} />
        <Select allowClear placeholder="نوع اقدام" style={{ minWidth: 170 }} value={actionType} onChange={(v) => { setActionType(v); if (st.submitted) st.setPage(1); }}
          options={[{ value: 'FormOpened', label: 'باز شدن فرم' }, { value: 'ButtonClicked', label: 'انتخاب دکمه' }, { value: 'InvalidRequest', label: 'درخواست نامعتبر' }, { value: 'Unauthorized', label: 'عدم دسترسی' }, { value: 'ServerError', label: 'خطای سرور' }]} />
        <span style={{ flex: 1 }} /><IntegrityButton ledger="activity" />
      </div>
      {!st.submitted ? <div className="notice-box">برای مشاهده گزارش فعالیت کاربران، بازه تاریخ را انتخاب و «نمایش گزارش» را بزنید. ثبت این گزارش باید در تنظیمات سازمان فعال باشد.</div> : null}
      {error ? <Alert type="error" showIcon message={error} style={{ marginBottom: 12 }} /> : null}
      <Table rowKey="id" loading={query.isFetching} dataSource={st.submitted ? (query.data?.items ?? []) : []} scroll={{ x: 1450 }} locale={{ emptyText: st.submitted ? 'در این بازه فعالیتی ثبت نشده است' : 'هنوز گزارشی اجرا نشده است' }}
        pagination={st.submitted ? { current: st.page, pageSize: st.pageSize, total: query.data?.total ?? 0, showSizeChanger: true, pageSizeOptions: [10, 20, 50, 100], showTotal: (t: number) => `${t} فعالیت` } : false}
        onChange={(p) => st.onTableChange(p, null, null)}
        columns={[
          { title: 'زمان رویداد (شمسی و میلادی)', dataIndex: 'occurredAtUtc', render: (v: string) => <div><div>{formatJalaliCell(v)}</div><div className="muted" dir="ltr" style={{ fontSize: 11 }}>{new Date(v).toLocaleString('en-GB')}</div></div> },
          { title: 'نوع اقدام', dataIndex: 'actionTypeText', render: (v: string) => <Tag color={v === 'عدم دسترسی' ? 'red' : v === 'درخواست نامعتبر' ? 'orange' : 'blue'}>{v}</Tag> },
          { title: 'فرم', dataIndex: 'form' }, { title: 'گزینه انتخاب‌شده', dataIndex: 'selectedOption', render: (v: string) => <span dir="ltr" style={{ fontSize: 11 }}>{v}</span> },
          { title: 'توضیحات', dataIndex: 'description' }, { title: 'نام کاربر', dataIndex: 'username', render: (v: string) => <span dir="ltr">{v}</span> },
          { title: 'زیرسامانه', dataIndex: 'subsystemTitle' }, { title: 'نام رایانه', dataIndex: 'computerName' }, { title: 'کاربر رایانه', dataIndex: 'computerUser' },
          { title: 'نشانی شبکه', dataIndex: 'ipAddress', render: (v: string) => <span dir="ltr">{v || 'نامشخص'}</span> }, { title: 'سیستم‌عامل', key: 'os', render: (_: any, r: any) => `${r.osType ?? ''} ${r.osVersion ?? ''}` },
        ]} />
    </div>
  );
}

function ChangesPanel() {
  const st = useReportState();
  const [search, setSearch] = useState('');
  const params = { ...st.applied, page: st.page, pageSize: st.pageSize, sortBy: st.sortBy, sortDir: st.sortDir, search, run: st.runId };
  const query = useQuery({ queryKey: ['report-changes', params], queryFn: () => api<any>(`/api/v1/reports/changes${buildQuery(params)}`), enabled: st.submitted });
  const error = query.error instanceof ApiError ? query.error.message : query.error ? 'خطا در دریافت گزارش' : null;
  return (
    <div>
      <DateRangeBar draft={st.draft} setDraft={st.setDraft} onShow={st.show} loading={query.isFetching} />
      <div className="toolbar">
        <Input.Search allowClear placeholder="جست‌وجوی انجام‌دهنده، موضوع یا شرح" style={{ width: 330 }} onSearch={(v) => { setSearch(v.trim()); if (st.submitted) st.setPage(1); }} />
        <span style={{ flex: 1 }} /><IntegrityButton ledger="change" />
      </div>
      {!st.submitted ? <div className="notice-box">برای مشاهده گزارش تغییرات حساب، دسترسی و تنظیمات، بازه تاریخ را انتخاب و «نمایش گزارش» را بزنید.</div> : null}
      {error ? <Alert type="error" showIcon message={error} style={{ marginBottom: 12 }} /> : null}
      <Table rowKey="id" loading={query.isFetching} dataSource={st.submitted ? (query.data?.items ?? []) : []} scroll={{ x: 1100 }} locale={{ emptyText: st.submitted ? 'در این بازه تغییری ثبت نشده است' : 'هنوز گزارشی اجرا نشده است' }}
        pagination={st.submitted ? { current: st.page, pageSize: st.pageSize, total: query.data?.total ?? 0, showSizeChanger: true, pageSizeOptions: [10, 20, 50, 100], showTotal: (t: number) => `${t} تغییر` } : false}
        onChange={(p) => st.onTableChange(p, null, null)}
        columns={[
          { title: 'زمان تغییر', dataIndex: 'occurredAtUtc', render: (v: string) => <JalaliDate value={v} /> },
          { title: 'نوع تغییر', dataIndex: 'changeTypeText', render: (v: string) => <Tag color="blue">{v}</Tag> },
          { title: 'انجام‌دهنده', dataIndex: 'actorUsername', render: (v: string) => <span>{v || 'سامانه'}</span> },
          { title: 'موضوع تغییر', dataIndex: 'subjectTitle', render: (v: string, r: any) => <span>{v} <span className="muted" style={{ fontSize: 11 }}>({subjectTypeLabel(r.subjectType)})</span></span> },
          { title: 'شرح اقدام', dataIndex: 'description' },
        ]} />
    </div>
  );
}

function ErrorsPanel() {
  const st = useReportState();
  const [search, setSearch] = useState('');
  const params = { ...st.applied, page: st.page, pageSize: st.pageSize, search, run: st.runId };
  const query = useQuery({ queryKey: ['report-errors', params], queryFn: () => api<any>(`/api/v1/reports/errors${buildQuery(params)}`), enabled: st.submitted });
  const error = query.error instanceof ApiError ? query.error.message : query.error ? 'خطا در دریافت گزارش' : null;
  return (
    <div>
      <DateRangeBar draft={st.draft} setDraft={st.setDraft} onShow={st.show} loading={query.isFetching} />
      <div className="toolbar"><Input.Search allowClear placeholder="جست‌وجوی شرح خطا، شناسه رهگیری یا بخش" style={{ width: 340 }} onSearch={(v) => { setSearch(v.trim()); if (st.submitted) st.setPage(1); }} /></div>
      {!st.submitted ? <div className="notice-box">این گزارش به خطاهای پیش‌بینی‌نشده و سیستمی اختصاص دارد و شامل رویدادهای عادی کاربران نیست. برای مشاهده، بازه تاریخ را انتخاب و «نمایش گزارش» را بزنید.</div> : null}
      {error ? <Alert type="error" showIcon message={error} style={{ marginBottom: 12 }} /> : null}
      <Table rowKey="id" loading={query.isFetching} dataSource={st.submitted ? (query.data?.items ?? []) : []} scroll={{ x: 1250 }} locale={{ emptyText: st.submitted ? 'در این بازه خطای سامانه‌ای ثبت نشده است' : 'هنوز گزارشی اجرا نشده است' }}
        pagination={st.submitted ? { current: st.page, pageSize: st.pageSize, total: query.data?.total ?? 0, showSizeChanger: true, pageSizeOptions: [10, 20, 50, 100], showTotal: (t: number) => `${t} خطا` } : false}
        onChange={(p) => st.onTableChange(p, null, null)}
        columns={[
          { title: 'زمان رخداد', dataIndex: 'occurredAtUtc', render: (v: string) => <JalaliDate value={v} /> },
          { title: 'شناسه رهگیری', dataIndex: 'traceId', render: (v: string) => <span dir="ltr" style={{ fontSize: 11 }}>{v}</span> },
          { title: 'نام رایانه', dataIndex: 'computerName' }, { title: 'کاربر', dataIndex: 'username' }, { title: 'زیرسامانه', dataIndex: 'subsystemTitle' },
          { title: 'بخش مرتبط', dataIndex: 'section', render: (v: string) => <span dir="ltr" style={{ fontSize: 11 }}>{v}</span> }, { title: 'شرح خطا', dataIndex: 'errorDescription' },
        ]} />
    </div>
  );
}

function subjectTypeLabel(type: string): string {
  return ({ user: 'کاربر', group: 'گروه', role: 'نقش', activity: 'فعالیت', settings: 'تنظیمات', access: 'دسترسی', subsystem: 'زیرسامانه', origin: 'مبدأ شبکه', activity_tree: 'ساختار فعالیت' } as Record<string, string>)[type] ?? type;
}

function formatJalaliCell(value: string): string {
  return (document.documentElement.lang, new Intl.DateTimeFormat('fa-IR-u-ca-persian', { timeZone: 'Asia/Tehran', year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23' }).format(new Date(value)));
}

export default function ReportsPage() {
  const me = useQuery({ queryKey: ['me'], queryFn: () => api<Me>('/api/v1/me') }).data;
  const menu = useQuery({ queryKey: ['menu'], queryFn: () => api<MenuResponse>('/api/v1/me/menu') }).data;
  const meta = useQuery({ queryKey: ['meta'], queryFn: () => api<Meta>('/api/v1/meta') }).data;
  const advanced = !!me?.isSuperAdmin || !!menu?.visibleActivities.some((a) => a.code === 'AdvancedReports');
  const tabs: any[] = [
    { key: 'login', label: advanced ? 'ورود و خروج' : 'ورود و خروج من', children: <LoginPanel personalOnly={!advanced} /> },
  ];
  if (advanced) {
    tabs.push({ key: 'activity', label: 'فعالیت کاربران', children: <ActivityPanel /> });
    tabs.push({ key: 'changes', label: 'تغییرات حساب، دسترسی و تنظیمات', children: <ChangesPanel /> });
    if (meta?.showErrorReports) tabs.push({ key: 'errors', label: 'خطاهای سامانه', children: <ErrorsPanel /> });
  }
  return (
    <div>
      <div className="page-head">
        <div><h1 className="page-title">گزارش‌ها و ممیزی</h1><p className="page-sub">گزارش‌های ورود و خروج، فعالیت کاربران، تغییرات حساب و دسترسی و خطاهای سامانه. گزارش‌های ممیزی خروجی اکسل ندارند و امکان بررسی صحت زنجیره سوابق برای آن‌ها فراهم است.</p></div>
      </div>
      <Card className="page-card report-tabs">
        <Alert type="info" showIcon message="همه گزارش‌ها فیلتر ستونی و صفحه‌بندی دارند. بازه پیش‌فرض هفت روز اخیر تا امروز و حداکثر بازه هر گزارش ده روز است." style={{ marginBottom: 14 }} />
        <Tabs items={tabs} destroyOnHidden />
      </Card>
    </div>
  );
}
