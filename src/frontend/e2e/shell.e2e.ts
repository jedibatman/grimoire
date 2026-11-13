import {
  expect,
  expectNoClientSecrets,
  expectNoHorizontalOverflow,
  expectAxeClean,
  server,
  test,
} from './support/fixtures'

const immutable = 'public, max-age=31536000, immutable'
const shellMarker = '<div id="app">'

// Everything here needs only a running target origin, so it also runs in external mode.
test.describe('release shell', { tag: '@absent' }, () => {
  test('workspace shell is accessible, fits the viewport, and stores nothing', async ({ page }) => {
    await page.goto(server('absent'))

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Grimoire Rewrite Workspace')
    await expect(page.getByRole('navigation', { name: 'Primary Navigation' })).toBeVisible()
    await expect(page.getByRole('main')).toBeVisible()
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)
    await expectNoClientSecrets(page)
  })

  test('an unknown client route renders the not-found view on direct load and refresh', async ({
    page,
  }) => {
    const response = await page.goto(new URL('/no/such/client/route', server('absent')).href)

    expect(response?.status()).toBe(200)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Page Not Found')
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)

    await page.reload()
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Page Not Found')
    await expect(page.getByRole('link', { name: 'Return To Workspace' })).toBeVisible()
  })

  for (const path of ['/app-api/nope', '/health/nope']) {
    test(`${path} is a 404 problem, not the shell`, async ({ page, request }) => {
      // A browser navigation (Accept: text/html) and a plain API client must agree.
      const navigation = await page.goto(new URL(path, server('absent')).href)
      expect(navigation?.status()).toBe(404)
      expect(navigation?.headers()['content-type']).toContain('application/problem+json')
      expect(await navigation?.text()).not.toContain(shellMarker)

      const response = await request.get(new URL(path, server('absent')).href)
      expect(response.status()).toBe(404)
      expect(response.headers()['content-type']).toContain('application/problem+json')
      const body = (await response.json()) as Record<string, unknown>
      expect(body['status']).toBe(404)
      expect(JSON.stringify(body)).not.toContain(shellMarker)
    })
  }

  test('the shell revalidates, fingerprinted assets are immutable, missing assets are 404', async ({
    page,
    request,
  }) => {
    const assetResponses: { url: string; cacheControl: string | undefined }[] = []
    page.on('response', (response) => {
      if (new URL(response.url()).pathname.startsWith('/app-assets/')) {
        assetResponses.push({ url: response.url(), cacheControl: response.headers()['cache-control'] })
      }
    })

    const root = await page.goto(server('absent'))
    expect(root?.headers()['cache-control']).toBe('no-cache')
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()

    const catalog = await page.goto(new URL('/catalog', server('absent')).href)
    expect(catalog?.headers()['cache-control']).toBe('no-cache')
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Catalog')

    // Every script and stylesheet the shell references lives under /app-assets/.
    const references = await page.evaluate(() =>
      [...document.querySelectorAll<HTMLScriptElement | HTMLLinkElement>('script[src], link[href]')].map(
        (element) => new URL('src' in element ? element.src : element.href).pathname,
      ),
    )
    expect(references.length).toBeGreaterThan(0)
    for (const reference of references) {
      expect(reference).toMatch(/^\/app-assets\/assets\//)
    }

    expect(assetResponses.length).toBeGreaterThan(0)
    for (const asset of assetResponses) {
      expect(asset.url).toMatch(/\/app-assets\/assets\/[^/]+-[\w-]{8,}\.(js|css)$/)
      expect(asset.cacheControl, asset.url).toBe(immutable)
    }

    for (const path of ['/app-assets/assets/index-00000000.js', '/app-assets/missing']) {
      const missing = await request.get(new URL(path, server('absent')).href)
      expect(missing.status(), path).toBe(404)
      expect(missing.headers()['content-type']).toContain('application/problem+json')
      expect(await missing.text()).not.toContain(shellMarker)
    }
  })
})
