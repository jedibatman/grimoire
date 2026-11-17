import { randomBytes } from 'node:crypto'
import { setTimeout as delay } from 'node:timers/promises'

import AxeBuilder from '@axe-core/playwright'
import {
  expect,
  test as base,
  type APIRequestContext,
  type BrowserContext,
  type Locator,
  type Page,
} from '@playwright/test'

import { serverEnvironment, type ServerName } from './stack'

export { expect }

type StorageState = Awaited<ReturnType<BrowserContext['storageState']>>

export const catalogListPath = '/app-api/bootstrap/catalog/cards'
export const alphaCardId = '20000000-0000-0000-0000-000000000001'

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

/** Signed-in storage states for read-only catalog checks, one per server and project. */
const catalogSessions = new Map<string, StorageState>()

export const test = base.extend<{
  /**
   * Set with `test.use({ catalogServer })` on read-only catalog checks: every test in that
   * scope starts signed in to that one server, reusing one sign-in per server and project.
   * Account journeys leave it unset and sign in fresh.
   */
  catalogServer: ServerName | null
  requestGuard: undefined
  runtimeErrorGuard: undefined
}>({
  catalogServer: [null, { option: true }],
  storageState: async ({ catalogServer, browser, storageState }, use, testInfo) => {
    if (catalogServer === null) {
      await use(storageState)
      return
    }
    const key = `${testInfo.project.name}:${catalogServer}`
    let state = catalogSessions.get(key)
    if (state === undefined) {
      // A context of its own, used against this one server only.
      const context = await browser.newContext()
      try {
        const page = await context.newPage()
        await signIn(page, server(catalogServer), { email: uniqueEmail(`catalog-${catalogServer}`) })
        await expectSessionCookies(context, server(catalogServer), 'signed-in')
        state = await context.storageState()
      } finally {
        await context.close()
      }
      catalogSessions.set(key, state)
    }
    // One stored session per server comes from the per-server (and per-project) cache key above:
    // every server shares the host 127.0.0.1, so a cookie's domain cannot tell them apart. The
    // state may still hold storage only for this server's origin.
    const own = new URL(server(catalogServer))
    expect(
      state.origins.map((entry) => entry.origin).filter((origin) => origin !== own.origin),
      `stored session for ${key} holds another origin's storage`,
    ).toEqual([])
    await use(state)
  },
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
          request.isNavigationRequest() &&
          request.frame() === page.mainFrame() &&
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
})

/** Structural rules that must hold in every checked state, at any impact level. */
const requiredRules = new Set([
  'heading-order',
  'landmark-one-main',
  'page-has-heading-one',
  'region',
])

/**
 * Runs every default axe rule, WCAG and best practice. Fails on any serious or critical
 * finding, and on a finding of any impact from the structural rules above.
 */
export async function expectAxeClean(page: Page): Promise<void> {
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
const allowedSearchParameters = new Set(['q', 'page', 'returnUrl', 'continue', 'reason'])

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
 * No browser storage, only the cookies the session state allows, and no URL parameters beyond
 * the allowlist, with no token-shaped value anywhere in the URL.
 */
export async function expectNoClientSecrets(page: Page, session: 'anonymous' | 'signed-in'): Promise<void> {
  const storage = await page.evaluate(async () => ({
    localStorage: Object.keys(window.localStorage),
    sessionStorage: Object.keys(window.sessionStorage),
    indexedDb: (await window.indexedDB.databases()).map((database) => database.name ?? ''),
  }))
  expect(storage).toEqual({ localStorage: [], sessionStorage: [], indexedDb: [] })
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
  throw new Error(`Focus did not reach the target within ${String(limit)} Tab presses.`)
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
  { email, remember = true, returnUrl }: { email: string; remember?: boolean; returnUrl?: string },
): Promise<void> {
  await requestSignInLink(page, baseUrl, email, returnUrl)
  const link = await readSignInLink(baseUrl, email)
  await page.goto(link)
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Confirm Sign-In')
  expectNoTokenInUrl(page.url())
  await page
    .getByRole('button', { name: remember ? 'Keep me signed in on this device' : 'Sign in only this time' })
    .click()
  await expect(page).not.toHaveURL(/\/users\/log-in\/confirm/u)
  await expect(page.getByRole('button', { name: 'Sign Out' })).toBeVisible()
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

/** The element has keyboard focus and draws a visible focus indicator. */
export async function expectVisibleFocus(locator: Locator): Promise<void> {
  await expect(locator).toBeFocused()
  const visible = await locator.evaluate(async (element) => {
    // Let focus transitions settle before measuring.
    await Promise.all(element.getAnimations().map((animation) => animation.finished))
    const style = getComputedStyle(element)
    return (
      element.matches(':focus-visible') &&
      ((style.outlineStyle !== 'none' && Number.parseFloat(style.outlineWidth) > 0) ||
        style.boxShadow !== 'none')
    )
  })
  expect(visible, 'no visible focus indicator').toBe(true)
}

/** The polite live region on the catalog list and detail routes. */
export function catalogStatus(page: Page) {
  return page.locator('.catalog-status')
}
