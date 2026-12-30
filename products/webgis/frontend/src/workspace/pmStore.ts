import { create } from 'zustand';
import { persist } from 'zustand/middleware';

export type ProgramType = 'visit' | 'service';
export type ProgramStatus = 'draft' | 'pending' | 'in_progress' | 'done' | 'canceled' | 'returned';
export type WorkflowStatus = 'done' | 'current' | 'pending' | 'rejected';

export interface WorkflowStep { title: string; role: string; user: string; status: WorkflowStatus; date?: string; comment?: string }
export interface PmProgram {
  id: string; code: string; title: string; type: ProgramType; status: ProgramStatus; region: string; areaCode: string;
  contractor: string; unit: string; startDate: string; endDate: string; progress: number; defectCount: number; score: number;
  description: string; collectionId?: string; workflow: WorkflowStep[];
}
export interface ServiceCollection {
  id: string; code: string; name: string; type: string; nature: string; status: string; startDate: string; endDate: string;
  startDailyHour: string; endDailyHour: string; irregularWorkHours: boolean; requirePowerOff: boolean;
  transmissionDistribution: boolean; comment: string; programIds: string[];
}
export interface Defect {
  id: string; code: string; title: string; domain: 'line' | 'post'; priority: number; head: string; equipmentCode: string;
  equipmentName: string; areaCode: string; areaTitle: string; status: 'open' | 'in_service' | 'serviced' | 'closed' | 'canceled';
  visitUser: string; serviceUser: string; visitUnit: string; serviceUnit: string; visitContractor: string; serviceContractor: string;
  contract: string; sourceProgram: string; serviceProgram: string; visitDate: string; serviceDate: string; insertionMethod: string;
  operationsCount: number; servicedOperationsCount: number; operationsCost: number; goodsCount: number; goodsCost: number;
  description: string; lat: number; lon: number; featureId?: string;
}
export interface Incident {
  id: string; code: string; title: string; type: string; severity: 'low' | 'medium' | 'high' | 'critical'; status: 'open' | 'investigating' | 'closed';
  date: string; time: string; region: string; areaCode: string; equipment: string; featureId?: string; location: string; description: string;
  reporter: string; unit: string; attachment: string; lat: number; lon: number;
}
export interface InvoiceHistory { action: string; user: string; date: string; comment: string }
export interface Invoice {
  id: string; number: string; title: string; type: 'invoice' | 'aggregate'; contract: string; region: string; areaCode: string;
  status: 'draft' | 'submitted' | 'approved' | 'returned'; startDate: string; endDate: string; baseAmount: number; nightAmount: number;
  overtimeAmount: number; totalAmount: number; score: number; programIds: string[]; description: string; history: InvoiceHistory[];
}
export interface GisChange {
  id: string; rowGuid: string; operation: 'insert' | 'update' | 'delete'; layer: string; entity: string; entityEn: string; edsId: string;
  attrEn: string; attrFa: string; lastValue: string; newValue: string; date: string; x: number; y: number; status: 'pending' | 'approved' | 'rejected';
  createBy: string; uploadBy: string; programType: ProgramType | 'tree'; featureId?: string;
}
export interface MobileRecord {
  id: string; fileId: string; username: string; androidUser: string; fileName: string; programName: string; programType: ProgramType;
  direction: 'import' | 'export'; startDate: string; endDate: string; status: 'queued' | 'in_progress' | 'done' | 'failed';
  progress: number; count: number; visits: number; disaCount: number; opCount: number; featuresCount: number; mobileVersion: string;
}
export interface TrackPoint { lon: number; lat: number; time: string; speed: number; accuracy: number }
export interface TrackRecord { id: string; userId: string; user: string; unit: string; contractor: string; programId: string; programName: string; programType: ProgramType; startDate: string; endDate: string; points: TrackPoint[] }
export interface BayStatus {
  id: string; substationCode: string; substation: string; areaCode: string; bay: string; bayType: string; voltage: number;
  status: 'ready' | 'not_ready' | 'in_progress'; readiness: number; lastService: string; district: string; defects: number; tests: number; programName: string;
}
export interface PmDocument { id: string; entityType: string; entityId: string; title: string; fileName: string; date: string; user: string; size: string }
export interface NotificationItem { id: string; title: string; text: string; date: string; read: boolean; kind: 'program' | 'incident' | 'invoice' | 'defect' }
export interface ActivityLog { id: string; user: string; action: string; entity: string; date: string; ip: string }
export interface TreeItem { id: string; parentId: string | null; title: string; code: string; kind: 'network' | 'area' | 'line' | 'post' | 'bay' | 'equipment' | 'defect' | 'section'; meta?: string }
export interface SettingRow { id: string; [key: string]: any }

export interface PmState {
  programs: PmProgram[]; serviceCollections: ServiceCollection[]; defects: Defect[]; incidents: Incident[]; invoices: Invoice[];
  gisChanges: GisChange[]; mobileRecords: MobileRecord[]; tracks: TrackRecord[]; bays: BayStatus[]; documents: PmDocument[];
  notifications: NotificationItem[]; logs: ActivityLog[]; treeNodes: TreeItem[]; defectTreeNodes: TreeItem[]; settings: Record<string, SettingRow[]>;
  documentsTab: Record<string, number>;
  addItem: (collection: string, item: any) => void;
  updateItem: (collection: string, id: string, patch: any) => void;
  removeItem: (collection: string, id: string) => void;
  addSettingRow: (section: string, row: SettingRow) => void;
  updateSettingRow: (section: string, id: string, patch: Partial<SettingRow>) => void;
  removeSettingRow: (section: string, id: string) => void;
  addLog: (action: string, entity: string, user?: string) => void;
  resetAll: () => void;
}

const AREAS = [
  { code: 'AM-01', title: 'امور مرکزی تهران' }, { code: 'AM-02', title: 'امور شرق تهران' }, { code: 'AM-03', title: 'امور غرب تهران' },
];
const USERS = ['مهندس رضا محمدی', 'مهندس سارا احمدی', 'مهندس علی کریمی', 'مهندس مریم حسینی', 'مهندس حسین رضایی', 'مهندس نگار موسوی'];
const UNITS = ['اکیپ خط ۱', 'اکیپ خط ۲', 'اکیپ پست مرکزی', 'اکیپ پست شرق', 'اکیپ تست و راه‌اندازی', 'اکیپ تعمیرات اضطراری'];
const CONTRACTORS = ['پارس نیرو', 'توان‌گستر', 'مهندسی برق پایدار', 'آریا صنعت انرژی', 'سپهر انتقال'];
const CONTRACTS = ['قرارداد سرویس و نگهداری ۱۴۰۵', 'قرارداد بازدید و رفع عیب خطوط', 'قرارداد تست و راه‌اندازی پست‌ها'];
const HEADS_LINE = ['عیب عایق و مقره', 'عیب سازه و برج', 'عیب هادی و اتصالات', 'عیب فونداسیون', 'حریم و پوشش گیاهی'];
const HEADS_POST = ['عیب ترانسفورماتور قدرت', 'عیب کلید قدرت و سکسیونر', 'عیب سیستم کنترل و حفاظت', 'عیب سیستم زمین', 'عیب تجهیزات اندازه‌گیری'];
const LINE_DEFECTS = ['شکستگی زنجیره مقره', 'زنگ‌زدگی اعضای برج', 'سایش هادی در اسپن', 'نشست فونداسیون پایه', 'رشد پوشش گیاهی در حریم', 'آسیب اسپیسر و دمپر', 'شکاف در اتصال کلمپ', 'انحراف برج از محور'];
const POST_DEFECTS = ['نشتی روغن ترانسفورماتور', 'نقص مکانیزم کلید قدرت', 'خطای رله حفاظتی', 'افزایش مقاومت سیستم زمین', 'نقص ترانسفورماتور جریان', 'آلارم دمای روغن', 'خرابی سیستم تهویه باتری‌خانه', 'نقص مدار فرمان'];
const EQUIPMENT_LINE = ['دکل انتقال ۲۳۰ کیلوولت', 'خط انتقال ۴۰۰ کیلوولت', 'هادی ACSR', 'زنجیره مقره سیلیکونی'];
const EQUIPMENT_POST = ['ترانسفورماتور قدرت ۲۳۰/۶۳ کیلوولت', 'کلید قدرت GIS', 'سکسیونر خط', 'ترانس جریان', 'بانک خازنی'];
const INCIDENT_TYPES = ['قطع خط انتقال', 'آتش‌سوزی تجهیز', 'صدمه مکانیکی', 'ناهنجاری جوی', 'خطای حفاظتی', 'نقص تجهیز پست'];
const LINE_NAMES = ['خط ۴۰۰ کیلوولت مرکزی-شرق', 'خط ۲۳۰ کیلوولت غرب-مرکزی', 'خط ۴۰۰ کیلوولت شرق-غرب', 'خط ۲۳۰ کیلوولت پایداری'];
const POST_NAMES = ['پست ۴۰۰/۲۳۰ کیلوولت مرکزی', 'پست ۲۳۰/۶۳ کیلوولت شرق', 'پست ۴۰۰/۶۳ کیلوولت غرب', 'پست ۲۳۰/۶۳ کیلوولت ولایت'];

const iso = (d: number, m = 11) => `2026-${String(m).padStart(2, '0')}-${String(d).padStart(2, '0')}T08:30:00`;
const id = (prefix: string, n: number | string) => `${prefix}-${n}`;
const money = (n: number) => n;
const pick = <T,>(arr: T[], i: number) => arr[i % arr.length];

function seedPrograms(): PmProgram[] {
  const specs: Array<[ProgramType, string, string, ProgramStatus, number, number]> = [
    ['visit', 'بازدید دوره‌ای خط ۴۰۰ کیلوولت مرکزی-شرق', 'AM-01', 'in_progress', 62, 0],
    ['visit', 'بازدید ویژه پایه‌های خط ۲۳۰ کیلوولت غرب-مرکزی', 'AM-03', 'pending', 20, 0],
    ['service', 'سرویس و نگهداری ترانسفورماتورهای پست مرکزی', 'AM-01', 'in_progress', 70, 86],
    ['service', 'تست و راه‌اندازی کلیدهای GIS پست شرق', 'AM-02', 'done', 100, 94],
    ['visit', 'بازدید آزمایشی خطوط شرق تهران', 'AM-02', 'pending', 10, 0],
    ['service', 'تعمیرات اضطراری خط ۴۰۰ کیلوولت شرق-غرب', 'AM-02', 'returned', 45, 71],
    ['service', 'سرویس دوره‌ای بانک‌های خازنی پست غرب', 'AM-03', 'draft', 0, 0],
    ['visit', 'بازدید سالیانه حریم خطوط انتقال', 'AM-01', 'done', 100, 88],
  ];
  return specs.map((s, i) => {
    const [type, title, areaCode, status, progress, score] = s;
    const steps: WorkflowStep[] = [
      { title: type === 'visit' ? 'ثبت برنامه بازدید' : 'ثبت برنامه سرویس', role: 'کارشناس برنامه‌ریزی', user: USERS[0], status: 'done', date: iso(2 + i) },
      { title: 'تایید سرپرست امور', role: 'سرپرست امور', user: USERS[1], status: status === 'draft' ? 'pending' : 'done', date: status === 'draft' ? undefined : iso(4 + i) },
      { title: type === 'visit' ? 'اجرای بازدید میدانی' : 'اجرای سرویس و تست', role: 'اکیپ اجرایی', user: USERS[2], status: status === 'draft' || status === 'pending' ? 'pending' : status === 'returned' ? 'rejected' : status === 'done' ? 'done' : 'current', date: status === 'draft' || status === 'pending' ? undefined : iso(8 + i) },
      { title: 'بازبینی و تایید نهایی', role: 'مدیر بهره‌برداری', user: USERS[4], status: status === 'done' ? 'done' : 'pending', date: status === 'done' ? iso(18 + i) : undefined, comment: status === 'returned' ? 'نواقص گزارش بازبینی و جهت اصلاح بازگردانده شد.' : undefined },
    ];
    return {
      id: id('prg', i + 1), code: `${type === 'visit' ? 'VP' : 'SP'}-1405-${String(i + 101)}`, title, type, status, region: 'تهران', areaCode,
      contractor: pick(CONTRACTORS, i), unit: pick(UNITS, i), startDate: iso(1 + i), endDate: iso(12 + i),
      progress, defectCount: 2 + i, score, description: type === 'visit' ? 'بازدید میدانی خطوط و ثبت معایب در کارتابل موبایل' : 'انجام عملیات سرویس، تست و ثبت نتایج در چک‌لیست فنی',
      collectionId: type === 'service' ? id('col', (i % 3) + 1) : undefined, workflow: steps,
    };
  });
}

function seedCollections(): ServiceCollection[] {
  return [
    { id: 'col-1', code: 'SPC-1405-001', name: 'مجموعه سرویس ترانسفورماتورهای انتقال', type: 'سرویس دوره‌ای', nature: 'برنامه‌ریزی‌شده', status: 'approved', startDate: iso(1), endDate: iso(28), startDailyHour: '08:00', endDailyHour: '16:00', irregularWorkHours: false, requirePowerOff: true, transmissionDistribution: false, comment: 'نیازمند هماهنگی خروج ترانسفورماتور با مرکز دیسپاچینگ', programIds: ['prg-3', 'prg-7'] },
    { id: 'col-2', code: 'SPC-1405-002', name: 'مجموعه تست و راه‌اندازی پست‌های شرق', type: 'تست و راه‌اندازی', nature: 'موردی', status: 'monthly_approval', startDate: iso(3), endDate: iso(20), startDailyHour: '07:30', endDailyHour: '15:30', irregularWorkHours: true, requirePowerOff: false, transmissionDistribution: true, comment: 'هماهنگی با بهره‌برداری منطقه شرق', programIds: ['prg-4', 'prg-6'] },
    { id: 'col-3', code: 'SPC-1405-003', name: 'مجموعه بازدید خطوط و حریم', type: 'بازدید', nature: 'برنامه‌ریزی‌شده', status: 'draft', startDate: iso(5), endDate: iso(25), startDailyHour: '08:00', endDailyHour: '15:00', irregularWorkHours: false, requirePowerOff: false, transmissionDistribution: false, comment: '', programIds: ['prg-1', 'prg-2', 'prg-5'] },
    { id: 'col-4', code: 'SPC-1405-004', name: 'مجموعه تعمیرات اضطراری پاییز', type: 'تعمیرات', nature: 'فوق‌برنامه', status: 'completed', startDate: iso(9), endDate: iso(22), startDailyHour: '16:00', endDailyHour: '23:00', irregularWorkHours: true, requirePowerOff: true, transmissionDistribution: false, comment: 'تیم آماده‌باش شبانه', programIds: ['prg-6', 'prg-8'] },
  ];
}

function seedDefects(): Defect[] {
  const rows: Defect[] = [];
  for (let i = 0; i < 32; i++) {
    const domain: 'line' | 'post' = i < 18 ? 'line' : 'post';
    const area = pick(AREAS, i);
    const status = pick(['open', 'in_service', 'serviced', 'closed', 'open'] as Defect['status'][], i);
    const device = domain === 'line' ? pick(EQUIPMENT_LINE, i) : pick(EQUIPMENT_POST, i);
    const baseLat = 35.62 + (i % 6) * 0.035; const baseLon = 51.25 + (i % 5) * 0.06;
    rows.push({
      id: id('ds', i + 1), code: `D-${domain === 'line' ? 'L' : 'P'}-${String(1401 + i)}`, title: domain === 'line' ? pick(LINE_DEFECTS, i) : pick(POST_DEFECTS, i + 2), domain,
      priority: (i % 3) + 1, head: domain === 'line' ? pick(HEADS_LINE, i) : pick(HEADS_POST, i + 1), equipmentCode: `${domain === 'line' ? 'TL' : 'SS'}-${String(101 + (i % 12))}`,
      equipmentName: domain === 'line' ? pick(LINE_NAMES, i) : pick(POST_NAMES, i), areaCode: area.code, areaTitle: area.title, status,
      visitUser: pick(USERS, i), serviceUser: status === 'serviced' || status === 'closed' ? pick(USERS, i + 2) : '—', visitUnit: pick(UNITS, i), serviceUnit: status === 'serviced' || status === 'closed' ? pick(UNITS, i + 1) : '—',
      visitContractor: pick(CONTRACTORS, i), serviceContractor: status === 'serviced' || status === 'closed' ? pick(CONTRACTORS, i + 2) : '—', contract: pick(CONTRACTS, i), sourceProgram: `VP-1405-${101 + (i % 6)}`, serviceProgram: `SP-1405-${101 + (i % 6)}`,
      visitDate: iso(1 + (i % 20)), serviceDate: status === 'serviced' || status === 'closed' ? iso(3 + (i % 20)) : '', insertionMethod: pick(['موبایل - بازدید میدانی', 'وب - کارتابل', 'ورود دسته‌ای'], i),
      operationsCount: 1 + (i % 4), servicedOperationsCount: status === 'serviced' || status === 'closed' ? 1 + (i % 3) : 0, operationsCost: money((1 + (i % 4)) * 18500000),
      goodsCount: i % 3, goodsCost: money((i % 3) * 7200000), description: 'شرح عیب مشاهده‌شده در بازدید میدانی همراه با تصاویر پیوست ثبت شده است.', lat: baseLat, lon: baseLon, featureId: undefined,
    });
  }
  return rows;
}

function seedIncidents(): Incident[] {
  const titles = ['قطع خط ۴۰۰ کیلوولت مرکزی-شرق بر اثر صاعقه', 'نشتی روغن ترانسفورماتور پست شرق', 'آتش‌سوزی محدود در باتری‌خانه پست غرب', 'برخورد جرثقیل با دکل خط ۲۳۰ کیلوولت', 'عملکرد نامناسب رله دیستانس خط شرق-غرب', 'ورود شاخه درخت به حریم خط ولایت'];
  return titles.map((title, i) => ({
    id: id('inc', i + 1), code: `INC-1405-${String(31 + i)}`, title, type: pick(INCIDENT_TYPES, i), severity: pick(['medium', 'high', 'critical', 'low'] as Incident['severity'][], i + 1),
    status: pick(['open', 'investigating', 'closed'] as Incident['status'][], i), date: iso(3 + i * 2, 11), time: pick(['09:45', '13:20', '18:05', '02:30'], i), region: 'تهران', areaCode: pick(AREAS, i).code,
    equipment: pick([...EQUIPMENT_LINE, ...EQUIPMENT_POST], i), location: `${pick(['جاده مخصوص', 'بزرگراه خرازی', 'میدان ونک', 'جاده دماوند'], i)} - محدوده ${pick(AREAS, i).title}`, description: 'گزارش اولیه حادثه ثبت شد؛ تیم عملیاتی در محل حاضر و اقدامات ایمن‌سازی انجام شد.', reporter: pick(USERS, i), unit: pick(UNITS, i), attachment: `incident-${i + 1}.jpg`,
    lat: 35.66 + i * 0.03, lon: 51.3 + i * 0.045,
  }));
}

function seedInvoices(): Invoice[] {
  const specs: Array<[string, number, number, Invoice['status'], string]> = [
    ['صورت وضعیت دوره‌ای خطوط انتقال - آذر', 1850000000, 92, 'submitted', 'AM-01'],
    ['صورت وضعیت تعمیرات اضطراری پست شرق', 940000000, 78, 'approved', 'AM-02'],
    ['صورت وضعیت سرویس ترانسفورماتور مرکزی', 1420000000, 88, 'draft', 'AM-01'],
    ['صورت وضعیت بازدید و رفع عیب غرب', 680000000, 0, 'returned', 'AM-03'],
    ['صورت وضعیت تست و راه‌اندازی پست‌ها', 770000000, 95, 'approved', 'AM-02'],
  ];
  return specs.map((s, i) => {
    const [title, base, score, status, area] = s;
    const night = Math.round(base * 0.06); const ot = Math.round(base * 0.09);
    return {
      id: id('inv', i + 1), number: `INV-1405-${String(i + 1).padStart(3, '0')}`, title, type: 'invoice', contract: pick(CONTRACTS, i), region: 'تهران', areaCode: area, status,
      startDate: iso(1, 10 + (i % 2)), endDate: iso(25, 10 + (i % 2)), baseAmount: base, nightAmount: night, overtimeAmount: ot, totalAmount: base + night + ot,
      score, programIds: [id('prg', i + 1), id('prg', ((i + 1) % 8) + 1)], description: 'صورت وضعیت بر اساس برنامه‌های اجراشده و تایید کارفرما محاسبه شده است.',
      history: [{ action: 'ایجاد', user: USERS[0], date: iso(26, 10 + (i % 2)), comment: 'ثبت اولیه' }, { action: status === 'approved' ? 'تایید نهایی' : status === 'returned' ? 'اعلام نواقص' : 'ارسال به گردش کار', user: USERS[4], date: iso(27, 10 + (i % 2)), comment: status === 'returned' ? 'مدارک تکمیل نشده است.' : 'بررسی شد.' }],
    };
  });
}

function seedGisChanges(): GisChange[] {
  const ops: GisChange['operation'][] = ['insert', 'update', 'delete', 'update', 'insert', 'update', 'delete', 'insert', 'update', 'update'];
  return ops.map((operation, i) => {
    const domain = i % 2 === 0 ? 'tower' : 'line';
    return {
      id: id('chg', i + 1), rowGuid: `{${String(100000 + i).padStart(8, '0')}-A1B2-4C3D-9E8F-${String(123456789 + i)}}`, operation,
      layer: domain === 'tower' ? 'دکل‌های انتقال' : 'خطوط انتقال هوایی', entity: domain === 'tower' ? 'دکل انتقال' : 'خط هوایی', entityEn: domain === 'tower' ? 'Tower' : 'OverheadLine',
      edsId: `${domain === 'tower' ? 'TW' : 'LN'}-${String(201 + i)}`, attrEn: pick(['height_m', 'material', 'voltage_kv', 'length_km', 'state'], i), attrFa: pick(['ارتفاع دکل', 'جنس دکل', 'سطح ولتاژ', 'طول خط', 'وضعیت'], i),
      lastValue: pick(['42', 'steel', '230', '12.4', 'Active', 'concrete'], i), newValue: pick(['45', 'concrete', '400', '14.2', 'UnderReview', 'steel'], i), date: iso(2 + i, 12),
      x: 51.3 + i * 0.04, y: 35.65 + (i % 4) * 0.03, status: i > 6 ? 'approved' : 'pending', createBy: pick(USERS, i), uploadBy: pick(USERS, i + 1), programType: i % 3 === 0 ? 'tree' : i % 2 === 0 ? 'visit' : 'service',
    };
  });
}

function seedMobiles(): MobileRecord[] {
  return Array.from({ length: 8 }, (_, i) => {
    const direction: MobileRecord['direction'] = i % 2 === 0 ? 'import' : 'export';
    const status = pick(['done', 'done', 'in_progress', 'queued', 'failed'] as MobileRecord['status'][], i);
    const type: ProgramType = i % 3 === 0 ? 'service' : 'visit';
    return {
      id: id('mob', i + 1), fileId: `FILE-${String(2300 + i)}`, username: pick(USERS, i), androidUser: pick(USERS, i + 2), fileName: `mobile-${direction}-${String(101 + i)}.zip`, programName: `${type === 'visit' ? 'بازدید' : 'سرویس'} ${pick(LINE_NAMES, i)}`,
      programType: type, direction, startDate: iso(1 + i * 2, 12), endDate: `${iso(2 + i * 2, 12).slice(0, 10)}T16:45:00`, status, progress: status === 'done' ? 100 : status === 'in_progress' ? 55 : status === 'queued' ? 0 : 38, count: 1 + (i % 2),
      visits: 2 + (i % 7), disaCount: 1 + (i % 9), opCount: i % 6, featuresCount: i % 4, mobileVersion: '2.8.4',
    };
  });
}

function seedTracks(): TrackRecord[] {
  return [0, 1, 2, 3].map((i) => {
    const startLon = 51.28 + i * 0.05; const startLat = 35.64 + (i % 2) * 0.04;
    const points: TrackPoint[] = Array.from({ length: 10 }, (_, k) => ({
      lon: startLon + k * 0.013 + Math.sin(k + i) * 0.003, lat: startLat + k * 0.009 + Math.cos(k + i) * 0.003,
      time: `${String(8 + Math.floor(k / 3)).padStart(2, '0')}:${String((k * 7 + i * 3) % 60).padStart(2, '0')}`,
      speed: Number((24 + (k * 5 + i * 3) % 42).toFixed(1)), accuracy: 3 + ((k + i) % 8),
    }));
    const type: ProgramType = i % 2 === 0 ? 'visit' : 'service';
    return { id: id('trk', i + 1), userId: id('usr', 11 + i), user: pick(USERS, i), unit: pick(UNITS, i), contractor: pick(CONTRACTORS, i), programId: id('prg', i + 1), programName: ['بازدید دوره‌ای خط ۴۰۰ کیلوولت', 'سرویس ترانسفورماتورهای پست مرکزی', 'بازدید ویژه پایه‌های خط غرب', 'تست و راه‌اندازی کلیدهای GIS'][i], programType: type, startDate: iso(6 + i, 12), endDate: iso(6 + i, 12), points };
  });
}

function seedBays(): BayStatus[] {
  const subs = ['پست ۴۰۰/۲۳۰ کیلوولت مرکزی', 'پست ۲۳۰/۶۳ کیلوولت شرق', 'پست ۴۰۰/۶۳ کیلوولت غرب', 'پست ۲۳۰/۶۳ کیلوولت ولایت'];
  const types = ['خط ۴۰۰ کیلوولت', 'خط ۲۳۰ کیلوولت', 'ترانسفورماتور ۱', 'ترانسفورماتور ۲', 'اتصال طولی', 'بانک خازنی'];
  return Array.from({ length: 12 }, (_, i) => {
    const status = pick(['ready', 'ready', 'not_ready', 'in_progress'] as BayStatus['status'][], i);
    return { id: id('bay', i + 1), substationCode: `SS-${101 + (i % 4)}`, substation: pick(subs, i), areaCode: pick(AREAS, i).code, bay: `${pick(types, i)} ${String(Math.floor(i / 4) + 1)}`, bayType: pick(types, i), voltage: pick([400, 230, 63], i), status, readiness: status === 'ready' ? 92 + (i % 8) : status === 'in_progress' ? 55 + (i % 20) : 24 + (i % 20), lastService: iso(2 + (i % 20), 10 + (i % 2)), district: pick(['مرکزی', 'شرق', 'غرب'], i), defects: status === 'ready' ? 0 : 1 + (i % 4), tests: 4 + (i % 8), programName: `SP-1405-${101 + (i % 6)}` };
  });
}

function seedTree(): TreeItem[] {
  const nodes: TreeItem[] = [];
  nodes.push({ id: 'net-root', parentId: null, title: 'شبکه انتقال برق تهران', code: 'NET-TH', kind: 'network' });
  AREAS.forEach((area, ai) => {
    const aid = `node-area-${ai}`; nodes.push({ id: aid, parentId: 'net-root', title: area.title, code: area.code, kind: 'area' });
    for (let l = 0; l < 2; l++) {
      const lid = `node-line-${ai}-${l}`; nodes.push({ id: lid, parentId: aid, title: pick(LINE_NAMES, ai + l), code: `LINE-${area.code}-${l + 1}`, kind: 'line', meta: `${ai + l === 1 ? 400 : 230} کیلوولت` });
      for (let t = 0; t < 2; t++) nodes.push({ id: `node-tower-${ai}-${l}-${t}`, parentId: lid, title: `پایه شماره ${101 + ai * 20 + l * 8 + t}`, code: `TW-${ai}${l}${t}`, kind: 'equipment', meta: 'دکل انتقال' });
    }
    for (let s = 0; s < 1; s++) {
      const sid = `node-post-${ai}`; nodes.push({ id: sid, parentId: aid, title: pick(POST_NAMES, ai), code: `SS-${101 + ai}`, kind: 'post' });
      for (let b = 0; b < 2; b++) nodes.push({ id: `node-bay-${ai}-${b}`, parentId: sid, title: b === 0 ? 'بی خط ۴۰۰ کیلوولت' : 'بی ترانسفورماتور اصلی', code: `BAY-${ai + 1}${b + 1}`, kind: 'bay', meta: b === 0 ? 'خط' : 'ترانسفورماتور' });
    }
  });
  return nodes;
}

function seedDefectTree(): TreeItem[] {
  const roots: TreeItem[] = [
    { id: 'dt-line', parentId: null, title: 'معایب خطوط انتقال', code: 'DT-LINE', kind: 'section' },
    { id: 'dt-post', parentId: null, title: 'معایب تجهیزات پست', code: 'DT-POST', kind: 'section' },
  ];
  HEADS_LINE.forEach((head, i) => {
    const hid = `dt-lh-${i}`; roots.push({ id: hid, parentId: 'dt-line', title: head, code: `DLH-${i + 1}`, kind: 'defect' });
    LINE_DEFECTS.slice(i, i + 2).forEach((d, k) => roots.push({ id: `dt-ld-${i}-${k}`, parentId: hid, title: d, code: `DLD-${i + 1}${k + 1}`, kind: 'defect', meta: ['کم', 'متوسط', 'زیاد'][k % 3] }));
  });
  HEADS_POST.forEach((head, i) => {
    const hid = `dt-ph-${i}`; roots.push({ id: hid, parentId: 'dt-post', title: head, code: `DPH-${i + 1}`, kind: 'defect' });
    POST_DEFECTS.slice(i, i + 2).forEach((d, k) => roots.push({ id: `dt-pd-${i}-${k}`, parentId: hid, title: d, code: `DPD-${i + 1}${k + 1}`, kind: 'defect', meta: ['کم', 'متوسط', 'زیاد'][(k + 1) % 3] }));
  });
  return roots;
}

function seedDocs(): PmDocument[] {
  const types = ['feature', 'incident', 'defect', 'program'];
  return Array.from({ length: 12 }, (_, i) => ({ id: id('doc', i + 1), entityType: pick(types, i), entityId: i % 4 === 0 ? id('inc', (i % 6) + 1) : i % 4 === 1 ? id('ds', (i % 20) + 1) : i % 4 === 2 ? id('prg', (i % 8) + 1) : 'TW-101', title: pick(['صورت‌جلسه بازدید', 'گزارش تست عایقی', 'دستورالعمل ایمنی', 'نقشه اصلاحی', 'عکس عیب'], i), fileName: `${pick(['report', 'checklist', 'photo', 'instruction'], i)}-${i + 1}.${i % 3 === 0 ? 'pdf' : 'jpg'}`, date: iso(3 + i, 12), user: pick(USERS, i), size: `${400 + i * 170} KB` }));
}

function initialSettings(): Record<string, SettingRow[]> {
  const dims: Record<string, Array<[string, string[]]>> = {
    contractors: [['نام پیمانکار', ['پارس نیرو', 'توان‌گستر', 'آریا صنعت انرژی', 'سپهر انتقال']], ['کد اقتصادی', ['۱۴۰۰۱۲۳۴', '۱۴۰۰۵۶۷۸', '۱۴۰۰۹۱۲۳', '۱۴۰۰۴۵۶۷']], ['مدیر عامل', ['مهندس کاوه رضایی', 'مهندس بابک نوری', 'مهندس فرهاد امینی', 'مهندس رامین مرادی']]],
    units: [['نام اکیپ', ['اکیپ خط ۱', 'اکیپ خط ۲', 'اکیپ پست مرکزی', 'اکیپ پست شرق', 'اکیپ تست و راه‌اندازی']], ['نوع', ['خط انتقال', 'خط انتقال', 'پست', 'پست', 'تست']], ['پیمانکار', ['پارس نیرو', 'توان‌گستر', 'آریا صنعت انرژی', 'سپهر انتقال', 'توان‌گستر']]],
    contracts: [['شماره قرارداد', ['CN-1405-01', 'CN-1405-02', 'CN-1404-11']], ['عنوان', ['سرویس و نگهداری خطوط', 'تست و راه‌اندازی پست‌ها', 'تعمیرات اضطراری']], ['پیمانکار', ['پارس نیرو', 'توان‌گستر', 'آریا صنعت انرژی']], ['مبلغ (ریال)', ['۱٬۸۵۰٬۰۰۰٬۰۰۰', '۹۴۰٬۰۰۰٬۰۰۰', '۶۸۰٬۰۰۰٬۰۰۰']]],
    classes: [['نام کلاس', ['ترانسفورماتور قدرت', 'خط انتقال هوایی', 'دکل انتقال', 'کلید قدرت', 'بانک خازنی']], ['کد', ['CLS-TR', 'CLS-LN', 'CLS-TW', 'CLS-CB', 'CLS-CAP']]],
    equipment: [['نام تجهیز', ['ترانسفورماتور ۲۳۰/۶۳', 'خط ۴۰۰ کیلوولت', 'دکل انتقال', 'کلید GIS', 'ترانس جریان']], ['کلاس', ['ترانسفورماتور قدرت', 'خط انتقال هوایی', 'دکل انتقال', 'کلید قدرت', 'تجهیزات اندازه‌گیری']]],
    heads: [['نام سرشاخه', [...HEADS_LINE, ...HEADS_POST]], ['نوع تجهیز', ['خط', 'خط', 'خط', 'خط', 'خط', 'پست', 'پست', 'پست', 'پست', 'پست']]],
    services: [['نام سرویس', ['سرویس دوره‌ای', 'بازدید میدانی', 'تست عایقی', 'راه‌اندازی', 'تعمیرات اضطراری']], ['نوع', ['سرویس', 'بازدید', 'تست', 'تست', 'تعمیر']]],
    visits: [['نام بازدید', ['بازدید دوره‌ای', 'بازدید فوق‌برنامه', 'بازدید حریم', 'بازدید پایه‌ها']], ['نوع', ['دوره‌ای', 'فوق‌برنامه', 'تخصصی', 'تخصصی']]],
    goods: [['نام کالا', ['مقره سیلیکونی', 'هادی ACSR', 'کلید قدرت GIS', 'رله حفاظتی', 'روغن ترانس']], ['واحد', ['عدد', 'متر', 'دستگاه', 'عدد', 'لیتر']]],
    humanResources: [['نام و نام خانوادگی', ['مهندس رضا محمدی', 'مهندس سارا احمدی', 'مهندس علی کریمی', 'مهندس مریم حسینی']], ['سمت', ['کارشناس بازدید', 'سرپرست امور', 'کارشناس سرویس', 'مدیر بهره‌برداری']]],
    machinery: [['نام تجهیز', ['دوربین حرارتی', 'تستر عایق', 'مولتی‌متر دیجیتال', 'تراز لیزری']], ['کد اموال', ['M-101', 'M-205', 'M-310', 'M-402']]],
    priceLists: [['عنوان فهرست بها', ['فهرست بهای سال ۱۴۰۵', 'فهرست بهای تجهیزات', 'فهرست بهای تست']], ['سال', ['۱۴۰۵', '۱۴۰۵', '۱۴۰۴']]],
    workflows: [['نام فرآیند', ['چرخه بازدید و سرویس', 'چرخه صورت وضعیت', 'چرخه گزارش حادثه']], ['مراحل', ['ثبت ← بررسی ← تایید ← اجرا ← خاتمه', 'ثبت ← بررسی مالی ← تایید ← پرداخت', 'ثبت ← بررسی فنی ← خاتمه']]],
    regions: [['نام امور', AREAS.map((a) => a.title)], ['کد', AREAS.map((a) => a.code)], ['استان', ['تهران', 'تهران', 'تهران']]],
    departments: [['نام اداره', ['اداره بهره‌برداری خطوط', 'اداره بهره‌برداری پست‌ها', 'اداره تست و راه‌اندازی']], ['امور', ['امور مرکزی تهران', 'امور شرق تهران', 'امور غرب تهران']]],
    provinces: [['نام استان', ['تهران', 'البرز', 'قزوین']], ['کد', ['THR', 'ALB', 'QZV']]],
    imei: [['IMEI', ['358912345678901', '358912345678902', '358912345678903']], ['نام دستگاه', ['تبلت بازدید ۱', 'تبلت سرویس ۲', 'تبلت پست ۳']]],
    nightShift: [['عنوان', ['شب‌کاری عادی', 'تعطیل‌کاری', 'فوق‌برنامه']], ['ضریب', ['۱.۴', '۱.۶', '۱.۸']]],
    extracurricular: [['عنوان', ['تعمیرات اضطراری', 'بازدید ویژه', 'تست خارج از برنامه']]],
    points: [['نام نقطه', ['پست مرکزی', 'پست شرق', 'پست غرب', 'دکل ۱۰۱']], ['نوع', ['پست', 'پست', 'پست', 'دکل']]],
    entities: [['نام موجودیت', ['دکل انتقال', 'خط هوایی', 'پست انتقال', 'ترانسفورماتور']], ['نام انگلیسی', ['Tower', 'OverheadLine', 'Substation', 'Transformer']]],
    periodicServices: [['عنوان', ['بازدید دوره‌ای فیدر', 'تست دوره‌ای ترانس', 'سرویس کلید']], ['دوره (ماه)', ['۳', '۶', '۱۲']]],
    spatialSettings: [['پارامتر', ['نزدیکی به تجهیز (متر)', 'الزام GPS', 'تلورانس رسم', 'رمزگذاری خودکار']], ['مقدار', ['۱۵', 'خیر', '۸', 'بله']]],
    quickSearch: [['ترتیب', ['۱', '۲', '۳', '۴']], ['فیلد', ['کد تجهیز', 'نام امور', 'نوع', 'وضعیت']]],
    mobileExport: [['پارامتر', ['اعتبار پیش‌فرض نقشه (روز)', 'حجم مجاز (مگابایت)', 'فشرده‌سازی']], ['مقدار', ['۳۰', '۵۰', 'فعال']]],
    logs: [['کاربر', ['مهندس رضا محمدی', 'مهندس سارا احمدی', 'مهندس علی کریمی']], ['عملیات', ['ورود به سامانه', 'ثبت برنامه بازدید', 'تایید صورت وضعیت']], ['تاریخ', [iso(1), iso(3), iso(5)]]],
    restoreRecords: [['فایل', ['restore-1405-01.xlsx', 'restore-1405-02.xlsx']], ['وضعیت', ['انجام شده', 'در انتظار']]],
    jobTitles: [['عنوان شغلی', ['کارشناس بازدید خطوط', 'کارشناس سرویس پست', 'سرپرست اکیپ', 'کارشناس تست و راه‌اندازی']], ['گروه شغلی', ['فنی', 'فنی', 'مدیریتی', 'فنی']]],
    personalRanks: [['رتبه', ['کارشناس', 'کارشناس ارشد', 'سرپرست', 'مدیر']], ['ضریب', ['۱', '۱.۲', '۱.۳۵', '۱.۵']]],
    fieldsOfStudy: [['رشته تحصیلی', ['مهندسی برق - قدرت', 'مهندسی برق - کنترل', 'مهندسی مکانیک', 'مهندسی ایمنی صنعتی']]],
    priceListSeasons: [['فصل', ['بهار ۱۴۰۵', 'تابستان ۱۴۰۵', 'پاییز ۱۴۰۵', 'زمستان ۱۴۰۵']], ['ضریب فصلی', ['۱', '۱.۰۲', '۱.۰۳', '۱.۰۵']]],
    priceListCoefficients: [['عنوان ضریب', ['ضریب ارتفاع', 'ضریب شرایط جوی', 'ضریب شب‌کاری', 'ضریب منطقه‌ای']], ['ضریب', ['۱.۱', '۱.۱۵', '۱.۴', '۱.۰۵']]],
    priceListColumns: [['نام ستون', ['شرح عملیات', 'واحد', 'مقدار', 'قیمت واحد', 'ضریب']], ['نوع داده', ['متن', 'متن', 'عدد', 'عدد', 'عدد']]],
    priceListDomains: [['دامنه', ['واحد سنجش', 'نوع تجهیز', 'سطح ولتاژ']], ['مقادیر', ['عدد، متر، کیلوگرم', 'خط، ترانس، کلید', '۶۳، ۲۳۰، ۴۰۰']]],
    countUnits: [['نام واحد', ['عدد', 'متر', 'کیلومتر', 'دستگاه', 'ساعت']], ['نماد', ['عد', 'م', 'کم', 'دس', 'س']]],
    ranks: [['نام رتبه', ['رتبه ۱', 'رتبه ۲', 'رتبه ۳', 'رتبه ۴']], ['حداقل امتیاز', ['۵۰', '۶۵', '۷۵', '۸۵']]],
    priceListRows: [['کد ردیف', ['PL-001', 'PL-002', 'PL-003', 'PL-004']], ['شرح', ['سرویس ترانسفورماتور قدرت', 'تست عایقی خط انتقال', 'تعویض مقره', 'راه‌اندازی کلید GIS']], ['قیمت واحد (ریال)', ['۱۸۰٬۰۰۰٬۰۰۰', '۹۵٬۰۰۰٬۰۰۰', '۴۵٬۰۰۰٬۰۰۰', '۱۲۰٬۰۰۰٬۰۰۰']]],
    labs: [['نام آزمایشگاه', ['آزمایشگاه عایق', 'آزمایشگاه روغن', 'آزمایشگاه رله و حفاظت']], ['کد', ['LAB-01', 'LAB-02', 'LAB-03']]],
    instruments: [['نام دستگاه', ['تستر عایق ۵ کیلوولت', 'آنالیز گاز محلول', 'تستر رله ثانویه', 'دوربین حرارتی']], ['آزمایشگاه', ['آزمایشگاه عایق', 'آزمایشگاه روغن', 'آزمایشگاه رله و حفاظت', 'آزمایشگاه عایق']]],
    equipmentQuality: [['عنوان', ['کیفیت عایقی', 'کیفیت روغن', 'کیفیت اتصالات', 'کیفیت سیستم زمین']], ['معیار', ['مقاومت عایقی > ۵ گیگااهم', 'رطوبت < ۱۵ ppm', 'مقاومت تماس < ۲۰ میکرواهم', 'مقاومت زمین < ۱ اهم']]],
    testSheetOperations: [['کد برگه تست', ['TS-001', 'TS-002', 'TS-003']], ['عنوان', ['تست راه‌اندازی ترانس', 'تست دوره‌ای کلید قدرت', 'تست حفاظت دیستانس']]],
    circuitBays: [['نام بی', ['بی خط ۴۰۰ کیلوولت', 'بی ترانسفورماتور ۱', 'بی ترانسفورماتور ۲', 'بی اتصال طولی']], ['نوع', ['خط', 'ترانسفورماتور', 'ترانسفورماتور', 'اتصال طولی']]],
    safetyCertificates: [['شماره گواهی', ['SC-1405-01', 'SC-1405-02', 'SC-1405-03']], ['عنوان', ['ایمنی کار در ارتفاع', 'ایمنی برق‌گرفتگی', 'کمک‌های اولیه']]],
    featureCalibrations: [['نام تجهیز', ['ترانسفورماتور قدرت', 'کلید GIS', 'دکل انتقال']], ['کالیبراسیون', ['سالانه', 'شش‌ماهه', 'دو ساله']]],
  };
  const out: Record<string, SettingRow[]> = {};
  for (const [key, columns] of Object.entries(dims)) {
    const count = columns[0][1].length;
    out[key] = Array.from({ length: count }, (_, i) => {
      const row: SettingRow = { id: `${key}-${i + 1}` };
      columns.forEach(([col, vals], ci) => { row[col] = vals[i] ?? (ci === 0 ? '—' : vals[0]); });
      row._status = i % 5 === 4 ? 'inactive' : 'active';
      return row;
    });
  }
  return out;
}

function initialData() {
  return {
    programs: seedPrograms(), serviceCollections: seedCollections(), defects: seedDefects(), incidents: seedIncidents(), invoices: seedInvoices(),
    gisChanges: seedGisChanges(), mobileRecords: seedMobiles(), tracks: seedTracks(), bays: seedBays(), documents: seedDocs(),
    notifications: [
      { id: 'ntf-1', title: 'برنامه بازدید در انتظار تایید', text: 'بازدید ویژه پایه‌های خط ۲۳۰ کیلوولت غرب-مرکزی نیازمند تایید شماست.', date: iso(12), read: false, kind: 'program' as const },
      { id: 'ntf-2', title: 'صورت وضعیت بازگشتی', text: 'صورت وضعیت بازدید و رفع عیب غرب با نواقص بازگردانده شد.', date: iso(11), read: false, kind: 'invoice' as const },
      { id: 'ntf-3', title: 'حادثه جدید ثبت شد', text: 'قطع خط ۴۰۰ کیلوولت مرکزی-شرق بر اثر صاعقه.', date: iso(10), read: true, kind: 'incident' as const },
      { id: 'ntf-4', title: 'تغییرات اطلاعات پایه', text: '۱۰ تغییر از موبایل در انتظار تایید است.', date: iso(9), read: false, kind: 'defect' as const },
    ],
    logs: Array.from({ length: 10 }, (_, i) => ({ id: `log-${i + 1}`, user: pick(USERS, i), action: pick(['ورود به سامانه', 'ثبت برنامه بازدید', 'ویرایش عیب', 'تایید صورت وضعیت', 'خروج از سامانه'], i), entity: pick(['SAMA', 'کارتابل برنامه', 'معایب خط', 'صورت وضعیت', 'UAMS'], i), date: iso(1 + i, 12), ip: `10.20.3.${20 + i}` })),
    treeNodes: seedTree(), defectTreeNodes: seedDefectTree(), settings: initialSettings(), documentsTab: {},
  };
}

export const usePmStore = create<PmState>()(persist((set) => ({
  ...initialData(),
  addItem: (collection, item) => set((state) => ({ [collection]: [...((state as any)[collection] ?? []), item] } as any)),
  updateItem: (collection, itemId, patch) => set((state) => ({ [collection]: ((state as any)[collection] ?? []).map((x: any) => x.id === itemId ? { ...x, ...patch } : x) } as any)),
  removeItem: (collection, itemId) => set((state) => ({ [collection]: ((state as any)[collection] ?? []).filter((x: any) => x.id !== itemId) } as any)),
  addSettingRow: (section, row) => set((state) => ({ settings: { ...state.settings, [section]: [...(state.settings[section] ?? []), row] } })),
  updateSettingRow: (section, rowId, patch) => set((state) => ({ settings: { ...state.settings, [section]: (state.settings[section] ?? []).map((r) => r.id === rowId ? { ...r, ...patch } : r) } })),
  removeSettingRow: (section, rowId) => set((state) => ({ settings: { ...state.settings, [section]: (state.settings[section] ?? []).filter((r) => r.id !== rowId) } })),
  addLog: (action, entity, user = 'مدیر ارشد') => set((state) => ({ logs: [{ id: `log-${Date.now()}`, user, action, entity, date: new Date().toISOString(), ip: '127.0.0.1' }, ...state.logs].slice(0, 200) })),
  resetAll: () => set(initialData() as any),
}), { name: 'webgis.pm.demo.v5', partialize: (state) => Object.fromEntries(Object.entries(state).filter(([key]) => typeof (state as any)[key] !== 'function')) as any }));

export function newId(prefix: string): string { return `${prefix}-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 6)}`; }
export { AREAS, USERS, UNITS, CONTRACTORS, CONTRACTS, LINE_NAMES, POST_NAMES, EQUIPMENT_LINE, EQUIPMENT_POST };
