import { fileURLToPath, URL } from 'node:url'

import vue from '@vitejs/plugin-vue'
import type { Plugin } from 'vite'
import { defineConfig } from 'vitest/config'

import { themeBootAssetName, themeBootSource } from './src/shared/themeBoot'

// The ASP.NET Core origin the development server proxies to. GRIMOIRE_DEV_PROXY_ORIGIN exists for
// scripts/check-dev-proxy.mjs, which points it at a stub; developers keep the default.
const backendServer = {
  target: process.env['GRIMOIRE_DEV_PROXY_ORIGIN'] || 'http://localhost:4110',
  changeOrigin: false,
}

/**
 * Emits the theme head script as a hashed asset (so the server's immutable cache rule covers
 * it) and links it first in the shell's `<head>`, so the stored palette applies before the
 * first paint. The dev server serves the same source at a fixed path.
 */
function themeBoot(): Plugin {
  const devPath = `/${themeBootAssetName}`
  let base = '/'
  let building = false
  return {
    name: 'grimoire-theme-boot',
    configResolved(config) {
      base = config.base
      building = config.command === 'build'
    },
    buildStart() {
      if (!building) {
        return
      }
      this.emitFile({
        type: 'asset',
        name: themeBootAssetName,
        originalFileName: themeBootAssetName,
        source: themeBootSource,
      })
    },
    configureServer(server) {
      server.middlewares.use(devPath, (_request, response) => {
        response.setHeader('Content-Type', 'text/javascript; charset=utf-8')
        response.setHeader('Cache-Control', 'no-cache')
        response.end(themeBootSource)
      })
    },
    transformIndexHtml: {
      order: 'post',
      handler(_html, context) {
        let src = devPath
        if (context.bundle) {
          const asset = Object.values(context.bundle).find(
            (output) => output.type === 'asset' && output.names.includes(themeBootAssetName),
          )
          if (!asset) {
            throw new Error(`The ${themeBootAssetName} asset was not emitted.`)
          }
          src = `${base}${asset.fileName}`
        }
        return [{ tag: 'script', attrs: { src }, injectTo: 'head-prepend' }]
      },
    },
  }
}

export default defineConfig(({ command }) => ({
  plugins: [vue(), themeBoot()],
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
    // links point at the Identity:Issuer origin (port 4110), so they open on ASP.NET Core.
    proxy: {
      '/app-api': backendServer,
      // The server-hosted API documentation page and its OAuth callback.
      '^/api/': backendServer,
      '/health': backendServer,
      '^/auth/': backendServer,
      '^/openid/': backendServer,
      '^/oauth/': backendServer,
      '^/\\.well-known/': backendServer,
      '^/dev/mailbox': backendServer,
    },
  },
  test: {
    environment: 'jsdom',
    // A non-resolving origin keeps any request that escapes MSW from reaching a local service.
    environmentOptions: { jsdom: { url: 'http://grimoire.test/' } },
    globals: false,
    css: true,
    setupFiles: ['./src/testSetup.ts'],
  },
}))
