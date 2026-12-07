import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import path from 'node:path';

export default defineConfig({
  plugins: [react()],
  base: './',
  build: {
    outDir: path.resolve(__dirname, '../CozyPortal.App/wwwroot'),
    emptyOutDir: true,
    sourcemap: false,
  },
  server: {
    port: 5179,
    strictPort: true,
  },
});
