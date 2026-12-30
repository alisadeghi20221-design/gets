import { Avatar, Badge, Button, Dropdown, Popover, Tag, Tooltip } from 'antd';
import type { MenuProps } from 'antd';
import {
  BellOutlined, BookOutlined, CheckOutlined, DownOutlined, EnvironmentOutlined, FilePdfOutlined, GlobalOutlined, LogoutOutlined, MenuOutlined,
  PlayCircleOutlined, QuestionCircleOutlined, ReadOutlined, SettingOutlined, TranslationOutlined, UserOutlined,
} from '@ant-design/icons';
import { useNavigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import type { Me, Meta } from '../../types';
import { SETTINGS_GROUPS, sectionLabel } from '../../workspace/settingsCatalog';
import { usePmStore } from '../../workspace/pmStore';
import { formatDateTime } from '../../utils';

interface Props {
  me?: Me; meta?: Meta; language: 'fa' | 'en'; onToggleLanguage: () => void; onLogout: () => void; loggingOut?: boolean;
  previousLogin?: string | null; title?: string; subtitle?: string; onToggleSidebar?: () => void;
}

export default function WorkspaceHeader({ me, meta, language, onToggleLanguage, onLogout, loggingOut, previousLogin, title, subtitle, onToggleSidebar }: Props) {
  const navigate = useNavigate();
  const { t } = useTranslation();
  const notifications = usePmStore((s) => s.notifications);
  const updateItem = usePmStore((s) => s.updateItem);
  const unread = notifications.filter((n) => !n.read).length;

  const settingsItems: MenuProps['items'] = SETTINGS_GROUPS.map((group) => ({
    key: group.key, label: group.label, icon: group.key === 'finance' ? <BookOutlined /> : group.key === 'technical' ? <SettingOutlined /> : group.key === 'base' ? <EnvironmentOutlined /> : <MenuOutlined />,
    children: group.sections.map((section) => ({ key: `settings:${section.key}`, label: <div className="header-menu-item"><strong>{section.label}</strong><small>{section.description}</small></div> })),
  }));
  const settingsMenu: MenuProps = {
    items: settingsItems, onClick: ({ key }) => { if (key.startsWith('settings:')) navigate(`/app/settings?section=${key.slice(9)}`); }, className: 'header-nested-menu',
  };

  const helpItems: MenuProps['items'] = [
    { key: 'guide', icon: <ReadOutlined />, label: 'راهنمای کاربر و مستندات' },
    { key: 'videos', icon: <PlayCircleOutlined />, label: 'آموزش‌ها و ویدیوها' },
    { key: 'standards', icon: <FilePdfOutlined />, label: 'استانداردها و دستورالعمل‌های بهره‌برداری' },
    { type: 'divider' },
    { key: 'about', icon: <QuestionCircleOutlined />, label: 'درباره سامانه' },
  ];
  const helpMenu: MenuProps = { items: helpItems, onClick: ({ key }) => navigate(`/app/help${key === 'guide' ? '' : `?tab=${key}`}`) };

  const notificationContent = (
    <div className="header-cartable">
      <div className="header-cartable-head"><strong><BellOutlined /> کارتابل اعلان‌ها</strong><Tag color={unread ? 'orange' : 'default'}>{unread} خوانده‌نشده</Tag></div>
      {notifications.length === 0 ? <p className="pm-muted">اعلانی وجود ندارد.</p> : notifications.map((n) => (
        <button key={n.id} type="button" className={`header-notification${n.read ? '' : ' unread'}`} onClick={() => { updateItem('notifications', n.id, { read: true }); if (n.kind === 'program') navigate('/app/map'); }}>
          <span className={`notification-dot kind-${n.kind}`} /><div><strong>{n.title}</strong><p>{n.text}</p><small>{formatDateTime(n.date, language)}</small></div>{n.read ? <CheckOutlined className="read-tick" /> : null}
        </button>
      ))}
      <Button size="small" type="link" onClick={() => { notifications.forEach((n) => { if (!n.read) updateItem('notifications', n.id, { read: true }); }); }}>خواندن همه</Button>
    </div>
  );

  return (
    <header className="ws-header">
      <div className="ws-header-brand">
        <button type="button" className="ws-brand-button" onClick={() => navigate('/app/map')} aria-label="بازگشت به میز کار نقشه">
          <span className="ws-brand-mark" aria-hidden="true"><svg viewBox="0 0 32 32" width="24" height="24" fill="none"><path d="M17.5 2 6.5 17h6.8L12 30l12.5-16.5h-7.2L17.5 2Z" fill="#F2B84B" /><circle cx="16" cy="16" r="14.5" stroke="rgba(255,255,255,.4)" /></svg></span>
          <span className="ws-brand-text"><strong>شرکت انتقال دانش صنعت انرژی برق</strong><small>{title ?? meta?.organizationName ?? 'سامانه یکپارچه مکانی انتقال، نگهداری و تعمیرات'}</small></span>
        </button>
        {subtitle ? <span className="ws-header-page-tag">{subtitle}</span> : null}
      </div>
      <div className="ws-header-actions">
        <Dropdown menu={settingsMenu} trigger={['click']} placement="bottomRight" overlayClassName="ws-dropdown-overlay">
          <Button type="text" className="ws-header-btn" icon={<SettingOutlined />} aria-label="منوی تنظیمات سامانه">تنظیمات <DownOutlined className="ws-caret" /></Button>
        </Dropdown>
        <Dropdown menu={helpMenu} trigger={['click']} placement="bottomRight" overlayClassName="ws-dropdown-overlay">
          <Button type="text" className="ws-header-btn" icon={<QuestionCircleOutlined />} aria-label="راهنما و آموزش">راهنما <DownOutlined className="ws-caret" /></Button>
        </Dropdown>
        <Popover content={notificationContent} title={null} trigger="click" placement="bottomRight" overlayClassName="ws-popover-overlay" arrow={false}>
          <Badge count={unread} size="small" offset={[-4, 4]}><Button type="text" className="ws-header-icon-btn" icon={<BellOutlined />} aria-label="کارتابل اعلان‌ها" /></Badge>
        </Popover>
        <Tooltip title={language === 'fa' ? 'Switch to English' : 'تغییر زبان به فارسی'}>
          <Button type="text" className="ws-header-btn" icon={<TranslationOutlined />} onClick={onToggleLanguage} aria-label={t('languageLabel')}>{language === 'en' ? 'فارسی' : 'English'}</Button>
        </Tooltip>
        <div className="ws-header-user">
          <Avatar size={34} icon={<UserOutlined />} style={{ background: '#0F8A76' }} />
          <div><strong>{me?.displayName || me?.username || 'مدیر ارشد'}</strong><small title={`${t('lastLogin')}: ${formatDateTime(previousLogin, language)}`}>{t('lastLogin')}: {previousLogin ? formatDateTime(previousLogin, language) : '—'}</small></div>
        </div>
        <Tooltip title={t('logout')}><Button type="text" className="ws-header-icon-btn logout" icon={<LogoutOutlined />} loading={loggingOut} onClick={onLogout} aria-label={t('logout')} /></Tooltip>
      </div>
    </header>
  );
}
