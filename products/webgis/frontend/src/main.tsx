import React from 'react';
import ReactDOM from 'react-dom/client';
import { BrowserRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { App as AntApp, ConfigProvider } from 'antd';
import faIR from 'antd/locale/fa_IR';
import '@fontsource-variable/vazirmatn/index.css';
import 'antd/dist/reset.css';
import 'ol/ol.css';
import './i18n';
import './styles.css';
import App from './App';
import { ensureCsrf } from './api';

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

ReactDOM.createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <ConfigProvider
      direction="rtl"
      locale={faIR}
      theme={{
        token: {
          colorPrimary: '#0b6272',
          colorInfo: '#0b6272',
          colorSuccess: '#2f8f5b',
          colorWarning: '#c48a1c',
          colorError: '#c0392b',
          borderRadius: 10,
          fontFamily: "'Vazirmatn Variable', Vazirmatn, Tahoma, sans-serif",
          colorBgLayout: '#f2f6f7',
        },
        components: {
          Button: { controlHeight: 38, fontWeight: 600 },
          Card: { borderRadiusLG: 14 },
          Layout: { headerBg: '#ffffff', siderBg: '#0c3b43' },
          Menu: { darkItemBg: '#0c3b43', darkSubMenuItemBg: '#0c3b43', darkItemSelectedBg: '#127383' },
          Table: { headerBg: '#f0f6f7', headerColor: '#16424b', cellPaddingBlock: 11 },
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
  </React.StrictMode>,
);
