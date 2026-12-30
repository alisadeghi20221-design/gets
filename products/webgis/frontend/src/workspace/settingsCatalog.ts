export interface SettingsSectionDef { key: string; label: string; description: string }
export interface SettingsGroupDef { key: string; label: string; description: string; sections: SettingsSectionDef[] }

export const SETTINGS_GROUPS: SettingsGroupDef[] = [
  { key: 'people', label: 'منابع انسانی، پیمانکاران و اکیپ‌ها', description: 'نیروی انسانی، پیمانکار، اکیپ و تجهیزات همراه', sections: [
    { key: 'humanResources', label: 'نیروی انسانی', description: 'کارکنان، سمت و اطلاعات منابع انسانی' },
    { key: 'contractors', label: 'پیمانکاران', description: 'اطلاعات شناسایی و مدیرعامل پیمانکاران' },
    { key: 'units', label: 'اکیپ‌ها', description: 'اکیپ‌های اجرایی، نوع و پیمانکار' },
    { key: 'imei', label: 'دستگاه‌های موبایل (IMEI)', description: 'IMEI و نام دستگاه‌های میدانی' },
    { key: 'jobTitles', label: 'عناوین شغلی', description: 'عنوان‌های شغلی و گروه‌های مربوطه' },
    { key: 'personalRanks', label: 'رتبه‌های پرسنلی', description: 'رتبه‌های سازمانی و ضرایب' },
    { key: 'fieldsOfStudy', label: 'رشته‌های تحصیلی', description: 'رشته‌های تحصیلی مرتبط' },
  ] },
  { key: 'finance', label: 'قرارداد، فهرست بها و مالی', description: 'قراردادها، فهرست بها و ضرایب مالی', sections: [
    { key: 'contracts', label: 'قراردادها', description: 'قراردادهای پیمانکاران و مبالغ' },
    { key: 'priceLists', label: 'فهرست بها', description: 'فهرست‌های بها و سال مالی' },
    { key: 'nightShift', label: 'شب‌کاری و تعطیل‌کاری', description: 'ضرایب و عناوین شب‌کاری و تعطیل‌کاری' },
    { key: 'extracurricular', label: 'علل فوق‌برنامه', description: 'دلایل انجام کار فوق‌برنامه' },
    { key: 'priceListSeasons', label: 'فصول فهرست بها', description: 'فصل‌ها و ضرایب فصلی' },
    { key: 'priceListCoefficients', label: 'ضرایب فهرست بها', description: 'ضرایب ارتفاع، جوی، شب‌کاری و منطقه‌ای' },
    { key: 'priceListColumns', label: 'ستون‌های فهرست بها', description: 'نام و نوع ستون‌های فهرست' },
    { key: 'priceListDomains', label: 'دامنه‌های فهرست بها', description: 'دامنه‌های مقادیر مجاز' },
    { key: 'countUnits', label: 'واحدهای شمارش', description: 'واحدهای سنجش و نمادها' },
    { key: 'ranks', label: 'رتبه‌های امتیازدهی', description: 'رتبه‌ها و حداقل امتیاز' },
    { key: 'priceListRows', label: 'ردیف‌های فهرست بها', description: 'ردیف‌های عملیات و قیمت واحد' },
  ] },
  { key: 'technical', label: 'کلاس‌ها، تجهیزات و سرویس‌ها', description: 'طبقه‌بندی فنی تجهیزات و فعالیت‌های سرویس', sections: [
    { key: 'classes', label: 'کلاس‌های اصلی تجهیزات', description: 'کلاس‌های تجهیزات شبکه انتقال' },
    { key: 'equipment', label: 'تجهیزات', description: 'انواع تجهیزات و کلاس مربوطه' },
    { key: 'heads', label: 'سرشاخه‌های عیب', description: 'سرشاخه‌های معایب خط و پست' },
    { key: 'services', label: 'سرویس‌ها', description: 'انواع سرویس و فعالیت‌های استاندارد' },
    { key: 'visits', label: 'بازدیدها', description: 'انواع برنامه بازدید' },
    { key: 'goods', label: 'کالاها', description: 'کالاهای مصرفی و واحد سنجش' },
    { key: 'periodicServices', label: 'سرویس دوره‌ای', description: 'دوره‌های بازدید و سرویس پیشگیرانه' },
    { key: 'machinery', label: 'ماشین‌آلات و تجهیزات تست', description: 'تجهیزات تست و کد اموال' },
    { key: 'workflows', label: 'کارتابل و گردش کار', description: 'فرآیندها و مراحل گردش کار' },
    { key: 'labs', label: 'آزمایشگاه‌ها', description: 'آزمایشگاه‌های تست و کالیبراسیون' },
    { key: 'instruments', label: 'تجهیزات آزمایشگاهی', description: 'دستگاه‌های تست و آزمایشگاه مربوطه' },
    { key: 'equipmentQuality', label: 'کیفیت تجهیزات', description: 'معیارهای ارزیابی کیفیت تجهیزات' },
    { key: 'testSheetOperations', label: 'برگه‌های تست و عملیات', description: 'عملیات استاندارد برگه تست' },
    { key: 'circuitBays', label: 'بی‌های پست (Circuits)', description: 'تعریف بی‌های خط، ترانس و اتصال طولی' },
    { key: 'safetyCertificates', label: 'گواهی‌های ایمنی', description: 'گواهی‌ها و آموزش‌های ایمنی' },
    { key: 'featureCalibrations', label: 'کالیبراسیون ویژگی‌ها', description: 'دوره کالیبراسیون تجهیزات' },
  ] },
  { key: 'base', label: 'اطلاعات پایه و مکانی', description: 'موجودیت‌ها، نقاط، تقسیمات و پارامترهای مکانی', sections: [
    { key: 'entities', label: 'موجودیت‌های مکانی', description: 'نام فارسی و انگلیسی موجودیت‌های GIS' },
    { key: 'points', label: 'نقاط و طبقه‌بندی', description: 'نقاط مرجع و نوع آن‌ها' },
    { key: 'regions', label: 'امورها', description: 'امورهای سازمانی و استان' },
    { key: 'departments', label: 'اداره‌ها', description: 'اداره‌های تابعه و امور مربوطه' },
    { key: 'provinces', label: 'استان‌ها', description: 'استان‌ها و کد اختصاری' },
    { key: 'spatialSettings', label: 'تنظیمات ورود اطلاعات مکانی', description: 'پارامترهای درج و ویرایش مکانی' },
  ] },
  { key: 'public', label: 'تنظیمات عمومی و ابزارها', description: 'لاگ، جست‌وجوی سریع، خروجی موبایل، بازیابی و نظایر آن', sections: [
    { key: 'logs', label: 'لاگ‌های سامانه', description: 'رویدادهای کاربران و عملیات' },
    { key: 'quickSearch', label: 'تنظیمات جست‌وجوی سریع', description: 'ترتیب فیلدهای جست‌وجو' },
    { key: 'mobileExport', label: 'تنظیمات خروجی به موبایل', description: 'اعتبار، حجم و فشرده‌سازی خروجی' },
    { key: 'restoreRecords', label: 'بازیابی رکوردها از اکسل', description: 'بارگذاری و بازیابی دسته‌ای رکوردها' },
  ] },
];

export const ALL_SETTINGS_SECTIONS = SETTINGS_GROUPS.flatMap((g) => g.sections.map((s) => ({ ...s, group: g.label, groupKey: g.key })));
export function sectionLabel(key: string): string { return ALL_SETTINGS_SECTIONS.find((s) => s.key === key)?.label ?? key; }
