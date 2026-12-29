import { filenameFromContentDisposition } from './exportLogic';

export class ApiError extends Error {
  status: number;
  code: string;
  fieldErrors?: Record<string, string[]>;

  constructor(status: number, code: string, message: string, fieldErrors?: Record<string, string[]>) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
    this.fieldErrors = fieldErrors;
  }
}

export const CSRF_COOKIE = 'webgis_csrf';
export const CSRF_HEADER = 'X-CSRF-Token';

export function getCookie(name: string): string | null {
  const prefix = name + '=';
  const item = document.cookie.split('; ').find((part) => part.startsWith(prefix));
  return item ? decodeURIComponent(item.slice(prefix.length)) : null;
}

function redirectToLogin(): void {
  if (window.location.pathname.startsWith('/login')) return;
  window.location.replace('/login?reason=session-ended');
}

let csrfPending: Promise<string | null> | null = null;

/** Reads the CSRF cookie; if it is missing, asks the BFF to issue one. Never logs the token. */
export async function ensureCsrf(force = false): Promise<string | null> {
  const existing = getCookie(CSRF_COOKIE);
  if (existing && !force) return existing;
  if (!csrfPending) {
    csrfPending = fetch('/api/v1/auth/csrf', { method: 'GET', credentials: 'include', headers: { Accept: 'application/json' } })
      .then(async (response) => {
        if (!response.ok) return null;
        const payload = await response.json().catch(() => null);
        return getCookie(CSRF_COOKIE) ?? (typeof payload?.token === 'string' ? payload.token : null);
      })
      .catch(() => null)
      .finally(() => { csrfPending = null; });
  }
  return csrfPending;
}

export interface RequestOptions {
  method?: string;
  body?: unknown;
  headers?: Record<string, string>;
  skipAuthRedirect?: boolean;
}

function normalizeErrors(raw: unknown): Record<string, string[]> | undefined {
  if (!raw || typeof raw !== 'object' || Array.isArray(raw)) return undefined;
  const result: Record<string, string[]> = {};
  for (const [key, value] of Object.entries(raw as Record<string, unknown>)) {
    if (Array.isArray(value)) result[key] = value.map(String);
    else if (value !== undefined && value !== null) result[key] = [String(value)];
  }
  return Object.keys(result).length > 0 ? result : undefined;
}

export interface ApiResult<T> {
  data: T;
  etag: string | null;
  status: number;
}

export async function apiWithMeta<T = any>(path: string, options: RequestOptions = {}): Promise<ApiResult<T>> {
  const method = (options.method ?? 'GET').toUpperCase();
  const safe = ['GET', 'HEAD', 'OPTIONS'].includes(method);

  const send = async (): Promise<Response> => {
    const headers: Record<string, string> = { Accept: 'application/json', ...(options.headers ?? {}) };
    if (options.body !== undefined) headers['Content-Type'] = 'application/json';
    if (!safe) {
      const token = (await ensureCsrf()) ?? getCookie(CSRF_COOKIE);
      if (token) headers[CSRF_HEADER] = token;
    }
    return fetch(path, {
      method,
      credentials: 'include',
      headers,
      body: options.body === undefined ? undefined : JSON.stringify(options.body),
    });
  };

  let response = await send();
  // A stale/missing CSRF token is recoverable: refresh it once and replay the mutation.
  if (response.status === 403 && !safe) {
    const token = await ensureCsrf(true);
    if (token) response = await send();
  }

  if (response.status === 401 && !options.skipAuthRedirect) redirectToLogin();

  if (!response.ok) {
    let payload: any = null;
    try { payload = await response.json(); } catch { /* non-json error body */ }
    throw new ApiError(
      response.status,
      payload?.code ?? 'request_failed',
      payload?.detail ?? payload?.title ?? 'خطایی در سرور رخ داده است',
      normalizeErrors(payload?.errors),
    );
  }
  const etag = response.headers.get('ETag');
  if (response.status === 204) return { data: undefined as T, etag, status: response.status };
  const text = await response.text();
  return { data: (text ? JSON.parse(text) : undefined) as T, etag, status: response.status };
}

export async function api<T = any>(path: string, options: RequestOptions = {}): Promise<T> {
  return (await apiWithMeta<T>(path, options)).data;
}

/** Multipart upload with the same CSRF/session handling as JSON requests. */
export async function uploadApi<T = any>(path: string, formData: FormData): Promise<T> {
  const send = async (forceCsrf: boolean): Promise<Response> => {
    const headers: Record<string, string> = { Accept: 'application/json' };
    const token = (await ensureCsrf(forceCsrf)) ?? getCookie(CSRF_COOKIE);
    if (token) headers[CSRF_HEADER] = token;
    return fetch(path, { method: 'POST', credentials: 'include', headers, body: formData });
  };
  let response = await send(false);
  if (response.status === 403) response = await send(true);
  if (response.status === 401) redirectToLogin();
  if (!response.ok) {
    let payload: any = null;
    try { payload = await response.json(); } catch { /* non-json error body */ }
    throw new ApiError(response.status, payload?.code ?? 'upload_failed', payload?.detail ?? payload?.title ?? 'بارگذاری فایل ناموفق بود', normalizeErrors(payload?.errors));
  }
  return (await response.json()) as T;
}

export function buildQuery(params: Record<string, unknown>): string {
  const query = new URLSearchParams();
  for (const [key, value] of Object.entries(params)) {
    if (value === undefined || value === null || value === '') continue;
    query.set(key, String(value));
  }
  const text = query.toString();
  return text ? '?' + text : '';
}

export interface DownloadFileOptions {
  method?: 'GET' | 'POST';
  body?: unknown;
  /** Used only when the server does not send a Content-Disposition filename. */
  fallbackFilename: string;
}

/**
 * Fetches a binary export (GET for layer/network exports, POST for the polygon-scoped export) with the
 * same CSRF + error handling as the JSON API, then saves it through a temporary anchor.
 * Returns the filename that was saved.
 */
export async function downloadApiFile(url: string, options: DownloadFileOptions): Promise<string> {
  const method = options.method ?? 'GET';
  const send = async (forceCsrf: boolean): Promise<Response> => {
    const headers: Record<string, string> = { Accept: '*/*' };
    if (options.body !== undefined) headers['Content-Type'] = 'application/json';
    if (method !== 'GET') {
      const token = (await ensureCsrf(forceCsrf)) ?? getCookie(CSRF_COOKIE);
      if (token) headers[CSRF_HEADER] = token;
    }
    return fetch(url, {
      method,
      credentials: 'include',
      headers,
      body: options.body === undefined ? undefined : JSON.stringify(options.body),
    });
  };
  let response = await send(false);
  if (response.status === 403 && method !== 'GET') response = await send(true);
  if (response.status === 401) redirectToLogin();
  if (!response.ok) {
    let payload: any = null;
    try { payload = await response.json(); } catch { /* binary/empty error body */ }
    throw new ApiError(
      response.status,
      payload?.code ?? 'export_failed',
      payload?.detail ?? payload?.title ?? 'خروجی‌گیری ناموفق بود',
      normalizeErrors(payload?.errors),
    );
  }
  const blob = await response.blob();
  const filename = filenameFromContentDisposition(response.headers.get('Content-Disposition')) ?? options.fallbackFilename;
  const objectUrl = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = objectUrl;
  link.download = filename;
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(objectUrl);
  return filename;
}
