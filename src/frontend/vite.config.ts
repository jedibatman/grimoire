import { fileURLToPath, URL } from 'node:url'

import vue from '@vitejs/plugin-vue'
import { defineConfig } from 'vitest/config'

export default defineConfig(({ command }) => ({
  plugins: [vue()],
  base: command === 'build' ? '/app-assets/' : '/',
  // scripts/check-bundle-budgets.mjs reads dist/.vite/manifest.json; release staging leaves it behind.
  build: { manifest: true },
  resolve: {
    alias: {
      '@': fileURLToPath(new URL('./src', import.meta.url)),
    },
  },
  server: {
    port: 5173,
    strictPort: true,
    proxy: {
      '/app-api': {
        target: 'http://localhost:4100',
        changeOrigin: false,
      },
      '/health': {
        target: 'http://localhost:4100',
        changeOrigin: false,
      },
    },
  },
  test: {
    environment: 'jsdom',
    // A non-resolving origin keeps any request that escapes MSW from reaching a local service.
    environmentOptions: { jsdom: { url: 'http://grimoire.test/' } },
    globals: false,
    css: true,
  },
}))
