import type { ReactNode } from 'react';
import { Button, Tooltip } from 'antd';
import { CloseOutlined, FullscreenExitOutlined, FullscreenOutlined } from '@ant-design/icons';
import {
  AccountBookOutlined, AimOutlined, ApartmentOutlined, BarChartOutlined, CalendarOutlined, CloudDownloadOutlined, CompassOutlined, DiffOutlined,
  FileDoneOutlined, FileSearchOutlined, HistoryOutlined, InfoCircleOutlined, MobileOutlined, ProjectOutlined, TagOutlined, ThunderboltOutlined, WarningOutlined, AlertOutlined,
} from '@ant-design/icons';
import { useWorkspaceStore, type ToolKey } from '../../workspace/workspaceStore';
import ProgramsModule from '../../modules/pm/ProgramsModule';
import DisaReportModule from '../../modules/pm/DisaReportModule';
import TreeStructureModule from '../../modules/pm/TreeStructureModule';
import ServiceCollectionModule from '../../modules/pm/ServiceCollectionModule';
import TrackingModule from '../../modules/pm/TrackingModule';
import MobileModule from '../../modules/pm/MobileModule';
import InvoiceModule from '../../modules/pm/InvoiceModule';
import IncidentModule from '../../modules/pm/IncidentModule';
import ServiceReportModule from '../../modules/pm/ServiceReportModule';
import UpdateGisModule from '../../modules/pm/UpdateGisModule';
import DefectivenessModule from '../../modules/pm/DefectivenessModule';
import { ExportMobileTool, LabelingTool, MeasurementTool, TooltipTool } from '../../modules/gis/GisTools';
import ReportsPage from '../../pages/ReportsPage';
import DashboardsPage from '../../pages/DashboardsPage';
import AnalyticsModule from '../../modules/pm/AnalyticsModule';

interface Meta { title: string; sub: string; icon: ReactNode; wide?: boolean }
const META: Partial<Record<ToolKey, Meta>> = {
  workbench: { title: 'کارتابل بازدید آزمایشی و برنامه‌ها', sub: 'برنامه‌های بازدید و سرویس، گردش کار و کارتابل', icon: <CalendarOutlined />, wide: true },
  disaReport: { title: 'گزارش معایب خط', sub: 'معایب موجود و سرویس‌شده خطوط انتقال', icon: <AlertOutlined />, wide: true },
  disaReportPost: { title: 'گزارش معایب پست', sub: 'معایب تجهیزات پست انتقال', icon: <WarningOutlined />, wide: true },
  tree: { title: 'ساختار درختی', sub: 'مدیریت سلسله‌مراتب شبکه، خطوط و پست‌ها', icon: <ApartmentOutlined /> },
  serviceCollection: { title: 'مجموعه برنامه‌ها', sub: 'مدیریت مجموعه‌های سرویس و بازدید و منابع', icon: <ProjectOutlined />, wide: true },
  tracking: { title: 'مشاهده مسیر کاربر', sub: 'ردیابی مسیر میدانی اکیپ‌ها', icon: <AimOutlined />, wide: true },
  mobileImport: { title: 'ورود اطلاعات از موبایل', sub: 'بارگذاری و اعمال داده میدانی', icon: <CloudDownloadOutlined />, wide: true },
  mobileHistory: { title: 'تاریخچه ورود و خروج اطلاعات موبایل', sub: 'پیگیری تبادل داده با اپلیکیشن موبایل', icon: <HistoryOutlined />, wide: true },
  invoice: { title: 'صورت وضعیت تجمعی', sub: 'مدیریت مالی، امتیازدهی و گردش تایید صورت وضعیت‌ها', icon: <AccountBookOutlined />, wide: true },
  updateGis: { title: 'بررسی تغییرات اطلاعات پایه', sub: 'تایید یا رد تغییرات GIS دریافتی از موبایل و وب', icon: <DiffOutlined />, wide: true },
  reportsV2: { title: 'گزارشات تحلیلی', sub: 'داشبوردها و گزارش‌های مدیریتی', icon: <BarChartOutlined />, wide: true },
  incident: { title: 'گزارش حادثه', sub: 'ثبت، بررسی، نمایش روی نقشه و چاپ گزارش حوادث', icon: <ThunderboltOutlined />, wide: true },
  serviceReport: { title: 'گزارش وضعیت سرویس و تست پست', sub: 'درصد آمادگی پست‌ها و بی‌های انتقال', icon: <FileDoneOutlined />, wide: true },
  defectiveness: { title: 'گزارش نواقص', sub: 'تحلیل تجمیعی نواقص بر اساس سرشاخه، امور و اولویت', icon: <FileSearchOutlined />, wide: true },
  exportMobile: { title: 'خروجی به موبایل', sub: 'ایجاد بسته داده میدانی چندمرحله‌ای', icon: <MobileOutlined />, wide: true },
  measurement: { title: 'اندازه‌گیری', sub: 'فاصله، مساحت و موقعیت مکانی', icon: <CompassOutlined /> },
  labeling: { title: 'برچسب‌گذاری', sub: 'برچسب فیلد روی عوارض لایه', icon: <TagOutlined /> },
  tooltip: { title: 'تولتیپ', sub: 'اطلاعات شناور عارضه', icon: <InfoCircleOutlined /> },
  reports: { title: 'گزارشات سامانه سما', sub: 'گزارش‌های سازمانی بر اساس لایه‌ها و امور', icon: <BarChartOutlined />, wide: true },
};

export default function ToolWindow() {
  const { activeTool, closeTool, windowMaximized, setMaximized } = useWorkspaceStore();
  if (!activeTool) return null;
  const meta = META[activeTool];
  if (!meta) return null;
  const body: ReactNode = (() => {
    switch (activeTool) {
      case 'workbench': return <ProgramsModule />;
      case 'disaReport': return <DisaReportModule domain="line" />;
      case 'disaReportPost': return <DisaReportModule domain="post" />;
      case 'tree': return <TreeStructureModule variant="network" />;
      case 'defectiveness': return <DefectivenessModule />;
      case 'serviceCollection': return <ServiceCollectionModule />;
      case 'tracking': return <TrackingModule />;
      case 'mobileImport': return <MobileModule initialTab="import" />;
      case 'mobileHistory': return <MobileModule initialTab="importHistory" />;
      case 'invoice': return <InvoiceModule />;
      case 'updateGis': return <UpdateGisModule />;
      case 'incident': return <IncidentModule />;
      case 'serviceReport': return <ServiceReportModule />;
      case 'exportMobile': return <ExportMobileTool />;
      case 'measurement': return <MeasurementTool />;
      case 'labeling': return <LabelingTool />;
      case 'tooltip': return <TooltipTool />;
      case 'reports': return <ReportsPage />;
      case 'reportsV2': return <AnalyticsModule />;
      default: return null;
    }
  })();
  return (
    <section className={`ws-tool-window${windowMaximized ? ' maximized' : ''}${meta.wide ? ' wide' : ''}${['measurement', 'labeling', 'tooltip'].includes(activeTool) ? ' narrow' : ''}`} role="dialog" aria-label={meta.title}>
      <header className="ws-tool-head">
        <span className="ws-tool-head-icon">{meta.icon}</span>
        <div className="ws-tool-head-text"><h2>{meta.title}</h2><small>{meta.sub}</small></div>
        <Tooltip title={windowMaximized ? 'بازگردانی اندازه' : 'بزرگ‌نمایی پنجره'}><Button type="text" icon={windowMaximized ? <FullscreenExitOutlined /> : <FullscreenOutlined />} aria-label="اندازه پنجره" onClick={() => setMaximized(!windowMaximized)} /></Tooltip>
        <Button type="text" icon={<CloseOutlined />} aria-label="بستن پنجره" onClick={closeTool} />
      </header>
      <div className="ws-tool-body">{body}</div>
    </section>
  );
}
