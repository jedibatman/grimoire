import type { Page, Route } from '@playwright/test'

import {
  alphaCardId,
  alphaPrintId,
  boltCardId,
  catalogListPath,
  expect,
  expectAxeClean,
  expectNoHorizontalOverflow,
  expectStorageAllowlist,
  expectNoTokenInUrl,
  expectVisibleFocus,
  fireIceCardId,
  heraldCardId,
  lostEtchingCardId,
  realProblem,
  server,
  signIn,
  test,
  themeStorageKey,
  uniqueEmail,
} from './support/fixtures'
import type { ServerName } from './support/stack'

// Accessibility matrix (design Decision 9). Every Vue route and state, in three color schemes
// (light, dark, and a stored choice that contradicts the operating system), at both viewport
// projects. Each row runs axe, checks for sideways scrolling, and checks that the resolved
// `data-theme` matches the scheme. Read-only: rows that need a session reuse the per-server
// sign-in, except the settings rows, which sign in fresh so the ten-minute recency window never
// turns them into the reauthentication state (that state is its own row).
//
// | Route or state                      | Server     | Session  | How it is reached                                        |
// | ----------------------------------- | ---------- | -------- | -------------------------------------------------------- |
// | Home, anonymous                     | not_ready  | none     | `/`                                                      |
// | Sign in                             | not_ready  | none     | `/users/log-in`                                          |
// | Sign in required                    | not_ready  | none     | `/catalog/mtg/cards` redirects to sign-in with a reason  |
// | Check your email                    | not_ready  | none     | `/users/check-email`                                     |
// | Confirm sign-in, no link held       | not_ready  | none     | `/users/log-in/confirm`                                  |
// | Approve external sign-in, no link   | not_ready  | none     | `/users/external-identities/confirm`                     |
// | Page not found                      | not_ready  | none     | `/no/such/route`                                         |
// | Catalog absent, list and detail     | absent     | stored   | `/catalog/mtg/cards`, `/catalog/mtg/cards/{alpha}`       |
// | Catalog not ready                   | not_ready  | stored   | `/catalog/mtg/cards`                                     |
// | Home, signed in                     | available  | stored   | `/`                                                      |
// | Browse                              | available  | stored   | `/catalog/mtg/cards`                                     |
// | Search results                      | available  | stored   | `?q=alpha`                                               |
// | Filter chips                        | available  | stored   | `?sets[]=TST&colors[]=R`                                 |
// | Filters dialog open                 | available  | stored   | Filters button                                           |
// | Empty search                        | available  | stored   | `?q=no-such-card-zz`                                     |
// | Search text too long                | available  | stored   | `?q=` with 201 characters                                |
// | Loading                             | available  | stored   | list request held by `page.route`                        |
// | Request failed                      | available  | stored   | list answered 500 from a real problem body               |
// | Catalog incompatible (both reasons) | available  | stored   | list answered 503 from a real problem body               |
// | Catalog sign-in required            | available  | stored   | list answered 401 from a real problem body               |
// | Sign-in unavailable                 | available  | stored   | session status answered 503 from a real problem body     |
// | Oracle detail                       | available  | stored   | `/catalog/mtg/cards/{bolt}`                              |
// | Image dialog open                   | available  | stored   | Enlarge image button on the Oracle detail                |
// | Second face                         | available  | stored   | `/catalog/mtg/cards/{fire-ice}`, then the Ice face       |
// | Release pending                     | available  | stored   | `/catalog/mtg/cards/{horizon-herald}`                    |
// | No image                            | available  | stored   | `/catalog/mtg/cards/{lost-etching}`                      |
// | Print detail                        | available  | stored   | `/catalog/mtg/prints/{alpha print}`                      |
// | Card not found                      | available  | stored   | `/catalog/mtg/cards/{unknown}`                           |
// | Print not found                     | available  | stored   | `/catalog/mtg/prints/not-a-print-id`                     |
// | Administrator denial redirect       | available  | stored   | `/admin` as a member: home, with the denial announced    |
// | Operator console, loading           | accounts   | admin    | console read held by `page.route`                        |
// | Operator console                    | accounts   | admin    | `/admin`                                                 |
// | Operator console, degraded section  | accounts   | admin    | the real console body with Card Data marked degraded     |
// | Refresh job not found               | accounts   | admin    | `/admin/jobs/999999999`                                  |
// | Cancel confirmation open            | accounts   | admin    | Queue Seed Refresh, then Cancel Job on that queued job   |
// | Retry confirmation open             | accounts   | admin    | that job reshaped as discarded in the real console body  |
// | Import field errors                 | accounts   | admin    | a local import refused: server-local files not enabled   |
// | Job ineligible                      | accounts   | admin    | a stale job page cancels a job a second tab cancelled    |
// | Account settings                    | accounts   | fresh    | sign in, then `/users/settings`                          |
// | Reauthentication                    | accounts   | fresh    | sign in, then `/users/log-in?reason=reauthentication-…`  |
// | Email change, no link held          | accounts   | fresh    | sign in, then `/users/settings/confirm-email`            |
// | Email change, link held             | accounts   | fresh    | then a token-shaped link no email ever carried           |
// | Email change, link refused          | accounts   | fresh    | then Confirm: the server refuses the unknown token       |
//
// The administrator rows reuse one stored sign-in as the seeded administrator per project. They
// queue real seed refresh jobs, which stay queued because e2e runs no worker; a repeat queue
// answers with the job already queued, and the job-ineligible row cancels the one it uses.
//
// The three email-change states share one fresh sign-in per scheme. The refused confirmation
// changes nothing on the server: the token was never issued.
//
// Focus checks for the filters dialog, the image dialog, and paging run in every scheme, and a
// full Tab walk of the shell and catalog list checks every stop's focus ring contrast.

type ColorScheme = 'light' | 'dark'

interface Scheme {
  name: string
  colorScheme: ColorScheme
  stored: ColorScheme | null
  expected: ColorScheme
}

const schemes: Scheme[] = [
  { name: 'light', colorScheme: 'light', stored: null, expected: 'light' },
  { name: 'dark', colorScheme: 'dark', stored: null, expected: 'dark' },
  { name: 'stored light on a dark system', colorScheme: 'dark', stored: 'light', expected: 'light' },
]

interface Row {
  name: string
  /** The page's level-one heading once the state is showing. */
  heading: string | RegExp
  open: (page: Page) => Promise<void>
}

const unknownId = '2fffffff-ffff-4fff-8fff-ffffffffffff'

function at(name: ServerName, path: string): string {
  return new URL(path, server(name)).href
}

/** Applies the scheme before any page script runs, including the theme head script. */
async function applyScheme(page: Page, scheme: Scheme): Promise<void> {
  await page.emulateMedia({ colorScheme: scheme.colorScheme })
  await page.addInitScript(
    ([key, stored]) => {
      if (stored !== null) {
        window.localStorage.setItem(key, stored)
      }
    },
    [themeStorageKey, scheme.stored] as const,
  )
}

/**
 * Tabs from the top of the page until focus leaves it, checking every stop's focus ring (drawn,
 * and at least 3:1 against what it sits on). Returns each stop as `tag:type-or-name`.
 */
async function walkFocus(page: Page, limit = 80): Promise<string[]> {
  await page.evaluate(() => {
    ;(document.activeElement as HTMLElement | null)?.blur()
    window.scrollTo(0, 0)
  })
  const stops: string[] = []
  for (let press = 0; press < limit; press += 1) {
    await page.keyboard.press('Tab')
    const stop = await page.evaluate(() => {
      const element = document.activeElement
      if (!(element instanceof HTMLElement) || element === document.body) {
        return null
      }
      const kind = element instanceof HTMLInputElement ? element.type : (element.textContent ?? '').replace(/\s+/gu, ' ').trim()
      return `${element.tagName.toLowerCase()}:${kind}`
    })
    if (stop === null || stop === stops[0]) {
      return stops
    }
    await expectVisibleFocus(page.locator(':focus'))
    stops.push(stop)
  }
  throw new Error(`Focus did not leave the page within ${String(limit)} Tab presses: ${stops.join(' → ')}`)
}

async function expectRow(page: Page, row: Row, scheme: Scheme): Promise<void> {
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(row.heading)
  await expect(page.locator('html')).toHaveAttribute('data-theme', scheme.expected)
  await expectAxeClean(page)
  await expectNoHorizontalOverflow(page)
  await expectStorageAllowlist(page)
}

/** A real problem body from this server, reshaped into another problem. */
async function problemFrom(page: Page, name: ServerName, overrides: Record<string, unknown>): Promise<string> {
  const notFound = await realProblem(page.request, at(name, '/app-api/nope'), 404)
  return JSON.stringify({ ...notFound, ...overrides })
}

async function fulfillList(page: Page, status: number, body: string): Promise<void> {
  await page.route(
    (url) => url.pathname === catalogListPath,
    (route) => route.fulfill({ status, contentType: 'application/problem+json', body }),
  )
}

const anonymousRows: Row[] = [
  { name: 'home, anonymous', heading: 'Build from the cards you own.', open: (page) => page.goto(at('not_ready', '/')).then(() => undefined) },
  { name: 'sign in', heading: 'Sign In Or Create Your Account', open: (page) => page.goto(at('not_ready', '/users/log-in')).then(() => undefined) },
  {
    name: 'sign in required',
    heading: 'Sign In Or Create Your Account',
    open: async (page) => {
      await page.goto(at('not_ready', '/catalog/mtg/cards?q=bolt'))
      await expect(page).toHaveURL(/\/users\/log-in\?/u)
    },
  },
  { name: 'check your email', heading: /.+/u, open: (page) => page.goto(at('not_ready', '/users/check-email')).then(() => undefined) },
  { name: 'confirm sign-in, no link held', heading: /.+/u, open: (page) => page.goto(at('not_ready', '/users/log-in/confirm')).then(() => undefined) },
  {
    name: 'approve external sign-in, no link held',
    heading: 'Approve External Sign-In',
    open: async (page) => {
      await page.goto(at('not_ready', '/users/external-identities/confirm'))
      await expect(page.getByRole('alert')).toHaveText('This link is no longer available here. Reopen it from your email.')
    },
  },
  { name: 'page not found', heading: 'Page Not Found', open: (page) => page.goto(at('not_ready', '/no/such/route')).then(() => undefined) },
]

const absentRows: Row[] = [
  { name: 'catalog absent, list', heading: 'MTG Catalog', open: (page) => page.goto(at('absent', '/catalog/mtg/cards')).then(() => undefined) },
  {
    name: 'catalog absent, detail',
    heading: 'Card Detail',
    open: async (page) => {
      await page.goto(at('absent', `/catalog/mtg/cards/${alphaCardId}`))
      await expect(page.getByRole('heading', { level: 2 })).toHaveText('Catalog Not Set Up')
    },
  },
]

const notReadyRows: Row[] = [
  {
    name: 'catalog not ready',
    heading: 'MTG Catalog',
    open: async (page) => {
      await page.goto(at('not_ready', '/catalog/mtg/cards'))
      await expect(page.getByRole('heading', { level: 2 })).toHaveText('Catalog Not Imported Yet')
    },
  },
]

function list(page: Page, query = '') {
  return page.goto(at('available', `/catalog/mtg/cards${query}`))
}

const availableRows: Row[] = [
  { name: 'home, signed in', heading: 'Build from the cards you own.', open: (page) => page.goto(at('available', '/')).then(() => undefined) },
  {
    name: 'browse',
    heading: 'MTG Catalog',
    open: async (page) => {
      await list(page)
      await expect(page.getByRole('heading', { level: 2 })).toHaveText('Browse Cards')
    },
  },
  {
    name: 'search results',
    heading: 'MTG Catalog',
    open: async (page) => {
      await list(page, '?q=alpha')
      await expect(page.getByRole('heading', { level: 2 })).toHaveText('Results For “alpha”')
    },
  },
  {
    name: 'filter chips',
    heading: 'MTG Catalog',
    open: async (page) => {
      await list(page, '?sets[]=TST&colors[]=R')
      await expect(page.getByRole('group', { name: 'Active filters' })).toBeVisible()
      await expect(page.locator('.catalog-status')).not.toHaveText('Loading catalog…')
    },
  },
  {
    name: 'filters dialog open',
    heading: 'MTG Catalog',
    open: async (page) => {
      await list(page)
      await page.getByRole('button', { name: 'Filters' }).click()
      const dialog = page.getByRole('dialog', { name: 'Filters' })
      await expect(dialog.getByRole('checkbox').first()).toBeVisible()
    },
  },
  {
    name: 'empty search',
    heading: 'MTG Catalog',
    open: async (page) => {
      await list(page, '?q=no-such-card-zz')
      await expect(page.getByRole('heading', { level: 2 })).toHaveText('No Cards Found')
    },
  },
  {
    name: 'search text too long',
    heading: 'MTG Catalog',
    open: async (page) => {
      // 201 characters of words, not one unbroken run: a run of 43 or more letters is
      // token-shaped, and the end-of-test URL check would rightly flag it.
      await list(page, `?q=${encodeURIComponent(`${'bolt '.repeat(40)}x`)}`)
      await expect(page.getByRole('heading', { level: 2 })).toHaveText('Search Text Too Long')
    },
  },
  {
    name: 'loading',
    heading: 'MTG Catalog',
    open: async (page) => {
      // Held for the rest of the test; the page is discarded after the checks.
      await page.route((url) => url.pathname === catalogListPath, () => new Promise<void>(() => undefined))
      await list(page)
      await expect(page.locator('.catalog-status')).toHaveText('Loading catalog…')
    },
  },
  {
    name: 'request failed',
    heading: 'MTG Catalog',
    open: async (page) => {
      await fulfillList(
        page,
        500,
        await problemFrom(page, 'available', {
          status: 500,
          title: 'An error occurred while processing your request.',
          type: 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1',
        }),
      )
      await list(page)
      await expect(page.getByRole('heading', { level: 2 })).toHaveText('Catalog Request Failed')
    },
  },
  ...([
    ['catalog_shape_incompatible', 'Catalog Shape Out Of Date'],
    [null, 'Catalog Not Readable'],
  ] as const).map(
    ([reason, heading]): Row => ({
      name: `catalog incompatible (${reason ?? 'no reason'})`,
      heading: 'MTG Catalog',
      open: async (page) => {
        await fulfillList(
          page,
          503,
          await problemFrom(page, 'available', {
            status: 503,
            title: 'The catalog is unavailable.',
            type: 'urn:grimoire:problem:catalog-unavailable',
            catalogState: 'incompatible',
            ...(reason === null ? {} : { catalogReason: reason }),
          }),
        )
        await list(page)
        await expect(page.getByRole('heading', { level: 2 })).toHaveText(heading)
      },
    }),
  ),
  {
    name: 'catalog sign-in required',
    heading: 'MTG Catalog',
    open: async (page) => {
      await fulfillList(
        page,
        401,
        await problemFrom(page, 'available', {
          status: 401,
          title: 'Sign in to continue.',
          type: 'urn:grimoire:problem:unauthenticated',
        }),
      )
      await list(page)
      await expect(page.getByRole('heading', { level: 2 })).toHaveText('Sign In Required')
    },
  },
  {
    name: 'sign-in unavailable',
    heading: 'Sign-In Is Unavailable',
    open: async (page) => {
      const body = await problemFrom(page, 'available', {
        status: 503,
        title: 'Sign-in is unavailable.',
        type: 'urn:grimoire:problem:identity-unavailable',
      })
      await page.route('**/app-api/account/session', (route) =>
        route.request().method() === 'GET'
          ? route.fulfill({ status: 503, contentType: 'application/problem+json', body })
          : route.fallback(),
      )
      await list(page)
    },
  },
  {
    name: 'Oracle detail',
    heading: 'Lightning Bolt',
    open: async (page) => {
      await page.goto(at('available', `/catalog/mtg/cards/${boltCardId}`))
      await expect(page.getByRole('heading', { level: 2, name: 'Legality' })).toBeVisible()
    },
  },
  {
    name: 'image dialog open',
    heading: 'Lightning Bolt',
    open: async (page) => {
      await page.goto(at('available', `/catalog/mtg/cards/${boltCardId}`))
      await page.getByRole('button', { name: 'Enlarge image of Lightning Bolt' }).click()
      await expect(page.getByRole('dialog', { name: 'Lightning Bolt' })).toBeVisible()
    },
  },
  {
    name: 'second face',
    heading: 'Fire // Ice',
    open: async (page) => {
      await page.goto(at('available', `/catalog/mtg/cards/${fireIceCardId}`))
      await page.getByRole('group', { name: 'Card face' }).first().getByRole('button', { name: 'Ice' }).click()
      await expect(page.getByRole('button', { name: 'Enlarge image of Ice' })).toBeVisible()
    },
  },
  {
    name: 'release pending',
    heading: 'Horizon Herald',
    open: async (page) => {
      await page.goto(at('available', `/catalog/mtg/cards/${heraldCardId}`))
      await expect(page.getByRole('heading', { level: 2, name: 'Release Pending' })).toBeVisible()
    },
  },
  {
    name: 'no image',
    heading: 'Lost Etching',
    open: async (page) => {
      await page.goto(at('available', `/catalog/mtg/cards/${lostEtchingCardId}`))
      await expect(page.locator('p.no-image')).toBeVisible()
    },
  },
  {
    name: 'print detail',
    heading: 'Alpha Card',
    open: async (page) => {
      await page.goto(at('available', `/catalog/mtg/prints/${alphaPrintId}`))
      await expect(page.locator('.catalog-status')).toHaveText(/^Showing Alpha Card, .+\.$/u)
    },
  },
  {
    name: 'card not found',
    heading: 'Card Detail',
    open: async (page) => {
      await page.goto(at('available', `/catalog/mtg/cards/${unknownId}`))
      await expect(page.getByRole('heading', { level: 2 })).toHaveText('Card Not Found')
    },
  },
  {
    name: 'print not found',
    heading: 'Print Detail',
    open: async (page) => {
      await page.goto(at('available', '/catalog/mtg/prints/not-a-print-id'))
      await expect(page.getByRole('heading', { level: 2 })).toHaveText('Print Not Found')
    },
  },
]

const adminConsolePath = '/app-api/admin/operations/console'

/** Answers every console read with the real body, changed by `change`. */
async function reshapeConsole(page: Page, change: (body: Record<string, unknown>) => Record<string, unknown>): Promise<void> {
  await page.route(
    (url) => url.pathname === adminConsolePath,
    async (route: Route) => {
      const response = await route.fetch()
      const body = (await response.json()) as Record<string, unknown>
      await route.fulfill({ response, body: JSON.stringify(change(body)) })
    },
  )
}

/** Queues a seed refresh from the console (or finds the one already queued) and returns its id. */
async function queuedSeedJob(page: Page): Promise<string> {
  await page.goto(at('accounts', '/admin'))
  await page.getByRole('button', { name: 'Queue Seed Refresh' }).click()
  const outcome = page.getByTestId('admin-outcome')
  await expect(outcome).toHaveText(/^(Queued seed refresh job #\d+\.|Seed refresh job #\d+ is already queued or running\.)$/u)
  const id = /#(\d+)/u.exec((await outcome.textContent()) ?? '')?.[1]
  expect(id, 'the queued job id').toBeDefined()
  return id ?? ''
}

const deniedRow: Row = {
  name: 'administrator denial redirect',
  heading: 'Build from the cards you own.',
  open: async (page) => {
    await page.goto(at('available', '/admin'))
    await expect(page).toHaveURL(at('available', '/'))
    await expect(page.getByTestId('app-announcer')).toHaveText('You do not have access to that page.')
  },
}

const adminRows: Row[] = [
  {
    name: 'operator console, loading',
    heading: 'Operator Console',
    open: async (page) => {
      // Held for the rest of the test; the page is discarded after the checks.
      await page.route((url) => url.pathname === adminConsolePath, () => new Promise<void>(() => undefined))
      await page.goto(at('accounts', '/admin'))
      await expect(page.getByText('Loading the operator console…')).toBeVisible()
    },
  },
  {
    name: 'operator console',
    heading: 'Operator Console',
    open: async (page) => {
      await page.goto(at('accounts', '/admin'))
      await expect(page.getByRole('heading', { level: 2, name: 'Cross-Domain Summaries' })).toBeVisible()
      await expect(page.getByRole('heading', { level: 2, name: 'Catalog Refresh Jobs' })).toBeVisible()
    },
  },
  {
    name: 'operator console, degraded section',
    heading: 'Operator Console',
    open: async (page) => {
      await reshapeConsole(page, (body) => ({ ...body, cardData: { value: null, degraded: true } }))
      await page.goto(at('accounts', '/admin'))
      await expect(page.getByTestId('admin-section-card-data').getByTestId('admin-degraded')).toBeVisible()
      await expect(page.getByRole('heading', { level: 2, name: 'Cross-Domain Summaries' })).toBeVisible()
    },
  },
  {
    name: 'refresh job not found',
    heading: 'Refresh Job',
    open: async (page) => {
      await page.goto(at('accounts', '/admin/jobs/999999999'))
      await expect(page.getByRole('heading', { level: 2 })).toHaveText('Job Not Found')
    },
  },
  {
    name: 'cancel confirmation open',
    heading: 'Operator Console',
    open: async (page) => {
      const id = await queuedSeedJob(page)
      await page.getByRole('button', { name: `Cancel Job #${id}`, exact: true }).click()
      await expect(page.getByRole('dialog', { name: 'Cancel This Job?' })).toBeVisible()
    },
  },
  {
    name: 'retry confirmation open',
    heading: 'Operator Console',
    open: async (page) => {
      const id = await queuedSeedJob(page)
      await reshapeConsole(page, (body) => {
        const cardData = body['cardData'] as { value: { recentJobs: Record<string, unknown>[] } | null }
        if (cardData.value !== null) {
          cardData.value.recentJobs = cardData.value.recentJobs.map((job) =>
            String(job['id']) === id ? { ...job, state: 'discarded', stateLabel: 'Discarded' } : job,
          )
        }
        return body
      })
      await page.reload()
      await page.getByRole('button', { name: `Retry Job #${id}`, exact: true }).click()
      await expect(page.getByRole('dialog', { name: 'Retry This Job?' })).toBeVisible()
    },
  },
  {
    name: 'import field errors',
    heading: 'Operator Console',
    open: async (page) => {
      await page.goto(at('accounts', '/admin'))
      // The e2e servers configure no import directory, so any server-local path is refused.
      const cards = page.getByLabel('Cards snapshot file')
      await cards.fill('/imports/cards.json')
      await page.getByRole('button', { name: 'Queue Local Snapshot Import' }).click()
      await expect(cards).toHaveAttribute('aria-invalid', 'true')
      await expect(page.locator('#admin-import-from-file-error')).toContainText('server-local import files are not enabled')
      await expect(cards).toBeFocused()
    },
  },
  {
    name: 'job ineligible',
    heading: /^.+ Job #\d+$/u,
    open: async (page) => {
      const id = await queuedSeedJob(page)
      await page.goto(at('accounts', `/admin/jobs/${id}`))
      const stale = page.getByRole('button', { name: 'Cancel Job' })
      await expect(stale).toBeVisible()

      // A second tab in the same session cancels the job first.
      const other = await page.context().newPage()
      try {
        await other.goto(at('accounts', `/admin/jobs/${id}`))
        await other.getByRole('button', { name: 'Cancel Job' }).click()
        await other.getByRole('dialog', { name: 'Cancel This Job?' }).getByRole('button', { name: 'Cancel Job' }).click()
        await expect(other.getByTestId('admin-outcome')).toContainText(`job #${id} before it started.`)
      } finally {
        await other.close()
      }

      await stale.click()
      await page.getByRole('dialog', { name: 'Cancel This Job?' }).getByRole('button', { name: 'Cancel Job' }).click()
      await expect(page.getByTestId('admin-alert')).toHaveText(
        new RegExp(`^Cancel is only available for queued or scheduled jobs\\. .+ job #${id} is currently cancelled\\.$`, 'u'),
      )
    },
  },
]

const freshSignInRows: Row[] = [
  {
    name: 'account settings',
    heading: 'Account Settings',
    open: async (page) => {
      await signIn(page, server('accounts'), { email: uniqueEmail('matrix-settings') })
      await page.goto(at('accounts', '/users/settings'))
    },
  },
  {
    name: 'reauthentication',
    heading: 'Confirm It Is You',
    open: async (page) => {
      await signIn(page, server('accounts'), { email: uniqueEmail('matrix-reauth') })
      await page.goto(at('accounts', '/users/log-in?reason=reauthentication-required&returnUrl=%2Fusers%2Fsettings'))
    },
  },
]

for (const scheme of schemes) {
  test.describe(`accessibility matrix, ${scheme.name}`, () => {
    test.beforeEach(async ({ page }) => {
      await applyScheme(page, scheme)
    })

    test.describe('anonymous', { tag: '@not_ready' }, () => {
      for (const row of anonymousRows) {
        test(row.name, async ({ page }) => {
          await row.open(page)
          await expectRow(page, row, scheme)
        })
      }
    })

    test.describe('signed in, absent catalog', () => {
      test.use({ catalogServer: 'absent' })
      for (const row of absentRows) {
        test(row.name, async ({ page }) => {
          await row.open(page)
          await expectRow(page, row, scheme)
        })
      }
    })

    test.describe('signed in, catalog not ready', { tag: '@not_ready' }, () => {
      test.use({ catalogServer: 'not_ready' })
      for (const row of notReadyRows) {
        test(row.name, async ({ page }) => {
          await row.open(page)
          await expectRow(page, row, scheme)
        })
      }
    })

    test.describe('signed in, catalog available', () => {
      test.use({ catalogServer: 'available' })
      for (const row of availableRows) {
        test(row.name, async ({ page }) => {
          await row.open(page)
          await expectRow(page, row, scheme)
        })
      }

      test('focus: every Tab stop on the list, the filtered list, and a detail draws a ring with 3:1 contrast', async ({
        page,
      }) => {
        await list(page)
        await expect(page.getByRole('heading', { level: 2 })).toHaveText('Browse Cards')
        const browseStops = await walkFocus(page)
        // The checked theme option is one of the stops: its ring once sat on the accent fill.
        expect(browseStops).toContain('input:radio')
        expect(browseStops.length).toBeGreaterThan(20)

        await list(page, '?sets[]=TST&colors[]=R')
        await expect(page.getByRole('group', { name: 'Active filters' })).toBeVisible()
        await expect(page.locator('.catalog-status')).not.toHaveText('Loading catalog…')
        expect(await walkFocus(page)).toContain('a:Clear filters')

        await page.goto(at('available', `/catalog/mtg/cards/${boltCardId}`))
        await expect(page.getByRole('heading', { level: 2, name: 'Legality' })).toBeVisible()
        expect((await walkFocus(page)).length).toBeGreaterThan(10)
      })

      test('focus: the filters dialog, the image dialog, and paging', async ({ page }) => {
        await list(page)
        const filters = page.getByRole('button', { name: 'Filters' })
        await filters.focus()
        await page.keyboard.press('Enter')
        const dialog = page.getByRole('dialog', { name: 'Filters' })
        await expect(dialog).toBeVisible()
        await expect(page.locator('html')).toHaveAttribute('data-theme', scheme.expected)
        await page.keyboard.press('Tab')
        await expectVisibleFocus(page.locator(':focus'))
        expect(await page.evaluate(() => document.activeElement?.closest('dialog') !== null)).toBe(true)
        await page.keyboard.press('Escape')
        await expectVisibleFocus(filters)

        await page.getByRole('link', { name: 'Next Page' }).click()
        await expectVisibleFocus(page.getByRole('heading', { level: 2, name: 'Browse Cards' }))
        await expect(page).toHaveURL(/[?&]page=2$/u)

        await page.goto(at('available', `/catalog/mtg/cards/${boltCardId}`))
        const enlarge = page.getByRole('button', { name: 'Enlarge image of Lightning Bolt' })
        await enlarge.focus()
        await page.keyboard.press('Enter')
        await expect(page.getByRole('dialog', { name: 'Lightning Bolt' })).toBeVisible()
        await page.keyboard.press('Tab')
        await expectVisibleFocus(page.locator(':focus'))
        await page.keyboard.press('Escape')
        await expectVisibleFocus(enlarge)
      })
    })

    test.describe('signed in as a member, catalog available', () => {
      test.use({ catalogServer: 'available' })
      test(deniedRow.name, async ({ page }) => {
        await deniedRow.open(page)
        await expectRow(page, deniedRow, scheme)
        await expect(page.getByRole('link', { name: 'Admin', exact: true })).toHaveCount(0)
      })
    })

    test.describe('signed in as the administrator, accounts', () => {
      test.use({ catalogServer: 'accounts', catalogAccount: 'administrator' })
      for (const row of adminRows) {
        test(row.name, async ({ page }) => {
          await row.open(page)
          await expectRow(page, row, scheme)
        })
      }
    })

    test.describe('fresh sign-in, accounts', () => {
      for (const row of freshSignInRows) {
        test(row.name, async ({ page }) => {
          await row.open(page)
          await expectRow(page, row, scheme)
        })
      }

      test('email change confirmation: no link held, link held, and link refused', async ({ page }) => {
        const row: Row = { name: 'email change', heading: 'Confirm Email Change', open: async () => undefined }
        await signIn(page, server('accounts'), { email: uniqueEmail('matrix-email-change') })

        await page.goto(at('accounts', '/users/settings/confirm-email'))
        await expect(page.getByRole('alert')).toHaveText('This link is no longer available here. Reopen it from your email.')
        await expectRow(page, row, scheme)

        // A token-shaped link that no email carried: the page holds it and offers to confirm.
        await page.goto(at('accounts', `/users/settings/confirm-email/${'a'.repeat(43)}`))
        const confirm = page.getByRole('button', { name: 'Confirm Email Change' })
        await expect(confirm).toBeVisible()
        expectNoTokenInUrl(page.url())
        await expectRow(page, row, scheme)

        await confirm.click()
        await expect(page.getByRole('alert')).toHaveText('Email change link is invalid or it has expired.')
        await expect(page.getByRole('link', { name: 'Return To Settings' })).toBeVisible()
        await expectRow(page, row, scheme)
      })
    })
  })
}
