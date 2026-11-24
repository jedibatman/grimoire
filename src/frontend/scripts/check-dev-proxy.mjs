// Proves the development server proxies the API documentation page and its OAuth callback to
// ASP.NET Core instead of answering them with the Vue shell. A stub stands in for ASP.NET Core;
// Vite starts from the real vite.config.ts with GRIMOIRE_DEV_PROXY_ORIGIN pointed at the stub.
// Both servers listen on random loopback ports, so a running development server is never touched.
import assert from 'node:assert/strict'
import { mkdtemp, rm } from 'node:fs/promises'
import { createServer as createHttpServer } from 'node:http'
import { createServer as createNetServer } from 'node:net'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { after, before, test } from 'node:test'
import { fileURLToPath } from 'node:url'

import { createServer as createViteServer } from 'vite'

const frontendRoot = fileURLToPath(new URL('..', import.meta.url))
const spaShellMarker = '<div id="app">'
const docsMarker = 'grimoire-dev-proxy-stub:docs'
const callbackMarker = 'grimoire-dev-proxy-stub:oauth2-redirect'

/** Requests the stub received, as `METHOD path host`. */
const received = []

const stub = createHttpServer((request, response) => {
  received.push(`${request.method} ${request.url} ${request.headers.host}`)
  const html = (marker) => {
    response.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' })
    response.end(`<!doctype html><html lang="en"><title>Stub</title><main data-marker="${marker}"></main></html>`)
  }
  switch (request.url) {
    case '/api/docs':
      // ASP.NET Core redirects the bare path to the page; the Location is relative, as there.
      response.writeHead(301, { Location: '/api/docs/index.html' })
      response.end()
      return
    case '/api/docs/index.html':
      html(docsMarker)
      return
    case '/api/docs/oauth2-redirect':
      html(callbackMarker)
      return
    default:
      response.writeHead(404, { 'Content-Type': 'application/problem+json' })
      response.end(JSON.stringify({ title: 'Not Found', status: 404 }))
  }
})

let vite
let viteOrigin = ''
let cacheDir = ''

/** A free loopback port. Vite treats a configured port of 0 as unset and falls back to 5173. */
async function freePort() {
  const probe = createNetServer()
  await new Promise((resolve, reject) => {
    probe.once('error', reject)
    probe.listen(0, '127.0.0.1', resolve)
  })
  const port = listening(probe)
  await new Promise((resolve) => probe.close(resolve))
  return port
}

function listening(server) {
  const address = server.address()
  assert.ok(address !== null && typeof address === 'object', 'server is not listening on a TCP port')
  return address.port
}

// A hung Vite start or close fails the check instead of hanging `pnpm check`.
const TIMEOUT = { timeout: 30_000 }

before(async () => {
  await new Promise((resolve, reject) => {
    stub.once('error', reject)
    stub.listen(0, '127.0.0.1', resolve)
  })
  process.env['GRIMOIRE_DEV_PROXY_ORIGIN'] = `http://127.0.0.1:${listening(stub)}`
  cacheDir = await mkdtemp(join(tmpdir(), 'grimoire-dev-proxy-'))

  vite = await createViteServer({
    configFile: join(frontendRoot, 'vite.config.ts'),
    root: frontendRoot,
    cacheDir,
    logLevel: 'silent',
    // Nothing here loads app modules. Without these, serving the shell starts dependency
    // discovery and module pre-transforms in the background, and `close()` can wait on them.
    optimizeDeps: { noDiscovery: true, include: [] },
    server: {
      host: '127.0.0.1',
      port: await freePort(),
      strictPort: true,
      watch: null,
      hmr: false,
      preTransformRequests: false,
    },
  })
  await vite.listen()
  const port = listening(vite.httpServer)
  assert.notEqual(port, 5173, 'Vite took the developer port instead of a random one')
  viteOrigin = `http://127.0.0.1:${port}`
}, TIMEOUT)

after(async () => {
  await vite?.close()
  stub.closeAllConnections()
  await new Promise((resolve) => stub.close(resolve))
  if (cacheDir) {
    await rm(cacheDir, { recursive: true, force: true })
  }
}, TIMEOUT)

async function get(path) {
  const response = await fetch(new URL(path, viteOrigin))
  return { response, body: await response.text() }
}

test('a client route on the development server returns the Vue shell', TIMEOUT, async () => {
  const { response, body } = await get('/catalog/mtg/cards')
  assert.equal(response.status, 200)
  assert.ok(body.includes(spaShellMarker), 'the SPA route did not return the Vue shell')
  assert.ok(!body.includes(docsMarker))
})

test('/api/docs opens the ASP.NET Core documentation page through the proxy, not the Vue shell', TIMEOUT, async () => {
  received.length = 0
  const { response, body } = await get('/api/docs')

  assert.equal(response.status, 200)
  // The redirect was followed on the Vite origin, which proxied the page as well.
  assert.equal(response.url, `${viteOrigin}/api/docs/index.html`)
  assert.ok(body.includes(docsMarker), 'the documentation page did not come from ASP.NET Core')
  assert.ok(!body.includes(spaShellMarker), 'the documentation page returned the Vue shell')
  // The proxy keeps the browser's Host (changeOrigin: false), as ASP.NET Core sees it in the loop.
  const viteHost = new URL(viteOrigin).host
  assert.deepEqual(received, [`GET /api/docs ${viteHost}`, `GET /api/docs/index.html ${viteHost}`])
})

test('/api/docs/index.html and the OAuth callback are proxied, not answered with the Vue shell', TIMEOUT, async () => {
  const page = await get('/api/docs/index.html')
  assert.equal(page.response.status, 200)
  assert.ok(page.body.includes(docsMarker))
  assert.ok(!page.body.includes(spaShellMarker))

  const callback = await get('/api/docs/oauth2-redirect')
  assert.equal(callback.response.status, 200)
  assert.ok(callback.body.includes(callbackMarker), 'the callback did not come from ASP.NET Core')
  assert.ok(!callback.body.includes(spaShellMarker), 'the callback returned the Vue shell')
})

test('an unknown /api/ path gets the ASP.NET Core 404, not the Vue shell', TIMEOUT, async () => {
  const { response, body } = await get('/api/no-such-route')
  assert.equal(response.status, 404)
  assert.match(response.headers.get('content-type') ?? '', /application\/problem\+json/u)
  assert.ok(!body.includes(spaShellMarker))
})
