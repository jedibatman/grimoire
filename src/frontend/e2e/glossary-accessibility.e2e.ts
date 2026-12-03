import type { Page, Route } from '@playwright/test'

import {
  expect,
  expectAxeClean,
  expectNoHorizontalOverflow,
  expectStorageAllowlist,
  expectVisibleFocus,
  realProblem,
  server,
  tabTo,
  test,
  themeStorageKey,
} from './support/fixtures'

// Mechanic glossary accessibility rows (design Decision 13), in the accessibility matrix's three
// color schemes at both viewport projects, on the `playtest` server, whose glossary holds the
// synthetic rules fixture's one edition (the keyword ability Flying). Each row runs axe, checks
// for sideways scrolling, checks that the resolved `data-theme` matches the scheme, and checks
// the storage allowlist, as `playtest-accessibility.e2e.ts` does. A per-feature file keeps the
// glossary out of the shared `accessibility-matrix.e2e.ts`.
//
// States the playtest server cannot reach live are reached as `playtest-accessibility.e2e.ts`
// reaches them: real responses rewritten with `page.route`, and real Problem bodies (the
// unknown-mechanic `404`) with their members changed.
//
// | Row                          | How it is reached                                                  |
// | ---------------------------- | ------------------------------------------------------------------ |
// | List, results                | `/glossary`                                                        |
// | List, empty search           | `/glossary?q=` with text no mechanic matches                        |
// | List, search too long        | `/glossary?q=` with over 100 characters of short words (never token-shaped) |
// | List, each rules state       | the real list read with `meta.rules.state` set and no mechanics    |
// | List, unexpected error       | the list read answered 500 from a real Problem body                |
// | Detail                       | `/glossary/flying`                                                 |
// | Detail, catalog not ready    | the real detail read with its examples' `catalog_state` `not_ready` |
// | Detail, not found            | `/glossary/` with an identifier the edition lacks                   |
// | Detail, each rules state     | the detail read answered the real 404 with its `rulesState` set     |
// | Detail, unexpected error     | the detail read answered 500 from a real Problem body              |
// | Keyboard journey             | search, kind, open a mechanic, follow an example card              |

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

test.describe.configure({ mode: 'parallel' })
test.use({ catalogServer: 'playtest' })

function at(path: string): string {
  return new URL(path, server('playtest')).href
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

/** The matrix's row checks, once the state is showing. */
async function expectRow(page: Page, scheme: Scheme, heading: string): Promise<void> {
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(heading)
  await expect(page.locator('html')).toHaveAttribute('data-theme', scheme.expected)
  await expectAxeClean(page)
  await expectNoHorizontalOverflow(page)
  await expectStorageAllowlist(page)
}

function glossaryStatus(page: Page) {
  return page.getByTestId('glossary-status')
}

const listPath = '/app-api/rules/mtg/mechanics'
const detailPath = /^\/app-api\/rules\/mtg\/mechanics\/[^/]+$/u
const rulesStates = [
  ['no_ruleset', 'No Rules Loaded'],
  ['no_text', 'Rules Text Not Loaded'],
  ['unavailable', 'Rules Not Set Up'],
] as const

/** Over 100 characters of short words: too long for the search, and never a token-shaped run. */
const tooLongSearch = Array.from({ length: 26 }, () => 'word').join(' ')

/** The playtest server's real unknown-mechanic 404 body, with `overrides` applied. */
async function glossaryProblem(page: Page, overrides: Record<string, unknown>): Promise<string> {
  const notFound = await realProblem(page.request, at(`${listPath}/placeholder-no-such-mechanic`), 404)
  expect(notFound['type']).toBe('urn:grimoire:problem:mechanic-not-found')
  return JSON.stringify({ ...notFound, ...overrides })
}

/** A real Problem body reshaped as the server's unhandled-error 500. */
function serverError(page: Page): Promise<string> {
  return glossaryProblem(page, {
    status: 500,
    title: 'An error occurred while processing your request.',
    type: 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1',
    rulesState: undefined,
  })
}

/** Answers every read whose path `matches` with `status` and a Problem body. */
async function answerProblem(page: Page, matches: (path: string) => boolean, status: number, body: string): Promise<void> {
  await page.route(
    (url) => matches(url.pathname),
    (route: Route) => route.fulfill({ status, contentType: 'application/problem+json', body }),
  )
}

/** Answers every read whose path `matches` with the real JSON body after `change` rewrites it. */
async function rewriteRead(page: Page, matches: (path: string) => boolean, change: (body: Record<string, unknown>) => void): Promise<void> {
  await page.route(
    (url) => matches(url.pathname),
    async (route: Route) => {
      const response = await route.fetch()
      const body = (await response.json()) as Record<string, unknown>
      change(body)
      await route.fulfill({ response, body: JSON.stringify(body) })
    },
  )
}

function record(value: unknown): Record<string, unknown> {
  expect(typeof value === 'object' && value !== null && !Array.isArray(value)).toBe(true)
  return value as Record<string, unknown>
}

/** The unexpected-error panel: its heading, a keyboard-operable Retry, and the trace id. */
async function expectErrorPanel(page: Page): Promise<void> {
  await expect(page.getByRole('heading', { level: 2, name: 'Glossary Could Not Be Shown' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Retry' })).toBeVisible()
  await expect(page.locator('.trace-id code')).not.toBeEmpty()
}

for (const scheme of schemes) {
  test.describe(`glossary accessibility, ${scheme.name}`, () => {
    test.beforeEach(async ({ page }) => {
      await applyScheme(page, scheme)
    })

    test('list rows: results, empty search, search too long, each rules state, and an unexpected error', async ({ page }) => {
      test.slow()
      await test.step('results', async () => {
        await page.goto(at('/glossary'))
        await expect(glossaryStatus(page)).toHaveText('1 mechanic.')
        await expectRow(page, scheme, 'Glossary')
      })

      await test.step('empty search', async () => {
        await page.goto(at('/glossary?q=placeholder-no-mechanic-matches'))
        await expect(page.getByRole('heading', { level: 2, name: 'No Mechanics Found' })).toBeVisible()
        await expectRow(page, scheme, 'Glossary')
      })

      await test.step('search too long', async () => {
        await page.goto(at(`/glossary?q=${encodeURIComponent(tooLongSearch)}`))
        await expect(page.getByRole('heading', { level: 2, name: 'Search Text Too Long' })).toBeVisible()
        await expectRow(page, scheme, 'Glossary')
      })

      for (const [state, heading] of rulesStates) {
        await test.step(`rules state ${state}`, async () => {
          await rewriteRead(page, (path) => path === listPath, (body) => {
            body['data'] = []
            const meta = record(body['meta'])
            meta['total_entries'] = 0
            meta['rules'] = { state, rules_version: null, effective_date: null, parser_version: null }
            meta['coverage'] = { state: 'unavailable' }
          })
          await page.goto(at('/glossary'))
          await expect(page.getByRole('heading', { level: 2, name: heading })).toBeVisible()
          await expect(page.getByRole('button', { name: 'Check Again' })).toBeVisible()
          await expectRow(page, scheme, 'Glossary')
          await page.unrouteAll()
        })
      }

      await test.step('unexpected error', async () => {
        await answerProblem(page, (path) => path === listPath, 500, await serverError(page))
        await page.goto(at('/glossary'))
        await expectErrorPanel(page)
        await expectRow(page, scheme, 'Glossary')
        await page.unrouteAll()
      })
    })

    test('detail rows: a mechanic, an unready catalog, an unknown identifier, each rules state, and an unexpected error', async ({ page }) => {
      test.slow()
      await test.step('mechanic', async () => {
        await page.goto(at('/glossary/flying'))
        await expect(page.locator('.rule-list')).toBeVisible()
        await expect(page.locator('.example-cards')).toBeVisible()
        await expectRow(page, scheme, 'Flying')
      })

      await test.step('catalog not ready', async () => {
        await rewriteRead(page, (path) => detailPath.test(path), (body) => {
          const data = record(body['data'])
          data['examples'] = { catalog_state: 'not_ready', total: null, cards: [] }
          data['coverage'] = null
          record(body['meta'])['coverage'] = { state: 'unavailable' }
        })
        await page.goto(at('/glossary/flying'))
        await expect(page.getByTestId('glossary-catalog-state')).toContainText('pnpm catalog:bootstrap')
        await expect(page.locator('.coverage')).toHaveText('Coverage unknown')
        await expectRow(page, scheme, 'Flying')
        await page.unrouteAll()
      })

      await test.step('not found', async () => {
        await page.goto(at('/glossary/placeholder-no-such-mechanic'))
        await expect(page.getByRole('heading', { level: 2, name: 'Mechanic Not Found' })).toBeVisible()
        await expectRow(page, scheme, 'Glossary')
      })

      for (const [state, heading] of rulesStates) {
        await test.step(`rules state ${state}`, async () => {
          await answerProblem(page, (path) => detailPath.test(path), 404, await glossaryProblem(page, { rulesState: state }))
          await page.goto(at('/glossary/flying'))
          await expect(page.getByRole('heading', { level: 2, name: heading })).toBeVisible()
          await expectRow(page, scheme, 'Glossary')
          await page.unrouteAll()
        })
      }

      await test.step('unexpected error', async () => {
        await answerProblem(page, (path) => detailPath.test(path), 500, await serverError(page))
        await page.goto(at('/glossary/flying'))
        await expectErrorPanel(page)
        await expectRow(page, scheme, 'Glossary')
        await page.unrouteAll()
      })
    })

    test('a keyboard-only user searches, changes the kind, opens a mechanic, and follows an example card', async ({ page }) => {
      await page.goto(at('/glossary'))
      await expect(glossaryStatus(page)).toHaveText('1 mechanic.')

      const search = page.getByRole('searchbox', { name: 'Search mechanics' })
      await tabTo(page, search, 40)
      await page.keyboard.type('fly')
      await expect(page).toHaveURL(/\/glossary\?q=fly$/u)
      await expect(glossaryStatus(page)).toHaveText('1 mechanic matches this search.')

      // The checked radio takes focus; an arrow key moves the choice within the native group.
      const kind = page.getByRole('group', { name: 'Kind' })
      await tabTo(page, kind.getByRole('radio', { name: 'All' }), 5)
      await page.keyboard.press('ArrowRight')
      await expectVisibleFocus(kind.getByRole('radio', { name: 'Keyword abilities' }))
      await expect(kind.getByRole('radio', { name: 'Keyword abilities' })).toBeChecked()
      await expect(page).toHaveURL(/\/glossary\?q=fly&kind=keyword_ability$/u)
      await expectNoHorizontalOverflow(page)

      const mechanic = page.getByRole('region', { name: 'Glossary results' }).getByRole('link', { name: 'Flying' })
      await tabTo(page, mechanic, 10)
      await page.keyboard.press('Enter')
      await expect(page).toHaveURL(/\/glossary\/flying\?q=fly&kind=keyword_ability$/u)
      await expect(page.getByRole('heading', { level: 1 })).toHaveText('Flying')
      await expect(page.getByRole('heading', { level: 1 })).toBeFocused()
      await expectAxeClean(page)
      await expectNoHorizontalOverflow(page)

      const card = page.locator('.example-cards > li').first().getByRole('link')
      const name = (await card.textContent())?.trim() ?? ''
      await tabTo(page, card, 10)
      await page.keyboard.press('Enter')
      await expect(page).toHaveURL(/\/catalog\/mtg\/cards\/[0-9a-f-]{36}$/u)
      await expect(page.getByRole('heading', { level: 1 })).toHaveText(name)
      await expectStorageAllowlist(page)
    })
  })
}
