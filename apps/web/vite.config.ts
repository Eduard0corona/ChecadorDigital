import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import { fileURLToPath } from 'node:url';
import { defineConfig } from 'vitest/config';

// The build goes to the wwwroot of Jornada.Api, which serves it on the same origin as the API and the BFF (05 §15.1); wwwroot is output, never
// versioned. In development, Vite proxies /api to the host (launchSettings: https://localhost:7180), so the cookie of the BFF is of the same origin.
export default defineConfig({
  plugins: [react(), tailwindcss()],
  build: {
    outDir: fileURLToPath(new URL('../../src/Hosts/Jornada.Api/wwwroot', import.meta.url)),
    emptyOutDir: true,
    // No inline script or style in index.html: the CSP of the host has no 'unsafe-inline' (SEC-044).
    assetsInlineLimit: 0,
  },
  server: {
    port: 5173,
    strictPort: true,
    proxy: { '/api': { target: 'https://localhost:7180', changeOrigin: false, secure: false } },
  },
  test: {
    environment: 'jsdom',
    setupFiles: ['./vitest.setup.ts'],
  },
});
