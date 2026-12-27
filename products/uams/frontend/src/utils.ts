import { message } from 'antd';
import { toJalaali, toGregorian, isValidJalaaliDate } from 'jalaali-js';
import { ApiError } from './api';

const persianDigits = '۰۱۲۳۴۵۶۷۸۹';

export function toEnglishDigits(input: string): string {
  return input
    .replace(/[۰-۹]/g, (d) => String(persianDigits.indexOf(d)))
    .replace(/[٠-٩]/g, (d) => String('٠١٢٣٤٥٦٧٨٩'.indexOf(d)));
}

export function formatJalali(value?: string | null, withTime = true): string {
  if (!value) return '—';
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '—';
  const parts = new Intl.DateTimeFormat('en-US-u-ca-gregory', {
    timeZone: 'Asia/Tehran', year: 'numeric', month: '2-digit', day: '2-digit',
    ...(withTime ? { hour: '2-digit', minute: '2-digit', second: '2-digit', hourCycle: 'h23' as const } : {}),
  }).formatToParts(date);
  const get = (type: string) => parts.find((p) => p.type === type)?.value ?? '';
  const gy = Number(get('year')); const gm = Number(get('month')); const gd = Number(get('day'));
  const j = toJalaali(gy, gm, gd);
  const dateText = `${faNum(String(j.jy))}/${faNum(String(j.jm).padStart(2, '0'))}/${faNum(String(j.jd).padStart(2, '0'))}`;
  return withTime ? `${dateText} ${faNum(get('hour'))}:${faNum(get('minute'))}:${faNum(get('second'))}` : dateText;
}

export function faNum(input: string | number): string {
  return String(input).replace(/\d/g, (d) => persianDigits[Number(d)]);
}

export function todayGregorianDate(): string {
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Tehran', year: 'numeric', month: '2-digit', day: '2-digit' }).format(new Date());
  return parts;
}

export function addDaysGregorian(dateText: string, days: number): string {
  const [y, m, d] = dateText.split('-').map(Number);
  const date = new Date(Date.UTC(y, m - 1, d + days));
  return `${date.getUTCFullYear()}-${String(date.getUTCMonth() + 1).padStart(2, '0')}-${String(date.getUTCDate()).padStart(2, '0')}`;
}

export function defaultReportRange(): { startDate: string; endDate: string } {
  const end = todayGregorianDate();
  return { startDate: addDaysGregorian(end, -6), endDate: end };
}

export function gregorianToJalaliText(dateText?: string | null): string {
  if (!dateText) return '';
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(dateText);
  if (!match) return '';
  const j = toJalaali(Number(match[1]), Number(match[2]), Number(match[3]));
  return `${j.jy}/${String(j.jm).padStart(2, '0')}/${String(j.jd).padStart(2, '0')}`;
}

export function jalaliTextToGregorian(text: string): string | null {
  const clean = toEnglishDigits(text.trim()).replace(/-/g, '/');
  const match = /^(\d{4})\/(\d{1,2})\/(\d{1,2})$/.exec(clean);
  if (!match) return null;
  const jy = Number(match[1]); const jm = Number(match[2]); const jd = Number(match[3]);
  if (jy < 1200 || jy > 1600 || !isValidJalaaliDate(jy, jm, jd)) return null;
  const g = toGregorian(jy, jm, jd);
  return `${g.gy}-${String(g.gm).padStart(2, '0')}-${String(g.gd).padStart(2, '0')}`;
}

export function expiryDateToUtc(dateText?: string | null): string | null {
  if (!dateText || !/^\d{4}-\d{2}-\d{2}$/.test(dateText)) return null;
  return `${dateText}T20:29:59Z`;
}

export function utcToTehranDate(dateValue?: string | null): string | null {
  if (!dateValue) return null;
  const date = new Date(dateValue);
  if (Number.isNaN(date.getTime())) return null;
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Tehran', year: 'numeric', month: '2-digit', day: '2-digit' }).format(date);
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

export function formatBytes(): string { return ''; }

export function boolFa(value: boolean): string { return value ? 'بله' : 'خیر'; }

export function dateToFaNumberText(text: string): string { return faNum(text); }
