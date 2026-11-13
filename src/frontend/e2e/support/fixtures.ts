import AxeBuilder from '@axe-core/playwright'
import {
  expect,
  test as base,
  type APIRequestContext,
  type Locator,
  type Page,
} from '@playwright/test'

import { serverEnvironment, type CatalogState } from './stack'

export { expect }

export const catalogListPath = '/app-api/bootstrap/catalog/cards'
export const alphaCardId = '20000000-0000-0000-0000-000000000001'

/** Hosts the seeded catalog points images at; requests to them are answered locally. */
const fixtureImageHosts = new Set(['example.invalid'])
const placeholderImage =
  '<svg xmlns="http://www.w3.org/2000/svg" width="488" height="680"><rect width="488" height="680" fill="#555"/></svg>'

/** Base URL of the server whose catalog is in the given state (set by global setup). */
export function server(state: CatalogState): string {
  const url = process.env[serverEnvironment[state]]
  if (!url) {
    throw new Error(`${serverEnvironment[state]} is not set; is the ${state} server running?`)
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

export const test = base.extend<{ requestGuard: undefined; runtimeErrorGuard: undefined }>({
  // Every test: a page may talk only to its own origin. Fixture image hosts are answered
  // locally; any other request is aborted and fails the test.
  requestGuard: [
    async ({ context, page }, use) => {
      const servers = configuredOrigins()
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
        // A top-level navigation to a stack server sets the origin the page may use.
        if (
          request.isNavigationRequest() &&
          request.frame() === page.mainFrame() &&
          servers.has(url.origin)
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

/** No browser storage, cookies, or URL parameters beyond the catalog's own q/page. */
export async function expectNoClientSecrets(page: Page): Promise<void> {
  const storage = await page.evaluate(async () => ({
    localStorage: Object.keys(window.localStorage),
    sessionStorage: Object.keys(window.sessionStorage),
    indexedDb: (await window.indexedDB.databases()).map((database) => database.name ?? ''),
  }))
  expect(storage).toEqual({ localStorage: [], sessionStorage: [], indexedDb: [] })
  expect(await page.context().cookies()).toEqual([])

  const url = new URL(page.url())
  expect([...url.searchParams.keys()].filter((key) => key !== 'q' && key !== 'page')).toEqual([])
  expect(url.hash).toBe('')
  expect(url.username + url.password).toBe('')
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
