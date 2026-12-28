import { useEffect, useMemo, useState } from 'react';
import { Avatar, Button, Card, Layout, Menu, Result, Spin, Tooltip } from 'antd';
import type { MenuProps } from 'antd';
import {
  AppstoreOutlined, BarChartOutlined, DesktopOutlined, EnvironmentOutlined, GlobalOutlined,
  LogoutOutlined, MenuFoldOutlined, MenuUnfoldOutlined, PartitionOutlined, PictureOutlined, ProfileOutlined, SwapOutlined, UserOutlined,
} from '@ant-design/icons';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Navigate, Outlet, Route, Routes, useLocation, useNavigate } from 'react-router-dom';
import * as signalR from '@microsoft/signalr';
import { useTranslation } from 'react-i18next';
import { api } from './api';
import type { Me, Meta } from './types';
import { PERM } from './types';
import { faNum, showApiError } from './utils';
import LoginPage from './pages/LoginPage';
import MapPage from './pages/MapPage';
import ProfilesPage from './pages/ProfilesPage';
import ReportsPage from './pages/ReportsPage';
import DashboardsPage from './pages/DashboardsPage';
import DevicesPage from './pages/DevicesPage';
import NetworkPage from './pages/NetworkPage';
import DataTransferPage from './pages/DataTransferPage';
import BasemapAdminPage from './pages/BasemapAdminPage';

const { Header, Sider, Content } = Layout;

/** Where a signed-in user can go given their permissions (first allowed page), or null if none. */
export function firstAllowedRoute(permissions?: Record<string, boolean>): string | null {
  if (permissions?.[PERM.MAP_VIEW]) return '/app/map';
  if (permissions?.[PERM.REPORTS_RUN]) return '/app/reports';
  if (permissions?.[PERM.DASHBOARDS_VIEW]) return '/app/dashboards';
  if (permissions?.[PERM.MAP_PROFILES]) return '/app/profiles';
  if (permissions?.[PERM.DEVICES_MANAGE]) return '/app/devices';
  return null;
}

function LoadingScreen() {
  return (
    <div className="full-center">
      <Spin size="large" tip="در حال بارگذاری…"><div style={{ height: 72, width: 160 }} /></Spin>
    </div>
  );
}

export function AccessDenied({ permissions }: { permissions?: Record<string, boolean> }) {
  const navigate = useNavigate();
  const target = firstAllowedRoute(permissions);
  return (
    <Card className="page-card">
      <Result
        status="403"
        title="دسترسی لازم را ندارید"
        subTitle="شما مجوز مشاهده این بخش را ندارید. در صورت نیاز، دسترسی خود را از مدیر سامانه درخواست کنید."
        extra={target ? <Button type="primary" onClick={() => navigate(target)}>رفتن به بخش مجاز</Button> : null}
      />
    </Card>
  );
}

function RequirePerm({ perm, children }: { perm: string; children: React.ReactNode }) {
  const meQuery = useQuery({ queryKey: ['me'], queryFn: () => api<Me>('/api/v1/me') });
  if (meQuery.isLoading) return <div className="center-pad"><Spin /></div>;
  if (meQuery.isError || !meQuery.data) {
    return <Result status="warning" title="اطلاعات نشست در دسترس نیست" subTitle="ارتباط با سامانه برقرار نشد. لطفاً دوباره تلاش کنید." />;
  }
  if (!meQuery.data.permissions?.[perm]) return <AccessDenied permissions={meQuery.data.permissions} />;
  return <>{children}</>;
}

function AppLayout() {
  const { t } = useTranslation();
  const location = useLocation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [loggingOut, setLoggingOut] = useState(false);
  const [navCollapsed, setNavCollapsed] = useState(() => {
    try { return localStorage.getItem('webgis.nav.collapsed') === '1'; } catch { return false; }
  });
  const setNavCollapsedPersisted = (value: boolean) => {
    setNavCollapsed(value);
    try { localStorage.setItem('webgis.nav.collapsed', value ? '1' : '0'); } catch { /* storage unavailable */ }
  };

  const meQuery = useQuery({ queryKey: ['me'], queryFn: () => api<Me>('/api/v1/me') });
  const metaQuery = useQuery({ queryKey: ['meta'], queryFn: () => api<Meta>('/api/v1/meta') });
  const me = meQuery.data;
  const meta = metaQuery.data;

  // Realtime session revocation: the hub event carries no identity data, it only invalidates this tab.
  useEffect(() => {
    if (!me?.sid) return;
    const connection = new signalR.HubConnectionBuilder()
      .withUrl('/hubs/session', { withCredentials: true })
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
      .configureLogging(signalR.LogLevel.None)
      .build();
    connection.on('SessionRevoked', () => {
      window.location.replace('/login?reason=session-ended');
    });
    connection.on('BasemapCatalogChanged', () => {
      void queryClient.invalidateQueries({ queryKey: ['basemaps'] });
      void queryClient.invalidateQueries({ queryKey: ['basemap-admin'] });
      void queryClient.invalidateQueries({ queryKey: ['catalog'] });
    });
    connection.onreconnected(() => {
      queryClient.invalidateQueries({ queryKey: ['me'] });
    });
    connection.start().catch(() => { /* every API call still validates the session online */ });
    return () => { void connection.stop(); };
  }, [me?.sid, queryClient]);

  // Presence heartbeat (60s) + activity touch (45s). The API helper handles 401 redirects.
  useEffect(() => {
    if (!me?.sid) return;
    const ping = (path: string) => {
      if (document.visibilityState !== 'visible') return;
      api(path, { method: 'POST' }).catch(() => { /* 401 is redirected by api(); transient errors are ignored */ });
    };
    const presence = window.setInterval(() => ping('/api/v1/sessions/presence'), 60_000);
    const touch = window.setInterval(() => ping('/api/v1/sessions/touch'), 45_000);
    return () => {
      window.clearInterval(presence);
      window.clearInterval(touch);
    };
  }, [me?.sid]);

  const permissions = me?.permissions;
  const navItems = useMemo<MenuProps['items']>(() => {
    const items: NonNullable<MenuProps['items']> = [];
    if (permissions?.[PERM.MAP_VIEW]) items.push({ key: '/app/map', icon: <GlobalOutlined />, label: t('nav.map') });
    if (permissions?.[PERM.MAP_PROFILES]) items.push({ key: '/app/profiles', icon: <ProfileOutlined />, label: t('nav.profiles') });
    if (permissions?.[PERM.ADMIN_LAYERS]) items.push({ key: '/app/basemaps', icon: <PictureOutlined />, label: 'مدیریت نقشه‌های پایه' });
    if (permissions?.[PERM.MAP_VIEW]) items.push({ key: '/app/data-transfer', icon: <SwapOutlined />, label: 'ورود و خروج داده' });
    if (permissions?.[PERM.NETWORK_TRACE]) items.push({ key: '/app/network', icon: <PartitionOutlined />, label: t('nav.network') });
    if (permissions?.[PERM.REPORTS_RUN]) items.push({ key: '/app/reports', icon: <BarChartOutlined />, label: t('nav.reports') });
    if (permissions?.[PERM.DASHBOARDS_VIEW]) items.push({ key: '/app/dashboards', icon: <AppstoreOutlined />, label: t('nav.dashboards') });
    if (permissions?.[PERM.DEVICES_MANAGE]) items.push({ key: '/app/devices', icon: <DesktopOutlined />, label: t('nav.devices') });
    return items;
  }, [permissions, t]);

  const logout = async () => {
    setLoggingOut(true);
    try {
      await api('/api/v1/auth/logout', { method: 'POST' });
      window.location.replace('/login?reason=logout');
    } catch (error) {
      showApiError(error);
      setLoggingOut(false);
    }
  };

  if (meQuery.isLoading || metaQuery.isLoading) return <LoadingScreen />;
  if (meQuery.isError || !me) {
    return (
      <div className="full-center">
        <Result status="warning" title="خطا در دریافت اطلاعات نشست" subTitle="ارتباط با سامانه برقرار نشد یا نشست شما پایان یافته است."
          extra={<Button type="primary" onClick={() => window.location.replace('/login')}>ورود مجدد</Button>} />
      </div>
    );
  }

  const isMap = location.pathname.startsWith('/app/map');
  const appTitle = meta?.appTitle || t('appName');

  return (
    <Layout className="app-shell">
      <Sider
        breakpoint="lg" collapsedWidth="0" width={232} className="app-sider" collapsible trigger={null}
        collapsed={navCollapsed}
        onBreakpoint={(broken) => { if (broken && !navCollapsed) setNavCollapsedPersisted(true); }}
      >
        <div className="brand-block">
          <span className="brand-logo" aria-hidden="true">
            <svg viewBox="0 0 32 32" width="30" height="30" fill="none">
              <path d="M16 3 5 12l4 15 7-5 7 5 4-15L16 3Z" fill="#0b6272" />
              <circle cx="16" cy="13" r="4" fill="#fff" />
              <path d="M16 3v5M5 12l6 3M27 12l-6 3M9 27l5-7M23 27l-5-7" stroke="#fff" strokeWidth="1.2" opacity=".65" />
            </svg>
          </span>
          <div>
            <div className="brand-title">WebGIS</div>
            <div className="brand-sub">{appTitle}</div>
          </div>
        </div>
        <Menu theme="dark" mode="inline" selectedKeys={[location.pathname]} items={navItems}
          onClick={({ key }) => navigate(key)} className="side-menu" aria-label="منوی اصلی" />
        <div className="sider-foot">
          <div>نشست سازمانی شما فعال است</div>
          <div className="sider-sub">{meta?.organizationName || 'سازمان'} · بازنگری داده {faNum(me.referenceRevision ?? 0)}</div>
        </div>
      </Sider>
      <Layout>
        <Header className="app-header">
          <div className="header-org">
            <Tooltip title={navCollapsed ? 'باز کردن منوی اصلی' : 'بستن منوی اصلی'}>
              <Button
                type="text" className="nav-collapse-btn" icon={navCollapsed ? <MenuUnfoldOutlined /> : <MenuFoldOutlined />}
                aria-label={navCollapsed ? 'باز کردن منوی اصلی' : 'بستن منوی اصلی'}
                onClick={() => setNavCollapsedPersisted(!navCollapsed)}
              >
                <span className="nav-collapse-label">{navCollapsed ? 'باز کردن منو' : 'بستن منو'}</span>
              </Button>
            </Tooltip>
            <EnvironmentOutlined className="header-org-icon" />
            <span className="org-name">{meta?.organizationName || 'سازمان'}</span>
            {meta?.version ? (
              <Tooltip title="نسخه نرمافزار WebGIS">
                <span className="version-chip">نسخه {faNum(meta.version)}</span>
              </Tooltip>
            ) : null}
          </div>
          <div className="header-actions">
            <div className="header-user">
              <Avatar size={34} icon={<UserOutlined />} style={{ background: '#0b6272' }} />
              <span className="user-trigger-text">
                <strong>{me.displayName || me.username}</strong>
                <small dir="ltr">{me.username}</small>
              </span>
            </div>
            <Button icon={<LogoutOutlined />} loading={loggingOut} onClick={() => { void logout(); }} className="logout-btn">{t('logout')}</Button>
          </div>
        </Header>
        <Content className={`app-content${isMap ? ' app-content--map' : ''}`}>
          <Outlet />
        </Content>
      </Layout>
    </Layout>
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
        <Route path="profiles" element={<RequirePerm perm={PERM.MAP_PROFILES}><ProfilesPage /></RequirePerm>} />
        <Route path="basemaps" element={<RequirePerm perm={PERM.ADMIN_LAYERS}><BasemapAdminPage /></RequirePerm>} />
        <Route path="data-transfer" element={<RequirePerm perm={PERM.MAP_VIEW}><DataTransferPage /></RequirePerm>} />
        <Route path="network" element={<RequirePerm perm={PERM.NETWORK_TRACE}><NetworkPage /></RequirePerm>} />
        <Route path="reports" element={<RequirePerm perm={PERM.REPORTS_RUN}><ReportsPage /></RequirePerm>} />
        <Route path="dashboards" element={<RequirePerm perm={PERM.DASHBOARDS_VIEW}><DashboardsPage /></RequirePerm>} />
        <Route path="devices" element={<RequirePerm perm={PERM.DEVICES_MANAGE}><DevicesPage /></RequirePerm>} />
        <Route path="access-denied" element={<AccessDeniedRoute />} />
        <Route path="*" element={<Navigate to="/app/map" replace />} />
      </Route>
      <Route path="*" element={<Navigate to="/app/map" replace />} />
    </Routes>
  );
}

function AccessDeniedRoute() {
  const meQuery = useQuery({ queryKey: ['me'], queryFn: () => api<Me>('/api/v1/me') });
  return <AccessDenied permissions={meQuery.data?.permissions} />;
}
