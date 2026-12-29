import { useEffect, useState } from 'react';
import { Alert, Button, Input } from 'antd';
import { CheckCircleOutlined, LoginOutlined, MessageOutlined, SafetyCertificateOutlined, TranslationOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { api, ApiError } from '../api';
import type { Meta } from '../types';
import { formatDateTime } from '../utils';

interface CaptchaView { captchaId: string; imageDataUrl: string; expiresAtUtc?: string }
interface DirectAuthResult {
  succeeded: boolean; code?: string; message?: string; requiresTwoFactor?: boolean; challengeId?: string | null;
  captcha?: CaptchaView | null; waitSeconds?: number | null;
}

function BrandMark() {
  return (
    <span className="login-logo" aria-hidden="true">
      <svg viewBox="0 0 48 48" width="42" height="42" fill="none">
        <path d="M24 5 8 18l6 22 10-7 10 7 6-22L24 5Z" fill="#ffffff" fillOpacity=".96" />
        <circle cx="24" cy="19" r="6" fill="#0f766e" />
        <path d="M24 5v8M8 18l10 4M40 18l-10 4M14 40l8-11M34 40l-8-11" stroke="#0f766e" strokeWidth="1.6" opacity=".5" />
      </svg>
    </span>
  );
}

export default function LoginPage() {
  const { t, i18n } = useTranslation();
  const language = i18n.language === 'en' ? 'en' : 'fa';
  const [params] = useSearchParams();
  const reason = params.get('reason');
  const metaQuery = useQuery({ queryKey: ['meta'], queryFn: () => api<Meta>('/api/v1/meta'), staleTime: 60_000 });
  const meta = metaQuery.data;
  const appTitle = meta?.appTitle || 'WebGIS';
  const orgName = meta?.organizationName || t('orgFallback');
  const year = new Date().getFullYear();
  const lastLogin = (() => { try { return localStorage.getItem('webgis.lastLoginAt'); } catch { return null; } })();
  const yearText = language === 'en' ? String(year) : year.toLocaleString('fa-IR', { useGrouping: false });

  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [captcha, setCaptcha] = useState<CaptchaView | null>(null);
  const [captchaCode, setCaptchaCode] = useState('');
  const [otpChallenge, setOtpChallenge] = useState<string | null>(null);
  const [otpCode, setOtpCode] = useState('');
  const [otpMessage, setOtpMessage] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const loadCaptcha = async () => {
    try {
      const issued = await api<CaptchaView>('/api/v1/auth/captcha');
      if (issued?.captchaId && issued?.imageDataUrl) setCaptcha(issued);
      setCaptchaCode('');
    } catch { /* shown after the first submit attempt if needed */ }
  };

  useEffect(() => {
    let cancelled = false;
    void (async () => {
      try {
        const context = await api<{ captchaRequired?: boolean }>('/api/v1/auth/context?username=');
        if (!cancelled && context?.captchaRequired) await loadCaptcha();
      } catch { /* the login attempt will still request a captcha if UAMS requires one */ }
    })();
    return () => { cancelled = true; };
  }, []);

  const reasonAlert = reason === 'session-ended'
    ? { type: 'warning' as const, title: t('sessionEnded'), description: t('login.sessionEnded') }
    : reason === 'logout'
      ? { type: 'success' as const, title: t('logoutSuccess'), description: t('login.logout') }
      : reason === 'forbidden'
        ? { type: 'error' as const, title: t('accessDenied'), description: t('login.forbidden') }
        : null;

  const finishSignIn = () => {
    const requested = params.get('returnUrl');
    const target = requested && requested.startsWith('/app/') ? requested : '/app/map';
    window.location.replace(target);
  };

  const submitLogin = async (event?: React.FormEvent) => {
    event?.preventDefault();
    if (busy) return;
    if (!username.trim() || !password) { setError(language === 'en' ? 'Username and password are required.' : 'نام کاربری و رمز عبور را وارد کنید.'); return; }
    setBusy(true); setError(null);
    try {
      const result = await api<DirectAuthResult>('/api/v1/auth/direct-login', {
        method: 'POST',
        body: { username: username.trim(), password, captchaId: captcha?.captchaId, captchaCode: captcha ? captchaCode : undefined },
      });
      if (result.succeeded) { finishSignIn(); return; }
      if (result.requiresTwoFactor && result.challengeId) {
        setOtpChallenge(String(result.challengeId)); setOtpMessage(result.message ?? null); setOtpCode(''); setPassword(''); return;
      }
      if (result.captcha) { setCaptcha(result.captcha); setCaptchaCode(''); }
      if (result.code === 'captcha_required' || result.code === 'captcha_invalid') { if (!result.captcha) await loadCaptcha(); }
      setError(result.message ?? t('login.failed'));
    } catch (err) {
      setError(err instanceof ApiError ? err.message : err instanceof Error ? err.message : t('login.failed'));
    } finally { setBusy(false); }
  };

  const submitOtp = async (event?: React.FormEvent) => {
    event?.preventDefault();
    if (busy || !otpChallenge) return;
    if (!otpCode.trim()) { setError(language === 'en' ? 'Enter the SMS code.' : 'کد پیامکی را وارد کنید.'); return; }
    setBusy(true); setError(null);
    try {
      const result = await api<DirectAuthResult>('/api/v1/auth/direct-otp', { method: 'POST', body: { challengeId: otpChallenge, code: otpCode.trim() } });
      if (result.succeeded) { finishSignIn(); return; }
      if (result.code === 'otp_expired' || result.code === 'otp_invalid' && !result.challengeId) {
        setOtpChallenge(null); setOtpCode('');
        if (result.code === 'otp_expired') { await loadCaptcha(); setCaptcha(c => c); }
      }
      setError(result.message ?? t('login.failed'));
    } catch (err) {
      setError(err instanceof ApiError ? err.message : err instanceof Error ? err.message : t('login.failed'));
    } finally { setBusy(false); }
  };

  return (
    <main className="login-page">
      <div className="login-decor" aria-hidden="true" />
      <button type="button" className="login-lang" onClick={() => { void i18n.changeLanguage(language === 'en' ? 'fa' : 'en'); }}>
        <TranslationOutlined /> {t('language')}
      </button>
      <section className="login-shell" aria-label={t('login.title')}>
        <div className="login-hero">
          <div className="login-brand">
            <BrandMark />
            <div>
              <div className="login-brand-title">WebGIS</div>
              <div className="login-brand-sub">{t('appName')}</div>
            </div>
          </div>
          <h1 className="login-hero-title">{t('login.welcome')}</h1>
          <p className="login-hero-text">{t('login.heroText')}</p>
          <ul className="login-features">
            <li><CheckCircleOutlined /> {t('help.tip1')}</li>
            <li><CheckCircleOutlined /> {t('help.tip2')}</li>
            <li><CheckCircleOutlined /> {t('help.tip3')}</li>
          </ul>
          <div className="login-hero-art" aria-hidden="true">
            <svg viewBox="0 0 420 150" preserveAspectRatio="none">
              <path d="M0 105 C60 70 90 120 150 88 S250 40 300 72 370 58 420 30" stroke="rgba(255,255,255,.38)" strokeWidth="2" fill="none" strokeDasharray="7 8" />
              <path d="M0 128 C80 100 150 140 210 110 S330 84 420 92" stroke="rgba(255,255,255,.18)" strokeWidth="1.5" fill="none" />
              <circle cx="150" cy="88" r="6" fill="#fff" /><circle cx="300" cy="72" r="6" fill="#fff" />
              <circle cx="150" cy="88" r="14" fill="none" stroke="rgba(255,255,255,.5)" strokeWidth="1.5" />
              <circle cx="300" cy="72" r="14" fill="none" stroke="rgba(255,255,255,.5)" strokeWidth="1.5" />
            </svg>
          </div>
        </div>

        <div className="login-panel">
          <div className="login-panel-head">
            <span className="login-org">{orgName}</span>
            {meta?.version ? <span className="login-version">v{meta.version}</span> : null}
          </div>
          <h2 className="login-panel-title">{t('login.title')}</h2>
          <p className="login-panel-sub">{t('login.noPassword')}</p>

          {reasonAlert ? <Alert className="login-alert" type={reasonAlert.type} showIcon title={reasonAlert.title} description={reasonAlert.description} /> : null}
          {error ? <Alert className="login-alert" type="error" showIcon title={t('login.failed')} description={error} closable onClose={() => setError(null)} /> : null}

          {!otpChallenge ? (
            <form className="login-form" onSubmit={(event) => { void submitLogin(event); }} autoComplete="on">
              <div className="login-security-steps">
                <div className="login-security-step"><span><SafetyCertificateOutlined /></span><div><strong>{t('login.stepCaptcha')}</strong><small>CAPTCHA</small></div></div>
                <div className="login-security-step"><span><MessageOutlined /></span><div><strong>{t('login.stepOtp')}</strong><small>OTP · SMS</small></div></div>
              </div>
              <p className="login-steps-note">{t('login.stepNote')} {t('login.security')}</p>
              <label className="login-field" htmlFor="login-username"><span>{t('login.username')}</span><Input id="login-username" size="large" dir="ltr" value={username} autoComplete="username" placeholder={t('login.usernamePh')} onChange={(e) => setUsername(e.target.value)} autoFocus /></label>
              <label className="login-field" htmlFor="login-password"><span>{t('login.password')}</span><Input.Password id="login-password" size="large" dir="ltr" value={password} autoComplete="current-password" placeholder={t('login.passwordPh')} onChange={(e) => setPassword(e.target.value)} /></label>
              {captcha ? (
                <div className="login-captcha-row">
                  <label className="login-field" htmlFor="login-captcha"><span>{t('login.stepCaptcha')}</span><Input id="login-captcha" size="large" dir="ltr" value={captchaCode} maxLength={8} placeholder={t('login.captchaPlaceholder')} onChange={(e) => setCaptchaCode(e.target.value.toUpperCase())} /></label>
                  <button type="button" className="login-captcha-img" onClick={() => { void loadCaptcha(); }} title={t('login.captchaRefresh')} aria-label={t('login.captchaRefresh')}><img src={captcha.imageDataUrl} alt={t('login.stepCaptcha')} /></button>
                </div>
              ) : null}
              <Button className="login-submit" htmlType="submit" type="primary" size="large" block loading={busy} icon={<LoginOutlined />}>{busy ? t('login.busy') : t('login.submit')}</Button>
            </form>
          ) : (
            <form className="login-form" onSubmit={(event) => { void submitOtp(event); }}>
              <div className="login-otp-info"><MessageOutlined /><span>{otpMessage || t('login.stepOtp')}</span></div>
              <label className="login-field" htmlFor="login-otp"><span>{t('login.otpLabel')}</span><Input id="login-otp" size="large" dir="ltr" className="login-otp-input" value={otpCode} maxLength={6} inputMode="numeric" autoComplete="one-time-code" placeholder={t('login.otpPlaceholder')} onChange={(e) => setOtpCode(e.target.value.replace(/\D/g, ''))} autoFocus /></label>
              <Button className="login-submit" htmlType="submit" type="primary" size="large" block loading={busy} icon={<LoginOutlined />}>{t('login.otpSubmit')}</Button>
              <Button type="link" onClick={() => { setOtpChallenge(null); setOtpCode(''); setError(null); }}>{t('login.back')}</Button>
            </form>
          )}

          <div className="login-last">
            <span>{t('login.lastLogin')}</span>
            <strong dir="ltr">{lastLogin ? formatDateTime(lastLogin, language) : t('never')}</strong>
          </div>

          {metaQuery.isError ? <div className="login-meta-error">{t('login.metaError')}</div> : null}

          <div className="login-foot">
            <span>{orgName}</span>
            <span>© {yearText} · WebGIS</span>
          </div>
        </div>
      </section>
    </main>
  );
}
