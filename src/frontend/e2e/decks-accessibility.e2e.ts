import type { Page } from '@playwright/test'

import { appAnnouncer } from './support/collection'
import {
  addCards,
  canvas,
  canvasCounts,
  createDeck,
  deckAt,
  deckCards,
  deckStatus,
  importPanel,
  openDeck,
  searchCards,
  sendDeckRequest,
  signInDeckUser,
  unknownDeckId,
} from './support/decks'
import {
  catalogListPath,
  expect,
  expectAxeClean,
  expectNoHorizontalOverflow,
  expectPrimaryLinks,
  expectStorageAllowlist,
  expectVisibleFocus,
  noticeStack,
  realProblem,
  test,
  themeStorageKey,
} from './support/fixtures'

// Deck accessibility rows (design Decision 16), in the accessibility matrix's three color
// schemes at both viewport projects. Each row runs axe, checks for sideways scrolling, checks
// that the resolved `data-theme` matches the scheme, and checks the storage allowlist, as the
// matrix in `accessibility-matrix.e2e.ts` does. Every test signs in a fresh user on the
// `accounts` server and makes its own decks, so the tests spread across workers.
//
// | Row                                       | How it is reached                                          |
// | ----------------------------------------- | ---------------------------------------------------------- |
// | List, empty                               | `/decks` for a user with no decks                          |
// | New form, field errors                    | Create Deck with a blank name                              |
// | Incomplete create-time preview            | Create Deck with a list naming a card the catalog lacks    |
// | List, results                             | `/decks` after a deck is made                              |
// | Edit form, field errors                   | Save Deck with a blank name                                |
// | Workspace, empty construction             | a new Commander deck                                       |
// | Workspace, each view mode                 | `?view=stacks`, `grid`, `list` on a deck with cards        |
// | Workspace, search results                 | a catalog search from Add Cards                            |
// | Workspace, open card menu                 | a card's Actions button                                    |
// | Workspace, not-found                      | `/decks/{unknown id}`                                      |
// | Workspace, loading                        | the workspace read held by `page.route`                    |
// | Workspace, deck-unavailable               | the workspace read answered 503 from a real problem body   |
// | Workspace, unexpected error               | the workspace read answered 500 from a real problem body   |
// | Workspace, catalog-unavailable search     | the catalog search answered 503 from a real problem body   |
// | Import preview, complete and incomplete   | Preview Import with a matching list, then a missing card   |
// | Stale announcement                        | Save Changes after the deck changed through the API        |
// | Conflict announcement                     | a card menu change answered 409 `deck-conflict`            |
// | Delete confirmation and focused fallback  | Delete on the list, Escape, then Confirm Delete            |
// | Success notice with Undo                  | Remove from deck, confirmed; Undo and Dismiss focused      |
// | Four notices                              | four commanders refused with 500 from a real problem body  |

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

/** The matrix's row checks, with the page's level-one heading once the state is showing. */
async function expectRow(page: Page, heading: string, scheme: Scheme): Promise<void> {
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(heading)
  await expect(page.locator('html')).toHaveAttribute('data-theme', scheme.expected)
  await expectAxeClean(page)
  await expectNoHorizontalOverflow(page)
  await expectStorageAllowlist(page)
}

/** A real problem body from the deck server, reshaped into another problem. */
async function problemFrom(page: Page, overrides: Record<string, unknown>): Promise<string> {
  const notFound = await realProblem(page.request, deckAt('/app-api/nope'), 404)
  return JSON.stringify({ ...notFound, ...overrides })
}

async function fulfillPath(page: Page, path: string, status: number, body: string): Promise<void> {
  await page.route(
    (url) => url.pathname === path,
    (route) => route.fulfill({ status, contentType: 'application/problem+json', body }),
  )
}

function preview(page: Page) {
  return importPanel(page).getByTestId('import-preview')
}

function importNotice(page: Page) {
  return importPanel(page).getByTestId('import-notice')
}

for (const scheme of schemes) {
  test.describe(`deck accessibility, ${scheme.name}`, () => {
    test.beforeEach(async ({ page }) => {
      await applyScheme(page, scheme)
    })

    test('list and form rows', async ({ page }) => {
      test.slow()
      await signInDeckUser(page, 'a11y-forms')

      await test.step('list, empty', async () => {
        await page.goto(deckAt('/decks'))
        await expect(page.getByRole('heading', { level: 2, name: 'No Decks Yet' })).toBeVisible()
        await expectRow(page, 'Decks', scheme)
      })

      await test.step('new form, field errors', async () => {
        await page.goto(deckAt('/decks/new'))
        await page.getByRole('button', { name: 'Create Deck' }).click()
        await expect(page.getByRole('group', { name: 'Deck Not Saved' })).toBeFocused()
        await expectRow(page, 'New Deck', scheme)
      })

      await test.step('incomplete create-time preview', async () => {
        await page.getByLabel('Name').fill('Matrix Import')
        await page.getByLabel('Deck list (optional)').fill('1 Missing Catalog Card\n2 Island\n')
        await page.getByRole('button', { name: 'Create Deck' }).click()
        await expect(page.getByRole('heading', { level: 2, name: 'Import Needs Attention' })).toBeFocused()
        await expectRow(page, 'New Deck', scheme)
      })

      const id = await createDeck(page, { name: 'Matrix Deck', notes: 'Row notes.' })

      await test.step('list, results', async () => {
        await page.goto(deckAt('/decks'))
        await expect(page.getByRole('heading', { level: 2, name: 'Your Decks' })).toBeVisible()
        await expectRow(page, 'Decks', scheme)
      })

      await test.step('edit form, field errors', async () => {
        await page.goto(deckAt(`/decks/${id}/edit`))
        await page.getByLabel('Name').fill('')
        await page.getByLabel('Notes').fill('n'.repeat(1001))
        await page.getByRole('button', { name: 'Save Deck' }).click()
        await expect(page.getByRole('group', { name: 'Deck Not Saved' })).toBeFocused()
        await expectRow(page, 'Edit Deck', scheme)
      })
    })

    test('workspace rows: empty, each view mode, search results, and an open card menu', async ({ page }) => {
      test.slow()
      await signInDeckUser(page, 'a11y-workspace')

      await test.step('workspace, empty construction', async () => {
        const empty = await createDeck(page, { name: 'Matrix Empty' })
        await openDeck(page, empty)
        await expect(canvas(page).getByRole('heading', { level: 3, name: 'No Cards Yet' })).toBeVisible()
        await expectRow(page, 'Matrix Empty', scheme)
      })

      const id = await createDeck(page, {
        name: 'Matrix Cards',
        importText: "1 Atraxa, Praetors' Voice\n1 Sol Ring\n1 Counterspell\n1 Island\n",
      })
      const designated = await sendDeckRequest(page, 'POST', `/app-api/decks/${id}/commanders`, { oracleCardId: deckCards.atraxa })
      expect(designated.status).toBe(200)

      for (const view of ['stacks', 'grid', 'list'] as const) {
        await test.step(`workspace, ${view} view`, async () => {
          await openDeck(page, id, `?view=${view}`)
          await expect(canvas(page).locator('.canvas-groups')).toHaveAttribute('data-view', view)
          await expectRow(page, 'Matrix Cards', scheme)
        })
      }

      // A child page of the Decks section: Decks is marked, in the bottom bar at 390 pixels and
      // in the header's row at 1440. Scrolled partway, so the bar and the header cover content.
      await test.step('workspace, Decks marked in the primary links', async () => {
        await expectPrimaryLinks(page, 'Decks', 'true')
        await page.evaluate(() => {
          window.scrollTo(0, 240)
        })
        await expectRow(page, 'Matrix Cards', scheme)
        await page.evaluate(() => {
          window.scrollTo(0, 0)
        })
      })

      await test.step('workspace, search results', async () => {
        await searchCards(page, 'Lightning')
        await expect(addCards(page).getByRole('list', { name: 'Search results' })).toBeVisible()
        await expectRow(page, 'Matrix Cards', scheme)
      })

      await test.step('workspace, open card menu', async () => {
        const button = canvas(page).getByRole('button', { name: 'Actions for Sol Ring' })
        await button.focus()
        await page.keyboard.press('Enter')
        const menu = page.getByRole('menu', { name: 'Actions for Sol Ring' })
        await expect(menu.getByRole('menuitem', { name: 'Add one copy' })).toBeFocused()
        await expectVisibleFocus(menu.getByRole('menuitem', { name: 'Add one copy' }))
        await expectRow(page, 'Matrix Cards', scheme)
        await page.keyboard.press('Escape')
        await expect(menu).toBeHidden()
        await expectVisibleFocus(button)
      })
    })

    test('workspace problem rows: not-found, loading, deck-unavailable, unexpected, and catalog-unavailable search', async ({ page }) => {
      test.slow()
      await signInDeckUser(page, 'a11y-problems')
      const id = await createDeck(page, { name: 'Matrix Problems', format: 'modern' })
      const workspacePath = `/app-api/decks/${id}`

      await test.step('workspace, not-found', async () => {
        await page.goto(deckAt(`/decks/${unknownDeckId}`))
        await expect(page.getByRole('link', { name: 'Back To Decks' })).toBeVisible()
        await expectRow(page, 'Deck Not Found', scheme)
      })

      await test.step('workspace, loading', async () => {
        // Held until the step ends; the next navigation drops the request.
        await page.route((url) => url.pathname === workspacePath, () => new Promise<void>(() => undefined))
        await page.goto(deckAt(`/decks/${id}`))
        await expect(deckStatus(page)).toHaveText('Loading deck…')
        await expectRow(page, 'Deck', scheme)
        await page.unrouteAll({ behavior: 'ignoreErrors' })
      })

      await test.step('workspace, deck-unavailable', async () => {
        await fulfillPath(
          page,
          workspacePath,
          503,
          await problemFrom(page, {
            status: 503,
            title: 'Decks are unavailable.',
            type: 'urn:grimoire:problem:decks-unavailable',
            decksState: 'absent',
          }),
        )
        await page.goto(deckAt(`/decks/${id}`))
        await expect(page.getByRole('heading', { level: 2, name: 'Decks Not Set Up' })).toBeVisible()
        await expectRow(page, 'Deck', scheme)
        await page.unrouteAll()
      })

      await test.step('workspace, unexpected error', async () => {
        await fulfillPath(
          page,
          workspacePath,
          500,
          await problemFrom(page, {
            status: 500,
            title: 'An error occurred while processing your request.',
            type: 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1',
          }),
        )
        await page.goto(deckAt(`/decks/${id}`))
        await expect(page.getByRole('heading', { level: 2, name: 'Decks Could Not Be Shown' })).toBeVisible()
        await expectRow(page, 'Deck', scheme)
        await page.unrouteAll()
      })

      await test.step('workspace, catalog-unavailable search', async () => {
        await fulfillPath(
          page,
          catalogListPath,
          503,
          await problemFrom(page, {
            status: 503,
            title: 'The catalog is unavailable.',
            type: 'urn:grimoire:problem:catalog-unavailable',
            catalogState: 'incompatible',
          }),
        )
        await openDeck(page, id)
        await addCards(page).getByLabel('Card name').fill('Lightning')
        await addCards(page).getByRole('button', { name: 'Search', exact: true }).click()
        await expect(addCards(page).getByTestId('catalog-unavailable')).toBeFocused()
        await expectRow(page, 'Matrix Problems', scheme)
        await page.unrouteAll()
      })
    })

    test('import rows: complete and incomplete previews, and the stale and conflict announcements', async ({ page }) => {
      test.slow()
      await signInDeckUser(page, 'a11y-import')
      const id = await createDeck(page, { name: 'Matrix Import Panel', format: 'modern' })
      await openDeck(page, id)
      const panel = importPanel(page)
      const list = panel.getByLabel('Deck list')
      const previewButton = panel.getByRole('button', { name: 'Preview Import' })

      await test.step('import preview, complete', async () => {
        await list.fill('4 Lightning Bolt\n2 Island\n')
        await previewButton.click()
        await expect(preview(page).getByRole('heading', { name: 'Pending Import Ready' })).toBeFocused()
        await expectRow(page, 'Matrix Import Panel', scheme)
      })

      await test.step('import preview, incomplete', async () => {
        await list.fill('1 Missing Catalog Card\n2 Island\n')
        await previewButton.click()
        await expect(preview(page).getByRole('heading', { name: 'Import Needs Attention' })).toBeFocused()
        await expectRow(page, 'Matrix Import Panel', scheme)
      })

      await test.step('stale announcement', async () => {
        await list.fill('2 Island\n')
        await previewButton.click()
        await expect(preview(page).getByRole('heading', { name: 'Pending Import Ready' })).toBeFocused()
        const changed = await sendDeckRequest(page, 'PUT', `/app-api/decks/${id}/entries`, {
          section: 'mainboard',
          oracleCardId: deckCards.solRing,
          catalogPrintId: null,
          quantity: 1,
        })
        expect(changed.status).toBe(200)
        await panel.getByRole('button', { name: 'Save Changes' }).click()
        const stale = 'The deck or catalog changed since the preview. Import the deck list again.'
        await expect(importNotice(page)).toHaveText(stale)
        await expect(importNotice(page)).toBeFocused()
        await expect(appAnnouncer(page)).toHaveText(stale)
        await expect(canvas(page).getByText('Sol Ring', { exact: true })).toBeVisible()
        await expectRow(page, 'Matrix Import Panel', scheme)
      })

      await test.step('conflict announcement', async () => {
        // A card change answered 409 `deck-conflict`, which the entry PATCH declares. Another tab
        // adds Counterspell first, so the refetched workspace is the proof of the refetch.
        await page.route(
          (url) => url.pathname.startsWith(`/app-api/decks/${id}/entries/`),
          async (route) => {
            if (route.request().method() !== 'PATCH') {
              return route.fallback()
            }
            return route.fulfill({
              status: 409,
              contentType: 'application/problem+json',
              body: await problemFrom(page, {
                status: 409,
                title: 'The deck changed while saving.',
                type: 'urn:grimoire:problem:deck-conflict',
              }),
            })
          },
        )
        const added = await sendDeckRequest(page, 'PUT', `/app-api/decks/${id}/entries`, {
          section: 'mainboard',
          oracleCardId: deckCards.counterspell,
          catalogPrintId: null,
          quantity: 1,
        })
        expect(added.status).toBe(200)
        await expect(canvas(page).getByText('Counterspell', { exact: true })).toHaveCount(0)

        const refetched = page.waitForResponse(
          (response) => response.request().method() === 'GET' && new URL(response.url()).pathname === `/app-api/decks/${id}`,
        )
        await canvas(page).getByRole('button', { name: 'Actions for Sol Ring' }).click()
        await page.getByRole('menuitem', { name: 'Add one copy' }).click()
        await refetched
        const conflict = 'The deck changed while saving. Try again.'
        await expect(appAnnouncer(page)).toHaveText(conflict)
        await expect(canvas(page).getByText('Counterspell', { exact: true })).toBeVisible()
        await expect(canvasCounts(page)).toHaveText('2 cards · 2 copies')
        await expectRow(page, 'Matrix Import Panel', scheme)
        await page.unrouteAll()
      })
    })

    test('delete confirmation and the focused fallback', async ({ page }) => {
      await signInDeckUser(page, 'a11y-delete')
      await createDeck(page, { name: 'Matrix Alpha' })
      await createDeck(page, { name: 'Matrix Beta' })
      await page.goto(deckAt('/decks'))

      const remove = page.getByRole('button', { name: 'Delete Matrix Alpha' })
      await remove.focus()
      await page.keyboard.press('Enter')
      const dialog = page.getByRole('dialog', { name: 'Delete Matrix Alpha?' })
      await expect(dialog).toBeVisible()
      expect(await page.evaluate(() => document.activeElement?.closest('dialog') !== null)).toBe(true)
      await expectRow(page, 'Decks', scheme)
      await page.keyboard.press('Tab')
      await expectVisibleFocus(page.locator(':focus'))
      await page.keyboard.press('Escape')
      await expect(dialog).toBeHidden()
      await expectVisibleFocus(remove)

      await page.keyboard.press('Enter')
      await expect(dialog).toBeVisible()
      await dialog.getByRole('button', { name: 'Confirm Delete' }).focus()
      await page.keyboard.press('Enter')
      await expect(dialog).toBeHidden()
      const fallback = page.getByRole('link', { name: 'Matrix Beta', exact: true })
      await expect(fallback).toBeFocused()
      await expectVisibleFocus(fallback)
      await expect(appAnnouncer(page)).toHaveText('Matrix Alpha was deleted.')
      await expectRow(page, 'Decks', scheme)
    })

    test('notice rows: a success notice with Undo, and four notices', async ({ page }) => {
      await signInDeckUser(page, 'a11y-notices')
      const names = ['Counterspell', 'Island', 'Lightning Bolt', 'Sol Ring'] as const
      const id = await createDeck(page, { name: 'Matrix Notices', importText: names.map((name) => `1 ${name}`).join('\n') })
      await openDeck(page, id)

      await test.step('a success notice with Undo: focus rings, and the last control clear of the stack', async () => {
        const menuButton = canvas(page).getByRole('button', { name: 'Actions for Sol Ring' })
        await menuButton.focus()
        await page.keyboard.press('Enter')
        await page.getByRole('menuitem', { name: 'Remove from deck' }).click()
        const dialog = page.getByRole('dialog', { name: 'Remove Sol Ring from the deck?' })
        await dialog.getByRole('button', { name: 'Confirm Remove' }).focus()
        await page.keyboard.press('Enter')
        await expect(dialog).toBeHidden()

        const notice = noticeStack(page).locator('[data-tone="success"]')
        await expect(notice).toHaveText(/Removed Sol Ring from the deck\./u)
        await expectRow(page, 'Matrix Notices', scheme)

        const undo = notice.getByRole('button', { name: 'Undo' })
        const dismiss = notice.getByRole('button', { name: 'Dismiss' })
        await undo.focus()
        await expectVisibleFocus(undo)
        await page.keyboard.press('Tab')
        await expect(dismiss).toBeFocused()
        await expectVisibleFocus(dismiss)

        // Shift+Tab out of the stack reaches the last control of the page. The page's scroll
        // padding keeps it clear of the notice.
        await page.keyboard.press('Shift+Tab')
        await page.keyboard.press('Shift+Tab')
        const last = page.locator(':focus')
        expect(await last.evaluate((element) => element.closest('[data-testid="notice-stack"]') === null)).toBe(true)
        await expectVisibleFocus(last)
        const covered = await last.evaluate((element) => {
          const control = element.getBoundingClientRect()
          return [...document.querySelectorAll('[data-testid="notice-stack"] [data-tone]')].some((card) => {
            const box = card.getBoundingClientRect()
            return control.left < box.right && box.left < control.right && control.top < box.bottom && box.top < control.bottom
          })
        })
        expect(covered).toBe(false)
      })

      await test.step('four notices', async () => {
        await page.reload()
        await expect(noticeStack(page)).toHaveCount(0)
        await fulfillPath(
          page,
          `/app-api/decks/${id}/commanders`,
          500,
          await problemFrom(page, { status: 500, title: 'An error occurred while processing your request.', type: 'about:blank' }),
        )
        for (const name of ['Counterspell', 'Island', 'Lightning Bolt'] as const) {
          await canvas(page).getByRole('button', { name: `Actions for ${name}` }).click()
          await page.getByRole('menuitem', { name: 'Set as commander' }).click()
          await expect(noticeStack(page)).toContainText(`${name} could not be set as commander. Try again.`)
        }
        // The fourth is a success with Undo, so both tones and an action show together.
        await canvas(page).getByRole('button', { name: 'Actions for Island' }).click()
        await page.getByRole('menuitem', { name: 'Add one copy' }).click()
        await expect(noticeStack(page)).toContainText('Island: 2 copies.')
        await expect(noticeStack(page).locator('[data-tone]')).toHaveCount(4)
        await expectRow(page, 'Matrix Notices', scheme)
        await page.unrouteAll()
      })
    })
  })
}
