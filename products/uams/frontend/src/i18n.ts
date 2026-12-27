import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';

i18n.use(initReactI18next).init({
  lng: 'fa',
  fallbackLng: 'fa',
  interpolation: { escapeValue: false },
  resources: {
    fa: {
      translation: {
        appName: 'سامانه مدیریت دسترسی کاربران',
        activities: 'فعالیت‌ها',
        users: 'کاربران',
        groups: 'گروه‌ها',
        roles: 'نقش‌ها',
        managers: 'مدیران',
        sessions: 'نشست‌های فعال',
        reports: 'گزارش‌ها',
        settings: 'تنظیمات',
        logout: 'خروج',
        help: 'راهنما',
        changePassword: 'تغییر رمز عبور',
        save: 'ذخیره',
        cancel: 'انصراف',
        search: 'جست‌وجو',
        add: 'افزودن',
        edit: 'ویرایش',
        delete: 'حذف',
        actions: 'عملیات',
        loading: 'در حال بارگذاری…',
      },
    },
  },
});

export default i18n;
