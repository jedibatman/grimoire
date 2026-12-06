import type { Page } from '@playwright/test'

import { addCards, canvas, createDeck, deckAt, openDeck, searchCards, signInDeckUser } from './support/decks'
import {
  accountMenu,
  alphaCardId,
  alphaPrintId,
  catalogListPath,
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
      expect(asset.url).toMatch(/\/app-assets\/assets\/[^/]+-[\w-]{8,}\.(js|css|png)$/)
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
})

// The account menu is a disclosure in the header: the Account button shows and hides a panel of
// links, the theme control, and Sign Out. These journeys run at 1440 pixels in both projects; the
// short-viewport one sets its own size.
test.describe('account menu', () => {
  test.describe('as a member with a stored session', () => {
    test.use({ catalogServer: 'available' })

    function accountButton(page: Page) {
      return accountMenu(page).getByRole('button', { name: 'Account', exact: true })
    }

    test('opens by keyboard, tabs through every item in order, and Escape returns focus to Account', async ({ page }) => {
      await page.setViewportSize({ width: 1440, height: 900 })
      await page.goto(new URL('/cards', server('available')).href)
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
      await expect(menu.getByRole('link')).toHaveText(['Glossary', 'Rules Support', 'API Docs', 'Settings'])
      await expect(menu.getByRole('link', { name: 'API Docs', exact: true })).toHaveAttribute('href', '/api/docs')

      for (const name of ['Glossary', 'Rules Support', 'API Docs', 'Settings']) {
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
      await page.setViewportSize({ width: 1440, height: 900 })
      await page.goto(new URL('/cards', server('available')).href)
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Collection')
      const menu = await openAccountMenu(page)
      await expect(menu.getByRole('button', { name: 'Sign Out' })).toBeVisible()

      await page.getByRole('main').click({ position: { x: 4, y: 4 } })

      await expect(accountButton(page)).toHaveAttribute('aria-expanded', 'false')
      await expect(menu.getByRole('link')).toHaveCount(0)
      await expect(accountButton(page)).not.toBeFocused()
      // The press lands in the main landmark, which takes focus: it does not drop to the page body.
      expect(await page.evaluate(() => document.activeElement?.tagName)).toBe('MAIN')
    })

    test('on a short viewport, Sign Out can be reached by keyboard and is fully in view', async ({ page }) => {
      await page.setViewportSize({ width: 640, height: 360 })
      await page.goto(new URL('/cards', server('available')).href)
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
    await page.setViewportSize({ width: 1440, height: 900 })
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
        rem: Number.parseFloat(getComputedStyle(document.documentElement).fontSize),
      }
    })

    expect(place.position).toBe('fixed')
    expect(place.gap).toBeGreaterThan(0)
    expect(Math.abs(place.pageWidth - place.right - place.gap)).toBeLessThanOrEqual(1)
    expect(Math.abs(place.pageHeight - place.bottom - place.gap)).toBeLessThanOrEqual(1)
    if (testInfo.project.name === 'mobile-390') {
      // Below 48rem: from one edge gap to the other.
      expect(Math.abs(place.left - place.gap)).toBeLessThanOrEqual(1)
    } else {
      // From 48rem: at most 24rem wide, in the right-hand corner.
      expect(place.width).toBeLessThanOrEqual(24 * place.rem + 1)
      expect(place.left).toBeGreaterThan(place.pageWidth / 2)
    }
    await expectNoHorizontalOverflow(page)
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
