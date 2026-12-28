import { Alert } from 'antd';
import { CheckCircleOutlined, LoginOutlined, SafetyCertificateOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { api } from '../api';
import type { Meta } from '../types';
import { faNum } from '../utils';

const LOGIN_URL = '/api/v1/auth/login?returnUrl=/app/map';

function BrandMark() {
  return (
    <span className="login-logo" aria-hidden="true">
      <svg viewBox="0 0 48 48" width="40" height="40" fill="none">
        <path d="M24 5 8 18l6 22 10-7 10 7 6-22L24 5Z" fill="#ffffff" fillOpacity=".95" />
        <circle cx="24" cy="19" r="6" fill="#0b6272" />
        <path d="M24 5v8M8 18l10 4M40 18l-10 4M14 40l8-11M34 40l-8-11" stroke="#0b6272" strokeWidth="1.6" opacity=".55" />
      </svg>
    </span>
  );
}

function LoginReason({ reason }: { reason: string | null }) {
  if (reason === 'session-ended') {
    return (
      <Alert
        className="login-alert"
        type="warning"
        showIcon
        title="پایان نشست کاربری"
        description="نشست شما به پایان رسیده یا از سوی سامانه باطل شده است. برای ادامه کار، دوباره با حساب سازمانی خود وارد شوید."
      />
    );
  }
  if (reason === 'logout') {
    return (
      <Alert
        className="login-alert"
        type="success"
        showIcon
        title="با موفقیت خارج شدید"
        description="نشست شما در WebGIS بسته شد. برای استفاده دوباره باید مجدداً وارد شوید."
      />
    );
  }
  if (reason === 'forbidden') {
    return (
      <Alert
        className="login-alert"
        type="error"
        showIcon
        title="دسترسی غیرمجاز"
        description="حساب سازمانی شما مجوز استفاده از WebGIS را ندارد یا دسترسی آن محدود شده است. برای دریافت دسترسی با مدیر سامانه تماس بگیرید."
      />
    );
  }
  return null;
}

export default function LoginPage() {
  const { t } = useTranslation();
  const [params] = useSearchParams();
  const reason = params.get('reason');
  const metaQuery = useQuery({ queryKey: ['meta'], queryFn: () => api<Meta>('/api/v1/meta'), staleTime: 60_000 });
  const meta = metaQuery.data;
  const appTitle = meta?.appTitle || 'WebGIS | سامانه اطلاعات مکانی';
  const orgName = meta?.organizationName || 'سازمان';
  const year = faNum(new Date().getFullYear());

  return (
    <main className="login-page" dir="rtl">
      <div className="login-decor" aria-hidden="true" />
      <section className="login-shell" aria-label="ورود به WebGIS">
        <div className="login-hero">
          <div className="login-brand">
            <BrandMark />
            <div>
              <div className="login-brand-title">WebGIS</div>
              <div className="login-brand-sub">{t('appName')}</div>
            </div>
          </div>
          <h1 className="login-hero-title">{appTitle}</h1>
          <p className="login-hero-text">
            بستر یکپارچه مشاهده، ویرایش و انتشار داده‌های مکانی سازمان؛ با نقشه تعاملی، نسخه‌های خصوصی، گردش‌کار بازنگری و انتشار، گزارش‌های تحلیلی و داشبوردهای مدیریتی.
          </p>
          <ul className="login-features">
            <li><CheckCircleOutlined /> نمایش لایه‌ها و عوارض مکانی روی نقشه تعاملی</li>
            <li><CheckCircleOutlined /> ویرایش در نسخه خصوصی، رفع تعارض و انتشار کنترل‌شده</li>
            <li><CheckCircleOutlined /> گزارش‌های تحلیلی، داشبوردها و مدیریت دستگاه‌های سیار</li>
          </ul>
          <div className="login-hero-art" aria-hidden="true">
            <svg viewBox="0 0 420 150" preserveAspectRatio="none">
              <path d="M0 105 C60 70 90 120 150 88 S250 40 300 72 370 58 420 30" stroke="rgba(255,255,255,.35)" strokeWidth="2" fill="none" strokeDasharray="7 8" />
              <path d="M0 128 C80 100 150 140 210 110 S330 84 420 92" stroke="rgba(255,255,255,.18)" strokeWidth="1.5" fill="none" />
              <circle cx="150" cy="88" r="6" fill="#fff" />
              <circle cx="300" cy="72" r="6" fill="#fff" />
              <circle cx="150" cy="88" r="14" fill="none" stroke="rgba(255,255,255,.5)" strokeWidth="1.5" />
              <circle cx="300" cy="72" r="14" fill="none" stroke="rgba(255,255,255,.5)" strokeWidth="1.5" />
            </svg>
          </div>
        </div>

        <div className="login-panel">
          <div className="login-panel-head">
            <span className="login-org">{orgName}</span>
            {meta?.version ? <span className="login-version">نسخه {faNum(meta.version)}</span> : null}
          </div>
          <h2 className="login-panel-title">ورود به سامانه</h2>
          <p className="login-panel-sub">برای استفاده از WebGIS با حساب سازمانی خود وارد شوید.</p>

          <LoginReason reason={reason} />

          <a className="login-submit" href={LOGIN_URL}>
            <LoginOutlined />
            <span>{t('login.button')}</span>
          </a>

          <div className="login-note">
            <SafetyCertificateOutlined />
            <span>{t('login.noPassword')}</span>
          </div>

          {metaQuery.isError ? (
            <div className="login-meta-error">اطلاعات سازمان در حال حاضر در دسترس نیست؛ ورود همچنان از طریق UAMS امکان‌پذیر است.</div>
          ) : null}

          <div className="login-foot">
            <span>{orgName}</span>
            <span>© {year} · WebGIS</span>
          </div>
        </div>
      </section>
    </main>
  );
}
