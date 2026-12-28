import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

export default defineConfig({
  plugins: [react()],
  base: '/',
  server: {
    port: 5174,
    proxy: {
      '/api': 'http://127.0.0.1:5081',
      '/hubs': { target: 'http://127.0.0.1:5081', ws: true },
      '/login': 'http://127.0.0.1:5081',
    },
  },
  build: {
    outDir: '../backend/src/Host/wwwroot/app',
    emptyOutDir: true,
    sourcemap: false,
    chunkSizeWarningLimit: 2200,
  },
});
