import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';

i18n.use(initReactI18next).init({
  lng: 'fa',
  fallbackLng: 'fa',
  interpolation: { escapeValue: false },
  resources: {
    fa: {
      translation: {
        brand: 'WebGIS',
        appName: 'سامانه اطلاعات مکانی',
        nav: {
          map: 'نقشه',
          profiles: 'پروفایل‌های نقشه',
          network: 'تحلیل شبکه',
          reports: 'گزارش‌ها',
          dashboards: 'داشبوردها',
          devices: 'دستگاه‌های سیار',
        },
        logout: 'خروج',
        loading: 'در حال بارگذاری…',
        login: {
          button: 'ورود با حساب سازمانی UAMS',
          noPassword: 'ورود فقط از طریق سامانه مدیریت هویت سازمانی UAMS انجام می‌شود؛ WebGIS رمز عبور شما را دریافت یا ذخیره نمی‌کند.',
        },
      },
    },
  },
});

export default i18n;
