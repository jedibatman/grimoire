import type { Page } from '@playwright/test'

import { appAnnouncer } from './support/collection'
import { sendDeckRequest } from './support/decks'
import {
  expect,
  expectAxeClean,
  expectNoHorizontalOverflow,
  expectStorageAllowlist,
  test,
  themeStorageKey,
} from './support/fixtures'
import {
  captureCommands,
  checkReadiness,
  choiceActions,
  createBlockedDeck,
  createModernDeck,
  createReadyTable,
  deleteSession,
  endStoredSessions,
  expectNoHandleInUrl,
  fulfillProblem,
  legalActions,
  openPlaytest,
  opponentPicker,
  playtestProblem,
  pressAction,
  readinessRegion,
  rewrite,
  rewriteSessionRead,
  selectOpponents,
  setupNotice,
  signInPlaytestUser,
  startPlaytest,
  startReadyTable,
  tableNotice,
  tableRegion,
} from './support/playtest'

// Playtest accessibility rows (design Decision 18), in the accessibility matrix's three color
// schemes at both viewport projects. Each row runs axe, checks for sideways scrolling, checks
// that the resolved `data-theme` matches the scheme, and checks the storage allowlist (the one
// `grimoire:playtest` Session Storage entry allowed), as `decks-accessibility.e2e.ts` does. Every
// test signs in a fresh user on the `playtest` server and imports its own decks, and holds at
// most one live session at a time.
//
// | Row                           | How it is reached                                                       |
// | ----------------------------- | ----------------------------------------------------------------------- |
// | Non-Commander deck            | the playtester of a Modern deck                                         |
// | Setup, no selection           | the playtester of a ready Commander deck                                |
// | Three selected and blocked    | two ready opponents and an empty Commander deck, checked                |
// | Ready                         | three ready opponents, checked                                          |
// | Readiness failure             | the readiness check answered 503 from a real Problem body (`decks-unavailable`) |
// | Capacity                      | the start answered 503 from a real Problem body (`playtest-capacity`)   |
// | Unavailable                   | the setup read answered 503 from a real Problem body (`playtest-unavailable`) |
// | Unexpected error              | the setup read answered 500 from a real Problem body                    |
// | Started table                 | a live start                                                            |
// | Each choice kind              | the real session read with its legal actions replaced, then a reload    |
// | Wide select option            | an option appended to the target select after the choice-kind rows; an overflow check, not an axe row |
// | Budget exhausted, Continue    | the real session read with stop reason `budget_exhausted`, then a reload |
// | Rejected action               | an action answered 422 from a real Problem body                         |
// | State conflict                | an action answered 409 from a real Problem body carrying the real session |
// | Ended                         | the session deleted out of band, then a live action (404)               |
// | Stale                         | an opponent changed through the API, then a live action (409)           |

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

test.afterEach(async ({ context }) => {
  await endStoredSessions(context)
})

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

/** The matrix's row checks on the playtest page, once the state is showing. */
async function expectRow(page: Page, scheme: Scheme): Promise<void> {
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Playtest')
  await expect(page.locator('html')).toHaveAttribute('data-theme', scheme.expected)
  await expectAxeClean(page)
  await expectNoHorizontalOverflow(page)
  await expectStorageAllowlist(page)
  expectNoHandleInUrl(page)
}

const readinessPath = /^\/app-api\/playtests\/decks\/[0-9a-f-]{36}\/readiness$/u
const sessionsPath = /^\/app-api\/playtests\/decks\/[0-9a-f-]{36}\/sessions$/u
const setupPath = /^\/app-api\/playtests\/decks\/[0-9a-f-]{36}$/u

for (const scheme of schemes) {
  test.describe(`playtest accessibility, ${scheme.name}`, () => {
    test.beforeEach(async ({ page }) => {
      await applyScheme(page, scheme)
    })

    test('setup rows: non-Commander, no selection, blocked, ready, readiness failure, capacity, unavailable, and unexpected', async ({
      page,
    }) => {
      test.slow()
      await signInPlaytestUser(page, 'a11y-setup')
      const table = await createReadyTable(page)
      await createBlockedDeck(page)
      const modern = await createModernDeck(page)

      await test.step('non-Commander deck', async () => {
        await openPlaytest(page, modern)
        await expect(page.getByTestId('playtest-commander-only')).toBeVisible()
        await expectRow(page, scheme)
      })

      await test.step('setup, no selection', async () => {
        await openPlaytest(page, table.human)
        await expect(opponentPicker(page)).toContainText('0 / 3 opponents selected.')
        await expectRow(page, scheme)
      })

      await test.step('three selected and blocked', async () => {
        await selectOpponents(page, ['Opponent A', 'Opponent B', 'Empty Pile'])
        await checkReadiness(page, 'blocked')
        await expect(readinessRegion(page).getByRole('region', { name: 'Seat 4 (p4): Empty Pile' })).toBeVisible()
        await expectRow(page, scheme)
      })

      await test.step('ready', async () => {
        await opponentPicker(page).getByRole('checkbox', { name: 'Empty Pile' }).uncheck()
        await opponentPicker(page).getByRole('checkbox', { name: 'Opponent C' }).check()
        await checkReadiness(page)
        await expect(page.getByRole('button', { name: 'Start Playtest' })).toBeEnabled()
        await expectRow(page, scheme)
      })

      await test.step('readiness failure', async () => {
        // A real Problem body reshaped: the playtest server's deck shape is in place.
        const body = await playtestProblem(page, {
          status: 503,
          title: 'Decks are unavailable.',
          type: 'urn:grimoire:problem:decks-unavailable',
          decksState: 'absent',
        })
        await fulfillProblem(page, readinessPath, 503, body, { method: 'POST' })
        await opponentPicker(page).getByRole('checkbox', { name: 'Opponent C' }).uncheck()
        await opponentPicker(page).getByRole('checkbox', { name: 'Empty Pile' }).check()
        await page.getByRole('button', { name: 'Check Readiness' }).click()
        await expect(page.getByTestId('playtest-readiness-problem')).toHaveText(
          'Decks are unavailable, so readiness cannot be checked. Try again later.',
        )
        await expect(appAnnouncer(page)).toHaveText('Decks are unavailable, so readiness cannot be checked. Try again later.')
        await expectRow(page, scheme)
        await page.unrouteAll()
        await opponentPicker(page).getByRole('checkbox', { name: 'Empty Pile' }).uncheck()
        await opponentPicker(page).getByRole('checkbox', { name: 'Opponent C' }).check()
        await checkReadiness(page)
      })

      await test.step('capacity', async () => {
        // A real Problem body reshaped: the global cap cannot be filled from one parallel test.
        const body = await playtestProblem(page, {
          status: 503,
          title: 'Too many playtests are running. Try again later.',
          type: 'urn:grimoire:problem:playtest-capacity',
        })
        await fulfillProblem(page, sessionsPath, 503, body, { method: 'POST', headers: { 'Retry-After': '60' } })
        await page.getByRole('button', { name: 'Start Playtest' }).click()
        await expect(setupNotice(page)).toHaveText('Too many playtests are running right now. Try again in a minute.')
        await expectRow(page, scheme)
        await page.unrouteAll()
      })

      await test.step('unavailable', async () => {
        // A real Problem body reshaped: the playtest server's rules shape is in place.
        const body = await playtestProblem(page, {
          status: 503,
          title: 'Playtesting is unavailable.',
          type: 'urn:grimoire:problem:playtest-unavailable',
          playtestState: 'absent',
        })
        await fulfillProblem(page, setupPath, 503, body, { method: 'GET' })
        await page.reload()
        await expect(page.getByRole('heading', { level: 2, name: 'Playtesting Not Set Up' })).toBeVisible()
        await expectRow(page, scheme)
        await page.unrouteAll()
      })

      await test.step('unexpected error', async () => {
        const body = await playtestProblem(page, {
          status: 500,
          title: 'An error occurred while processing your request.',
          type: 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1',
        })
        await fulfillProblem(page, setupPath, 500, body, { method: 'GET' })
        await page.reload()
        await expect(page.getByRole('heading', { level: 2, name: 'Playtest Could Not Be Shown' })).toBeVisible()
        await expectRow(page, scheme)
        await page.unrouteAll()
      })
    })

    test('table rows: started, each choice kind, budget exhausted, rejected, conflict, ended, and stale', async ({ page }) => {
      test.slow()
      await signInPlaytestUser(page, 'a11y-table')
      const table = await createReadyTable(page)
      let started = await startReadyTable(page, table)

      await test.step('started table', async () => {
        await expect(tableRegion(page)).toBeVisible()
        await expectRow(page, scheme)
      })

      await test.step('an action with each choice kind', async () => {
        const stop = await rewriteSessionRead(page, (session) => rewrite(session, { legalActions: choiceActions(session) }))
        await page.reload()
        await expect(legalActions(page).getByRole('combobox', { name: 'Target permanent' })).toBeVisible()
        await expect(legalActions(page).getByRole('spinbutton', { name: 'Value of X' })).toBeVisible()
        await expect(legalActions(page).getByRole('group', { name: 'Mana color for Tap Command Tower for mana' })).toBeVisible()
        await expect(legalActions(page).getByRole('group', { name: 'Card to reveal for Play Vineglimmer Snarl (optional)' })).toBeVisible()
        await expect(legalActions(page).getByRole('group', { name: 'Card to find for Activate Terramorphic Expanse (optional)' })).toBeVisible()
        await expect(legalActions(page).getByRole('group', { name: 'Attackers for Declare attackers (optional)' })).toBeVisible()
        await expect(legalActions(page).getByRole('group', { name: 'Blockers for Declare blockers (optional)' })).toBeVisible()
        await expectRow(page, scheme)
        await stop()
      })

      await test.step('a select option wider than the form, whatever the font', async () => {
        // CI's Linux fonts made the real option label overflow 390 pixels where macOS fonts did
        // not; an option far wider than any form makes the check independent of the font.
        const select = legalActions(page).getByRole('combobox', { name: 'Target permanent' })
        await select.evaluate((element) => {
          const option = document.createElement('option')
          option.textContent = 'A target permanent whose name and controller are far wider than any phone-sized action form'
          element.append(option)
        })
        const overhang = await select.evaluate((element) => {
          const form = (element as HTMLSelectElement).form
          if (form === null) {
            throw new Error('The target select is outside its action form.')
          }
          return element.getBoundingClientRect().right - form.getBoundingClientRect().right
        })
        expect(overhang, 'select wider than its action form').toBeLessThanOrEqual(0.5)
        await expectNoHorizontalOverflow(page)
      })

      await test.step('budget exhausted with Continue', async () => {
        const stop = await rewriteSessionRead(page, (session) => rewrite(session, { stopReason: 'budget_exhausted' }))
        await page.reload()
        await expect(page.getByRole('button', { name: 'Continue' })).toBeVisible()
        await expectRow(page, scheme)
        await stop()
        await page.reload()
        await expect(page.getByRole('button', { name: 'Keep hand' })).toBeVisible()
      })

      await test.step('rejected action', async () => {
        const body = await playtestProblem(page, {
          status: 422,
          title: 'The action was rejected.',
          type: 'urn:grimoire:problem:playtest-action-rejected',
          reason: 'illegal_action_id',
        })
        const { stop } = await captureCommands(page, () => ({ status: 422, body, contentType: 'application/problem+json' }))
        await pressAction(page, 'Keep hand')
        await expect(tableNotice(page)).toHaveText('That action is no longer available. Review the table and choose again.')
        await expectRow(page, scheme)
        await stop()
      })

      await test.step('state conflict', async () => {
        const current = (await sendDeckRequest(page, 'GET', `/app-api/playtests/sessions/${started.sessionId}`, null)).body
        const body = await playtestProblem(page, {
          status: 409,
          title: 'The playtest moved on. Review the table and try again.',
          type: 'urn:grimoire:problem:playtest-state-conflict',
          current,
        })
        const { stop } = await captureCommands(page, () => ({ status: 409, body, contentType: 'application/problem+json' }))
        await pressAction(page, 'Keep hand')
        await expect(tableNotice(page)).toHaveText('The playtest moved on before your action arrived. Review the table and try again.')
        await expectRow(page, scheme)
        await stop()
      })

      await test.step('ended', async () => {
        expect(await deleteSession(page, started.sessionId)).toBe(204)
        expect((await pressAction(page, 'Keep hand')).status).toBe(404)
        await expect(setupNotice(page)).toHaveText('This playtest has ended. Check readiness and start again.')
        await expect(appAnnouncer(page)).toHaveText('This playtest has ended. Check readiness and start again.')
        await expectRow(page, scheme)
      })

      await test.step('stale', async () => {
        await checkReadiness(page)
        started = await startPlaytest(page)
        const changed = await sendDeckRequest(page, 'PUT', `/app-api/decks/${table.opponents[1] ?? ''}/entries`, {
          section: 'mainboard',
          oracleCardId: '6ad8011d-3471-4369-9d68-b264cc027487',
          catalogPrintId: null,
          quantity: 1,
        })
        expect(changed.status).toBe(200)
        expect((await pressAction(page, 'Keep hand')).status).toBe(409)
        await expect(setupNotice(page)).toHaveText('A selected deck changed, so this playtest ended. Check readiness and start again.')
        await expectRow(page, scheme)
      })
    })
  })
}
