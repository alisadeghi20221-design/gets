import { useEffect, useMemo, useRef, useState } from 'react';
import { Alert, Avatar, Button, Card, Dropdown, Form, Input, Layout, Menu, Modal, Result, Spin, Tag, Tooltip, message } from 'antd';
import type { MenuProps } from 'antd';
import {
  ApartmentOutlined, TeamOutlined, PartitionOutlined, SafetyCertificateOutlined, CrownOutlined,
  DesktopOutlined, BarChartOutlined, SettingOutlined, FileTextOutlined, KeyOutlined,
  LogoutOutlined, QuestionCircleOutlined, DownOutlined, UserOutlined,
} from '@ant-design/icons';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Navigate, Outlet, Route, Routes, useLocation, useNavigate } from 'react-router-dom';
import * as signalR from '@microsoft/signalr';
import { api } from './api';
import type { Me, MenuResponse, Meta } from './types';
import { showApiError } from './utils';
import { useUiStore } from './store';
import ActivitiesPage from './pages/ActivitiesPage';
import UsersPage from './pages/UsersPage';
import GroupsPage from './pages/GroupsPage';
import RolesPage from './pages/RolesPage';
import ManagersPage from './pages/ManagersPage';
import SessionsPage from './pages/SessionsPage';
import SettingsPage from './pages/SettingsPage';
import ReportsPage from './pages/ReportsPage';

const { Header, Sider, Content } = Layout;

function broadcastAuthEvent(reason: string) {
  try {
    localStorage.setItem('uams.authEvent', JSON.stringify({ at: Date.now(), reason }));
  } catch { /* ignore storage failures */ }
}

function AppLayout() {
  const location = useLocation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const versionOpen = useUiStore((s) => s.versionOpen);
  const setVersionOpen = useUiStore((s) => s.setVersionOpen);
  const [passwordOpen, setPasswordOpen] = useState(false);
  const [passwordForm] = Form.useForm();
  const lastSentRef = useRef(0);

  const meQuery = useQuery({ queryKey: ['me'], queryFn: () => api<Me>('/api/v1/me') });
  const menuQuery = useQuery({ queryKey: ['menu'], queryFn: () => api<MenuResponse>('/api/v1/me/menu') });
  const metaQuery = useQuery({ queryKey: ['meta'], queryFn: () => api<Meta>('/api/v1/meta') });
  const me = meQuery.data;
  const menu = menuQuery.data;
  const meta = metaQuery.data;

  useEffect(() => {
    if (!me) return;
    const connection = new signalR.HubConnectionBuilder()
      .withUrl('/hubs/sessions', { withCredentials: true })
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
      .configureLogging(signalR.LogLevel.None)
      .build();
    connection.on('SessionRevoked', () => {
      broadcastAuthEvent('session-ended');
      window.location.replace('/login?reason=session-ended');
    });
    connection.onreconnected(() => {
      queryClient.invalidateQueries({ queryKey: ['me'] });
    });
    connection.start().catch(() => { /* next API call still validates the session online */ });
    return () => { void connection.stop(); };
  }, [me?.sessionId, queryClient]);

  useEffect(() => {
    if (!me) return;
    const idleMs = Math.max(1, me.idleTimeoutMinutes) * 60_000;
    if (!localStorage.getItem('uams.lastActivityAt')) localStorage.setItem('uams.lastActivityAt', String(Date.now()));
    const touch = () => {
      const now = Date.now();
      localStorage.setItem('uams.lastActivityAt', String(now));
      if (now - lastSentRef.current < 15_000) return;
      lastSentRef.current = now;
      api('/api/v1/sessions/touch', { method: 'POST' }).catch(() => {});
    };
    const events: Array<[string, EventListener]> = [];
    for (const name of ['pointerdown', 'keydown', 'touchstart', 'wheel']) {
      const listener: EventListener = () => touch();
      window.addEventListener(name, listener, { passive: true, capture: true });
      events.push([name, listener]);
    }
    const scrollListener: EventListener = () => touch();
    window.addEventListener('scroll', scrollListener, { passive: true, capture: true });
    events.push(['scroll', scrollListener]);
    const presence = window.setInterval(() => {
      if (document.visibilityState === 'visible') api('/api/v1/sessions/presence', { method: 'POST' }).catch(() => {});
    }, 60_000);
    const idleCheck = window.setInterval(() => {
      const last = Number(localStorage.getItem('uams.lastActivityAt') ?? Date.now());
      if (Date.now() - last >= idleMs) {
        broadcastAuthEvent('session-ended');
        window.location.replace('/login?reason=session-ended');
      }
    }, 10_000);
    const storageListener = (event: StorageEvent) => {
      if (event.key !== 'uams.authEvent' || !event.newValue) return;
      try {
        const payload = JSON.parse(event.newValue) as { reason?: string };
        window.location.replace(`/login?reason=${encodeURIComponent(payload.reason ?? 'session-ended')}`);
      } catch { /* ignore malformed values */ }
    };
    window.addEventListener('storage', storageListener);
    return () => {
      for (const [name, listener] of events) window.removeEventListener(name, listener, true);
      window.clearInterval(presence);
      window.clearInterval(idleCheck);
      window.removeEventListener('storage', storageListener);
    };
  }, [me?.sessionId, me?.idleTimeoutMinutes]);

  const hasMenu = (code: string) => !!menu?.visibleActivities.some((a) => a.code.toLowerCase() === code.toLowerCase());
  const canAdvancedReports = !!me?.isSuperAdmin || hasMenu('AdvancedReports');
  const canUsers = !!me?.isSuperAdmin || hasMenu('Users');
  const canGroups = !!me?.isSuperAdmin || hasMenu('Groups');
  const canRoles = !!me?.isSuperAdmin || hasMenu('Roles');
  const canManagers = !!me?.isSuperAdmin || hasMenu('Managers');
  const canSessions = !!me?.isSuperAdmin || hasMenu('ActiveSessions');

  const navItems = useMemo<MenuProps['items']>(() => {
    const items: NonNullable<MenuProps['items']> = [
      { key: '/app/activities', icon: <ApartmentOutlined />, label: 'فعالیت‌ها' },
    ];
    if (canUsers) items.push({ key: '/app/users', icon: <TeamOutlined />, label: 'کاربران' });
    if (canGroups) items.push({ key: '/app/groups', icon: <PartitionOutlined />, label: 'گروه‌ها' });
    if (canRoles) items.push({ key: '/app/roles', icon: <SafetyCertificateOutlined />, label: 'نقش‌ها' });
    if (canManagers) items.push({ key: '/app/managers', icon: <CrownOutlined />, label: 'مدیران' });
    if (canSessions) items.push({ key: '/app/sessions', icon: <DesktopOutlined />, label: 'نشست‌های فعال' });
    items.push({ key: '/app/reports', icon: canAdvancedReports ? <BarChartOutlined /> : <FileTextOutlined />, label: canAdvancedReports ? 'گزارش‌ها' : 'گزارش ورود و خروج من' });
    if (me?.isSuperAdmin) items.push({ key: '/app/settings', icon: <SettingOutlined />, label: 'تنظیمات' });
    return items;
  }, [me?.isSuperAdmin, canUsers, canGroups, canRoles, canManagers, canSessions, canAdvancedReports]);

  const logout = async () => {
    try {
      await api('/api/v1/auth/logout', { method: 'POST' });
    } catch (error) {
      showApiError(error);
    }
    broadcastAuthEvent('logout');
    window.location.replace('/login?reason=logout');
  };

  const submitPassword = async (values: any) => {
    try {
      await api('/api/v1/me/change-password', { method: 'POST', body: values });
      message.success('رمز عبور با موفقیت تغییر کرد؛ لطفاً دوباره وارد شوید');
      setPasswordOpen(false);
      passwordForm.resetFields();
      broadcastAuthEvent('password-changed');
      window.location.replace('/login?reason=password-changed');
    } catch (error) {
      showApiError(error);
    }
  };

  if (meQuery.isLoading || menuQuery.isLoading || metaQuery.isLoading) {
    return <div className="full-center"><Spin size="large" tip="در حال بارگذاری…"><div style={{ height: 70 }} /></Spin></div>;
  }
  if (meQuery.isError || menuQuery.isError || metaQuery.isError || !me || !menu || !meta) {
    return (
      <div className="full-center">
        <Result status="warning" title="خطا در دریافت اطلاعات نشست" subTitle="ارتباط با سامانه برقرار نشد یا نشست شما پایان یافته است."
          extra={<Button type="primary" onClick={() => window.location.replace('/login')}>ورود مجدد</Button>} />
      </div>
    );
  }

  const userMenu: MenuProps['items'] = [
    { key: 'info', disabled: true, label: <div className="user-menu-info"><strong>{me.displayName}</strong><span>{me.username} · {me.subsystemTitle}</span></div> },
    { type: 'divider' },
    ...(me.canChangeOwnPassword ? [{ key: 'password', icon: <KeyOutlined />, label: 'تغییر رمز عبور', onClick: () => setPasswordOpen(true) }] : []),
    { key: 'help', icon: <QuestionCircleOutlined />, label: <a href="/api/v1/help/uams" download="uams-help.md">راهنمای زیرسامانه</a> },
    { key: 'logout', icon: <LogoutOutlined />, danger: true, label: 'خروج', onClick: () => { void logout(); } },
  ];

  return (
    <Layout className="app-shell">
      <Sider breakpoint="lg" collapsedWidth="0" width={238} className="app-sider">
        <div className="brand-block">
          <img src={meta.logoUrl} alt="نشان سامانه" className="brand-logo" />
          <div>
            <div className="brand-title">UAMS</div>
            <div className="brand-sub">مدیریت دسترسی سازمانی</div>
          </div>
        </div>
        <Menu theme="dark" mode="inline" selectedKeys={[location.pathname]} items={navItems}
          onClick={({ key }) => navigate(key)} className="side-menu" />
        <div className="sider-foot">
          <div>نشست شما در این زیرسامانه فعال است</div>
          <div className="sider-sub">{menu.subsystem.title}</div>
        </div>
      </Sider>
      <Layout>
        <Header className="app-header">
          <div className="header-org">
            <span className="org-name">{meta.organizationName}</span>
            <button type="button" className="version-chip" onClick={() => setVersionOpen(true)} title="مشاهده توضیحات نسخه">
              نسخه {meta.version}
            </button>
          </div>
          <div className="header-actions">
            <a href="/api/v1/help/uams" download="uams-help.md" className="header-help"><QuestionCircleOutlined /> راهنما</a>
            <Dropdown menu={{ items: userMenu }} trigger={['click']} placement="bottomLeft">
              <button type="button" className="user-trigger">
                <Avatar size={36} icon={<UserOutlined />} style={{ background: '#0b6272' }} />
                <span className="user-trigger-text"><strong>{me.displayName}</strong><small>{me.username}</small></span>
                <DownOutlined style={{ fontSize: 10 }} />
              </button>
            </Dropdown>
          </div>
        </Header>
        <Content className="app-content">
          <Outlet />
        </Content>
      </Layout>

      <Modal open={versionOpen} onCancel={() => setVersionOpen(false)} footer={<Button onClick={() => setVersionOpen(false)}>بستن</Button>}
        title="توضیحات نسخه UAMS">
        <div className="version-modal">
          <div className="version-badge">نسخه {meta.version}</div>
          <p style={{ whiteSpace: 'pre-wrap', lineHeight: 2 }}>{meta.versionNotes || 'توضیحی برای این نسخه ثبت نشده است.'}</p>
          <Alert type="info" showIcon message={`سازمان: ${meta.organizationName}`} />
        </div>
      </Modal>

      <Modal open={passwordOpen} onCancel={() => setPasswordOpen(false)} title="تغییر رمز عبور" footer={null} destroyOnHidden>
        <p className="muted">برای تغییر رمز، ابتدا رمز فعلی خود را وارد کنید. با تغییر موفق رمز، همه نشست‌های شما در زیرسامانه‌ها پایان می‌یابد.</p>
        <Form form={passwordForm} layout="vertical" onFinish={submitPassword} requiredMark={false}>
          <Form.Item name="currentPassword" label="رمز عبور فعلی" rules={[{ required: true, message: 'رمز عبور فعلی را وارد کنید' }]}>
            <Input.Password autoComplete="current-password" />
          </Form.Item>
          <Form.Item name="newPassword" label="رمز عبور جدید" rules={[{ required: true, message: 'رمز عبور جدید را وارد کنید' }]}>
            <Input.Password autoComplete="new-password" />
          </Form.Item>
          <Form.Item name="confirmPassword" label="تکرار رمز عبور جدید" dependencies={['newPassword']} rules={[
            { required: true, message: 'تکرار رمز عبور جدید را وارد کنید' },
            ({ getFieldValue }) => ({ validator(_, value) { return !value || value === getFieldValue('newPassword') ? Promise.resolve() : Promise.reject(new Error('تکرار رمز با رمز جدید مطابقت ندارد')); } }),
          ]}>
            <Input.Password autoComplete="new-password" />
          </Form.Item>
          <div className="form-actions">
            <Button type="primary" htmlType="submit">تغییر رمز عبور</Button>
            <Button onClick={() => setPasswordOpen(false)}>انصراف</Button>
          </div>
        </Form>
      </Modal>
    </Layout>
  );
}

function AccessDeniedPage() {
  return (
    <Card className="page-card">
      <Result status="403" title="دسترسی لازم را ندارید" subTitle="شما دسترسی لازم را ندارید. لطفاً با مدیریت سایت تماس بگیرید."
        extra={<Button type="primary" onClick={() => window.location.replace('/login')}>بازگشت</Button>} />
    </Card>
  );
}

export default function App() {
  return (
    <Routes>
      <Route path="/" element={<Navigate to="/app/activities" replace />} />
      <Route path="/app" element={<AppLayout />}>
        <Route index element={<Navigate to="activities" replace />} />
        <Route path="activities" element={<ActivitiesPage />} />
        <Route path="users" element={<UsersPage />} />
        <Route path="groups" element={<GroupsPage />} />
        <Route path="roles" element={<RolesPage />} />
        <Route path="managers" element={<ManagersPage />} />
        <Route path="sessions" element={<SessionsPage />} />
        <Route path="settings" element={<SettingsPage />} />
        <Route path="reports" element={<ReportsPage />} />
        <Route path="access-denied" element={<AccessDeniedPage />} />
        <Route path="*" element={<Navigate to="/app/activities" replace />} />
      </Route>
      <Route path="*" element={<Navigate to="/app/activities" replace />} />
    </Routes>
  );
}
