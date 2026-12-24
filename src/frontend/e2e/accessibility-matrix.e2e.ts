import type { Page, Route } from '@playwright/test'

import { appAnnouncer, createManualCard, manaBoxExport, otherAppExport } from './support/collection'
import { createDeck, signInDeckUser } from './support/decks'
import {
  alphaCardId,
  alphaPrintId,
  boltCardId,
  catalogListPath,
  closeAccountMenu,
  collectionFixture,
  datedCardDetail,
  dismissNotices,
  expect,
  expectAxeClean,
  expectNoHorizontalOverflow,
  expectNoTokenInUrl,
  expectPrimaryLinks,
  expectStorageAllowlist,
  expectVisibleFocus,
  fireIceCardId,
  heraldCardId,
  lostEtchingCardId,
  noticeStack,
  openAccountMenu,
  realProblem,
  server,
  signIn,
  tabTo,
  test,
  themeStorageKey,
  type StoredAccount,
  uniqueEmail,
  withLock,
} from './support/fixtures'
import { administratorEmail, type ServerName } from './support/stack'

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
// | Legality pending refresh            | available  | stored   | `/catalog/mtg/cards/{bolt}`, detail body dated 1990      |
// | No image                            | available  | stored   | `/catalog/mtg/cards/{lost-etching}`                      |
// | Print detail                        | available  | stored   | `/catalog/mtg/prints/{alpha print}`                      |
// | Card not found                      | available  | stored   | `/catalog/mtg/cards/{unknown}`                           |
// | Print not found                     | available  | stored   | `/catalog/mtg/prints/not-a-print-id`                     |
// | Engine coverage overview            | available  | stored   | `/catalog/mtg/rules-support`                             |
// | Engine coverage format page         | available  | stored   | `/catalog/mtg/rules-support/commander?blocker=…`         |
// | Engine coverage detail region       | available  | stored   | `/catalog/mtg/cards/{atraxa}`, focused from the badge    |
// | Engine coverage unavailable         | available  | stored   | overview and detail read answered 503 rules-support-…    |
// | Engine coverage, catalog unavailable| available  | stored   | format read answered 503 catalog-unavailable             |
// | Account menu open, member           | available  | stored   | `/catalog/mtg/cards`, then the Account button            |
// | Administrator denial redirect       | available  | stored   | `/admin` as a member: home, with the denial notice shown |
// | Operator console, loading           | accounts   | admin    | console read held by `page.route`                        |
// | Operator console                    | accounts   | admin    | `/admin`                                                 |
// | Operator console, degraded section  | accounts   | admin    | the real console body with Card Data marked degraded     |
// | Product access, subject loaded      | accounts   | admin    | Load Product Access for the administrator                |
// | Product access, field errors        | accounts   | admin    | lookup `not-an-email`: refused beside the email field    |
// | Product access, not found           | accounts   | admin    | lookup an unused `uniqueEmail` address                   |
// | Usage, degraded source              | accounts   | admin    | the real usage body with product events marked `error`   |
// | Usage, unavailable                  | accounts   | admin    | usage answered 503 analytics-unavailable                 |
// | Account menu open, administrator    | accounts   | admin    | `/admin`, then the Account button                        |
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
  /** Checked again once the row's checks have run, for a state the checks must not have ended. */
  after?: (page: Page) => Promise<void>
  /** A cross-worker lock the whole row holds (see `withLock`), for state one server holds once. */
  lock?: string
}

/** Held by every row that queues a seed refresh, as the admin journeys are: it is one live job per server. */
const adminJobsLock = 'admin-jobs'

// Every row and check stands alone (a per-test `beforeEach`, no shared variables), so the rows of
// this file spread across workers.
test.describe.configure({ mode: 'parallel' })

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
      await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText('Catalog Not Imported Yet')
    },
  },
]

function list(page: Page, query = '') {
  return page.goto(at('available', `/catalog/mtg/cards${query}`))
}

const availableRows: Row[] = [
  {
    // The stored session's user never writes a collection row or a deck, so both sections are empty.
    name: 'home, signed in, empty',
    heading: 'Home',
    open: async (page) => {
      await page.goto(at('available', '/'))
      await expect(page.getByRole('heading', { level: 3, name: 'No Cards Yet' })).toBeVisible()
      await expect(page.getByRole('heading', { level: 3, name: 'No Decks Yet' })).toBeVisible()
      await expect(page.locator('.home-status')).toBeEmpty()
    },
  },
  {
    name: 'home, signed in, collection section failed',
    heading: 'Home',
    open: async (page) => {
      const body = JSON.stringify({
        ...(await realProblem(page.request, at('available', '/app-api/nope'), 404)),
        status: 500,
        title: 'An error occurred while processing your request.',
        type: 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1',
      })
      await page.route(
        (url) => url.pathname === '/app-api/collection/cards',
        (route) => route.fulfill({ status: 500, contentType: 'application/problem+json', body }),
      )
      await page.goto(at('available', '/'))
      await expect(page.getByRole('heading', { level: 3, name: 'Collection Totals Not Loaded' })).toBeVisible()
      await expect(page.getByRole('heading', { level: 3, name: 'No Decks Yet' })).toBeVisible()
      await expect(page.locator('.home-status')).toHaveText('Your collection totals could not be shown.')
    },
  },
  {
    name: 'browse',
    heading: 'MTG Catalog',
    open: async (page) => {
      await list(page)
      await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText('Browse Cards')
    },
  },
  {
    name: 'search results',
    heading: 'MTG Catalog',
    open: async (page) => {
      await list(page, '?q=alpha')
      await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText('Results For “alpha”')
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
      await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText('No Cards Found')
    },
  },
  {
    name: 'search text too long',
    heading: 'MTG Catalog',
    open: async (page) => {
      // 201 characters of words, not one unbroken run: a run of 43 or more letters is
      // token-shaped, and the end-of-test URL check would rightly flag it.
      await list(page, `?q=${encodeURIComponent(`${'bolt '.repeat(40)}x`)}`)
      await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText('Search Text Too Long')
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
      await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText('Catalog Request Failed')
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
        await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText(heading)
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
      await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText('Sign In Required')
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
    name: 'legality pending refresh',
    heading: 'Lightning Bolt',
    open: async (page) => {
      await datedCardDetail(page, boltCardId, '1990-01-01T00:00:00+00:00', 'Jan 1, 1990')
      await page.goto(at('available', `/catalog/mtg/cards/${boltCardId}`))
      await expect(page.getByRole('region', { name: 'Legality' }).getByText(/Legality isn't shown because/u)).toBeVisible()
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

const rulesSupportApiPrefix = '/app-api/catalog/mtg/rules-support/'
const atraxaCardId = '7e6b9b59-cd68-4e3c-827b-38833c92d6eb'

/** Answers every rules support read whose path `matches` with a real problem body reshaped as `overrides`. */
async function fulfillRulesSupport(page: Page, matches: (path: string) => boolean, overrides: Record<string, unknown>): Promise<void> {
  const body = await problemFrom(page, 'available', { status: 503, ...overrides })
  await page.route(
    (url) => matches(url.pathname),
    (route) => route.fulfill({ status: 503, contentType: 'application/problem+json', body }),
  )
}

const rulesSupportUnavailable = {
  title: 'Rules support is unavailable.',
  type: 'urn:grimoire:problem:rules-support-unavailable',
}

const rulesSupportRows: Row[] = [
  {
    name: 'engine coverage overview',
    heading: 'Engine Coverage',
    open: async (page) => {
      await page.goto(at('available', '/catalog/mtg/rules-support'))
      await expect(page.getByRole('article', { name: 'Commander' })).toBeVisible()
    },
  },
  {
    name: 'engine coverage format page',
    heading: 'Commander Engine Coverage',
    open: async (page) => {
      await page.goto(at('available', '/catalog/mtg/rules-support/commander?blocker=capability:cap.lifelink'))
      await expect(page.getByRole('group', { name: 'Active filter' })).toBeVisible()
      await expect(page.getByRole('region', { name: 'Not Supported Cards' }).getByRole('link', { name: "Atraxa, Praetors' Voice" })).toBeVisible()
    },
  },
  {
    name: 'engine coverage detail region',
    heading: "Atraxa, Praetors' Voice",
    open: async (page) => {
      await page.goto(at('available', `/catalog/mtg/cards/${atraxaCardId}`))
      await page.getByRole('link', { name: 'Engine: Not Supported' }).click()
      await expect(page.getByRole('region', { name: 'Engine Coverage' })).toBeFocused()
      await expect(page.locator('#rules-support-face-0-reason-0')).toBeVisible()
    },
  },
  {
    name: 'engine coverage unavailable, overview',
    heading: 'Engine Coverage',
    open: async (page) => {
      await fulfillRulesSupport(page, (path) => path.startsWith(rulesSupportApiPrefix), { ...rulesSupportUnavailable, reason: 'snapshot_failed' })
      await page.goto(at('available', '/catalog/mtg/rules-support'))
      await expect(page.getByRole('heading', { level: 2, name: 'Counts Not Prepared' })).toBeVisible()
      await expect(page.getByRole('button', { name: 'Try Again' })).toBeVisible()
    },
  },
  {
    name: 'engine coverage unavailable, detail region',
    heading: "Atraxa, Praetors' Voice",
    open: async (page) => {
      await fulfillRulesSupport(page, (path) => path.endsWith('/rules-support'), { ...rulesSupportUnavailable, reason: 'manifest_version_mismatch' })
      await page.goto(at('available', `/catalog/mtg/cards/${atraxaCardId}`))
      await expect(page.getByRole('region', { name: 'Engine Coverage' }).getByText('Engine Coverage Out Of Date')).toBeVisible()
      await expect(page.getByRole('region', { name: 'Prints' })).toBeVisible()
    },
  },
  {
    name: 'engine coverage, catalog unavailable',
    heading: 'Format Engine Coverage',
    open: async (page) => {
      await fulfillRulesSupport(page, (path) => path.startsWith(rulesSupportApiPrefix), {
        title: 'The catalog is unavailable.',
        type: 'urn:grimoire:problem:catalog-unavailable',
        catalogState: 'not_ready',
        catalogReason: 'catalog_not_imported',
      })
      await page.goto(at('available', '/catalog/mtg/rules-support/commander'))
      await expect(page.getByRole('heading', { level: 2, name: 'Catalog Not Imported Yet' })).toBeVisible()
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

/** The row's checks read the open panel: it must still be open when they have run. */
async function expectMenuStillOpen(page: Page): Promise<void> {
  await expect(page.locator('header.site-header').getByRole('button', { name: 'Account', exact: true })).toHaveAttribute('aria-expanded', 'true')
}

// The account menu is open while the row's checks run, so axe reads its panel and the overflow
// check measures it. The member row also shows there is no Admin link in the open menu.
const accountMenuMemberRow: Row = {
  name: 'account menu open, member',
  heading: 'MTG Catalog',
  open: async (page) => {
    await list(page)
    await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText('Browse Cards')
    const menu = await openAccountMenu(page)
    await expect(menu.getByRole('button', { name: 'Sign Out' })).toBeVisible()
    await expect(menu.getByRole('link')).toHaveText(['Glossary', 'Engine Coverage', 'API Docs', 'Settings'])
  },
  after: expectMenuStillOpen,
}

// The primary links on a primary page. At 390 pixels they are the bottom bar, so axe reads the bar
// and the overflow check measures it; at 1440 they are the header's row.
const primaryLinksRow: Row = {
  name: 'primary links on the collection: the bottom bar on a phone',
  heading: 'Collection',
  open: async (page) => {
    await page.goto(at('available', '/cards'))
    await expectPrimaryLinks(page, 'Collection', 'page')
  },
}

// The open account panel with the bar showing under it at 390 pixels: every item of the panel
// ends above the bar.
const accountMenuAboveBarRow: Row = {
  name: 'account menu open on the collection, above the bottom bar on a phone',
  heading: 'Collection',
  open: async (page) => {
    await page.goto(at('available', '/cards'))
    await expectPrimaryLinks(page, 'Collection', 'page')
    const menu = await openAccountMenu(page)
    const signOutButton = menu.getByRole('button', { name: 'Sign Out' })
    await expect(signOutButton).toBeInViewport({ ratio: 1 })
    if ((page.viewportSize()?.width ?? Number.POSITIVE_INFINITY) <= 544) {
      const button = await signOutButton.boundingBox()
      const bar = await page.getByRole('navigation', { name: 'Primary Navigation' }).boundingBox()
      if (button === null || bar === null) {
        throw new Error('Sign Out or the bottom bar has no box.')
      }
      expect(button.y + button.height).toBeLessThanOrEqual(bar.y)
    }
  },
  after: expectMenuStillOpen,
}

const accountMenuAdministratorRow: Row = {
  name: 'account menu open, administrator on the console',
  heading: 'Operator Console',
  open: async (page) => {
    await page.goto(at('accounts', '/admin'))
    await expect(page.getByRole('heading', { level: 2, name: 'Cross-Domain Summaries' })).toBeVisible()
    const menu = await openAccountMenu(page)
    await expect(menu.getByRole('button', { name: 'Sign Out' })).toBeVisible()
    await expect(menu.getByRole('link', { name: 'Admin', exact: true })).toHaveAttribute('aria-current', 'page')
  },
  after: expectMenuStillOpen,
}

const deniedRow: Row = {
  name: 'administrator denial redirect',
  heading: 'Home',
  open: async (page) => {
    await page.goto(at('available', '/admin'))
    await expect(page).toHaveURL(at('available', '/'))
    await expect(page.getByTestId('app-announcer')).toHaveText('You do not have access to that page.')
    // The row's checks run with the failure notice showing.
    await expect(noticeStack(page).locator('[data-tone="failure"]')).toHaveText(/You do not have access to that page\./u)
  },
}

const adminUsagePath = '/app-api/admin/analytics/usage'

/** Opens the console and looks up one account's product access. */
async function lookUpProductAccess(page: Page, email: string): Promise<void> {
  await page.goto(at('accounts', '/admin'))
  const section = page.getByTestId('admin-section-product-access')
  await section.getByLabel('User email').fill(email)
  await section.getByRole('button', { name: 'Load Product Access' }).click()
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
    lock: adminJobsLock,
    heading: 'Operator Console',
    open: async (page) => {
      const id = await queuedSeedJob(page)
      await page.getByRole('button', { name: `Cancel Job #${id}`, exact: true }).click()
      await expect(page.getByRole('dialog', { name: 'Cancel This Job?' })).toBeVisible()
    },
  },
  {
    name: 'retry confirmation open',
    lock: adminJobsLock,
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
    lock: adminJobsLock,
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
  {
    name: 'product access, subject loaded',
    heading: 'Operator Console',
    open: async (page) => {
      await lookUpProductAccess(page, administratorEmail)
      await expect(page.getByTestId('admin-product-access-subject')).toContainText('Internal admin access enabled.')
    },
  },
  {
    name: 'product access, field errors',
    heading: 'Operator Console',
    open: async (page) => {
      await lookUpProductAccess(page, 'not-an-email')
      await expect(page.locator('#admin-product-access-email-error')).toHaveText('must have the @ sign and no spaces')
      await expect(page.getByLabel('User email')).toBeFocused()
    },
  },
  {
    name: 'product access, not found',
    heading: 'Operator Console',
    open: async (page) => {
      const missing = uniqueEmail('matrix-product-access')
      await lookUpProductAccess(page, missing)
      await expect(page.locator('#admin-product-access-email-error')).toHaveText(`No user was found for ${missing}.`)
    },
  },
  {
    name: 'usage, degraded source',
    heading: 'Operator Console',
    open: async (page) => {
      await page.route(
        (url) => url.pathname === adminUsagePath,
        async (route: Route) => {
          const response = await route.fetch()
          const body = (await response.json()) as Record<string, unknown>
          await route.fulfill({
            response,
            body: JSON.stringify({
              ...body,
              productEvents: { status: 'error', count: 0, distinctUsers: 0, latestAt: null, recent: [] },
              recentActivity: (body['recentActivity'] as { source: string }[]).filter((row) => row.source !== 'product_event'),
            }),
          })
        },
      )
      await page.goto(at('accounts', '/admin'))
      await expect(page.getByTestId('admin-usage-degraded')).toBeVisible()
    },
  },
  {
    name: 'usage, unavailable',
    heading: 'Operator Console',
    open: async (page) => {
      const unavailable = JSON.stringify({
        ...(await realProblem(page.request, at('accounts', '/app-api/nope'), 404)),
        status: 503,
        title: 'Analytics is unavailable.',
        type: 'urn:grimoire:problem:analytics-unavailable',
        analyticsState: 'absent',
      })
      await page.route(
        (url) => url.pathname === adminUsagePath,
        (route) => route.fulfill({ status: 503, contentType: 'application/problem+json', body: unavailable }),
      )
      await page.goto(at('accounts', '/admin'))
      await expect(page.getByTestId('admin-usage-failed')).toBeVisible()
    },
  },
]

const freshSignInRows: Row[] = [
  {
    name: 'home, signed in, with cards and decks',
    heading: 'Home',
    open: async (page) => {
      await signInDeckUser(page, 'matrix-home')
      await createManualCard(page, server('accounts'), 'Matrix Home Card')
      await createDeck(page, { name: 'Matrix Home Deck' })
      await page.goto(at('accounts', '/'))
      const collection = page.getByRole('region', { name: 'Collection' })
      await expect(collection.getByText('Total Copies')).toBeVisible()
      await expect(page.getByRole('region', { name: 'Your Decks' }).getByRole('link', { name: 'Matrix Home Deck' })).toBeVisible()
      await expect(page.locator('.home-status')).toBeEmpty()
    },
  },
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
          await row.after?.(page)
        })
      }
    })

    test.describe('signed in, absent catalog', () => {
      test.use({ catalogServer: 'absent' })
      for (const row of absentRows) {
        test(row.name, async ({ page }) => {
          await row.open(page)
          await expectRow(page, row, scheme)
          await row.after?.(page)
        })
      }
    })

    test.describe('signed in, catalog not ready', { tag: '@not_ready' }, () => {
      test.use({ catalogServer: 'not_ready' })
      for (const row of notReadyRows) {
        test(row.name, async ({ page }) => {
          await row.open(page)
          await expectRow(page, row, scheme)
          await row.after?.(page)
        })
      }
    })

    test.describe('signed in, catalog available', () => {
      test.use({ catalogServer: 'available' })
      for (const row of [...availableRows, ...rulesSupportRows, accountMenuMemberRow, primaryLinksRow, accountMenuAboveBarRow]) {
        test(row.name, async ({ page }) => {
          await row.open(page)
          await expectRow(page, row, scheme)
          await row.after?.(page)
        })
      }

      test('focus: every Tab stop on the list, the filtered list, and a detail draws a ring with 3:1 contrast', async ({
        page,
      }) => {
        await list(page)
        await expect(page.getByRole('region', { name: 'Catalog results' }).getByRole('heading', { level: 2 })).toHaveText('Browse Cards')
        const browseStops = await walkFocus(page)
        expect(browseStops.length).toBeGreaterThan(20)
        // The checked theme option's ring once sat on the accent fill. Signed in, the theme control
        // is in the account menu, which the walk leaves closed: open it and Tab to the option.
        const menu = await openAccountMenu(page)
        await menu.getByRole('link', { name: 'Settings', exact: true }).focus()
        await page.keyboard.press('Tab')
        await expectVisibleFocus(menu.getByRole('group', { name: 'Theme' }).getByRole('radio', { checked: true }))
        await closeAccountMenu(page)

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
        // A closed menu renders no item: open it and see Settings before reading Admin.
        const menu = await openAccountMenu(page)
        await expect(menu.getByRole('link', { name: 'Settings', exact: true })).toBeVisible()
        await expect(menu.getByRole('link', { name: 'Admin', exact: true })).toHaveCount(0)
      })
    })

    test.describe('signed in as the administrator, accounts', () => {
      test.use({ catalogServer: 'accounts', catalogAccount: 'administrator' })
      for (const row of [...adminRows, accountMenuAdministratorRow]) {
        test(row.name, async ({ page }) => {
          const check = async () => {
            await row.open(page)
            await expectRow(page, row, scheme)
          }
          await (row.lock === undefined ? check() : withLock(row.lock, check))
        })
      }
    })

    test.describe('fresh sign-in, accounts', () => {
      for (const row of freshSignInRows) {
        test(row.name, async ({ page }) => {
          await row.open(page)
          await expectRow(page, row, scheme)
          await row.after?.(page)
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

// Collection rows (design Decision 9), in the same three schemes and both viewport projects.
//
// | Route or state                        | Server    | Session        | How it is reached                                       |
// | ------------------------------------- | --------- | -------------- | ------------------------------------------------------- |
// | List                                  | available | fixture owner  | `/cards`                                                |
// | List, value-sorted                    | available | fixture owner  | `/cards?sort=value_desc`                                |
// | List, analytics panel locked          | available | fixture owner  | `/cards` (free tier)                                    |
// | Detail                                | available | fixture owner  | `/cards/{catalog-backed}`                               |
// | Card not found                        | available | fixture owner  | `/cards/{unknown}`                                      |
// | Form, manual                          | available | fixture owner  | `/cards/new?game=other&acquisition_context=manual`      |
// | Form, catalog-backed                  | available | fixture owner  | `/cards/{catalog-backed}/edit`                          |
// | Form, unknown finish                  | available | fixture owner  | `/cards/{unknown-finish}/edit`                          |
// | Re-identify redirect message          | available | fixture owner  | `/cards/{print-less}/edit`: the catalog with the banner |
// | Catalog, pack context without a set   | available | fixture owner  | `/catalog/mtg/cards?acquisition_context=pack`           |
// | Catalog, pack context with a set      | available | fixture owner  | `…&sets[]=TLE`                                          |
// | Import, preview                       | available | fixture owner  | `/cards/import-export`, then a ManaBox export chosen    |
// | Import, file refused                  | available | fixture owner  | `/cards/import-export`, then another app's CSV chosen   |
// | Delete dialog open (focus checks)     | available | fixture owner  | Delete Wastes, then Tab, Escape, and Cancel             |
// | Edit confirmation open (focus checks) | available | fixture owner  | Wastes' form, Quantity 1, then Tab, Escape, Keep Editing |
// | Add-print dialog open (focus checks)  | available | fixture owner  | Add this print on the Lightning Bolt detail, then Escape |
// | Form, field errors and summary        | available | stored (fresh) | Save Card on the blank form (the server refuses it)     |
// | List, empty                           | available | stored (fresh) | `/cards` for the cached catalog session's new user      |
// | List, loading                         | available | stored (fresh) | list request held by `page.route`                       |
// | List, request failed                  | available | stored (fresh) | list answered 500 from a real problem body              |
// | List, collection unavailable          | available | stored (fresh) | list answered 503 with `collectionState: absent`        |
// | Form, collection unavailable          | available | stored (fresh) | item answered 503 with `collectionState: incompatible`  |
// | Confirmed delete (focus, announce)    | accounts  | fresh          | two manual entries made, then the first one deleted     |
// | Export running warning                | accounts  | fresh          | one entry deleted, its answer marked by `page.route`    |
//
// The fixture owner signs in once per project through its own stored session and only renders or
// reads; it never submits a collection write (an import preview writes nothing). The stored session's user submits only the blank
// field-errors form, which the server refuses, so it never writes a collection row and its list
// stays empty. The confirmed-delete and export-warning rows each sign in a new `uniqueEmail` user
// per scheme on the `accounts` server, whose raised access-request limit absorbs those sign-ins.

const collectionListPath = '/app-api/collection/cards'

function openAt(path: string, check: (page: Page) => Promise<void>): (page: Page) => Promise<void> {
  return async (page) => {
    await page.goto(at('available', path))
    await check(page)
  }
}

const fixtureCollectionRows: Row[] = [
  {
    name: 'collection list',
    heading: 'Collection',
    open: openAt('/cards', (page) => expect(page.getByRole('heading', { level: 2, name: 'Your Cards' })).toBeVisible()),
  },
  {
    name: 'collection list, value-sorted',
    heading: 'Collection',
    open: openAt('/cards?sort=value_desc', (page) => expect(page.getByRole('radio', { name: 'Highest value' })).toBeChecked()),
  },
  {
    name: 'collection detail',
    heading: 'Lightning Bolt',
    open: openAt(`/cards/${collectionFixture.groups.catalogBacked}`, (page) =>
      expect(page.getByRole('link', { name: 'Catalog details' })).toBeVisible(),
    ),
  },
  {
    name: 'collection card not found',
    heading: 'Card Not Found',
    open: openAt(`/cards/${unknownId}`, (page) => expect(page.getByRole('link', { name: 'Back To Collection' }).first()).toBeVisible()),
  },
  {
    name: 'collection form, manual',
    heading: 'New Card',
    open: openAt('/cards/new?game=other&acquisition_context=manual', (page) =>
      expect(page.getByRole('textbox', { name: 'Card name' })).toBeVisible(),
    ),
  },
  {
    name: 'collection form, catalog-backed',
    heading: 'Edit Card',
    open: openAt(`/cards/${collectionFixture.groups.catalogBacked}/edit`, (page) =>
      expect(page.getByRole('region', { name: 'Catalog print' })).toBeVisible(),
    ),
  },
  {
    name: 'collection form, unknown finish',
    heading: 'Edit Card',
    open: openAt(`/cards/${collectionFixture.groups.unknownFinish}/edit`, (page) =>
      expect(page.getByRole('combobox', { name: 'Finish' })).toHaveValue('unknown'),
    ),
  },
  {
    name: 'collection re-identify redirect',
    heading: 'MTG Catalog',
    open: openAt(`/cards/${collectionFixture.groups.printlessMtg}/edit`, async (page) => {
      await expect(page.getByText('Select the matching printing to continue editing that MTG collection entry.')).toBeVisible()
      await expect(page.locator('.catalog-status')).not.toHaveText('Loading catalog…')
    }),
  },
  {
    name: 'catalog, pack context without an opened set',
    heading: 'MTG Catalog',
    open: openAt('/catalog/mtg/cards?acquisition_context=pack', (page) =>
      expect(page.locator('.catalog-status')).toHaveText('Choose the opened set to see results.'),
    ),
  },
  {
    name: 'catalog, pack context with an opened set',
    heading: 'MTG Catalog',
    open: openAt('/catalog/mtg/cards?acquisition_context=pack&sets[]=TLE', async (page) => {
      await expect(page.getByRole('combobox', { name: 'Opened set' })).toHaveValue('TLE')
      await expect(page.locator('.catalog-status')).toHaveText(/^Showing \d+ cards? on page 1\.$/u)
    }),
  },
  {
    name: 'collection import, preview',
    heading: 'Import And Export',
    open: openAt('/cards/import-export', async (page) => {
      await page.getByLabel('ManaBox CSV export').setInputFiles(manaBoxExport)
      await expect(page.getByRole('heading', { level: 3, name: 'Import Preview Ready' })).toBeFocused()
    }),
  },
  {
    name: 'collection import, file refused',
    heading: 'Import And Export',
    open: openAt('/cards/import-export', async (page) => {
      await page.getByLabel('ManaBox CSV export').setInputFiles(otherAppExport)
      await expect(page.getByRole('heading', { level: 3, name: 'File Not Imported' })).toBeFocused()
    }),
  },
  {
    name: 'collection list, analytics panel locked',
    heading: 'Collection',
    open: openAt('/cards', (page) =>
      expect(page.getByRole('region', { name: 'Analytics' }).getByText('Locked for this account')).toBeVisible(),
    ),
  },
]

async function fulfillCollection(page: Page, path: string, status: number, body: string): Promise<void> {
  await page.route(
    (url) => url.pathname === path,
    (route) => route.fulfill({ status, contentType: 'application/problem+json', body }),
  )
}

async function collectionUnavailable(page: Page, collectionState: 'absent' | 'incompatible'): Promise<string> {
  return problemFrom(page, 'available', {
    status: 503,
    title: 'The collection is unavailable.',
    type: 'urn:grimoire:problem:collection-unavailable',
    collectionState,
  })
}

const storedCollectionRows: Row[] = [
  {
    // The server refuses the blank form, so the stored session's user still writes nothing.
    name: 'collection form, field errors',
    heading: 'New Card',
    open: openAt('/cards/new', async (page) => {
      await page.getByRole('button', { name: 'Save Card' }).click()
      await expect(page.getByRole('group', { name: 'Card Not Saved' })).toBeFocused()
    }),
  },
  {
    name: 'collection list, empty',
    heading: 'Collection',
    open: openAt('/cards', (page) => expect(page.getByRole('heading', { level: 2, name: 'No Cards Yet' })).toBeVisible()),
  },
  {
    name: 'collection list, loading',
    heading: 'Collection',
    open: async (page) => {
      // Held for the rest of the test; the page is discarded after the checks.
      await page.route((url) => url.pathname === collectionListPath, () => new Promise<void>(() => undefined))
      await page.goto(at('available', '/cards'))
      await expect(page.locator('.collection-status')).toHaveText('Loading collection…')
    },
  },
  {
    name: 'collection list, request failed',
    heading: 'Collection',
    open: async (page) => {
      await fulfillCollection(
        page,
        collectionListPath,
        500,
        await problemFrom(page, 'available', {
          status: 500,
          title: 'An error occurred while processing your request.',
          type: 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1',
        }),
      )
      await page.goto(at('available', '/cards'))
      await expect(page.getByRole('heading', { level: 2, name: 'Collection Could Not Be Shown' })).toBeVisible()
    },
  },
  {
    name: 'collection list, unavailable',
    heading: 'Collection',
    open: async (page) => {
      await fulfillCollection(page, collectionListPath, 503, await collectionUnavailable(page, 'absent'))
      await page.goto(at('available', '/cards'))
      await expect(page.getByRole('heading', { level: 2, name: 'Collection Not Set Up' })).toBeVisible()
    },
  },
  {
    name: 'collection form, unavailable',
    heading: 'Edit Card',
    open: async (page) => {
      const id = collectionFixture.groups.catalogBacked
      await fulfillCollection(page, `${collectionListPath}/${id}`, 503, await collectionUnavailable(page, 'incompatible'))
      await page.goto(at('available', `/cards/${id}/edit`))
      await expect(page.getByRole('heading', { level: 2, name: 'Collection Not Readable' })).toBeVisible()
    },
  },
]

/** The warning a collection change saved during an export of the same collection raises. */
const exportRunningText =
  "This change was saved, but it won't be in the export of your collection that is running now. Export again after that export finishes to include it."

for (const scheme of schemes) {
  test.describe(`accessibility matrix, ${scheme.name}, collection`, () => {
    test.beforeEach(async ({ page }) => {
      await applyScheme(page, scheme)
    })

    test.describe('fixture owner, catalog available', () => {
      test.use({ catalogServer: 'available', catalogAccount: 'collection-owner' })

      test('fixture owner: the read-only collection rows, the delete and edit confirmations, and the add-print dialog', async ({ page }) => {
        test.slow()
        for (const row of fixtureCollectionRows) {
          await test.step(row.name, async () => {
            await row.open(page)
            await expectRow(page, row, scheme)
          })
        }

        await test.step('delete dialog open, with focus on open, Tab, Escape, and Cancel', async () => {
          await page.goto(at('available', '/cards'))
          const remove = page.getByRole('button', { name: 'Delete Wastes' })
          await remove.focus()
          await page.keyboard.press('Enter')
          const dialog = page.getByRole('dialog', { name: 'Delete all 3 copies of Wastes?' })
          await expect(dialog).toBeVisible()
          expect(await page.evaluate(() => document.activeElement?.closest('dialog') !== null)).toBe(true)
          await expectRow(page, { name: 'delete dialog', heading: 'Collection', open: async () => undefined }, scheme)
          await page.keyboard.press('Tab')
          await expectVisibleFocus(page.locator(':focus'))
          expect(await page.evaluate(() => document.activeElement?.closest('dialog') !== null)).toBe(true)
          await page.keyboard.press('Escape')
          await expect(dialog).toBeHidden()
          await expectVisibleFocus(remove)
          await page.keyboard.press('Enter')
          await expect(dialog).toBeVisible()
          await dialog.getByRole('button', { name: 'Cancel' }).focus()
          await page.keyboard.press('Enter')
          await expect(dialog).toBeHidden()
          await expectVisibleFocus(remove)
        })

        await test.step('edit confirmation open, with focus on open, Tab, Escape, and Keep Editing', async () => {
          await page.goto(at('available', `/cards/${collectionFixture.groups.threeCopies}/edit`))
          const quantity = page.getByRole('spinbutton', { name: 'Quantity' })
          await quantity.fill('1')
          await quantity.press('Enter')
          const dialog = page.getByRole('dialog', { name: 'Remove 2 of 3 copies of Wastes?' })
          await expect(dialog).toBeVisible()
          expect(await page.evaluate(() => document.activeElement?.closest('dialog') !== null)).toBe(true)
          await expectRow(page, { name: 'edit confirmation', heading: 'Edit Card', open: async () => undefined }, scheme)
          await page.keyboard.press('Tab')
          await expectVisibleFocus(page.locator(':focus'))
          expect(await page.evaluate(() => document.activeElement?.closest('dialog') !== null)).toBe(true)
          await page.keyboard.press('Escape')
          await expect(dialog).toBeHidden()
          await expectVisibleFocus(quantity)
          await page.keyboard.press('Enter')
          await expect(dialog).toBeVisible()
          await dialog.getByRole('button', { name: 'Keep Editing' }).focus()
          await page.keyboard.press('Enter')
          await expect(dialog).toBeHidden()
          await expectVisibleFocus(quantity)
          await expect(quantity).toHaveValue('1')
        })

        await test.step('add-print dialog open, with focus on open, Tab, and Escape', async () => {
          await page.goto(at('available', `/catalog/mtg/cards/${boltCardId}`))
          const action = page.getByRole('button', { name: 'Add this print' })
          await action.focus()
          await page.keyboard.press('Enter')
          const dialog = page.getByRole('dialog', { name: 'Lightning Bolt' })
          await expect(dialog.getByRole('button', { name: 'Save Card' })).toBeVisible()
          expect(await page.evaluate(() => document.activeElement?.closest('dialog') !== null)).toBe(true)
          await expectRow(page, { name: 'add-print dialog', heading: 'Lightning Bolt', open: async () => undefined }, scheme)
          await page.keyboard.press('Tab')
          await expectVisibleFocus(page.locator(':focus'))
          await page.keyboard.press('Escape')
          await expect(dialog).toBeHidden()
          await expectVisibleFocus(action)
        })
      })
    })

    test.describe('stored session, catalog available', () => {
      test.use({ catalogServer: 'available' })
      for (const row of storedCollectionRows) {
        test(row.name, async ({ page }) => {
          await row.open(page)
          await expectRow(page, row, scheme)
          await row.after?.(page)
        })
      }
    })

    test('fresh user: a confirmed delete moves focus to the named fallback and announces it', async ({ page }) => {
      await signIn(page, server('accounts'), { email: uniqueEmail('matrix-collection-delete') })
      await createManualCard(page, server('accounts'), 'Matrix Alpha')
      await createManualCard(page, server('accounts'), 'Matrix Beta')
      await page.getByRole('button', { name: 'Delete Matrix Alpha' }).focus()
      await page.keyboard.press('Enter')
      const dialog = page.getByRole('dialog', { name: 'Delete 1 copy of Matrix Alpha?' })
      await dialog.getByRole('button', { name: 'Confirm Delete' }).focus()
      await page.keyboard.press('Enter')
      await expect(dialog).toBeHidden()
      await expect(page.getByRole('link', { name: 'Matrix Beta', exact: true })).toBeFocused()
      await expect(appAnnouncer(page)).toHaveText('Deleted 1 copy of Matrix Alpha.')
      await expectRow(page, { name: 'after delete', heading: 'Collection', open: async () => undefined }, scheme)
    })

    test('fresh user: a success notice with a link, held by focusing the link', async ({ page }) => {
      await signIn(page, server('accounts'), { email: uniqueEmail('matrix-notice-link') })
      await createManualCard(page, server('accounts'), 'Matrix Notice')
      const notice = noticeStack(page).locator('[data-tone="success"]')
      await expect(notice).toHaveText(/Card created successfully\./u)
      // Focus inside the stack holds the timer, so the notice is still showing when the checks run.
      const link = notice.getByRole('link', { name: 'View Card' })
      // A Tab first, so the browser treats the focus that follows as keyboard focus.
      await page.keyboard.press('Tab')
      await link.focus()
      await expectVisibleFocus(link)
      await page.waitForTimeout(1_000)
      await expectRow(page, { name: 'success notice with a link', heading: 'Collection', open: async () => undefined }, scheme)
      await expect(notice).toBeVisible()
    })

    test('fresh user: a delete saved while an export runs shows the export warning', async ({ page }) => {
      await signIn(page, server('accounts'), { email: uniqueEmail('matrix-export-running') })
      await createManualCard(page, server('accounts'), 'Matrix Export')
      await dismissNotices(page)
      // The server sends the header only while an export of this user runs; the route adds it to
      // the real answer. `fulfill` replaces the answer's headers, so they are merged here.
      await page.route(
        (url) => /^\/app-api\/collection\/cards\/[^/]+$/u.test(url.pathname),
        async (route) => {
          if (route.request().method() !== 'DELETE') {
            await route.fallback()
            return
          }
          const response = await route.fetch()
          await route.fulfill({
            response,
            headers: { ...response.headers(), 'X-Grimoire-Collection-Export-Running': 'true' },
          })
        },
      )
      // The delete and the warning share the announcer, and either may replace the other within a
      // frame: the delete's notice waits on its refetch, so the spec fixes no order between them.
      // Record every text the announcer holds rather than polling for one that may be gone.
      await appAnnouncer(page).evaluate((announcer) => {
        const texts: string[] = []
        ;(window as unknown as { announced: string[] }).announced = texts
        new MutationObserver(() => {
          const text = announcer.textContent?.trim() ?? ''
          if (text !== '') texts.push(text)
        }).observe(announcer, { childList: true, characterData: true, subtree: true })
      })
      await page.getByRole('button', { name: 'Delete Matrix Export' }).focus()
      await page.keyboard.press('Enter')
      const dialog = page.getByRole('dialog', { name: 'Delete 1 copy of Matrix Export?' })
      await dialog.getByRole('button', { name: 'Confirm Delete' }).focus()
      await page.keyboard.press('Enter')
      await expect(dialog).toBeHidden()
      await expect
        .poll(() => page.evaluate(() => (window as unknown as { announced: string[] }).announced))
        .toEqual(expect.arrayContaining(['Deleted 1 copy of Matrix Export.', exportRunningText]))
      const notice = noticeStack(page).locator('[data-tone="warning"]')
      await expect(notice.locator('.notice-text')).toHaveText(exportRunningText)
      await expectRow(page, { name: 'export running warning', heading: 'Collection', open: async () => undefined }, scheme)
      await tabTo(page, notice.getByRole('button', { name: 'Dismiss' }), 40)
      await expectVisibleFocus(notice.getByRole('button', { name: 'Dismiss' }))
      await page.keyboard.press('Enter')
      await expect(notice).toHaveCount(0)
    })
  })
}

// Analytics rows (design Decisions 14 and 18), in the same three schemes and both viewport projects.
//
// | Route or state                      | Server    | Session            | How it is reached                                        |
// | ----------------------------------- | --------- | ------------------ | -------------------------------------------------------- |
// | Dashboard, results                  | available | analytics-history  | `/analytics`                                             |
// | List, analytics panel entitled      | available | analytics-history  | `/cards`: "Open analytics" in the panel                  |
// | Dashboard, loading                  | available | analytics-history  | dashboard read held by `page.route`                      |
// | Analytics load-failure redirect     | available | analytics-history  | dashboard answered 503 from a real problem body          |
// | Dashboard, single snapshot          | available | analytics-single   | `/analytics`                                             |
// | Dashboard, unpriced only            | available | analytics-unpriced | `/analytics`                                             |
// | Dashboard, empty history            | available | analytics-empty    | `/analytics`                                             |
// | Analytics denial redirect           | available | stored (member)    | `/analytics` as a free member: `/cards`, announced       |
//
// The premium fixture users sign in once per project through their own stored sessions and never
// change their collections: each test re-dates the fixture to the current UTC day first, so each
// one's latest snapshot is dated today and a dashboard load captures nothing (a `/cards` visit
// still records a product event).

const analyticsDashboardPath = '/app-api/analytics/dashboard'
const analyticsWaitingMessage = 'Need at least two daily snapshots before movers and losers can stabilize.'

const analyticsRows: { account: StoredAccount; rows: Row[] }[] = [
  {
    account: 'analytics-history',
    rows: [
      {
        name: 'analytics dashboard',
        heading: 'Analytics',
        open: openAt('/analytics', async (page) => {
          await expect(page.getByRole('table', { name: 'Largest priced gains since the prior snapshot' })).toBeVisible()
          await expect(page.getByRole('table', { name: 'Largest positions by share of the latest priced total' })).toBeVisible()
        }),
      },
      {
        name: 'collection list, analytics panel entitled',
        heading: 'Collection',
        open: openAt('/cards', (page) =>
          expect(page.getByRole('region', { name: 'Analytics' }).getByRole('link', { name: 'Open analytics' })).toBeVisible(),
        ),
      },
      {
        name: 'analytics dashboard, loading',
        heading: 'Analytics',
        open: async (page) => {
          // Held for the rest of the test; the page is discarded after the checks.
          await page.route((url) => url.pathname === analyticsDashboardPath, () => new Promise<void>(() => undefined))
          await page.goto(at('available', '/analytics'))
          await expect(page.locator('.analytics-status')).toHaveText('Loading analytics…')
        },
      },
      {
        name: 'analytics load-failure redirect',
        heading: 'Collection',
        open: async (page) => {
          const body = await problemFrom(page, 'available', {
            status: 503,
            title: 'Analytics is unavailable.',
            type: 'urn:grimoire:problem:analytics-unavailable',
            analyticsState: 'capture-failed',
          })
          await page.route(
            (url) => url.pathname === analyticsDashboardPath,
            (route) => route.fulfill({ status: 503, contentType: 'application/problem+json', body }),
          )
          await page.goto(at('available', '/analytics'))
          await expect(page).toHaveURL(at('available', '/cards'))
          await expect(appAnnouncer(page)).toHaveText(
            'Analytics could not be loaded right now. Try again from your collection page.',
          )
        },
      },
    ],
  },
  {
    account: 'analytics-single',
    rows: [
      {
        name: 'analytics dashboard, single snapshot',
        heading: 'Analytics',
        open: openAt('/analytics', (page) =>
          expect(page.getByRole('region', { name: 'Top Movers' }).getByText(analyticsWaitingMessage)).toBeVisible(),
        ),
      },
    ],
  },
  {
    account: 'analytics-unpriced',
    rows: [
      {
        name: 'analytics dashboard, unpriced only',
        heading: 'Analytics',
        open: openAt('/analytics', (page) =>
          expect(page.getByText('Add priced positions to see concentration share instead of an empty state.')).toBeVisible(),
        ),
      },
    ],
  },
  {
    account: 'analytics-empty',
    rows: [
      {
        name: 'analytics dashboard, empty history',
        heading: 'Analytics',
        open: openAt('/analytics', (page) =>
          expect(page.getByRole('table', { name: 'Daily snapshots, newest first' })).toBeVisible(),
        ),
      },
    ],
  },
  {
    account: 'member',
    rows: [
      {
        name: 'analytics denial redirect',
        heading: 'Collection',
        open: async (page) => {
          await page.goto(at('available', '/analytics'))
          await expect(page).toHaveURL(at('available', '/cards'))
          await expect(appAnnouncer(page)).toHaveText(
            'Analytics is not enabled for your account yet. Ask an administrator to turn it on.',
          )
          // The row's checks run with the failure notice showing.
          await expect(noticeStack(page).locator('[data-tone="failure"]')).toHaveText(/Analytics is not enabled/u)
        },
      },
    ],
  },
]

for (const scheme of schemes) {
  test.describe(`accessibility matrix, ${scheme.name}, analytics`, () => {
    test.beforeEach(async ({ page }) => {
      await applyScheme(page, scheme)
    })

    for (const { account, rows } of analyticsRows) {
      test.describe(`${account}, catalog available`, () => {
        test.use({ catalogServer: 'available', catalogAccount: account })
        for (const row of rows) {
          test(row.name, async ({ page }) => {
            await row.open(page)
            await expectRow(page, row, scheme)
          })
        }
      })
    }
  })
}
