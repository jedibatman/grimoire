import type { Page } from '@playwright/test'

import { addCards, canvas, createDeck, deckAt, openDeck, searchCards, signInDeckUser } from './support/decks'
import {
  accountMenu,
  alphaCardId,
  alphaPrintId,
  catalogListPath,
  catalogStatus,
  dismissNotices,
  expect,
  expectAxeClean,
  expectNoClientSecrets,
  expectNoHorizontalOverflow,
  expectSignedOut,
  expectVisibleFocus,
  noticeStack,
  openAccountMenu,
  primaryNavigation,
  realProblem,
  server,
  signIn,
  signOut,
  tabTo,
  test,
  uniqueEmail,
} from './support/fixtures'

const immutable = 'public, max-age=31536000, immutable'
const shellMarker = '<div id="app">'

// Everything here needs only a running app origin, so it also runs in external mode.
test.describe('release shell', { tag: '@not_ready' }, () => {
  test('home page is accessible, fits the viewport, and stores nothing', async ({ page }) => {
    await page.goto(server('not_ready'))

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Build from the cards you own.')
    // Shown only once the session status says no one is signed in, so the absence checks below
    // cannot pass before it arrives.
    await expect(page.getByRole('main').getByRole('link', { name: 'Access Your Account' })).toBeVisible()
    // A signed-out visitor has no navigation landmark: the header holds the brand, the theme
    // control, and Sign In.
    await expectSignedOut(page)
    await expect(primaryNavigation(page)).toHaveCount(0)
    await expect(accountMenu(page)).toHaveCount(0)
    await expect(page.getByRole('navigation')).toHaveCount(0)
    await expect(page.locator('header.site-header').getByRole('link')).toHaveText(['Grimoire', 'Sign In'])
    await expect(page.getByRole('main')).not.toContainText(/probe|bootstrap/iu)
    await expect(page.locator('header.site-header').getByRole('group', { name: 'Theme' })).toBeVisible()
    await expect(page.getByRole('main')).toBeVisible()
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)
    await expectNoClientSecrets(page, 'anonymous')
  })

  test('shell responses forbid framing, send no referrer, and keep link-token paths out of caches', async ({
    request,
  }) => {
    const frameAncestorsNone = /(?:^|;)\s*frame-ancestors 'none'\s*(?:;|$)/u
    for (const path of [
      '/',
      '/catalog',
      '/catalog/mtg/cards',
      `/catalog/mtg/cards/${alphaCardId}`,
      `/catalog/mtg/prints/${alphaPrintId}`,
      '/users/log-in',
      '/users/log-in/confirm',
    ]) {
      const response = await request.get(new URL(path, server('not_ready')).href)
      expect(response.status(), path).toBe(200)
      expect(response.headers()['content-security-policy'], path).toMatch(frameAncestorsNone)
      expect(response.headers()['referrer-policy'], path).toBe('no-referrer')
      expect(response.headers()['cache-control'], path).toBe('no-cache')
    }
    for (const path of [
      `/users/log-in/${'a'.repeat(43)}`,
      `/users/settings/confirm-email/${'a'.repeat(43)}`,
      `/users/external-identities/confirm/${'a'.repeat(43)}`,
    ]) {
      const response = await request.get(new URL(path, server('not_ready')).href)
      expect(response.status(), path).toBe(200)
      expect(response.headers()['content-security-policy'], path).toMatch(frameAncestorsNone)
      expect(response.headers()['referrer-policy'], path).toBe('no-referrer')
      expect(response.headers()['cache-control'], path).toContain('no-store')
    }

    const session = await request.get(new URL('/app-api/account/session', server('not_ready')).href)
    expect(session.status()).toBe(200)
    expect(session.headers()['content-security-policy']).toMatch(frameAncestorsNone)
    expect(session.headers()['cache-control']).toContain('no-store')
    expect(await session.json()).toEqual({ authenticated: false, isAdministrator: false, hasAnalyticsCapability: false, providers: [] })
  })

  test('anonymous catalog API requests are 401 problems that reveal no catalog state', async ({ request }) => {
    for (const path of [
      catalogListPath,
      `${catalogListPath}/${alphaCardId}`,
      `${catalogListPath}/${alphaCardId}/prints`,
      `/app-api/catalog/mtg/prints/${alphaPrintId}`,
      '/app-api/catalog/mtg/filter-options',
    ]) {
      const response = await request.get(new URL(path, server('not_ready')).href)
      expect(response.status(), path).toBe(401)
      expect(response.headers()['content-type'], path).toContain('application/problem+json')
      const body = (await response.json()) as Record<string, unknown>
      expect(body['type'], path).toBe('urn:grimoire:problem:unauthenticated')
      expect(body, path).not.toHaveProperty('catalogState')
      expect(body, path).not.toHaveProperty('catalogReason')
    }
    // The bootstrap probe is gone; its old path is an ordinary API 404.
    const retired = await request.get(new URL('/app-api/bootstrap/catalog/cards', server('not_ready')).href)
    expect(retired.status()).toBe(404)
  })

  test('an unknown client route renders the not-found view on direct load and refresh', async ({
    page,
  }) => {
    const response = await page.goto(new URL('/no/such/client/route', server('not_ready')).href)

    expect(response?.status()).toBe(200)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Page Not Found')
    await expectAxeClean(page)
    await expectNoHorizontalOverflow(page)

    await page.reload()
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Page Not Found')
    await expect(page.getByRole('link', { name: 'Return Home' })).toHaveAttribute('href', '/')
  })

  for (const path of ['/app-api/nope', '/health/nope']) {
    test(`${path} is a 404 problem, not the shell`, async ({ page, request }) => {
      // A browser navigation (Accept: text/html) and a plain API client must agree.
      const navigation = await page.goto(new URL(path, server('not_ready')).href)
      expect(navigation?.status()).toBe(404)
      expect(navigation?.headers()['content-type']).toContain('application/problem+json')
      expect(await navigation?.text()).not.toContain(shellMarker)

      const response = await request.get(new URL(path, server('not_ready')).href)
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

    const root = await page.goto(server('not_ready'))
    expect(root?.headers()['cache-control']).toBe('no-cache')
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()

    // Anonymous: the catalog shell still revalidates; the app turns /catalog into the MTG card
    // list and sends the browser to sign-in with that path.
    const catalog = await page.goto(new URL('/catalog?q=bolt', server('not_ready')).href)
    expect(catalog?.headers()['cache-control']).toBe('no-cache')
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Sign In Or Create Your Account')
    const signIn = new URL(page.url())
    expect(signIn.pathname).toBe('/users/log-in')
    expect(signIn.searchParams.get('returnUrl')).toBe('/catalog/mtg/cards?q=bolt')
    expect(signIn.searchParams.get('reason')).toBe('sign-in-required')

    // Every script, stylesheet, and icon the shell references lives under /app-assets/.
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
      expect(asset.url).toMatch(/\/app-assets\/assets\/[^/]+-[\w-]{8,}\.(js|css|png|webmanifest)$/)
      expect(asset.cacheControl, asset.url).toBe(immutable)
    }

    // The theme head script is a classic script, first in <head>, ahead of the module entry.
    const headScripts = await page.evaluate(() =>
      [...document.head.querySelectorAll('script')].map((script) => ({
        src: new URL(script.src, document.baseURI).pathname,
        type: script.type,
      })),
    )
    const bootIndex = headScripts.findIndex((script) => /^\/app-assets\/assets\/theme-boot-[\w-]{8}\.js$/u.test(script.src))
    const moduleIndex = headScripts.findIndex((script) => script.type === 'module')
    expect(bootIndex, JSON.stringify(headScripts)).toBe(0)
    expect(headScripts[bootIndex]?.type).toBe('')
    expect(moduleIndex).toBeGreaterThan(bootIndex)
    const boot = await request.get(new URL(headScripts[bootIndex]?.src ?? '', server('not_ready')).href)
    expect(boot.status()).toBe(200)
    expect(boot.headers()['cache-control']).toBe(immutable)
    expect(boot.headers()['content-type']).toMatch(/javascript/u)
    expect(await boot.text()).toContain('grimoire:theme')

    for (const path of ['/app-assets/assets/index-00000000.js', '/app-assets/missing']) {
      const missing = await request.get(new URL(path, server('not_ready')).href)
      expect(missing.status(), path).toBe(404)
      expect(missing.headers()['content-type']).toContain('application/problem+json')
      expect(await missing.text()).not.toContain(shellMarker)
    }
  })

  test('the shell links the emblem as its tab icon, touch icon, and manifest icons', async ({ page, request }) => {
    await page.goto(server('not_ready'))
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()

    const links = await page.evaluate(() =>
      [...document.head.querySelectorAll<HTMLLinkElement>('link[rel="icon"], link[rel="apple-touch-icon"], link[rel="manifest"]')].map(
        (link) => ({ rel: link.rel, sizes: link.getAttribute('sizes'), path: new URL(link.href).pathname }),
      ),
    )
    const linked = (rel: string, sizes: string | null) => {
      const matches = links.filter((link) => link.rel === rel && link.sizes === sizes)
      expect(matches, JSON.stringify(links)).toHaveLength(1)
      return matches[0]?.path ?? ''
    }

    // A PNG's IHDR chunk holds its width and height as big-endian integers at bytes 16 and 20.
    async function expectPng(path: string, size: number) {
      expect(path).toMatch(/^\/app-assets\/assets\/[^/]+-[\w-]{8}\.png$/u)
      const response = await request.get(new URL(path, server('not_ready')).href)
      expect(response.status(), path).toBe(200)
      expect(response.headers()['content-type'], path).toBe('image/png')
      expect(response.headers()['cache-control'], path).toBe(immutable)
      const body = await response.body()
      expect([body.readUInt32BE(16), body.readUInt32BE(20)], path).toEqual([size, size])
    }

    await expectPng(linked('icon', '32x32'), 32)
    await expectPng(linked('icon', '192x192'), 192)
    await expectPng(linked('apple-touch-icon', '180x180'), 180)

    const manifestPath = linked('manifest', null)
    expect(manifestPath).toMatch(/^\/app-assets\/assets\/grimoire-[\w-]{8}\.webmanifest$/u)
    const manifest = await request.get(new URL(manifestPath, server('not_ready')).href)
    expect(manifest.status()).toBe(200)
    expect(manifest.headers()['content-type']).toBe('application/manifest+json')
    expect(manifest.headers()['cache-control']).toBe(immutable)
    const body = (await manifest.json()) as {
      name?: unknown
      start_url?: unknown
      display?: unknown
      icons?: { src: string; sizes: string; type: string }[]
    }
    expect(body).toMatchObject({ name: 'Grimoire', start_url: '/', display: 'browser' })
    expect(body.icons?.map((icon) => [icon.sizes, icon.type])).toEqual([
      ['192x192', 'image/png'],
      ['512x512', 'image/png'],
    ])
    for (const icon of body.icons ?? []) {
      await expectPng(new URL(icon.src, new URL(manifestPath, server('not_ready'))).pathname, Number(icon.sizes.split('x')[0]))
    }
  })
})

// The account menu is a disclosure in the header: the Account button shows and hides a panel of
// links, the theme control, and Sign Out. These journeys run at each project's width; the
// short-viewport one sets its own size.
test.describe('account menu', () => {
  test.describe('as a member with a stored session', () => {
    test.use({ catalogServer: 'available' })

    function accountButton(page: Page) {
      return accountMenu(page).getByRole('button', { name: 'Account', exact: true })
    }

    test('opens by keyboard, tabs through every item in order, and Escape returns focus to Account', async ({ page }) => {
      await page.goto(new URL('/cards', server('available')).href)
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Collection')
      const menu = accountMenu(page)
      const button = accountButton(page)
      await expect(primaryNavigation(page)).toHaveCount(1)
      await expect(menu).toHaveCount(1)
      await expect(button).toHaveAttribute('aria-expanded', 'false')
      // Closed, the menu holds nothing but its button.
      await expect(menu.getByRole('link')).toHaveCount(0)
      await expect(menu.getByRole('button')).toHaveCount(1)

      await button.focus()
      await page.keyboard.press('Enter')
      await expect(button).toHaveAttribute('aria-expanded', 'true')
      await expect(button).toBeFocused()
      await expect(menu.getByText('Signed in as')).toHaveText(/^\s*Signed in as \S+@\S+\s*$/u)
      await expect(menu.getByRole('link')).toHaveText(['Glossary', 'Engine Coverage', 'API Docs', 'Settings'])
      await expect(menu.getByRole('link', { name: 'API Docs', exact: true })).toHaveAttribute('href', '/api/docs')

      for (const name of ['Glossary', 'Engine Coverage', 'API Docs', 'Settings']) {
        await page.keyboard.press('Tab')
        await expectVisibleFocus(menu.getByRole('link', { name, exact: true }))
      }
      // The theme control is one stop: its checked radio.
      await page.keyboard.press('Tab')
      await expectVisibleFocus(menu.getByRole('group', { name: 'Theme' }).getByRole('radio', { checked: true }))
      await page.keyboard.press('Tab')
      await expectVisibleFocus(menu.getByRole('button', { name: 'Sign Out' }))

      await page.keyboard.press('Escape')
      await expect(button).toHaveAttribute('aria-expanded', 'false')
      await expect(menu.getByRole('link')).toHaveCount(0)
      await expectVisibleFocus(button)

      // Space toggles it too, and Escape from the button closes it.
      await page.keyboard.press('Space')
      await expect(button).toHaveAttribute('aria-expanded', 'true')
      await expect(button).toBeFocused()
      await page.keyboard.press('Escape')
      await expect(button).toHaveAttribute('aria-expanded', 'false')
      await expectVisibleFocus(button)
    })

    test('closes on a press outside, without moving focus to Account', async ({ page }) => {
      await page.goto(new URL('/cards', server('available')).href)
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Collection')
      const menu = await openAccountMenu(page)
      await expect(menu.getByRole('button', { name: 'Sign Out' })).toBeVisible()

      // On a phone the open panel lies over the top of the main landmark: press below it.
      const mainBox = await page.getByRole('main').boundingBox()
      const panelBox = await menu.getByRole('button', { name: 'Sign Out' }).locator('xpath=..').boundingBox()
      if (mainBox === null || panelBox === null) {
        throw new Error('The main landmark or the panel has no box.')
      }
      const belowPanel = Math.max(panelBox.y + panelBox.height - mainBox.y, 0)
      await page.getByRole('main').click({ position: { x: 4, y: belowPanel + 4 } })

      await expect(accountButton(page)).toHaveAttribute('aria-expanded', 'false')
      await expect(menu.getByRole('link')).toHaveCount(0)
      await expect(accountButton(page)).not.toBeFocused()
      // The press lands in the main landmark, which takes focus: it does not drop to the page body.
      expect(await page.evaluate(() => document.activeElement?.tagName)).toBe('MAIN')
    })

    test('changing the theme inside the open menu keeps it open, with focus on the chosen radio', async ({ page }) => {
      await page.emulateMedia({ colorScheme: 'light' })
      await page.goto(new URL('/cards', server('available')).href)
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Collection')
      const menu = await openAccountMenu(page)
      const theme = menu.getByRole('group', { name: 'Theme' })
      await expect(theme.getByRole('radio', { name: 'System' })).toBeChecked()

      // By keyboard: the arrow moves the choice within the group.
      await theme.getByRole('radio', { name: 'System' }).focus()
      await page.keyboard.press('ArrowRight')
      const chosen = theme.getByRole('radio', { checked: true })
      await expect(chosen).not.toHaveAccessibleName('System')
      await expect(chosen).toBeFocused()
      await expect(accountButton(page)).toHaveAttribute('aria-expanded', 'true')
      await expect(menu.getByRole('button', { name: 'Sign Out' })).toBeVisible()

      // By a press on another choice.
      await theme.getByText('Dark', { exact: true }).click()
      await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark')
      await expect(theme.getByRole('radio', { name: 'Dark' })).toBeChecked()
      await expect(theme.getByRole('radio', { name: 'Dark' })).toBeFocused()
      await expect(accountButton(page)).toHaveAttribute('aria-expanded', 'true')
      await expect(menu.getByRole('button', { name: 'Sign Out' })).toBeVisible()
      await expectAxeClean(page)
    })

    test('on a short viewport, Sign Out can be reached by keyboard and is fully in view', async ({ page }) => {
      await page.setViewportSize({ width: 640, height: 360 })
      await page.goto(new URL('/cards', server('available')).href)
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Collection')
      const menu = accountMenu(page)
      await accountButton(page).focus()
      await page.keyboard.press('Enter')
      const signOutButton = menu.getByRole('button', { name: 'Sign Out' })
      const panel = signOutButton.locator('xpath=..')
      await expect(panel).toBeVisible()

      await tabTo(page, signOutButton)

      await expectVisibleFocus(signOutButton)
      const box = await signOutButton.boundingBox()
      const panelBox = await panel.boundingBox()
      if (box === null || panelBox === null) {
        throw new Error('Sign Out or its panel has no box.')
      }
      // Fully inside the viewport, and inside the visible part of the panel that scrolls it.
      expect(box.x).toBeGreaterThanOrEqual(0)
      expect(box.y).toBeGreaterThanOrEqual(0)
      expect(box.x + box.width).toBeLessThanOrEqual(640)
      expect(box.y + box.height).toBeLessThanOrEqual(360)
      expect(panelBox.y + panelBox.height).toBeLessThanOrEqual(360)
      expect(box.y).toBeGreaterThanOrEqual(panelBox.y)
      expect(box.y + box.height).toBeLessThanOrEqual(panelBox.y + panelBox.height)
    })
  })

  test('following Settings closes the menu and marks Account, and Sign Out in the menu ends the session', async ({ page }) => {
    // A fresh sign-in: settings needs a recent one, and signing out must not end a shared session.
    await signIn(page, server('accounts'), { email: uniqueEmail('account-menu') })
    const button = accountMenu(page).getByRole('button', { name: 'Account', exact: true })
    await expect(button).not.toHaveAttribute('data-current', 'true')
    const borderBottom = () => button.evaluate((element) => Number.parseFloat(getComputedStyle(element).borderBottomWidth))
    const unmarkedBorder = await borderBottom()
    const unmarkedColor = await button.evaluate((element) => getComputedStyle(element).color)

    const menu = await openAccountMenu(page)
    await menu.getByRole('link', { name: 'Settings', exact: true }).click()

    await expect(page).toHaveURL(new URL('/users/settings', server('accounts')).href)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Account Settings')
    await expect(page.getByRole('heading', { level: 1 })).toBeFocused()
    await expect(button).toHaveAttribute('aria-expanded', 'false')
    await expect(menu.getByRole('link')).toHaveCount(0)
    // The closed button carries the mark the primary links use, and no primary link is marked.
    await expect(button).toHaveAttribute('data-current', 'true')
    // Read with the pointer off the button: hovered, it takes its hover colours.
    await page.mouse.move(0, 0)
    expect(await borderBottom()).toBeGreaterThan(unmarkedBorder)
    await expect(button).not.toHaveCSS('color', unmarkedColor)
    await expect(primaryNavigation(page).locator('[aria-current]')).toHaveCount(0)
    await openAccountMenu(page)
    await expect(menu.getByRole('link', { name: 'Settings', exact: true })).toHaveAttribute('aria-current', 'page')

    await signOut(page)

    await expectSignedOut(page)
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Sign In Or Create Your Account')
    await expect(page.getByRole('heading', { level: 1 })).toBeFocused()
    await expect(page.getByRole('navigation')).toHaveCount(0)
  })
})

// At and below 34rem the primary links are a bar fixed to the bottom of the viewport: the same
// nav, still inside the header. Wider, they stay in the header's row.
test.describe('phone bottom bar', () => {
  const phone = 'mobile-390'
  const catalogList = () => new URL('/catalog/mtg/cards', server('available')).href

  /** The bar, the header, and the shell, measured in the page. */
  async function measureShell(page: Page) {
    return page.evaluate(() => {
      const bar = document.querySelector('nav[aria-label="Primary Navigation"]')
      const header = document.querySelector('header.site-header')
      const shell = document.querySelector('.app-shell')
      const footerLine = document.querySelector('footer.site-footer p:last-child')
      if (bar === null || header === null || shell === null || footerLine === null) {
        throw new Error('The shell is missing its bar, header, or footer.')
      }
      const box = (element: Element) => {
        const rect = element.getBoundingClientRect()
        return { left: rect.left, right: rect.right, top: rect.top, bottom: rect.bottom, width: rect.width, height: rect.height }
      }
      return {
        barPosition: getComputedStyle(bar).position,
        headerPosition: getComputedStyle(header).position,
        bar: box(bar),
        barScrollWidth: bar.scrollWidth,
        barClientWidth: bar.clientWidth,
        header: box(header),
        footerLine: box(footerLine),
        links: [...bar.querySelectorAll('a')].map(box),
        // The line drawn at the top of each link: its own border, or the mark's.
        linkMarks: [...bar.querySelectorAll('a')].map((link) => ({
          current: link.getAttribute('aria-current'),
          border: Number.parseFloat(getComputedStyle(link).borderTopWidth),
          mark: getComputedStyle(link, '::before').content === 'none' ? 0 : Number.parseFloat(getComputedStyle(link, '::before').borderTopWidth),
        })),
        scrollPaddingTop: getComputedStyle(document.documentElement).scrollPaddingTop,
        shellPaddingBottom: Number.parseFloat(getComputedStyle(shell).paddingBottom),
        scrollPaddingBottom: getComputedStyle(document.documentElement).scrollPaddingBottom,
        measured: document.documentElement.style.getPropertyValue('--bottom-bar-block-size'),
        viewportWidth: document.documentElement.clientWidth,
        viewportHeight: window.innerHeight,
      }
    })
  }

  test.describe('as a member with a stored session', () => {
    test.use({ catalogServer: 'available' })

    test('the primary links are a bar at the bottom of a phone, and stay in the header row on a desktop', async ({
      page,
    }, testInfo) => {
      await page.goto(catalogList())
      await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards on page 1\.$/u)
      // One landmark of each name at every width: the bar is the header's nav, not a copy.
      await expect(page.getByRole('navigation', { name: 'Primary Navigation', exact: true })).toHaveCount(1)
      await expect(page.getByRole('navigation', { name: 'Account', exact: true })).toHaveCount(1)
      await expect(primaryNavigation(page).getByRole('link')).toHaveText(['Collection', 'Decks', 'Catalog'])
      const accountButton = page.locator('header.site-header').getByRole('button', { name: 'Account', exact: true })
      await expect(accountButton).toBeVisible()

      if (testInfo.project.name !== phone) {
        const wide = await measureShell(page)
        expect(wide.barPosition).not.toBe('fixed')
        expect(wide.shellPaddingBottom).toBe(0)
        expect(wide.measured).toBe('')
        // The links are in the header's row, not at the bottom of the viewport.
        expect(wide.bar.bottom).toBeLessThanOrEqual(wide.header.bottom)
        return
      }

      await expect.poll(async () => (await measureShell(page)).measured).not.toBe('')
      const shell = await measureShell(page)
      expect(shell.barPosition).toBe('fixed')
      expect(Math.abs(shell.bar.bottom - shell.viewportHeight)).toBeLessThanOrEqual(0.5)
      expect(shell.bar.left).toBe(0)
      expect(Math.abs(shell.bar.right - shell.viewportWidth)).toBeLessThanOrEqual(0.5)
      // Three links, each at least 44 pixels tall, a third of the width each, edge to edge.
      expect(shell.links).toHaveLength(3)
      for (const link of shell.links) {
        expect(link.height).toBeGreaterThanOrEqual(44)
        expect(Math.abs(link.width - shell.viewportWidth / 3)).toBeLessThanOrEqual(0.5)
        expect(Math.abs(link.bottom - shell.viewportHeight)).toBeLessThanOrEqual(1)
      }
      expect(shell.links[0]?.left).toBe(0)
      expect(Math.abs((shell.links[2]?.right ?? 0) - shell.viewportWidth)).toBeLessThanOrEqual(0.5)
      // The page keeps the bar's measured height free, for scrolling and for keyboard focus.
      expect(shell.measured).toBe(`${String(Math.ceil(shell.bar.height))}px`)
      expect(shell.shellPaddingBottom).toBe(Math.ceil(shell.bar.height))
      expect(shell.scrollPaddingBottom).toBe(`${String(Math.ceil(shell.bar.height))}px`)

      // Scrolled to the end of a long page: the header is still there with Account in it, and
      // the footer's last line ends above the bar.
      expect(await page.evaluate(() => document.documentElement.scrollHeight > window.innerHeight * 1.5)).toBe(true)
      await page.evaluate(() => {
        window.scrollTo(0, document.documentElement.scrollHeight)
      })
      // The scroll settles over a frame or two: read until the footer's line is in its place.
      await expect
        .poll(async () => {
          const end = await measureShell(page)
          return (
            end.headerPosition === 'sticky' &&
            end.header.top === 0 &&
            end.footerLine.bottom <= end.bar.top &&
            end.footerLine.top >= end.header.bottom
          )
        })
        .toBe(true)
      await expect(accountButton).toBeInViewport({ ratio: 1 })
      await expectNoHorizontalOverflow(page)
    })

    test('on a phone, Tab visits the skip link, the brand, the bar links, and Account before the page', async ({
      page,
    }, testInfo) => {
      test.skip(testInfo.project.name !== phone, 'The bottom bar shows only at and below 34rem.')
      await page.goto(catalogList())
      await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards on page 1\.$/u)

      const focusedName = () => page.locator(':focus').evaluate((element) => element.textContent?.replace(/\s+/gu, ' ').trim())
      const visited: (string | undefined)[] = []
      for (let presses = 0; presses < 6; presses += 1) {
        await page.keyboard.press('Tab')
        visited.push(await focusedName())
        if (presses > 0) {
          await expectVisibleFocus(page.locator(':focus'))
        }
      }
      expect(visited).toEqual(['Skip To Main Content', 'Grimoire', 'Collection', 'Decks', 'Catalog', 'Account'])
      expect(await page.locator(':focus').evaluate((element) => element.closest('main') !== null)).toBe(false)
      // The closed menu holds one stop, so the next one is the page's first control.
      await page.keyboard.press('Tab')
      expect(await page.locator(':focus').evaluate((element) => element.closest('main') !== null)).toBe(true)
    })

    test('on a phone, the last control of a long page takes keyboard focus between the header and the bar', async ({
      page,
    }, testInfo) => {
      test.skip(testInfo.project.name !== phone, 'The bottom bar shows only at and below 34rem.')
      await page.goto(catalogList())
      await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards on page 1\.$/u)

      // Put focus on the control before the last one without scrolling, so Tab is what brings the
      // last one into view.
      const lastIsFar = await page.evaluate(() => {
        const controls = [...document.querySelectorAll<HTMLElement>('main :is(a[href], button, input, select, textarea)')].filter(
          (control) => !control.matches(':disabled') && control.tabIndex >= 0 && control.getClientRects().length > 0,
        )
        const last = controls.at(-1)
        const before = controls.at(-2)
        if (last === undefined || before === undefined) {
          throw new Error('The page has fewer than two controls.')
        }
        last.dataset['lastControl'] = 'true'
        before.focus({ preventScroll: true })
        window.scrollTo(0, 0)
        return last.getBoundingClientRect().top > window.innerHeight
      })
      expect(lastIsFar).toBe(true)

      await page.keyboard.press('Tab')

      const last = page.locator('[data-last-control="true"]')
      await expect(last).toBeFocused()
      await expectVisibleFocus(last)
      const box = await last.boundingBox()
      const shell = await measureShell(page)
      if (box === null) {
        throw new Error('The last control has no box.')
      }
      expect(box.y + box.height).toBeLessThanOrEqual(shell.bar.top)
      expect(box.y).toBeGreaterThanOrEqual(shell.header.bottom)
    })

    test('on a phone, with text at 200%, the bar does not scroll sideways and the page keeps its height free', async ({
      page,
    }, testInfo) => {
      test.skip(testInfo.project.name !== phone, 'The bottom bar shows only at and below 34rem.')
      await page.goto(catalogList())
      await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards on page 1\.$/u)
      await expect.poll(async () => (await measureShell(page)).measured).not.toBe('')
      const before = await measureShell(page)

      await page.evaluate(() => {
        document.documentElement.style.fontSize = '200%'
      })

      // The bar grows with the text, and the shell measures it again.
      await expect.poll(async () => (await measureShell(page)).bar.height).toBeGreaterThan(before.bar.height)
      await expect
        .poll(async () => {
          const shell = await measureShell(page)
          return shell.shellPaddingBottom - Math.ceil(shell.bar.height)
        })
        .toBe(0)
      const large = await measureShell(page)
      expect(large.barScrollWidth).toBeLessThanOrEqual(large.barClientWidth)
      expect(large.barPosition).toBe('fixed')
      // The document is not measured here: `html` and `body` keep a minimum width of 20rem, which
      // is 640 pixels at this font size, so the page itself is wider than a phone.
      for (const link of large.links) {
        expect(link.right).toBeLessThanOrEqual(large.bar.right + 0.5)
      }
    })

    test('on a phone, only the current link carries a line, and labels sit level', async ({ page }, testInfo) => {
      test.skip(testInfo.project.name !== phone, 'The bottom bar shows only at and below 34rem.')
      await page.goto(new URL('/cards', server('available')).href)
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Collection')
      await expect(primaryNavigation(page)).toHaveCSS('position', 'fixed')

      // A line every link carried would show on every link in forced colours.
      const shell = await measureShell(page)
      expect(shell.linkMarks).toEqual([
        { current: 'page', border: 0, mark: 2 },
        { current: null, border: 0, mark: 0 },
        { current: null, border: 0, mark: 0 },
      ])
      const labelTops = await primaryNavigation(page)
        .getByRole('link')
        .evaluateAll((links) =>
          links.map((link) => {
            const range = document.createRange()
            range.selectNodeContents(link)
            return Math.round(range.getBoundingClientRect().top * 2) / 2
          }),
        )
      expect(new Set(labelTops).size).toBe(1)
    })

    test('on a phone, a focused bar link draws its ring inside the viewport', async ({ page }, testInfo) => {
      test.skip(testInfo.project.name !== phone, 'The bottom bar shows only at and below 34rem.')
      await page.goto(catalogList())
      await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards on page 1\.$/u)

      for (const name of ['Collection', 'Decks', 'Catalog']) {
        const link = primaryNavigation(page).getByRole('link', { name, exact: true })
        await tabTo(page, link)
        await expectVisibleFocus(link)
        const ring = await link.evaluate((element) => {
          const style = getComputedStyle(element)
          const rect = element.getBoundingClientRect()
          const offset = Number.parseFloat(style.outlineOffset)
          const width = Number.parseFloat(style.outlineWidth)
          // The ring's outer edge: the link's box grown by the offset and the ring's width.
          const reach = offset + width
          return {
            offset,
            left: rect.left - reach,
            right: rect.right + reach,
            bottom: rect.bottom + reach,
            viewportWidth: document.documentElement.clientWidth,
            viewportHeight: window.innerHeight,
          }
        })
        expect(ring.offset).toBeLessThan(0)
        expect(ring.left).toBeGreaterThanOrEqual(0)
        expect(ring.right).toBeLessThanOrEqual(ring.viewportWidth)
        expect(ring.bottom).toBeLessThanOrEqual(ring.viewportHeight)
      }
    })

    test('on a phone, a label too long for its share breaks inside it and the links stay equal', async ({ page }, testInfo) => {
      test.skip(testInfo.project.name !== phone, 'The bottom bar shows only at and below 34rem.')
      await page.goto(catalogList())
      await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards on page 1\.$/u)

      // A one-word label far wider than a third of the bar.
      // Found by its place, not its name: the test is about to change its text.
      const long = primaryNavigation(page).getByRole('link').nth(1)
      await expect(long).toHaveText('Decks')
      await long.evaluate((link) => {
        link.textContent = 'Supercalifragilisticexpialidoc'
      })

      // The word breaks onto more lines, and every line of it stays inside its link.
      const label = await long.evaluate((link) => {
        const range = document.createRange()
        range.selectNodeContents(link)
        const text = range.getBoundingClientRect()
        const box = link.getBoundingClientRect()
        return { lines: range.getClientRects().length, inside: text.left >= box.left && text.right <= box.right }
      })
      expect(label.lines).toBeGreaterThan(1)
      expect(label.inside).toBe(true)
      const shell = await measureShell(page)
      expect(shell.barScrollWidth).toBeLessThanOrEqual(shell.barClientWidth)
      for (const link of shell.links) {
        expect(Math.abs(link.width - shell.viewportWidth / 3)).toBeLessThanOrEqual(0.5)
      }
      expect(Math.abs(shell.bar.right - shell.viewportWidth)).toBeLessThanOrEqual(0.5)
      // The page follows the taller bar.
      await expect.poll(async () => (await measureShell(page)).shellPaddingBottom).toBe(Math.ceil(shell.bar.height))
      await expectNoHorizontalOverflow(page)
    })

    test('on a phone, a control focused from inside the strip the bar covers scrolls clear of it', async ({ page }, testInfo) => {
      test.skip(testInfo.project.name !== phone, 'The bottom bar shows only at and below 34rem.')
      await page.goto(catalogList())
      await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards on page 1\.$/u)
      const cards = page.getByRole('region', { name: 'Catalog results' }).getByRole('listitem')
      const from = cards.nth(3).getByRole('link')
      const to = cards.nth(4).getByRole('link')

      // Focus the control before it without scrolling, then park the one that takes focus whole
      // inside the strip the bar covers: its bottom 4 pixels above the viewport's bottom edge. It
      // is fully inside the viewport there, so only the scroll padding can move it.
      await from.evaluate((element) => {
        ;(element as HTMLElement).focus({ preventScroll: true })
      })
      await to.evaluate((element) => {
        window.scrollBy(0, element.getBoundingClientRect().bottom - (window.innerHeight - 4))
      })
      const parked = await to.boundingBox()
      const bar = await primaryNavigation(page).boundingBox()
      if (parked === null || bar === null) {
        throw new Error('The control or the bar has no box.')
      }
      expect(parked.height).toBeLessThan(bar.height - 4)
      expect(parked.y).toBeGreaterThan(bar.y)
      expect(parked.y + parked.height).toBeLessThanOrEqual(bar.y + bar.height)

      await page.keyboard.press('Tab')

      await expect(to).toBeFocused()
      await expect
        .poll(async () => {
          const box = await to.boundingBox()
          return box === null ? Number.POSITIVE_INFINITY : box.y + box.height
        })
        .toBeLessThanOrEqual(bar.y)
    })

    test('on a short narrow viewport the header and the bar both stay', async ({ page }, testInfo) => {
      test.skip(testInfo.project.name !== phone, 'The bottom bar shows only at and below 34rem.')
      // A desktop window zoomed to 400% is 320 by 256 CSS pixels.
      await page.setViewportSize({ width: 320, height: 256 })
      await page.goto(catalogList())
      await expect(catalogStatus(page)).toHaveText(/^Showing \d+ cards on page 1\.$/u)

      const top = await measureShell(page)
      expect(top.headerPosition).toBe('sticky')
      expect(top.scrollPaddingTop).not.toBe('0px')
      expect(top.barPosition).toBe('fixed')
      expect(Math.abs(top.bar.bottom - top.viewportHeight)).toBeLessThanOrEqual(0.5)

      // The open panel ends inside the viewport, and Sign Out can be reached in it.
      const menu = await openAccountMenu(page)
      const signOutButton = menu.getByRole('button', { name: 'Sign Out' })
      const panelBox = await signOutButton.locator('xpath=..').boundingBox()
      if (panelBox === null) {
        throw new Error('The panel has no box.')
      }
      expect(panelBox.y + panelBox.height).toBeLessThanOrEqual(256)
      await signOutButton.scrollIntoViewIfNeeded()
      await expect(signOutButton).toBeInViewport({ ratio: 1 })
      // Nothing covers it: a trial press checks the button would receive the press.
      await signOutButton.click({ trial: true })
      await page.keyboard.press('Escape')

      await page.evaluate(() => {
        window.scrollTo(0, document.documentElement.scrollHeight)
      })
      await expect(page.locator('header.site-header')).toBeInViewport({ ratio: 1 })
      await expect(page.getByRole('navigation', { name: 'Account' }).getByRole('button', { name: 'Account' })).toBeInViewport({ ratio: 1 })
      await expect(primaryNavigation(page)).toBeInViewport({ ratio: 1 })
    })
  })

  test.describe('as a member with the analytics capability', () => {
    test.use({ catalogServer: 'available', catalogAccount: 'analytics-history' })

    test('on a phone, four links share the bar equally at 390 and at 320 pixels', async ({ page }, testInfo) => {
      test.skip(testInfo.project.name !== phone, 'The bottom bar shows only at and below 34rem.')
      await page.goto(new URL('/cards', server('available')).href)
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Collection')
      await expect(primaryNavigation(page).getByRole('link')).toHaveText(['Collection', 'Decks', 'Catalog', 'Analytics'])

      for (const width of [390, 320]) {
        await page.setViewportSize({ width, height: 844 })
        await expect.poll(async () => (await measureShell(page)).viewportWidth).toBe(width)
        const shell = await measureShell(page)
        expect(shell.barPosition).toBe('fixed')
        expect(shell.links).toHaveLength(4)
        for (const link of shell.links) {
          expect(Math.abs(link.width - width / 4)).toBeLessThanOrEqual(0.5)
          expect(link.height).toBeGreaterThanOrEqual(44)
        }
        expect(shell.barScrollWidth).toBeLessThanOrEqual(shell.barClientWidth)
        expect(Math.abs(shell.bar.right - width)).toBeLessThanOrEqual(0.5)
        await expectNoHorizontalOverflow(page)
      }
    })

    test('on a phone at 320 pixels, a link is no taller as the current one, and its label stays on one line', async ({
      page,
    }, testInfo) => {
      test.skip(testInfo.project.name !== phone, 'The bottom bar shows only at and below 34rem.')
      await page.setViewportSize({ width: 320, height: 844 })
      /** The bar's height, and each link's height and number of label lines, by label. */
      const measure = async () =>
        primaryNavigation(page).evaluate((bar) => ({
          bar: bar.getBoundingClientRect().height,
          links: Object.fromEntries(
            [...bar.querySelectorAll('a')].map((link) => {
              const range = document.createRange()
              range.selectNodeContents(link)
              return [link.textContent.trim(), { height: link.getBoundingClientRect().height, lines: range.getClientRects().length }]
            }),
          ),
        }))

      // Collection is the longest label, and the one most likely to break when it is current.
      await page.goto(new URL('/cards', server('available')).href)
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Collection')
      await expect(primaryNavigation(page).getByRole('link')).toHaveText(['Collection', 'Decks', 'Catalog', 'Analytics'])
      await expect(primaryNavigation(page).getByRole('link', { name: 'Collection' })).toHaveAttribute('aria-current', 'page')
      const onCollection = await measure()
      await expectAxeClean(page)

      await page.goto(new URL('/decks', server('available')).href)
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Decks')
      await expect(primaryNavigation(page).getByRole('link', { name: 'Decks' })).toHaveAttribute('aria-current', 'page')
      const onDecks = await measure()

      expect(onCollection.bar).toBe(onDecks.bar)
      for (const label of ['Collection', 'Decks', 'Catalog', 'Analytics']) {
        expect(onCollection.links[label]?.lines, `${label} on the collection`).toBe(1)
        expect(onDecks.links[label]?.lines, `${label} on the decks`).toBe(1)
        expect(onCollection.links[label]?.height, label).toBe(onDecks.links[label]?.height)
      }
    })
  })

  test('signed out on a phone, nothing is fixed to the bottom and the header scrolls away', async ({ page }, testInfo) => {
    test.skip(testInfo.project.name !== phone, 'The bottom bar shows only at and below 34rem.')
    // Short enough that the signed-out home page scrolls.
    await page.setViewportSize({ width: 390, height: 320 })
    await page.goto(server('not_ready'))
    await expect(page.getByRole('main').getByRole('link', { name: 'Access Your Account' })).toBeVisible()
    await expect(page.getByRole('navigation')).toHaveCount(0)

    const state = await page.evaluate(() => {
      const shell = document.querySelector('.app-shell')
      const header = document.querySelector('header.site-header')
      if (shell === null || header === null) {
        throw new Error('The shell or its header is missing.')
      }
      const fixedAtBottom = [...document.querySelectorAll<HTMLElement>('body *')].filter((element) => {
        const rect = element.getBoundingClientRect()
        return getComputedStyle(element).position === 'fixed' && rect.height > 0 && rect.bottom >= window.innerHeight - 1
      })
      return {
        fixedAtBottom: fixedAtBottom.map((element) => element.tagName.toLowerCase()),
        headerPosition: getComputedStyle(header).position,
        shellPaddingBottom: getComputedStyle(shell).paddingBottom,
        measured: document.documentElement.style.getPropertyValue('--bottom-bar-block-size'),
      }
    })
    expect(state).toEqual({ fixedAtBottom: [], headerPosition: 'static', shellPaddingBottom: '0px', measured: '' })

    await page.evaluate(() => {
      window.scrollTo(0, document.documentElement.scrollHeight)
    })
    await expect(page.locator('header.site-header')).not.toBeInViewport()
  })
})

// The notice stack belongs to the shell. These journeys raise real notices from a deck: an add
// from search is a timed success, and a commander the server refuses is a failure that stays.
test.describe('action notices', () => {
  const fourCards = ['Counterspell', 'Island', 'Lightning Bolt', 'Sol Ring'] as const

  async function openNoticeDeck(page: Page, label: string): Promise<void> {
    await signInDeckUser(page, `notices-${label}`)
    const id = await createDeck(page, { name: 'Notice Deck', importText: fourCards.map((name) => `1 ${name}`).join('\n') })
    await openDeck(page, id)
    await searchCards(page, 'sol ring')
  }

  /** The Add button for Sol Ring. Pressing it raises a timed success and keeps focus on the button. */
  function addButton(page: Page) {
    return addCards(page).getByRole('button', { name: 'Add to Mainboard: Sol Ring', exact: true })
  }

  /** Raises a timed success by keyboard, so the controls it leaves focus on show the focus ring. */
  async function raiseSuccess(page: Page) {
    await addButton(page).focus()
    await page.keyboard.press('Enter')
    const notice = noticeStack(page).locator('[data-tone="success"]')
    await expect(notice).toHaveText(/Sol Ring in Mainboard set to 1 copy\./u)
    return notice
  }

  test('a success notice leaves by itself, and waits while hovered or while Dismiss has focus', async ({ page }) => {
    test.slow()
    await openNoticeDeck(page, 'timing')

    // 1. Left alone, it is still there after three seconds and gone soon after five.
    await raiseSuccess(page)
    await page.waitForTimeout(3_000)
    await expect(noticeStack(page)).toHaveCount(1)
    await expect(noticeStack(page)).toHaveCount(0, { timeout: 6_000 })

    // 2. It stays while the pointer is over it, and leaves once the pointer has gone.
    const hovered = await raiseSuccess(page)
    await hovered.hover()
    await page.waitForTimeout(7_000)
    await expect(hovered).toBeVisible()
    await page.mouse.move(0, 0)
    await expect(noticeStack(page)).toHaveCount(0, { timeout: 8_000 })

    // 3. It stays while its Dismiss button has focus; Escape dismisses it, and focus returns to
    // the element it came from.
    const focused = await raiseSuccess(page)
    const dismiss = focused.getByRole('button', { name: 'Dismiss' })
    await dismiss.focus()
    await expectVisibleFocus(dismiss)
    await page.waitForTimeout(7_000)
    await expect(focused).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(noticeStack(page)).toHaveCount(0)
    await expect(addButton(page)).toBeFocused()
  })

  test('four failures all stay on screen until they are dismissed', async ({ page }) => {
    await openNoticeDeck(page, 'failures')
    // A real problem body from the deck server, reshaped into a server error.
    const notFound = await realProblem(page.request, deckAt('/app-api/nope'), 404)
    const body = JSON.stringify({
      ...notFound,
      status: 500,
      title: 'An error occurred while processing your request.',
      type: 'about:blank',
    })
    await page.route('**/app-api/decks/*/commanders', (route) =>
      route.fulfill({ status: 500, contentType: 'application/problem+json', body }),
    )

    for (const name of fourCards) {
      await canvas(page).getByRole('button', { name: `Actions for ${name}` }).click()
      await page.getByRole('menu', { name: `Actions for ${name}` }).getByRole('menuitem', { name: 'Set as commander' }).click()
      await expect(noticeStack(page)).toContainText(`${name} could not be set as commander. Try again.`)
    }

    const failures = noticeStack(page).locator('[data-tone="failure"]')
    await expect(failures).toHaveCount(4)
    await page.waitForTimeout(6_000)
    await expect(failures).toHaveCount(4)
    for (const failure of await failures.all()) {
      await expect(failure).toBeInViewport({ ratio: 1 })
    }
    await expectNoHorizontalOverflow(page)
    await expectAxeClean(page)

    await dismissNotices(page)
    await expect(noticeStack(page)).toHaveCount(0)
  })

  test('the stack sits at the bottom: across a phone, in the corner of a desktop', async ({ page }, testInfo) => {
    await openNoticeDeck(page, 'placement')
    const notice = await raiseSuccess(page)
    // Hold it while it is measured.
    await notice.hover()

    const place = await notice.evaluate((card) => {
      const stack = card.closest('section')
      const box = card.getBoundingClientRect()
      return {
        gap: stack === null ? Number.NaN : Number.parseFloat(getComputedStyle(stack).paddingLeft),
        position: stack === null ? '' : getComputedStyle(stack).position,
        left: box.left,
        right: box.right,
        bottom: box.bottom,
        width: box.width,
        pageWidth: document.documentElement.clientWidth,
        pageHeight: document.documentElement.clientHeight,
        // The phone's bottom bar, which the stack sits on; nothing is fixed there on a desktop.
        barHeight: (() => {
          const bar = document.querySelector('nav[aria-label="Primary Navigation"]')
          return bar !== null && getComputedStyle(bar).position === 'fixed' ? bar.getBoundingClientRect().height : 0
        })(),
        rem: Number.parseFloat(getComputedStyle(document.documentElement).fontSize),
      }
    })

    expect(place.position).toBe('fixed')
    expect(place.gap).toBeGreaterThan(0)
    expect(Math.abs(place.pageWidth - place.right - place.gap)).toBeLessThanOrEqual(1)
    expect(Math.abs(place.pageHeight - place.barHeight - place.bottom - place.gap)).toBeLessThanOrEqual(1)
    if (testInfo.project.name === 'mobile-390') {
      expect(place.barHeight).toBeGreaterThanOrEqual(44)
      // Below 48rem: from one edge gap to the other.
      expect(Math.abs(place.left - place.gap)).toBeLessThanOrEqual(1)
    } else {
      // From 48rem: at most 24rem wide, in the right-hand corner.
      expect(place.width).toBeLessThanOrEqual(24 * place.rem + 1)
      expect(place.left).toBeGreaterThan(place.pageWidth / 2)
    }
    await expectNoHorizontalOverflow(page)
  })

  test('on a phone a failure notice sits above the bottom bar, and both can be pressed', async ({ page }, testInfo) => {
    test.skip(testInfo.project.name !== 'mobile-390', 'The bottom bar shows only at and below 34rem.')
    await openNoticeDeck(page, 'above-bar')
    const notFound = await realProblem(page.request, deckAt('/app-api/nope'), 404)
    const body = JSON.stringify({
      ...notFound,
      status: 500,
      title: 'An error occurred while processing your request.',
      type: 'about:blank',
    })
    await page.route('**/app-api/decks/*/commanders', (route) =>
      route.fulfill({ status: 500, contentType: 'application/problem+json', body }),
    )
    const raiseFailure = async () => {
      await canvas(page).getByRole('button', { name: 'Actions for Sol Ring' }).click()
      await page.getByRole('menu', { name: 'Actions for Sol Ring' }).getByRole('menuitem', { name: 'Set as commander' }).click()
      const failure = noticeStack(page).locator('[data-tone="failure"]')
      await expect(failure).toHaveText(/Sol Ring could not be set as commander\. Try again\./u)
      return failure
    }

    const failure = await raiseFailure()
    const bar = primaryNavigation(page)
    const edges = async () => {
      const noticeBox = await failure.boundingBox()
      const stackBox = await noticeStack(page).boundingBox()
      const barBox = await bar.boundingBox()
      if (noticeBox === null || stackBox === null || barBox === null) {
        throw new Error('The notice, its stack, or the bar has no box.')
      }
      return { noticeBottom: noticeBox.y + noticeBox.height, stackBottom: stackBox.y + stackBox.height, barTop: barBox.y }
    }
    const placed = await edges()
    expect(placed.noticeBottom).toBeLessThanOrEqual(placed.barTop)
    // The stack ends exactly where the bar begins: it sits on the bar and covers none of it.
    expect(Math.abs(placed.stackBottom - placed.barTop)).toBeLessThanOrEqual(1)

    await failure.getByRole('button', { name: 'Dismiss' }).click()
    await expect(noticeStack(page)).toHaveCount(0)

    // With a notice showing again, every link in the bar still takes a press: a trial press checks
    // that the link, not the notice, is what a press at its centre reaches.
    await raiseFailure()
    for (const name of ['Collection', 'Decks', 'Catalog']) {
      await bar.getByRole('link', { name, exact: true }).click({ trial: true })
    }
    await bar.getByRole('link', { name: 'Collection', exact: true }).click()
    await expect(page).toHaveURL(deckAt('/cards'))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Collection')
  })

  test('a notice has no transition for a reader who asks for reduced motion', async ({ page }) => {
    await openNoticeDeck(page, 'motion')
    const notice = await raiseSuccess(page)
    await notice.hover()

    // The duration a notice would fade over while it leaves, read from a copy that carries the
    // leaving class: the real one only carries it for the length of the fade.
    const leaveDuration = () =>
      notice.evaluate((card) => {
        const probe = card.cloneNode(false) as HTMLElement
        probe.classList.add('notice-leave-active')
        card.parentElement?.append(probe)
        const duration = getComputedStyle(probe).transitionDuration
        probe.remove()
        return duration
      })

    await page.emulateMedia({ reducedMotion: 'no-preference' })
    expect(await leaveDuration()).not.toBe('0s')
    await page.emulateMedia({ reducedMotion: 'reduce' })
    expect(await leaveDuration()).toBe('0s')

    // With reduced motion it leaves at once.
    await notice.getByRole('button', { name: 'Dismiss' }).click()
    await expect(noticeStack(page)).toHaveCount(0, { timeout: 1_000 })
  })
})
