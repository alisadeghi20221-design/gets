import { message } from 'antd';
import { toJalaali } from 'jalaali-js';
import { ApiError } from './api';

const persianDigits = '۰۱۲۳۴۵۶۷۸۹';

export function faNum(input: string | number): string {
  return String(input).replace(/\d/g, (d) => persianDigits[Number(d)]);
}

/** Gregorian ISO value -> Jalali date (and optionally Tehran time), using Persian digits. */
export function formatJalali(value?: string | null, withTime = true): string {
  if (!value) return '—';
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '—';
  const parts = new Intl.DateTimeFormat('en-US-u-ca-gregory', {
    timeZone: 'Asia/Tehran', year: 'numeric', month: '2-digit', day: '2-digit',
    ...(withTime ? { hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23' as const } : {}),
  }).formatToParts(date);
  const get = (type: string) => parts.find((p) => p.type === type)?.value ?? '';
  const j = toJalaali(Number(get('year')), Number(get('month')), Number(get('day')));
  const dateText = `${faNum(String(j.jy))}/${faNum(String(j.jm).padStart(2, '0'))}/${faNum(String(j.jd).padStart(2, '0'))}`;
  return withTime ? `${dateText} ${faNum(get('hour'))}:${faNum(get('minute'))}:${faNum(get('second'))}` : dateText;
}

/** Locale-aware display: Jalali with Persian digits for fa, Gregorian Tehran time for en. */
export function formatDateTime(value: string | number | null | undefined, language: string, withTime = true): string {
  if (value === null || value === undefined || value === '') return '—';
  if (language !== 'en') return formatJalali(typeof value === 'number' ? new Date(value).toISOString() : value, withTime);
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '—';
  return new Intl.DateTimeFormat('en-GB', {
    timeZone: 'Asia/Tehran', year: 'numeric', month: '2-digit', day: '2-digit',
    ...(withTime ? { hour: '2-digit', minute: '2-digit', hourCycle: 'h23' as const } : {}),
  }).format(date);
}

export function localizedNumber(value: string | number, language: string): string {
  return language === 'en' ? String(value) : faNum(value);
}

/** yyyy-MM-dd (Gregorian, e.g. the value of an <input type="date">) -> Jalali text. */
export function gregorianDateToJalali(value?: string | null): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(value ?? '');
  if (!match) return '';
  const j = toJalaali(Number(match[1]), Number(match[2]), Number(match[3]));
  return `${faNum(String(j.jy))}/${faNum(String(j.jm).padStart(2, '0'))}/${faNum(String(j.jd).padStart(2, '0'))}`;
}

export function showApiError(error: unknown): void {
  if (error instanceof ApiError) {
    const fieldErrors = error.fieldErrors ? Object.values(error.fieldErrors).flat() : [];
    message.error(fieldErrors.length > 0 ? `${error.message}: ${fieldErrors[0]}` : error.message);
  } else if (error instanceof Error) {
    message.error(error.message);
  } else {
    message.error('خطایی در پردازش رخ داد');
  }
}

export function apiErrorMessage(error: unknown, fallback = 'خطایی در سرور رخ داده است'): string {
  if (error instanceof ApiError) return error.message || fallback;
  if (error instanceof Error) return error.message || fallback;
  return fallback;
}

/** Profile content is `any` on the wire; accept both objects and JSON strings. */
export function parseProfileContent(raw: unknown): import('./types').MapProfileContent {
  let value = raw;
  if (typeof value === 'string') {
    try { value = JSON.parse(value); } catch { return {}; }
  }
  return value && typeof value === 'object' && !Array.isArray(value) ? (value as import('./types').MapProfileContent) : {};
}
