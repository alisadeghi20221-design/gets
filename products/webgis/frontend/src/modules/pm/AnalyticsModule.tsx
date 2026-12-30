import { useMemo, useState } from 'react';
import { Button, Card, Empty, Progress, Segmented, Select, Space, Table, Tag, message } from 'antd';
import { AreaChartOutlined, BarChartOutlined, CheckCircleOutlined, DownloadOutlined, PieChartOutlined, PrinterOutlined, ReloadOutlined, ThunderboltOutlined } from '@ant-design/icons';
import { AREAS, usePmStore } from '../../workspace/pmStore';
import { Kpi, PriorityTag, StatusTag, downloadCsv, formatJalali, formatNumber, printHtml } from '../../workspace/ui';

const MONTHS = ['مهر ۱۴۰۵', 'آبان ۱۴۰۵', 'آذر ۱۴۰۵', 'دی ۱۴۰۵'];
const MONTH_INDEX: Record<string, number> = { '10': 0, '11': 1, '12': 2, '01': 3 };

export default function AnalyticsModule() {
  const { programs, defects, incidents, invoices, bays, tracks } = usePmStore();
  const [tab, setTab] = useState<'overview' | 'defects' | 'operations' | 'finance'>('overview');
  const [area, setArea] = useState<string>('all'); const [refreshedAt, setRefreshedAt] = useState(new Date());

  const scopedDefects = useMemo(() => defects.filter((d) => area === 'all' || d.areaCode === area), [defects, area]);
  const scopedIncidents = useMemo(() => incidents.filter((i) => area === 'all' || i.areaCode === area), [incidents, area]);
  const scopedPrograms = useMemo(() => programs.filter((p) => area === 'all' || p.areaCode === area), [programs, area]);
  const scopedInvoices = useMemo(() => invoices.filter((i) => area === 'all' || i.areaCode === area), [invoices, area]);
  const totalCost = scopedDefects.reduce((s, d) => s + d.operationsCost + d.goodsCost, 0);
  const avgReadiness = Math.round(bays.reduce((s, b) => s + b.readiness, 0) / Math.max(1, bays.length));
  const monthlyDefects = MONTHS.map((label, index) => ({ label, count: defects.filter((d) => MONTH_INDEX[d.visitDate.slice(5, 7)] === index).length, serviced: defects.filter((d) => MONTH_INDEX[d.visitDate.slice(5, 7)] === index && ['serviced', 'closed'].includes(d.status)).length }));
  const monthlyMax = Math.max(1, ...monthlyDefects.map((m) => m.count));
  const byArea = AREAS.map((a) => ({ ...a, total: defects.filter((d) => d.areaCode === a.code).length, open: defects.filter((d) => d.areaCode === a.code && ['open', 'in_service'].includes(d.status)).length, programs: programs.filter((p) => p.areaCode === a.code).length }));
  const areaMax = Math.max(1, ...byArea.map((a) => a.total));
  const byStatus = ['open', 'in_service', 'serviced', 'closed'].map((status) => ({ status, count: defects.filter((d) => d.status === status).length }));
  const invoiceByMonth = MONTHS.map((label, index) => ({ label, amount: invoices.filter((i) => i.status === 'approved' && MONTH_INDEX[i.endDate.slice(5, 7)] === index).reduce((s, i) => s + i.totalAmount, 0) + (index === 2 ? invoices.filter((i) => i.status === 'approved').reduce((s, i) => s + i.totalAmount * 0.25, 0) : 0) }));

  const exportAll = () => downloadCsv('analytics-overview.csv', [{ title: 'امور', value: (r) => r.title }, { title: 'تعداد معایب', value: (r) => r.total }, { title: 'معایب باز', value: (r) => r.open }, { title: 'تعداد برنامه‌ها', value: (r) => r.programs }], byArea);
  const printOverview = () => printHtml('گزارش تحلیلی مدیریتی', `<div class="brand">شرکت انتقال دانش صنعت انرژی برق</div><h1>گزارش تحلیلی مدیریتی</h1><div class="meta"><span>تاریخ گزارش: ${formatJalali(new Date().toISOString())}</span><span>محدوده: ${area === 'all' ? 'همه امور' : AREAS.find((a) => a.code === area)?.title}</span></div><table><tr><th>شاخص</th><th>مقدار</th></tr><tr><td>تعداد برنامه‌ها</td><td>${scopedPrograms.length}</td></tr><tr><td>تعداد معایب</td><td>${scopedDefects.length}</td></tr><tr><td>معایب باز</td><td>${scopedDefects.filter((d) => ['open', 'in_service'].includes(d.status)).length}</td></tr><tr><td>حوادث ثبت‌شده</td><td>${scopedIncidents.length}</td></tr><tr><td>میانگین آمادگی پست‌ها</td><td>${avgReadiness}٪</td></tr><tr><td>هزینه برآوردی معایب</td><td>${formatNumber(totalCost)} ریال</td></tr></table><h3>تفکیک امور</h3><table><tr><th>امور</th><th>معایب</th><th>معایب باز</th><th>برنامه‌ها</th></tr>${byArea.map((a) => `<tr><td>${a.title}</td><td>${a.total}</td><td>${a.open}</td><td>${a.programs}</td></tr>`).join('')}</table>`);

  return (
    <div className="pm-module analytics-module">
      <div className="analytics-hero">
        <div><span className="pm-eyebrow"><BarChartOutlined /> گزارشات تحلیلی مدیریتی</span><h3>نمای یکپارچه عملکرد بهره‌برداری، معایب و مالی</h3><p>گزارش‌های تحلیلی بر پایه داده‌های ماژول‌های پایش؛ بدون وابستگی به ابزارهای تجاری خارجی.</p></div>
        <div className="analytics-hero-actions"><Select value={area} onChange={setArea} style={{ width: 175 }} options={[{ value: 'all', label: 'همه امور' }, ...AREAS.map((a) => ({ value: a.code, label: a.title }))]} /><Button icon={<ReloadOutlined />} onClick={() => { setRefreshedAt(new Date()); message.success('گزارش‌ها به‌روزرسانی شد'); }}>تازه‌سازی</Button><Button icon={<DownloadOutlined />} onClick={exportAll}>خروجی CSV</Button><Button type="primary" icon={<PrinterOutlined />} onClick={printOverview}>چاپ گزارش</Button></div>
      </div>
      <div className="pm-toolbar"><Segmented value={tab} onChange={(v) => setTab(v as any)} options={[{ value: 'overview', label: 'نمای کلی' }, { value: 'defects', label: 'تحلیل معایب' }, { value: 'operations', label: 'برنامه و آمادگی' }, { value: 'finance', label: 'مالی و صورت وضعیت' }]} /><span className="pm-toolbar-spacer" /><span className="pm-muted">آخرین به‌روزرسانی: {refreshedAt.toLocaleTimeString('fa-IR', { hour: '2-digit', minute: '2-digit' })}</span></div>
      {tab === 'overview' ? (
        <>
          <div className="pm-kpis">
            <Kpi label="برنامه‌های ثبت‌شده" value={scopedPrograms.length} hint={`${scopedPrograms.filter((p) => p.status === 'done').length} انجام‌شده`} tone="ink" icon={<CheckCircleOutlined />} />
            <Kpi label="معایب ثبت‌شده" value={scopedDefects.length} hint={`${scopedDefects.filter((d) => d.priority === 1).length} بحرانی`} tone="coral" icon={<ThunderboltOutlined />} />
            <Kpi label="میانگین آمادگی پست‌ها" value={`${formatNumber(avgReadiness)}٪`} hint={`${bays.length} بی تحت پایش`} tone="teal" icon={<AreaChartOutlined />} />
            <Kpi label="هزینه برآوردی معایب" value={`${formatNumber(Math.round(totalCost / 1_000_000))} م.ر`} hint={`${scopedInvoices.length} صورت وضعیت`} tone="amber" icon={<PieChartOutlined />} />
          </div>
          <div className="analytics-grid">
            <Card size="small" title="روند ماهانه معایب ثبت‌شده و سرویس‌شده" className="analytics-card">
              <div className="analytics-bars">{monthlyDefects.map((m) => <div key={m.label} className="analytics-bar-col"><div className="analytics-bar-pair"><span className="bar-total" style={{ height: `${(m.count / monthlyMax) * 100}%` }} title={`${m.count} معیب`} /><span className="bar-done" style={{ height: `${(m.serviced / monthlyMax) * 100}%` }} title={`${m.serviced} سرویس‌شده`} /></div><strong>{formatNumber(m.count)}</strong><small>{m.label}</small></div>)}</div>
              <div className="analytics-legend"><span><i className="dot-total" />کل معایب</span><span><i className="dot-done" />سرویس‌شده / بسته</span></div>
            </Card>
            <Card size="small" title="پراکندگی معایب به تفکیک امور" className="analytics-card"><div className="readiness-bars">{byArea.map((a) => <div key={a.code} className="readiness-bar-row"><div className="readiness-bar-label"><strong>{a.title}</strong><small>{a.programs} برنامه · {a.open} عیب باز</small></div><div className="readiness-bar-track"><span style={{ width: `${(a.total / areaMax) * 100}%` }} /></div><b>{formatNumber(a.total)}</b></div>)}</div></Card>
          </div>
          <div className="analytics-grid">
            <Card size="small" title="وضعیت معایب" className="analytics-card"><div className="analytics-status-grid">{byStatus.map((s) => <div key={s.status}><StatusTag status={s.status} /><strong>{formatNumber(s.count)}</strong><small>{formatNumber(Math.round(s.count / Math.max(1, defects.length) * 100))}٪ از کل</small></div>)}</div></Card>
            <Card size="small" title="حوادث اخیر و برنامه‌های در جریان" className="analytics-card"><Table size="small" pagination={false} rowKey="id" dataSource={[...scopedIncidents.slice(0, 3).map((i) => ({ id: i.id, title: i.title, sub: `${i.code} · ${i.type}`, status: i.status })), ...scopedPrograms.filter((p) => p.status === 'in_progress').slice(0, 2).map((p) => ({ id: p.id, title: p.title, sub: `${p.code} · پیشرفت ${p.progress}٪`, status: p.status }))]} columns={[{ title: 'عنوان', dataIndex: 'title', ellipsis: true }, { title: 'وضعیت', dataIndex: 'status', width: 100, render: (v: string) => <StatusTag status={v} /> }] as any} /></Card>
          </div>
        </>
      ) : null}
      {tab === 'defects' ? (
        <>
          <div className="pm-kpis"><Kpi label="کل معایب در محدوده" value={scopedDefects.length} tone="ink" /><Kpi label="نرخ سرویس" value={`${formatNumber(Math.round(scopedDefects.filter((d) => ['serviced', 'closed'].includes(d.status)).length / Math.max(1, scopedDefects.length) * 100))}٪`} tone="teal" /><Kpi label="میانگین هزینه هر عیب (م.ر)" value={formatNumber(Math.round((totalCost / Math.max(1, scopedDefects.length)) / 1_000_000))} tone="amber" /><Kpi label="معایب بحرانی باز" value={scopedDefects.filter((d) => d.priority === 1 && ['open', 'in_service'].includes(d.status)).length} tone="coral" /></div>
          <div className="analytics-grid"><Card size="small" title="معایب به تفکیک اولویت" className="analytics-card">{[1, 2, 3].map((p) => { const count = scopedDefects.filter((d) => d.priority === p).length; return <div key={p} className="analytics-progress-line"><div><PriorityTag level={p} /><span>{formatNumber(count)} مورد</span></div><Progress percent={Math.round(count / Math.max(1, scopedDefects.length) * 100)} strokeColor={p === 1 ? '#D95D4F' : p === 2 ? '#E9A23B' : '#0F8A76'} /></div>; })}</Card><Card size="small" title="پرشیوع‌ترین سرشاخه‌های عیب" className="analytics-card"><div className="readiness-bars">{Object.entries(scopedDefects.reduce((acc, d) => { acc[d.head] = (acc[d.head] ?? 0) + 1; return acc; }, {} as Record<string, number>)).sort((a, b) => b[1] - a[1]).slice(0, 6).map(([head, count]) => <div key={head} className="readiness-bar-row"><div className="readiness-bar-label"><strong>{head}</strong></div><div className="readiness-bar-track"><span style={{ width: `${count / Math.max(1, scopedDefects.length) * 100}%` }} /></div><b>{formatNumber(count)}</b></div>)}</div></Card></div>
        </>
      ) : null}
      {tab === 'operations' ? (
        <div className="analytics-grid"><Card size="small" title="آمادگی پست‌ها" className="analytics-card"><div className="readiness-bars">{bays.slice(0, 8).map((b) => <div key={b.id} className="readiness-bar-row"><div className="readiness-bar-label"><strong>{b.substation}</strong><small>{b.bay}</small></div><div className="readiness-bar-track"><span style={{ width: `${b.readiness}%`, background: b.status === 'ready' ? 'linear-gradient(90deg,#0F8A76,#65C8AD)' : 'linear-gradient(90deg,#D97706,#F1C264)' }} /></div><b>{formatNumber(b.readiness)}٪</b></div>)}</div></Card><Card size="small" title="وضعیت برنامه‌های بازدید و سرویس" className="analytics-card"><Table size="small" pagination={false} rowKey="id" dataSource={scopedPrograms} columns={[{ title: 'برنامه', dataIndex: 'title', ellipsis: true }, { title: 'نوع', dataIndex: 'type', width: 75, render: (v: string) => <Tag color={v === 'visit' ? 'blue' : 'cyan'}>{v === 'visit' ? 'بازدید' : 'سرویس'}</Tag> }, { title: 'پیشرفت', dataIndex: 'progress', width: 125, render: (v: number) => <Progress percent={v} size="small" /> }, { title: 'وضعیت', dataIndex: 'status', width: 100, render: (v: string) => <StatusTag status={v} /> }] as any} /></Card></div>
      ) : null}
      {tab === 'finance' ? (
        <>
          <div className="pm-kpis"><Kpi label="کل مبالغ صورت وضعیت‌ها (میلیارد ریال)" value={formatNumber(Math.round(invoices.reduce((s, i) => s + i.totalAmount, 0) / 1_000_000_000), 1)} tone="ink" /><Kpi label="تاییدشده" value={formatNumber(Math.round(invoices.filter((i) => i.status === 'approved').reduce((s, i) => s + i.totalAmount, 0) / 1_000_000_000), 1)} tone="teal" /><Kpi label="در جریان / برگشتی" value={invoices.filter((i) => i.status === 'submitted' || i.status === 'returned').length} tone="amber" /><Kpi label="میانگین امتیاز" value={formatNumber(Math.round(invoices.filter((i) => i.score > 0).reduce((s, i) => s + i.score, 0) / Math.max(1, invoices.filter((i) => i.score > 0).length)))} tone="coral" /></div>
          <div className="analytics-grid"><Card size="small" title="روند مبالغ صورت وضعیت تاییدشده" className="analytics-card"><div className="analytics-bars">{invoiceByMonth.map((m) => { const max = Math.max(1, ...invoiceByMonth.map((x) => x.amount)); return <div key={m.label} className="analytics-bar-col"><div className="analytics-bar-pair"><span className="bar-total" style={{ height: `${Math.max(4, (m.amount / max) * 100)}%`, background: '#0F8A76' }} title={`${formatNumber(m.amount)} ریال`} /></div><strong>{formatNumber(Math.round(m.amount / 1_000_000_000), 1)}</strong><small>{m.label}</small></div>; })}</div><div className="pm-note-box">مقادیر به میلیارد ریال؛ شامل صورت وضعیت‌های تاییدشده در دوره جاری.</div></Card><Card size="small" title="صورت وضعیت‌ها بر اساس امور" className="analytics-card"><Table size="small" pagination={false} rowKey="code" dataSource={AREAS.map((a) => ({ code: a.code, title: a.title, count: scopedInvoices.filter((i) => i.areaCode === a.code).length, amount: scopedInvoices.filter((i) => i.areaCode === a.code).reduce((s, i) => s + i.totalAmount, 0) }))} columns={[{ title: 'امور', dataIndex: 'title', ellipsis: true }, { title: 'تعداد', dataIndex: 'count', width: 65, align: 'center' }, { title: 'مبلغ کل (میلیارد ریال)', dataIndex: 'amount', width: 145, render: (v: number) => formatNumber(Math.round(v / 1_000_000_000), 1) }] as any} /></Card></div>
        </>
      ) : null}
    </div>
  );
}
