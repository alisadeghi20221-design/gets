import { useEffect, useRef, useState } from 'react';
import { Button, Modal, Result, Spin } from 'antd';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Navigate, Outlet, Route, Routes, useLocation, useNavigate } from 'react-router-dom';
import * as signalR from '@microsoft/signalr';
import { useTranslation } from 'react-i18next';
import { api } from './api';
import type { Me, Meta } from './types';
import { PERM } from './types';
import { showApiError } from './utils';
import { shouldLogoutIdle, shouldWarnIdle } from './map/clientLogic';
import LoginPage from './pages/LoginPage';
import MapPage from './pages/MapPage';
import ReportsPage from './pages/ReportsPage';
import DashboardsPage from './pages/DashboardsPage';
import AnalyticsModule from './modules/pm/AnalyticsModule';
import BasemapAdminPage from './pages/BasemapAdminPage';
import HelpPage from './pages/HelpPage';
import SettingsPage from './pages/SettingsPage';
import WorkspaceHeader from './components/workspace/WorkspaceHeader';
import LauncherRail from './components/workspace/LauncherRail';
import ToolWindow from './components/workspace/ToolWindow';

const IDLE_TIMEOUT_MINUTES = 15;
const LAST_LOGIN_KEY = 'webgis.lastLoginAt';

export function firstAllowedRoute(permissions?: Record<string, boolean>): string | null {
  if (permissions?.[PERM.MAP_VIEW]) return '/app/map';
  if (permissions?.[PERM.REPORTS_RUN]) return '/app/reports';
  if (permissions?.[PERM.DASHBOARDS_VIEW]) return '/app/dashboards';
  if (permissions?.[PERM.MAP_PROFILES]) return '/app/map';
  if (permissions?.[PERM.ADMIN_LAYERS]) return '/app/basemaps';
  return '/app/help';
}

function LoadingScreen({ label }: { label: string }) {
  return (
    <div className="full-center">
      <Spin size="large" tip={label}><div style={{ height: 72, width: 180 }} /></Spin>
    </div>
  );
}

function RequirePerm({ perm, children }: { perm: string; children: React.ReactNode }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const meQuery = useQuery({ queryKey: ['me'], queryFn: () => api<Me>('/api/v1/me') });
  if (meQuery.isLoading) return <div className="center-pad"><Spin /></div>;
  if (meQuery.isError || !meQuery.data) {
    return (
      <Result status="warning" title={t('sessionError')} subTitle={t('sessionErrorSub')}
        extra={<Button type="primary" onClick={() => window.location.replace('/login')}>{t('loginAgain')}</Button>} />
    );
  }
  if (!meQuery.data.permissions?.[perm]) {
    const target = firstAllowedRoute(meQuery.data.permissions);
    return (
      <Result status="403" title={t('accessDenied')} subTitle={t('accessDeniedSub')}
        extra={target ? <Button type="primary" onClick={() => navigate(target)}>{t('goAllowed')}</Button> : null} />
    );
  }
  return <>{children}</>;
}

function AppLayout() {
  const { t, i18n } = useTranslation();
  const language = i18n.language === 'en' ? 'en' : 'fa';
  const location = useLocation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [loggingOut, setLoggingOut] = useState(false);
  const [navCollapsed, setNavCollapsed] = useState(() => {
    try { return localStorage.getItem('webgis.nav.collapsed') === '1' || window.innerWidth < 900; } catch { return false; }
  });
  const [idleWarning, setIdleWarning] = useState(false);
  const [idleSeconds, setIdleSeconds] = useState(60);
  const lastActivityRef = useRef(Date.now());
  const loggingOutRef = useRef(false);
  const previousLoginRef = useRef<string | null>((() => { try { return localStorage.getItem(LAST_LOGIN_KEY); } catch { return null; } })());
  const [previousLogin, setPreviousLogin] = useState<string | null>(previousLoginRef.current);
  const recordedSessionRef = useRef<string | null>(null);

  const meQuery = useQuery({ queryKey: ['me'], queryFn: () => api<Me>('/api/v1/me') });
  const metaQuery = useQuery({ queryKey: ['meta'], queryFn: () => api<Meta>('/api/v1/meta') });
  const me = meQuery.data;
  const meta = metaQuery.data;

  // SignalR keeps the tab informed when UAMS revokes the session from elsewhere.
  useEffect(() => {
    if (!me?.sid) return;
    const connection = new signalR.HubConnectionBuilder()
      .withUrl('/hubs/session', { withCredentials: true })
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
      .configureLogging(signalR.LogLevel.None)
      .build();
    connection.on('SessionRevoked', () => { window.location.replace('/login?reason=session-ended'); });
    connection.on('BasemapCatalogChanged', () => {
      void queryClient.invalidateQueries({ queryKey: ['basemaps'] });
      void queryClient.invalidateQueries({ queryKey: ['basemap-admin'] });
      void queryClient.invalidateQueries({ queryKey: ['catalog'] });
    });
    connection.onreconnected(() => { void queryClient.invalidateQueries({ queryKey: ['me'] }); });
    connection.start().catch(() => { /* every API call still validates the session online */ });
    return () => { void connection.stop(); };
  }, [me?.sid, queryClient]);

  // Record the previous successful sign-in once per application session and show it to the user.
  useEffect(() => {
    if (!me?.sid || recordedSessionRef.current === me.sid) return;
    recordedSessionRef.current = me.sid;
    setPreviousLogin(previousLoginRef.current);
    try { localStorage.setItem(LAST_LOGIN_KEY, new Date().toISOString()); } catch { /* storage unavailable */ }
  }, [me?.sid]);

  const signOutToLogin = async () => {
    if (loggingOutRef.current) return;
    loggingOutRef.current = true;
    setLoggingOut(true);
    try {
      await api('/api/v1/auth/logout', { method: 'POST' });
      window.location.replace('/login?reason=logout');
    } catch (error) {
      loggingOutRef.current = false;
      setLoggingOut(false);
      showApiError(error);
    }
  };
  const signOutRef = useRef(signOutToLogin);
  signOutRef.current = signOutToLogin;

  // Client-side inactivity protection (15 minutes) with a one-minute warning.
  useEffect(() => {
    if (!me?.sid) return;
    lastActivityRef.current = Date.now();
    let lastTouchSent = 0;
    const markActive = () => {
      lastActivityRef.current = Date.now();
      setIdleWarning(false);
      setIdleSeconds(60);
      const now = Date.now();
      if (now - lastTouchSent > 60_000 && document.visibilityState === 'visible') {
        lastTouchSent = now;
        api('/api/v1/sessions/touch', { method: 'POST' }).catch(() => { /* 401 is redirected by api() */ });
      }
    };
    const events: (keyof WindowEventMap)[] = ['pointerdown', 'keydown', 'wheel', 'touchstart'];
    events.forEach((name) => window.addEventListener(name, markActive, { passive: true }));
    const timer = window.setInterval(() => {
      const now = Date.now();
      if (shouldLogoutIdle(lastActivityRef.current, now, IDLE_TIMEOUT_MINUTES)) {
        void signOutRef.current();
      } else if (shouldWarnIdle(lastActivityRef.current, now, IDLE_TIMEOUT_MINUTES, 60)) {
        setIdleWarning(true);
        setIdleSeconds(Math.max(1, Math.ceil(((lastActivityRef.current + IDLE_TIMEOUT_MINUTES * 60_000) - now) / 1000)));
      } else {
        setIdleWarning(false);
      }
    }, 1000);
    return () => {
      events.forEach((name) => window.removeEventListener(name, markActive));
      window.clearInterval(timer);
    };
  }, [me?.sid]);

  const permissions = me?.permissions;
  const isMap = location.pathname.startsWith('/app/map');
  const pageTitles: Record<string, string> = { '/app/reports': 'گزارشات سازمانی', '/app/dashboards': 'داشبوردهای تحلیلی', '/app/help': 'راهنما، آموزش و استانداردها', '/app/basemaps': 'مدیریت نقشه‌های پایه', '/app/settings': 'تنظیمات سامانه' };
  const pageTitle = Object.entries(pageTitles).find(([path]) => location.pathname.startsWith(path))?.[1];
  const toggleLanguage = () => { void i18n.changeLanguage(language === 'en' ? 'fa' : 'en'); };
  if (meQuery.isLoading || metaQuery.isLoading) return <LoadingScreen label={t('loading')} />;
  if (meQuery.isError || !me) {
    return (
      <div className="full-center">
        <Result status="warning" title={t('sessionError')} subTitle={t('sessionErrorSub')}
          extra={<Button type="primary" onClick={() => window.location.replace('/login')}>{t('loginAgain')}</Button>} />
      </div>
    );
  }
  const header = <WorkspaceHeader me={me} meta={meta} language={language} onToggleLanguage={toggleLanguage} onLogout={() => { void signOutToLogin(); }} loggingOut={loggingOut} previousLogin={previousLogin} title={pageTitle ?? meta?.appTitle ?? 'سامانه یکپارچه مکانی انتقال، نگهداری و تعمیرات'} subtitle={pageTitle} />;
  const idleModal = (
    <Modal open={idleWarning} title={t('idle.title')} maskClosable={false} closable={false} keyboard={false}
      onCancel={() => { lastActivityRef.current = Date.now(); setIdleWarning(false); }} footer={[
        <Button key="out" danger loading={loggingOut} onClick={() => { void signOutToLogin(); }}>{t('idle.now')}</Button>,
        <Button key="stay" type="primary" onClick={() => { lastActivityRef.current = Date.now(); setIdleWarning(false); setIdleSeconds(60); }}>{t('idle.stay')}</Button>,
      ]}>
      <p>{t('idle.desc')}</p>
      <p className="idle-countdown"><strong>{language === 'en' ? idleSeconds : idleSeconds.toLocaleString('fa-IR')}</strong> {t('idle.remain')}</p>
    </Modal>
  );
  if (isMap) {
    if (!permissions?.[PERM.MAP_VIEW]) {
      const target = firstAllowedRoute(permissions);
      return <div className="ws-root nonmap-root">{header}<div className="ws-content"><Result status="403" title={t('accessDenied')} subTitle={t('accessDeniedSub')} extra={target ? <Button type="primary" onClick={() => window.location.assign(target)}>{t('goAllowed')}</Button> : null} /></div></div>;
    }
    return (
      <div className="ws-root workspace-root">
        {header}
        <div className="ws-body"><LauncherRail /><main className="ws-map-area"><MapPage embedded /></main><ToolWindow /></div>
        {idleModal}
      </div>
    );
  }
  return (
    <div className="ws-root nonmap-root">
      {header}
      <div className="ws-content"><Outlet /></div>
      {idleModal}
    </div>
  );
}

export default function App() {
  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />
      <Route path="/" element={<Navigate to="/app/map" replace />} />
      <Route path="/app" element={<AppLayout />}>
        <Route index element={<Navigate to="map" replace />} />
        <Route path="map" element={<RequirePerm perm={PERM.MAP_VIEW}><MapPage /></RequirePerm>} />
        <Route path="profiles" element={<Navigate to="/app/map" replace />} />
        <Route path="basemaps" element={<RequirePerm perm={PERM.ADMIN_LAYERS}><BasemapAdminPage /></RequirePerm>} />
        <Route path="reports" element={<RequirePerm perm={PERM.REPORTS_RUN}><ReportsPage /></RequirePerm>} />
        <Route path="dashboards" element={<RequirePerm perm={PERM.DASHBOARDS_VIEW}><AnalyticsModule /></RequirePerm>} />
        <Route path="help" element={<HelpPage />} />
        <Route path="settings" element={<SettingsPage />} />
        <Route path="access-denied" element={<Navigate to="/app/map" replace />} />
        <Route path="*" element={<Navigate to="/app/map" replace />} />
      </Route>
      <Route path="*" element={<Navigate to="/app/map" replace />} />
    </Routes>
  );
}
