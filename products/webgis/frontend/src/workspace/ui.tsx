import type { ReactNode } from 'react';
import { Tag } from 'antd';
export { formatJalali, formatNumber } from './mapBus';

export const PROGRAM_STATUS: Record<string, { label: string; color: string }> = {
  draft: { label: 'پیش‌نویس', color: 'default' }, pending: { label: 'در انتظار تایید', color: 'gold' }, in_progress: { label: 'در حال اجرا', color: 'blue' },
  done: { label: 'انجام شده', color: 'green' }, canceled: { label: 'لغو شده', color: 'default' }, returned: { label: 'برگشتی', color: 'red' },
  submitted: { label: 'ارسال شده', color: 'blue' }, approved: { label: 'تایید شده', color: 'green' }, rejected: { label: 'رد شده', color: 'red' },
  open: { label: 'باز', color: 'red' }, in_service: { label: 'در سرویس', color: 'blue' }, serviced: { label: 'سرویس شده', color: 'cyan' }, closed: { label: 'بسته شده', color: 'green' },
  investigating: { label: 'در حال بررسی', color: 'gold' }, active: { label: 'فعال', color: 'green' }, inactive: { label: 'غیرفعال', color: 'default' },
  ready: { label: 'آماده', color: 'green' }, not_ready: { label: 'ناآماده', color: 'red' }, queued: { label: 'در صف', color: 'default' }, failed: { label: 'ناموفق', color: 'red' },
  pending_review: { label: 'در انتظار بررسی', color: 'gold' },
};
export function StatusTag({ status, persisted = false }: { status: string; persisted?: boolean }) {
  const s = PROGRAM_STATUS[status] ?? { label: status, color: 'default' };
  return <Tag color={s.color} className="pm-status-tag">{s.label}</Tag>;
}
export function PriorityTag({ level }: { level: number }) {
  const label = level === 1 ? 'بحرانی' : level === 2 ? 'متوسط' : 'کم';
  const color = level === 1 ? 'red' : level === 2 ? 'orange' : 'green';
  return <Tag color={color}>{label}</Tag>;
}
export function Kpi({ label, value, hint, tone = 'teal', icon }: { label: string; value: ReactNode; hint?: string; tone?: 'teal' | 'amber' | 'coral' | 'ink'; icon?: ReactNode }) {
  return (
    <div className={`pm-kpi tone-${tone}`}>
      <div className="pm-kpi-top"><span>{label}</span>{icon ? <i className="pm-kpi-icon">{icon}</i> : null}</div>
      <strong>{value}</strong>
      {hint ? <small>{hint}</small> : null}
    </div>
  );
}
export const SEVERITY: Record<string, { label: string; color: string }> = {
  low: { label: 'کم', color: 'green' }, medium: { label: 'متوسط', color: 'gold' }, high: { label: 'زیاد', color: 'orange' }, critical: { label: 'بحرانی', color: 'red' },
};

export function downloadBlob(filename: string, content: BlobPart, type = 'text/plain;charset=utf-8'): void {
  const blob = content instanceof Blob ? content : new Blob([content], { type });
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a'); a.href = url; a.download = filename; document.body.appendChild(a); a.click(); a.remove();
  window.setTimeout(() => URL.revokeObjectURL(url), 2000);
}

export function downloadCsv(filename: string, headers: Array<{ title: string; value: (row: any) => any }>, rows: any[]): void {
  const esc = (v: unknown) => `"${String(v ?? '').replace(/"/g, '""')}"`;
  const lines = [headers.map((h) => esc(h.title)).join(','), ...rows.map((row) => headers.map((h) => esc(h.value(row))).join(','))];
  downloadBlob(filename, '\uFEFF' + lines.join('\r\n'), 'text/csv;charset=utf-8');
}

export function printHtml(title: string, bodyHtml: string): void {
  const win = window.open('', '_blank', 'width=900,height=700');
  if (!win) return;
  win.document.write(`<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8"><title>${title}</title><style>
    body{font-family:Vazirmatn,Tahoma,sans-serif;color:#142622;padding:28px;line-height:1.9}h1,h2,h3{margin:0 0 10px}table{width:100%;border-collapse:collapse;margin:14px 0}th,td{border:1px solid #cbdad5;padding:7px 9px;text-align:right;font-size:12px}th{background:#edf6f3}.meta{display:flex;flex-wrap:wrap;gap:18px;color:#45635c;font-size:12px;margin-bottom:12px}.brand{font-size:11px;color:#0f766e;margin-bottom:4px}.total{font-weight:800;font-size:15px;text-align:left;margin-top:12px}@media print{body{padding:0}}
  </style></head><body>${bodyHtml}</body></html>`);
  win.document.close(); win.focus(); window.setTimeout(() => { win.print(); }, 350);
}
