import { randomBytes } from 'node:crypto'
import { mkdirSync, renameSync, rmSync, statSync } from 'node:fs'
import { join } from 'node:path'
import { setTimeout as delay } from 'node:timers/promises'

import AxeBuilder from '@axe-core/playwright'
import {
  expect,
  test as base,
  type APIRequestContext,
  type Browser,
  type BrowserContext,
  type Locator,
  type Page,
  type Request,
} from '@playwright/test'

import { administratorEmail, locksRoot, redateAnalyticsFixture, serverEnvironment, type ServerName } from './stack'

export { expect }

type StorageState = Awaited<ReturnType<BrowserContext['storageState']>>

/** The catalog API; `/app-api/catalog/mtg/cards/{id}`, `/prints/{id}`, and `/filter-options` sit beside it. */
export const catalogListPath = '/app-api/catalog/mtg/cards'
export const catalogApiPrefix = '/app-api/catalog/mtg/'

/** Oracle cards and prints in the shared catalog read fixture (tests/Fixtures/catalog/catalog.v1.data.sql). */
export const alphaCardId = '20000000-0000-0000-0000-000000000001'
export const alphaPrintId = '30000000-0000-0000-0000-000000000001'
export const boltCardId = '4457ed35-7c10-48c8-9776-456485fdf070'
export const boltFeaturedPrintId = '6881d7c8-5bb7-4f8c-9f03-50fb1309d9c8'
export const fireIceCardId = 'ae92942b-919c-4ea9-b693-85fcef765d5a'
export const heraldCardId = '60000000-0000-4000-8000-000000000002'
export const lostEtchingCardId = '60000000-0000-4000-8000-000000000005'

/**
 * The harness users and groups of the collection fixture (tests/Fixtures/collection/collection.v1.data.sql),
 * loaded on the `available` server. Both users are read-only across the suite; journeys that change
 * data sign in as a fresh `uniqueEmail` user. Group ids are each group's representative copy.
 */
export const collectionFixture = {
  owner: { id: '70000000-0000-4000-8000-00000000000a', email: 'collection-fixture-a@example.test' },
  other: { id: '70000000-0000-4000-8000-00000000000b', email: 'collection-fixture-b@example.test' },
  groups: {
    catalogBacked: '71000000-0000-4000-8000-000000000001',
    unknownFinish: '71000000-0000-4000-8000-000000000002',
    printlessMtg: '71000000-0000-4000-8000-000000000003',
    manual: '71000000-0000-4000-8000-000000000004',
    threeCopies: '71000000-0000-4000-8000-000000000005',
  },
} as const

/**
 * The premium harness users of the analytics fixture (tests/Fixtures/analytics/analytics.data.sql),
 * loaded where the collection fixture is. Each user's latest snapshot is dated today (a test signed
 * in as one of them first re-dates the fixture to the current UTC day; see `analyticsFixtureDay`),
 * so a dashboard load reports it present without capturing. `history` has four snapshots
 * with one mover and one loser against yesterday; `single` has one snapshot, so no movers or
 * losers; `unpriced` has no priced position; `empty` has no cards and an empty snapshot. Every
 * other user is on the free tier. All four are read-only across the suite; journeys that change
 * data or the tier use a fresh `uniqueEmail` user.
 */
export const analyticsFixture = {
  history: { id: '72000000-0000-4000-8000-00000000000a', email: 'analytics-fixture-history@example.test' },
  single: { id: '72000000-0000-4000-8000-00000000000b', email: 'analytics-fixture-single@example.test' },
  unpriced: { id: '72000000-0000-4000-8000-00000000000c', email: 'analytics-fixture-unpriced@example.test' },
  empty: { id: '72000000-0000-4000-8000-00000000000d', email: 'analytics-fixture-empty@example.test' },
} as const

/** The premium analytics fixture users a stored session can belong to (see `analyticsFixture`). */
export type AnalyticsFixtureUser = keyof typeof analyticsFixture

/**
 * The redirect URI of the stub authorization clients the e2e suite registers. The page there is
 * the client's own (answered locally by the test), and its URL carries the authorization code
 * the client is meant to receive, so the end-of-test URL check skips that one path.
 */
export const clientCallbackPath = '/e2e/authorize-callback'

/** The browser-local theme key, the one storage entry the app may write. */
export const themeStorageKey = 'grimoire:theme'
/** The one Session Storage entry the app may write: the playtest page's deck and session handle. */
export const playtestStorageKey = 'grimoire:playtest'
const playtestDeckIdPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/iu
const playtestSessionIdPattern = /^[A-Za-z0-9_-]{22}$/u

/** Hosts the seeded catalog points images at; requests to them are answered locally. */
const fixtureImageHosts = new Set(['cards.scryfall.io', 'svgs.scryfall.io'])
const placeholderImage =
  '<svg xmlns="http://www.w3.org/2000/svg" width="488" height="680"><rect width="488" height="680" fill="#555"/></svg>'

/** Base URL of the named e2e server (set by global setup). */
export function server(name: ServerName): string {
  const url = process.env[serverEnvironment[name]]
  if (!url) {
    throw new Error(`${serverEnvironment[name]} is not set; is the ${name} server running?`)
  }
  return url
}

function configuredOrigins(): Set<string> {
  return new Set(
    Object.values(serverEnvironment)
      .map((name) => process.env[name])
      .filter((url): url is string => Boolean(url))
      .map((url) => new URL(url).origin),
  )
}

/**
 * A navigation of `page`'s main frame. A popup's first navigation has no frame yet, and
 * `request.frame()` throws for it; that request is not this page's navigation.
 */
function isMainFrameNavigation(request: Request, page: Page): boolean {
  if (!request.isNavigationRequest()) {
    return false
  }
  try {
    return request.frame() === page.mainFrame()
  } catch {
    return false
  }
}

/**
 * Who a stored session belongs to. `member` is a fresh `uniqueEmail` user. `administrator` is the
 * seeded administrator (`administratorEmail`), which only the `accounts` server holds. The
 * `collection-*` accounts are the read-only collection fixture users (`collectionFixture`), and
 * the `analytics-*` accounts the read-only premium analytics fixture users (`analyticsFixture`);
 * both fixtures are loaded only where the catalog fixture is (`available` and `accounts`).
 */
export type StoredAccount =
  | 'member'
  | 'administrator'
  | 'collection-owner'
  | 'collection-other'
  | `analytics-${AnalyticsFixtureUser}`

/** Signed-in storage states, one per project, server, and account. */
const storedSessions = new Map<string, StorageState>()

/**
 * The signed-in storage state for `account` on `serverName`, signing in once per worker, project,
 * server, and account and reusing it after that. A known address (the administrator and the
 * collection and analytics fixture users) collects one sign-in mail per sign-in, and the server
 * caps mails per address in its window (`Identity:RateLimits:AccessRequestMailsPerEmail`, raised
 * on every e2e server except `rate-limited`), so those accounts sign in once per worker and
 * project, not once per test. The cache lives in the worker, so a worker restarted after a failure signs in again.
 */
export async function storedSession(
  browser: Browser,
  project: string,
  serverName: ServerName,
  account: StoredAccount,
): Promise<StorageState> {
  const key = `${project}:${serverName}:${account}`
  let state = storedSessions.get(key)
  if (state === undefined) {
    // A context of its own, used against this one server only.
    const context = await browser.newContext()
    try {
      const page = await context.newPage()
      const baseUrl = server(serverName)
      if (account === 'administrator') {
        await signInAsAdministrator(page, baseUrl)
      } else if (account === 'collection-owner') {
        await signInAsKnownUser(page, baseUrl, collectionFixture.owner.email)
      } else if (account === 'collection-other') {
        await signInAsKnownUser(page, baseUrl, collectionFixture.other.email)
      } else if (account.startsWith('analytics-')) {
        // `StoredAccount` allows only `analytics-` followed by a fixture user's name.
        const user = account.slice('analytics-'.length) as AnalyticsFixtureUser
        await signInAsKnownUser(page, baseUrl, analyticsFixture[user].email)
      } else {
        await signIn(page, baseUrl, { email: uniqueEmail(`catalog-${serverName}`) })
      }
      await expectSessionCookies(context, baseUrl, 'signed-in')
      state = await context.storageState()
    } finally {
      await context.close()
    }
    storedSessions.set(key, state)
  }
  // One stored session per server comes from the per-server (and per-project) cache key above:
  // every server shares the host 127.0.0.1, so a cookie's domain cannot tell them apart. The
  // state may still hold storage only for this server's origin.
  const own = new URL(server(serverName))
  expect(
    state.origins.map((entry) => entry.origin).filter((origin) => origin !== own.origin),
    `stored session for ${key} holds another origin's storage`,
  ).toEqual([])
  return state
}

export const test = base.extend<{
  /**
   * Set with `test.use({ catalogServer })` on read-only checks: every test in that scope starts
   * signed in to that one server, reusing one sign-in per server, account, and project. Account
   * journeys leave it unset and sign in fresh.
   */
  catalogServer: ServerName | null
  /** Who the stored session belongs to (see `StoredAccount`). */
  catalogAccount: StoredAccount
  analyticsFixtureDay: undefined
  requestGuard: undefined
  runtimeErrorGuard: undefined
  storageGuard: undefined
}>({
  catalogServer: [null, { option: true }],
  catalogAccount: ['member', { option: true }],
  storageState: async ({ catalogServer, catalogAccount, browser, storageState }, use, testInfo) => {
    if (catalogServer === null) {
      await use(storageState)
      return
    }
    await use(await storedSession(browser, testInfo.project.name, catalogServer, catalogAccount))
  },
  // A test signed in as an analytics fixture user: the fixture is re-dated to the current UTC day
  // first, so a run that crosses midnight UTC still finds each user's latest snapshot dated today.
  analyticsFixtureDay: [
    async ({ catalogServer, catalogAccount }, use) => {
      if (catalogServer !== null && catalogAccount.startsWith('analytics-')) {
        redateAnalyticsFixture(catalogServer)
      }
      await use(undefined)
    },
    { auto: true },
  ],
  // Every test: a page may talk only to its own origin, and a test uses one server only (with
  // `catalogServer` set, that server). Fixture image hosts are answered locally; any other
  // request is aborted and fails the test.
  requestGuard: [
    async ({ catalogServer, context, page }, use) => {
      const servers = configuredOrigins()
      const allowedServer = catalogServer === null ? null : new URL(server(catalogServer)).origin
      const blocked: string[] = []
      let pageOrigin: string | null = null

      await context.route('**/*', (route) => {
        const request = route.request()
        const url = new URL(request.url())
        if (fixtureImageHosts.has(url.hostname)) {
          return route.fulfill({
            status: 200,
            contentType: 'image/svg+xml',
            body: placeholderImage,
          })
        }
        // The first top-level navigation to a stack server sets the origin the page may use; a
        // later one to a different server would mix sessions in one context, so it is refused.
        if (
          isMainFrameNavigation(request, page) &&
          servers.has(url.origin) &&
          (pageOrigin === null || pageOrigin === url.origin) &&
          (allowedServer === null || allowedServer === url.origin)
        ) {
          pageOrigin = url.origin
          return route.fallback()
        }
        if (url.origin === pageOrigin) {
          return route.fallback()
        }
        blocked.push(request.url())
        return route.abort('blockedbyclient')
      })

      await use(undefined)
      expect(blocked, 'requests outside the page origin and fixture image hosts').toEqual([])
    },
    { auto: true },
  ],
  // Every test: the app must not throw or log an error. Error HTTP responses are expected in
  // the unavailable and failure states, so only the browser's own "Failed to load resource"
  // report for them is ignored.
  runtimeErrorGuard: [
    async ({ page }, use) => {
      const errors: string[] = []
      page.on('pageerror', (error) => errors.push(`pageerror: ${error.message}`))
      page.on('console', (message) => {
        if (message.type() === 'error' && !message.text().startsWith('Failed to load resource')) {
          errors.push(`console.error: ${message.text()}`)
        }
      })

      await use(undefined)
      expect(errors, 'uncaught exceptions or console errors').toEqual([])
    },
    { auto: true },
  ],
  // Every test: wherever its pages end, browser storage holds at most the theme choice and no
  // address bar holds a token. Every page still open in the test's context is checked (the test
  // page, popups, and extra tabs); a page still on about:blank, or a test that already failed, is
  // skipped. Extra contexts a test opens itself are closed by that test before this runs.
  storageGuard: [
    async ({ context, page }, use, testInfo) => {
      await use(undefined)
      if (testInfo.status !== testInfo.expectedStatus) {
        return
      }
      for (const open of [page, ...context.pages().filter((other) => other !== page)]) {
        if (open.isClosed() || !/^https?:$/u.test(new URL(open.url()).protocol)) {
          continue
        }
        await settledStorageAllowlist(open)
        const address = addressForTokenCheck(open.url())
        if (address !== null) {
          expectNoTokenInUrl(address)
        }
      }
    },
    { auto: true },
  ],
})

/**
 * The storage allowlist, once the page has settled. A test may end with a navigation still in
 * flight (a Back, or the app replacing a link-token URL), which destroys the page's script
 * context mid-check; the check then waits for the new document and runs again.
 */
async function settledStorageAllowlist(page: Page): Promise<void> {
  for (let attempt = 1; ; attempt += 1) {
    await page.waitForLoadState('load')
    try {
      await expectStorageAllowlist(page)
      return
    } catch (error) {
      const navigated = error instanceof Error && /Execution context was destroyed|navigation/u.test(error.message)
      if (!navigated || attempt === 3) {
        throw error
      }
    }
  }
}

/**
 * The address the end-of-test token check reads, or null to skip it. Two protocol values are
 * token-shaped but are not identity secrets held by the application, so they are excused
 * narrowly, on a stack server only:
 * - the stub client's callback page carries the authorization code issued to that client; the
 *   page is the client's, not the application's, so only its `code` parameter is dropped before
 *   the check (its storage is checked too);
 * - an authorization request left on the server's `/openid/authorize` error page carries its
 *   PKCE `code_challenge`, a public S256 hash, which is dropped before the check.
 */
function addressForTokenCheck(href: string): string | null {
  const url = new URL(href)
  if (!configuredOrigins().has(url.origin)) {
    return href
  }
  if (url.pathname === clientCallbackPath) {
    // The stub client's callback legitimately carries its authorization code; check the rest.
    url.searchParams.delete('code')
  }
  if (url.pathname === '/openid/authorize') {
    url.searchParams.delete('code_challenge')
  }
  return url.href
}

/** Structural rules that must hold in every checked state, at any impact level. */
const requiredRules = new Set([
  'heading-order',
  'landmark-one-main',
  'page-has-heading-one',
  'region',
])

/**
 * Runs every default axe rule, WCAG and best practice. Fails on any serious or critical
 * finding, and on a finding of any impact from the structural rules above. Then holds the page's
 * form controls to the shared baseline (`expectControlBaseline`).
 */
export async function expectAxeClean(page: Page): Promise<void> {
  // An action notice fades in and out. Measured part-way through the fade, its text and buttons
  // read as lower contrast than they settle at, so the check waits for the fade to end.
  await expect(page.locator('.notice-enter-active, .notice-leave-active')).toHaveCount(0)
  const results = await new AxeBuilder({ page }).analyze()
  const findings = results.violations
    .filter(
      (violation) =>
        violation.impact === 'serious' ||
        violation.impact === 'critical' ||
        requiredRules.has(violation.id),
    )
    .map((violation) => ({
      id: violation.id,
      impact: violation.impact,
      targets: violation.nodes.map((node) => node.target.join(' ')),
    }))
  expect(findings).toEqual([])
  await expectControlBaseline(page)
}

/** The smallest font size an entry control may have: below it, a phone zooms the page on focus. */
const minimumEntryFontSize = 16

/**
 * The shared look of form controls, in whatever state the page is in:
 * - every visible text entry control (`input` of type text, search, email, number, url, or
 *   password, `textarea`) and `select` has a computed font size of at least 16 pixels;
 * - every visible checkbox and radio takes its tint from the styles (`accent-color` is not `auto`);
 * - every visible entry control marked invalid keeps its `--danger` border while the pointer is
 *   over it. Only a control that is the top element at its own centre is hovered, where it
 *   stands: nothing is scrolled, and a control under a dialog or outside the viewport is skipped.
 *   The pointer then moves to the page's top left corner, so no later step starts on a hovered
 *   control.
 */
export async function expectControlBaseline(page: Page): Promise<void> {
  const baseline = await page.evaluate((minimum) => {
    const entryTypes = new Set(['text', 'search', 'email', 'number', 'url', 'password'])
    const isEntry = (element: Element): element is HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement =>
      element instanceof HTMLTextAreaElement ||
      element instanceof HTMLSelectElement ||
      (element instanceof HTMLInputElement && entryTypes.has(element.type))
    const isChoice = (element: Element): element is HTMLInputElement =>
      element instanceof HTMLInputElement && (element.type === 'checkbox' || element.type === 'radio')
    const visible = (element: Element): boolean => {
      const box = element.getBoundingClientRect()
      return box.width > 0 && box.height > 0 && getComputedStyle(element).visibility === 'visible'
    }
    const describe = (element: HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement): string => {
      const tag = element.tagName.toLowerCase()
      const type = element instanceof HTMLInputElement ? `[type="${element.type}"]` : ''
      const id = element.id ? `#${element.id}` : ''
      const name = element.name ? `[name="${element.name}"]` : ''
      const label = (element.labels?.[0]?.textContent ?? element.getAttribute('aria-label') ?? '').replace(/\s+/gu, ' ').trim()
      return `${tag}${type}${id}${name}${label ? ` (${label})` : ''}`
    }

    const smallText: string[] = []
    const untinted: string[] = []
    const invalid: { index: number; name: string; x: number; y: number }[] = []
    // The index is the control's place among all controls, which the hover step reads it back by.
    document.querySelectorAll<HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement>('input, textarea, select').forEach((element, index) => {
      if (!visible(element)) {
        return
      }
      const style = getComputedStyle(element)
      if (isEntry(element)) {
        if (Number.parseFloat(style.fontSize) < minimum) {
          smallText.push(`${describe(element)}: ${style.fontSize}`)
        }
        if (element.getAttribute('aria-invalid') === 'true') {
          const box = element.getBoundingClientRect()
          const x = box.left + box.width / 2
          const y = box.top + box.height / 2
          if (document.elementFromPoint(x, y) === element) {
            invalid.push({ index, name: describe(element), x, y })
          }
        }
      } else if (isChoice(element) && style.accentColor === 'auto') {
        untinted.push(describe(element))
      }
    })
    return { smallText, untinted, invalid }
  }, minimumEntryFontSize)
  expect(baseline.smallText, `entry controls with a font size under ${String(minimumEntryFontSize)} pixels`).toEqual([])
  expect(baseline.untinted, 'checkboxes and radios whose accent-color is auto').toEqual([])

  if (baseline.invalid.length === 0) {
    return
  }
  try {
    for (const control of baseline.invalid) {
      await page.mouse.move(control.x, control.y)
      // Polled, so a border colour still in transition settles before it is judged.
      await expect
        .poll(
          async () => {
            const state = await page.evaluate((index) => {
              const element = document.querySelectorAll('input, textarea, select')[index]
              if (element === undefined) {
                return null
              }
              const style = getComputedStyle(element)
              const token = style.getPropertyValue('--danger').trim()
              // The token resolved to a computed colour by a probe element, so both sides are in
              // the browser's one serialization.
              const probe = document.createElement('span')
              probe.style.color = token
              document.body.append(probe)
              const danger = token === '' || probe.style.color === '' ? null : getComputedStyle(probe).color
              probe.remove()
              const border = new Set([style.borderTopColor, style.borderRightColor, style.borderBottomColor, style.borderLeftColor])
              return { hovered: element.matches(':hover'), border: [...border].join(' '), danger }
            }, control.index)
            if (state === null) {
              return 'the control left the page'
            }
            if (state.danger === null) {
              return '--danger does not resolve to a colour'
            }
            if (!state.hovered) {
              return 'the pointer at its centre does not hover it'
            }
            return state.border === state.danger ? 'the --danger colour' : `${state.border}, where --danger is ${state.danger}`
          },
          { message: `border colour of the invalid control ${control.name} while hovered`, timeout: 2_000 },
        )
        .toBe('the --danger colour')
    }
  } finally {
    await page.mouse.move(0, 0)
  }
}

export async function expectNoHorizontalOverflow(page: Page): Promise<void> {
  const overflow = await page.evaluate(() => {
    const root = document.documentElement
    return { scrollWidth: root.scrollWidth, clientWidth: root.clientWidth }
  })
  expect(overflow.scrollWidth, 'document wider than the viewport').toBeLessThanOrEqual(
    overflow.clientWidth,
  )
}

/** URL parameters the app may show: catalog state, and the sign-in return path and reason. */
const allowedSearchParameters = new Set([
  'q',
  'page',
  'sets[]',
  'rarities[]',
  'colors[]',
  'types[]',
  'returnUrl',
  'continue',
  'reason',
  // Collection context, normalized by src/shared/collectionUrlContext.ts.
  'acquisition_context',
  'return_to_card_id',
  'return_to',
  'add_print',
  'catalog_print_id',
  'sort',
  'game',
  // Deck workspace view state.
  'view',
  'group',
])

/** A link token is 43 base64url characters. */
const tokenShaped = /[A-Za-z0-9_-]{43}/u
const tokenRoutePath =
  /^\/users\/(?:log-in\/(?!confirm\/?$)[^/]+|settings\/confirm-email\/[^/]+|external-identities\/confirm\/[^/]+)\/?$/iu

/** The address bar holds no token route and no token-shaped value, in any part. */
export function expectNoTokenInUrl(href: string): void {
  const url = new URL(href)
  expect(url.pathname, 'token route in the address bar').not.toMatch(tokenRoutePath)
  expect(decodeURIComponent(url.pathname + url.search + url.hash), 'token-shaped value in the URL').not.toMatch(tokenShaped)
}

/**
 * Browser storage holds nothing but the theme choice and the playtest handle: Local Storage may
 * hold only `grimoire:theme` set to `light` or `dark`; Session Storage may hold only
 * `grimoire:playtest` (see `expectPlaytestHandle`); IndexedDB stays empty.
 */
export async function expectStorageAllowlist(page: Page): Promise<void> {
  const storage = await page.evaluate(async () => ({
    localStorage: Object.entries(window.localStorage),
    sessionStorage: Object.entries(window.sessionStorage),
    indexedDb: (await window.indexedDB.databases()).map((database) => database.name ?? ''),
  }))
  for (const [key, value] of storage.localStorage) {
    expect(key, 'Local Storage key outside the allowlist').toBe(themeStorageKey)
    expect(['light', 'dark'], `Local Storage ${themeStorageKey} value`).toContain(value)
  }
  for (const [key, value] of storage.sessionStorage) {
    expect(key, 'Session Storage key outside the allowlist').toBe(playtestStorageKey)
    expectPlaytestHandle(value)
  }
  expect(storage.indexedDb).toEqual([])
}

/** The `grimoire:playtest` value: JSON with exactly a UUID `deckId` and a 22-character base64url `sessionId`. */
function expectPlaytestHandle(value: string): void {
  let handle: unknown
  try {
    handle = JSON.parse(value)
  } catch {
    throw new Error(`Session Storage ${playtestStorageKey} is not JSON`)
  }
  expect(typeof handle === 'object' && handle !== null && !Array.isArray(handle), `${playtestStorageKey} is an object`).toBe(true)
  const entry = handle as Record<string, unknown>
  expect(Object.keys(entry).sort(), `${playtestStorageKey} members`).toEqual(['deckId', 'sessionId'])
  const { deckId, sessionId } = entry
  // Boolean checks with fixed messages, so a failure never prints the handle itself.
  expect(typeof deckId === 'string' && playtestDeckIdPattern.test(deckId), `${playtestStorageKey} deckId is a UUID`).toBe(true)
  expect(
    typeof sessionId === 'string' && playtestSessionIdPattern.test(sessionId),
    `${playtestStorageKey} sessionId is 22 base64url characters`,
  ).toBe(true)
}

/**
 * Storage within the allowlist, only the cookies the session state allows, and no URL parameters
 * beyond the allowlist, with no token-shaped value anywhere in the URL.
 */
export async function expectNoClientSecrets(page: Page, session: 'anonymous' | 'signed-in'): Promise<void> {
  await expectStorageAllowlist(page)
  await expectSessionCookies(page.context(), page.url(), session === 'anonymous' ? 'none' : 'signed-in')

  const url = new URL(page.url())
  expect([...url.searchParams.keys()].filter((key) => !allowedSearchParameters.has(key))).toEqual([])
  expectNoTokenInUrl(page.url())
  expect(url.hash).toBe('')
  expect(url.username + url.password).toBe('')
}

/**
 * The exact cookie set of one context, which is only ever used against one server.
 * `signed-in`: exactly `grimoire_session` (`Lax`) and `grimoire_antiforgery` (`Strict`), each
 * HttpOnly, host-only, path `/`, and not `Secure` over HTTP. `signed-out`: the session cookie is
 * gone; the antiforgery cookie may remain. `none`: no cookies.
 */
export async function expectSessionCookies(
  context: BrowserContext,
  baseUrl: string,
  expected: 'none' | 'signed-in' | 'signed-out',
): Promise<void> {
  const host = new URL(baseUrl).hostname
  const cookies = (await context.cookies())
    .map(({ name, domain, path, httpOnly, secure, sameSite }) => ({ name, domain, path, httpOnly, secure, sameSite }))
    .sort((left, right) => left.name.localeCompare(right.name))
  const attributes = { domain: host, path: '/', httpOnly: true, secure: false }
  const antiforgery = { name: 'grimoire_antiforgery', ...attributes, sameSite: 'Strict' as const }
  const session = { name: 'grimoire_session', ...attributes, sameSite: 'Lax' as const }

  if (expected === 'none') {
    expect(cookies).toEqual([])
  } else if (expected === 'signed-in') {
    expect(cookies).toEqual([antiforgery, session])
  } else {
    expect(cookies.filter((cookie) => cookie.name !== antiforgery.name)).toEqual([])
    for (const cookie of cookies) {
      expect(cookie).toEqual(antiforgery)
    }
  }
}

/** A mail address no other test or run uses. */
export function uniqueEmail(label: string): string {
  return `${label}-${Date.now().toString(36)}-${randomBytes(4).toString('hex')}@example.test`
}

interface MailboxMessage {
  to: string
  subject: string
  text: string
  sentAt: string
}

/** Messages the Development mail preview holds for `email`, oldest first. */
async function mailFor(baseUrl: string, email: string): Promise<MailboxMessage[]> {
  const response = await fetch(new URL('/dev/mailbox', baseUrl), { headers: { Accept: 'application/json' } })
  expect(response.status, 'GET /dev/mailbox (is Identity:MailPreview:Enabled set?)').toBe(200)
  const body = (await response.json()) as { messages: MailboxMessage[] }
  return body.messages.filter((message) => String(message.to).toLowerCase() === email.toLowerCase())
}

/** The mailed link kinds and the token route each one opens. */
const mailedLinkPatterns = {
  'sign-in': /https?:\/\/[^\s/]+\/users\/log-in\/[A-Za-z0-9_-]{43}/u,
  'email-change': /https?:\/\/[^\s/]+\/users\/settings\/confirm-email\/[A-Za-z0-9_-]{43}/u,
} as const

/**
 * Waits for message number `count` to `email` and returns the sign-in link in it. The link must
 * open on `baseUrl`'s origin: mailed links use `Identity:Issuer`, so a different origin means
 * the server (or, in external mode, `GRIMOIRE_E2E_BASE_URL`) is not the issuer.
 */
export async function readSignInLink(baseUrl: string, email: string, count = 1): Promise<string> {
  return readMailedLink(baseUrl, email, 'sign-in', count)
}

/** As `readSignInLink`, for the email-change link mailed to the new address. */
export async function readEmailChangeLink(baseUrl: string, newEmail: string, count = 1): Promise<string> {
  return readMailedLink(baseUrl, newEmail, 'email-change', count)
}

async function readMailedLink(
  baseUrl: string,
  email: string,
  kind: keyof typeof mailedLinkPatterns,
  count: number,
): Promise<string> {
  const origin = new URL(baseUrl).origin
  const pattern = mailedLinkPatterns[kind]
  const deadline = Date.now() + 10_000
  // Only messages of this kind count, so other mail to the same address (such as an email-change
  // notice) cannot shift the numbering.
  let messages: MailboxMessage[] = []
  while (Date.now() < deadline) {
    messages = (await mailFor(baseUrl, email)).filter((message) => pattern.test(message.text))
    if (messages.length >= count) {
      break
    }
    await delay(200)
  }
  const message = messages[count - 1]
  if (message === undefined) {
    throw new Error(`No ${kind} message number ${String(count)} for ${email} in ${origin}/dev/mailbox.`)
  }
  const link = pattern.exec(message.text)?.[0] ?? ''
  if (new URL(link).origin !== origin) {
    throw new Error(`The ${kind} link opens on ${new URL(link).origin}, not ${origin}; the base URL must be the Identity:Issuer origin.`)
  }
  return link
}

/**
 * Tabs forward until `target` has focus, checking that every stop on the way draws a visible
 * focus indicator. Fails if `target` is not reached within `limit` presses.
 */
export async function tabTo(page: Page, target: Locator, limit = 20): Promise<void> {
  for (let press = 0; press < limit; press += 1) {
    await page.keyboard.press('Tab')
    await expectVisibleFocus(page.locator(':focus'))
    if (await target.evaluate((element) => element === document.activeElement)) {
      return
    }
  }
  throw new Error(`Focus did not reach the element within ${String(limit)} Tab presses.`)
}

/** Requests a sign-in link through the access page and waits on check-email. */
export async function requestSignInLink(page: Page, baseUrl: string, email: string, returnUrl?: string): Promise<void> {
  const logIn = new URL('/users/log-in', baseUrl)
  if (returnUrl !== undefined) {
    logIn.searchParams.set('returnUrl', returnUrl)
  }
  await page.goto(logIn.href)
  await page.getByLabel('Email').fill(email)
  await page.getByRole('button', { name: 'Email Me A Sign-In Link' }).click()
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Check Your Email')
}

/**
 * Signs in through unified access and a mailed link, in this page's context. Resolves on the
 * page the sign-in returned to.
 */
export async function signIn(
  page: Page,
  baseUrl: string,
  {
    email,
    remember = true,
    returnUrl,
    message = 1,
  }: { email: string; remember?: boolean; returnUrl?: string; message?: number },
): Promise<void> {
  await requestSignInLink(page, baseUrl, email, returnUrl)
  const link = await readSignInLink(baseUrl, email, message)
  await page.goto(link)
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Confirm Sign-In')
  expectNoTokenInUrl(page.url())
  await page
    .getByRole('button', { name: remember ? 'Keep me signed in on this device' : 'Sign in only this time' })
    .click()
  await expect(page).not.toHaveURL(/\/users\/log-in\/confirm/u)
  await expectSignedIn(page)
}

/** The primary links: one navigation landmark, rendered only for a signed-in user. */
export function primaryNavigation(page: Page): Locator {
  return page.getByRole('navigation', { name: 'Primary Navigation' })
}

/**
 * Sees the primary links with one of them marked: `page` on the link's own page, `true` on a page
 * of its section. At and below 34rem (544 pixels) they are the bar fixed to the bottom of the
 * viewport; wider, they sit in the header's row.
 */
export async function expectPrimaryLinks(page: Page, current: string, value: 'page' | 'true'): Promise<void> {
  const navigation = primaryNavigation(page)
  await expect(navigation.locator('[aria-current]')).toHaveText([current])
  await expect(navigation.getByRole('link', { name: current, exact: true })).toHaveAttribute('aria-current', value)
  const narrow = (page.viewportSize()?.width ?? Number.POSITIVE_INFINITY) <= 544
  if (!narrow) {
    await expect(navigation).not.toHaveCSS('position', 'fixed')
    return
  }
  await expect(navigation).toHaveCSS('position', 'fixed')
  const box = await navigation.boundingBox()
  const viewport = page.viewportSize()
  if (box === null || viewport === null) {
    throw new Error('The bottom bar has no box.')
  }
  expect(Math.abs(box.y + box.height - viewport.height)).toBeLessThanOrEqual(1)
}

/** The navigation named Account: the Account button and, while it is open, its panel. */
export function accountMenu(page: Page): Locator {
  return page.getByRole('navigation', { name: 'Account' })
}

function accountButton(page: Page): Locator {
  return accountMenu(page).getByRole('button', { name: 'Account', exact: true })
}

/**
 * Presses Account if the menu is closed, and returns the Account navigation. A closed menu renders
 * no item, so a test opens it before it asserts that an item is absent.
 */
export async function openAccountMenu(page: Page): Promise<Locator> {
  // The routed view is on the page first, so the press does not race the first navigation.
  await expect(page.locator('main h1').first()).toBeVisible()
  const button = accountButton(page)
  if ((await button.getAttribute('aria-expanded')) !== 'true') {
    await button.click()
  }
  await expect(button).toHaveAttribute('aria-expanded', 'true')
  return accountMenu(page)
}

/**
 * Whether the open account menu holds an Admin link. A closed menu renders no item, so the check
 * opens it and sees Settings there before it reads Admin; it closes the menu again so the panel
 * covers nothing the test presses next.
 */
export async function expectAdminLink(page: Page, shown: boolean): Promise<void> {
  const menu = await openAccountMenu(page)
  await expect(menu.getByRole('link', { name: 'Settings', exact: true })).toBeVisible()
  await expect(menu.getByRole('link', { name: 'Admin', exact: true })).toHaveCount(shown ? 1 : 0)
  await closeAccountMenu(page)
}

/** Presses Account if the menu is open, so its panel covers no control the test presses next. */
export async function closeAccountMenu(page: Page): Promise<void> {
  const button = accountButton(page)
  if ((await button.getAttribute('aria-expanded')) === 'true') {
    await button.click()
  }
  await expect(button).toHaveAttribute('aria-expanded', 'false')
}

/** The Account button renders only from an authenticated session status. */
export async function expectSignedIn(page: Page): Promise<void> {
  await expect(accountButton(page)).toBeVisible()
}

/**
 * No Account button, and a visible Sign In link except on the sign-in route, where the header shows none.
 * A page whose session status has not arrived yet also shows no Account button, so a caller first
 * waits for something only the settled page shows (the action it took, or the routed heading).
 */
export async function expectSignedOut(page: Page): Promise<void> {
  await expect(page.getByRole('button', { name: 'Account', exact: true })).toHaveCount(0)
  // Sign-out from a page that needs a session moves to the sign-in route a moment later.
  await expect(async () => {
    if (new URL(page.url()).pathname !== '/users/log-in') {
      await expect(page.locator('header.site-header').getByRole('link', { name: 'Sign In', exact: true })).toBeVisible({
        timeout: 1_000,
      })
    }
  }).toPass({ timeout: 10_000 })
}

/** Opens the account menu and presses Sign Out. */
export async function signOut(page: Page): Promise<void> {
  const menu = await openAccountMenu(page)
  await menu.getByRole('button', { name: 'Sign Out' }).click()
}

const lockPollMs = 100
/** No locked section runs this long, so an older lock was left by a crashed worker. */
const staleLockMs = 120_000

/**
 * Runs `action` while holding the cross-worker lock `name`: an atomic directory under
 * `locksRoot`, which `startStack` empties. While it waits, the test's timeout grows by the time
 * waited, so waiting never uses up its budget. Call it only inside a test or a test-scoped
 * fixture.
 */
export async function withLock<T>(name: string, action: () => Promise<T>): Promise<T> {
  const path = join(locksRoot, encodeURIComponent(name))
  mkdirSync(locksRoot, { recursive: true })
  const info = base.info()
  // The timeout is raised before each wait, by the time since the last raise plus the wait.
  let creditedUntil = Date.now()
  for (;;) {
    try {
      mkdirSync(path)
      break
    } catch (error) {
      if ((error as NodeJS.ErrnoException).code !== 'EEXIST') {
        throw error
      }
    }
    try {
      if (Date.now() - statSync(path).mtimeMs > staleLockMs) {
        // Renaming first lets only one waiter break a stale lock: a second rename finds nothing.
        const stale = `${path}.stale-${randomBytes(4).toString('hex')}`
        renameSync(path, stale)
        rmSync(stale, { recursive: true, force: true })
        continue
      }
    } catch {
      // Released or broken by another waiter meanwhile; try again at once.
      continue
    }
    if (info.timeout > 0) {
      const now = Date.now()
      info.setTimeout(info.timeout + (now - creditedUntil) + lockPollMs)
      creditedUntil = now + lockPollMs
    }
    await delay(lockPollMs)
  }
  try {
    return await action()
  } finally {
    rmSync(path, { recursive: true, force: true })
  }
}

/**
 * Signs in as a user with a known address (the seeded administrator or a collection fixture
 * user). Unlike a unique address, a known one collects a sign-in message per sign-in across the
 * run, so the link used is the one after those already sent. A lock per server and address keeps
 * another worker's sign-in to it from interleaving between the count and the read. Prefer a
 * stored session (`catalogAccount`): it signs in once per worker, project, and server.
 */
export async function signInAsKnownUser(page: Page, baseUrl: string, email: string): Promise<void> {
  await withLock(`sign-in ${new URL(baseUrl).host} ${email.toLowerCase()}`, async () => {
    const sent = (await mailFor(baseUrl, email)).filter((entry) => mailedLinkPatterns['sign-in'].test(entry.text))
    await signIn(page, baseUrl, { email, message: sent.length + 1 })
  })
}

/** Signs in as the seeded administrator (see `signInAsKnownUser`). */
export async function signInAsAdministrator(page: Page, baseUrl: string): Promise<void> {
  await signInAsKnownUser(page, baseUrl, administratorEmail)
}

/**
 * Answers the browser card-detail read for `cardId` with the real body, its catalog data date set to
 * `asOf` and `display`: the fixture's latest import records no source time, so this is how a browser
 * test reaches a dated catalog without changing the shared fixture.
 */
export async function datedCardDetail(page: Page, cardId: string, asOf: string, display: string): Promise<void> {
  await page.route(
    (url) => url.pathname === `${catalogApiPrefix}cards/${cardId}`,
    async (route) => {
      const response = await route.fetch()
      const body = (await response.json()) as { data: Record<string, unknown> }
      body.data['catalog_data_as_of'] = asOf
      body.data['catalog_data_as_of_display'] = display
      await route.fulfill({ response, body: JSON.stringify(body) })
    },
  )
}

/** Fetches a real problem body from a running server, to build mocked states from. */
export async function realProblem(
  request: APIRequestContext,
  url: string,
  expectedStatus: number,
): Promise<Record<string, unknown>> {
  const response = await request.get(url)
  expect(response.status()).toBe(expectedStatus)
  expect(response.headers()['content-type']).toContain('application/problem+json')
  return (await response.json()) as Record<string, unknown>
}

/** What the focused element's focus ring looks like, measured in the page. */
export interface FocusRing {
  /** The element matches `:focus-visible`. */
  focusVisible: boolean
  /** The element that draws the ring: the focused element, or an ancestor drawing it for it. */
  drawnBy: string | null
  /** The ring's color, as computed. */
  color: string | null
  /** The colors the ring sits on: the painted background behind it (each gradient stop counts). */
  backgrounds: string[]
  /** The lowest contrast between the ring and any background it sits on. */
  contrast: number
}

/**
 * Measures the focus ring of `locator`'s element. The ring is an outline drawn by the element or,
 * when the element draws none (a radio inside a filled label), by the nearest ancestor that
 * does. A ring with a non-negative offset sits outside its owner, on the nearest painted
 * ancestor's background; an inset ring sits on the owner's own background. Translucent layers
 * are composited down to the first opaque one (or the white canvas).
 */
export async function measureFocusRing(locator: Locator): Promise<FocusRing> {
  return locator.evaluate(async (element) => {
    // Let focus transitions (the skip link slides in) settle before measuring.
    await Promise.all(element.getAnimations().map((animation) => animation.finished))

    type Rgba = [number, number, number, number]
    const parse = (value: string): Rgba | null => {
      const match = /^rgba?\(([^)]*)\)$/u.exec(value.trim())
      if (!match) {
        return null
      }
      const parts = (match[1] ?? '').split(/[\s,/]+/u).filter(Boolean).map((part) => Number.parseFloat(part))
      if (parts.length < 3 || parts.some((part) => Number.isNaN(part))) {
        return null
      }
      return [parts[0] ?? 0, parts[1] ?? 0, parts[2] ?? 0, parts[3] ?? 1]
    }
    const over = (top: Rgba, bottom: Rgba): Rgba => {
      const alpha = top[3] + bottom[3] * (1 - top[3])
      if (alpha === 0) {
        return [0, 0, 0, 0]
      }
      const mix = (index: 0 | 1 | 2) => (top[index] * top[3] + bottom[index] * bottom[3] * (1 - top[3])) / alpha
      return [mix(0), mix(1), mix(2), alpha]
    }
    const luminance = ([r, g, b]: Rgba) => {
      const linear = (channel: number) => {
        const srgb = channel / 255
        return srgb <= 0.04045 ? srgb / 12.92 : ((srgb + 0.055) / 1.055) ** 2.4
      }
      return 0.2126 * linear(r) + 0.7152 * linear(g) + 0.0722 * linear(b)
    }
    const ratio = (left: Rgba, right: Rgba) => {
      const [lighter, darker] = [luminance(left), luminance(right)].sort((a, b) => b - a) as [number, number]
      return (lighter + 0.05) / (darker + 0.05)
    }
    const describe = (node: Element) =>
      `${node.tagName.toLowerCase()}${node.id ? `#${node.id}` : ''}${[...node.classList].map((name) => `.${name}`).join('')}`
    const drawsRing = (node: Element) => {
      const style = getComputedStyle(node)
      return style.outlineStyle !== 'none' && Number.parseFloat(style.outlineWidth) > 0
    }

    const focusVisible = element.matches(':focus-visible')
    let owner: Element | null = element
    while (owner !== null && !drawsRing(owner)) {
      owner = owner.parentElement
    }
    if (owner === null) {
      return { focusVisible, drawnBy: null, color: null, backgrounds: [], contrast: 0 }
    }
    const ownerStyle = getComputedStyle(owner)
    const ringColor = parse(ownerStyle.outlineColor)

    // The backgrounds behind the ring: translucent layers collected until an opaque color or a
    // gradient, whose stops are each a candidate.
    let layer: Element | null = Number.parseFloat(ownerStyle.outlineOffset) < 0 ? owner : owner.parentElement
    const translucent: Rgba[] = []
    let bases: Rgba[] = []
    while (layer !== null && bases.length === 0) {
      const style = getComputedStyle(layer)
      const stops = [...style.backgroundImage.matchAll(/rgba?\([^)]*\)/gu)]
        .map((stop) => parse(stop[0]))
        .filter((stop): stop is Rgba => stop !== null)
      const color = parse(style.backgroundColor)
      if (stops.length > 0) {
        bases = stops.map((stop) => (color === null ? stop : over(stop, color)))
      } else if (color !== null && color[3] >= 1) {
        bases = [color]
      } else if (color !== null && color[3] > 0) {
        translucent.push(color)
      }
      layer = layer.parentElement
    }
    if (bases.length === 0) {
      bases = [[255, 255, 255, 1]]
    }
    const backgrounds = bases.map((base) => translucent.reduceRight((below, top) => over(top, below), base))
    const contrast =
      ringColor === null
        ? 0
        : Math.min(...backgrounds.map((background) => ratio(over(ringColor, background), background)))
    const css = ([r, g, b, a]: Rgba) => `rgba(${[r, g, b].map((channel) => Math.round(channel)).join(', ')}, ${a})`
    return {
      focusVisible,
      drawnBy: owner === element ? 'self' : describe(owner),
      color: ownerStyle.outlineColor,
      backgrounds: backgrounds.map(css),
      contrast,
    }
  })
}

/** Non-text contrast for a focus indicator (WCAG 1.4.11). */
export const minimumFocusContrast = 3

/**
 * The element has keyboard focus and draws a visible focus ring: it matches `:focus-visible`,
 * an outline is drawn for it (by itself or an ancestor that draws its ring), and the ring's
 * color has at least 3:1 contrast against every background it sits on.
 */
export async function expectVisibleFocus(locator: Locator): Promise<void> {
  await expect(locator).toBeFocused()
  const ring = await measureFocusRing(locator)
  const summary = JSON.stringify(ring)
  expect(ring.focusVisible, `not :focus-visible: ${summary}`).toBe(true)
  expect(ring.drawnBy, `no focus ring drawn: ${summary}`).not.toBeNull()
  expect(ring.contrast, `focus ring contrast below 3:1: ${summary}`).toBeGreaterThanOrEqual(minimumFocusContrast)
}

/** The polite live region on the catalog list and detail routes. */
export function catalogStatus(page: Page) {
  return page.locator('.catalog-status')
}

/** The region the shell shows action notices in. It is absent while no notice shows. */
export function noticeStack(page: Page) {
  return page.getByRole('region', { name: 'Notices', exact: true })
}

/** Presses each Dismiss button until no notice shows, for a test whose next press a notice would cover. */
export async function dismissNotices(page: Page): Promise<void> {
  const dismiss = noticeStack(page).getByRole('button', { name: 'Dismiss' })
  await expect(async () => {
    if ((await dismiss.count()) > 0) {
      await dismiss.first().click({ timeout: 1_000 })
    }
    await expect(noticeStack(page)).toHaveCount(0, { timeout: 250 })
  }).toPass()
}

/** A notice that stays: still shown after ten seconds, twice a timed notice's lifetime, and removed by Dismiss. */
export async function expectStayingNotice(page: Page, text: string): Promise<void> {
  const notice = noticeStack(page).getByText(text, { exact: true })
  await expect(notice).toBeVisible()
  await page.waitForTimeout(10_000)
  await expect(notice).toBeVisible()
  await dismissNotices(page)
}
