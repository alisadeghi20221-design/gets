import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

export default defineConfig({
  plugins: [react()],
  base: '/app/',
  server: {
    port: 5173,
    proxy: {
      '/api': 'http://127.0.0.1:5080',
      '/hubs': { target: 'http://127.0.0.1:5080', ws: true },
      '/connect': 'http://127.0.0.1:5080',
      '/login': 'http://127.0.0.1:5080',
      '/logo.svg': 'http://127.0.0.1:5080',
    },
  },
  build: {
    outDir: '../backend/src/Host/wwwroot/app',
    emptyOutDir: true,
    sourcemap: false,
  },
});
