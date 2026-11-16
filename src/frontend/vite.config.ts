import { fileURLToPath, URL } from 'node:url'

import vue from '@vitejs/plugin-vue'
import { defineConfig } from 'vitest/config'

const targetServer = { target: 'http://localhost:4100', changeOrigin: false }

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
    // Keys starting with `^` are regular expressions. The protocol and mail-preview paths use
    // anchored patterns so SPA routes that merely contain those words stay with Vite. Mailed
    // links point at the Identity:Issuer origin (port 4100), so they open on ASP.NET Core.
    proxy: {
      '/app-api': targetServer,
      '/health': targetServer,
      '^/auth/': targetServer,
      '^/openid/': targetServer,
      '^/oauth/': targetServer,
      '^/\\.well-known/': targetServer,
      '^/dev/mailbox': targetServer,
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
