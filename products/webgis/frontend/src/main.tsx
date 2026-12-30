import React from 'react';
import ReactDOM from 'react-dom/client';
import { BrowserRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { App as AntApp, ConfigProvider } from 'antd';
import faIR from 'antd/locale/fa_IR';
import enUS from 'antd/locale/en_US';
import { useTranslation } from 'react-i18next';
import '@fontsource-variable/vazirmatn/index.css';
import 'antd/dist/reset.css';
import 'ol/ol.css';
import './i18n';
import './styles.css';
import './workspace.css';
import App from './App';
import { ensureCsrf } from './api';
import { applyDocumentLanguage } from './i18n';

// Issue the CSRF cookie up-front so the first mutation (even a logout) already has a token.
void ensureCsrf();

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      refetchOnWindowFocus: false,
      retry: (failureCount, error: any) => ![401, 403, 404].includes(error?.status) && failureCount < 1,
      staleTime: 10_000,
    },
  },
});

function Root() {
  const { i18n } = useTranslation();
  const language = i18n.language === 'en' ? 'en' : 'fa';
  React.useEffect(() => { applyDocumentLanguage(language); }, [language]);
  return (
    <ConfigProvider
      direction={language === 'en' ? 'ltr' : 'rtl'}
      locale={language === 'en' ? enUS : faIR}
      theme={{
        token: {
          colorPrimary: '#0F8A76',
          colorInfo: '#0F8A76',
          colorSuccess: '#15803d',
          colorWarning: '#b45309',
          colorError: '#b91c1c',
          borderRadius: 12,
          fontFamily: "'Vazirmatn Variable', Vazirmatn, Tahoma, sans-serif",
          colorBgLayout: '#F2EFE6',
          colorText: '#132622',
          colorTextSecondary: '#657A74',
          colorBorderSecondary: '#DCE7E1',
        },
        components: {
          Button: { controlHeight: 36, fontWeight: 600, primaryShadow: 'none' },
          Card: { borderRadiusLG: 18 },
          Layout: { headerBg: '#ffffff', siderBg: '#08231F' },
          Menu: { darkItemBg: '#08231F', darkSubMenuItemBg: '#08231F', darkItemSelectedBg: '#0F8A76' },
          Table: { headerBg: '#F1F5EF', headerColor: '#36574F', cellPaddingBlock: 9 },
          Drawer: { paddingLG: 18 },
          Modal: { borderRadiusLG: 16 },
        },
      }}
    >
      <AntApp>
        <QueryClientProvider client={queryClient}>
          <BrowserRouter>
            <App />
          </BrowserRouter>
        </QueryClientProvider>
      </AntApp>
    </ConfigProvider>
  );
}

ReactDOM.createRoot(document.getElementById('root')!).render(<Root />);
