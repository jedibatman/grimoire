import { randomUUID } from 'node:crypto'

import { appAnnouncer } from './support/collection'
import { sendDeckRequest } from './support/decks'
import { expect, expectStorageAllowlist, tabTo, test, withLock } from './support/fixtures'
import {
  actionLog,
  captureCommands,
  checkReadiness,
  choiceActions,
  command,
  commandBody,
  createBlockedDeck,
  createModernDeck,
  createReadyTable,
  deleteSession,
  driveToLandPlay,
  endStoredSessions,
  importDeck,
  inSecondPage,
  expectFreshCommandIds,
  expectHandleOnlyInSessionStorage,
  expectNoHandleInUrl,
  expectStopAnnouncement,
  legalAction,
  legalActions,
  opponentNames,
  opponentPicker,
  openPlaytest,
  playtestAt,
  pressAction,
  publishedInputs,
  readinessRegion,
  readyImport,
  readSession,
  rewrite,
  rewriteSessionRead,
  selectOpponents,
  setupNotice,
  setupRegion,
  signInPlaytestUser,
  signInPlaytestUserAgain,
  solRingCardId,
  startPlaytest,
  startReadyTable,
  storedHandle,
  tableNotice,
  tableRegion,
  type LiveSession,
} from './support/playtest'
import { restartServer } from './support/stack'

// Playtest journeys (design Decision 18). Each test signs in a fresh user on the `playtest`
// server and imports its own decks; the restart-loss journey alone runs on `playtest-restart`,
// the one server a test may restart. The playtest cases of the earlier app's
// `deck_live_test.exs` are named in a comment above the test that carries them ("Earlier: ...");
// the choice-control cases are reached by rewriting a real session read (see
// `support/playtest.ts`), since the engine deals from a random seed. Two earlier cases are
// carried by Vitest alone, in `src/features/playtest/PlaytestView.test.ts`: "surfaces
// unsupported playtester cards as grouped selected-deck blockers" (no catalog card is known to
// stay unsupported) and "does not persist playtest sessions across deck page remounts" (not kept:
// the Behavior Changes row "Browser reload" resumes a session on reload).

test.describe.configure({ mode: 'parallel' })

const endedMessage = 'This playtest has ended. Check readiness and start again.'
const staleMessage = 'A selected deck changed, so this playtest ended. Check readiness and start again.'

test.afterEach(async ({ context }) => {
  await endStoredSessions(context)
})

test.describe('playtest setup', () => {
  test('the deck workspace links a Commander deck to its playtester', async ({ page }) => {
    await signInPlaytestUser(page, 'link')
    const { human } = await createReadyTable(page)
    await page.goto(playtestAt(`/decks/${human}`))
    await page.getByRole('link', { name: 'Playtest', exact: true }).click()
    await expect(page).toHaveURL(new RegExp(`/decks/${human}/playtest$`, 'u'))
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Playtest')
    await expect(setupRegion(page)).toBeVisible()
  })

  // Earlier: renders non-Commander decks as outside the current playtester target
  test('a non-Commander deck shows the Commander-only notice and no picker', async ({ page }) => {
    await signInPlaytestUser(page, 'modern')
    const modern = await createModernDeck(page)
    await openPlaytest(page, modern)
    await expect(page.getByTestId('playtest-commander-only')).toContainText('The playtester supports Commander decks only.')
    await expect(opponentPicker(page)).toHaveCount(0)
    await expect(page.getByRole('button', { name: 'Start Playtest' })).toHaveCount(0)
  })

  // Earlier: renders playtester opponent selection and grouped readiness blockers
  test('opponent selection caps at three, and readiness groups blockers by seat', async ({ page }) => {
    await signInPlaytestUser(page, 'blockers')
    const table = await createReadyTable(page)
    await createBlockedDeck(page)
    await openPlaytest(page, table.human)

    const start = page.getByRole('button', { name: 'Start Playtest' })
    await expect(start).toBeDisabled()
    await selectOpponents(page, ['Opponent A', 'Opponent B', 'Empty Pile'])
    await expect(opponentPicker(page)).toContainText('3 / 3 opponents selected.')
    await expect(opponentPicker(page).getByRole('checkbox', { name: 'Opponent C' })).toBeDisabled()
    await expect(page.getByRole('list', { name: 'Selected seats' }).getByRole('listitem')).toHaveText([
      'Seat 2 (p2): Opponent A',
      'Seat 3 (p3): Opponent B',
      'Seat 4 (p4): Empty Pile',
    ])

    await checkReadiness(page, 'blocked')
    const seat = readinessRegion(page).getByRole('region', { name: 'Seat 4 (p4): Empty Pile' })
    await expect(seat.getByRole('listitem').first()).toBeVisible()
    await expect(readinessRegion(page).getByRole('region', { name: /Seat 2/u })).toHaveCount(0)
    await expect(start).toBeDisabled()

    // A changed selection needs a new check before it can start.
    await opponentPicker(page).getByRole('checkbox', { name: 'Empty Pile' }).uncheck()
    await opponentPicker(page).getByRole('checkbox', { name: 'Opponent C' }).check()
    await expect(start).toBeDisabled()
    await checkReadiness(page)
    await expect(start).toBeEnabled()
  })
})

test.describe('playtest table', () => {
  // Earlier: starts a playtest when the selected table is ready
  // Earlier: keeps opponent hidden-zone card names out of the playtester HTML
  test('select, check readiness, start, keep, play a land, and pass to the next human choice', async ({ page }) => {
    test.slow()
    await signInPlaytestUser(page, 'ready')
    const table = await createReadyTable(page)
    const started = await startReadyTable(page, table)

    await expect(appAnnouncer(page)).toHaveText('Playtest started. You are seat p1.')
    expect(await storedHandle(page)).toEqual({ deckId: table.human, sessionId: started.sessionId })
    expectNoHandleInUrl(page, started.sessionId)
    await expectHandleOnlyInSessionStorage(page, started.sessionId)
    await expectStorageAllowlist(page)

    // Opponents' hands are counts only, in the read model and on the page.
    const players = started['players'] as { playerId: string; hand: unknown; handCount: number }[]
    for (const player of players.filter((candidate) => candidate.playerId !== 'p1')) {
      expect(player.hand, `${player.playerId} hand`).toBeNull()
    }
    const opponents = page.getByTestId('playtest-opponents')
    await expect(opponents).toContainText('hidden')
    await expect(opponents).not.toContainText('Island')

    const kept = await driveToLandPlay(page)
    await expect(actionLog(page)).toContainText('Seat 1 (p1): Keep hand')
    await expectStopAnnouncement(appAnnouncer(page), kept)

    const played = await pressAction(page, 'Play Island')
    expect(played.status).toBe(200)
    await expect(page.getByTestId('playtest-human').getByRole('region', { name: 'Battlefield' })).toContainText('Island')
    await expect(page.getByRole('heading', { level: 3, name: 'Your Actions' })).toBeFocused()

    const passed = await pressAction(page, 'Pass priority')
    expect(passed.status).toBe(200)
    expect(['human_choice', 'budget_exhausted', 'game_over']).toContain(passed.body.stopReason)
    await expectStopAnnouncement(appAnnouncer(page), passed)
    await expect(page.getByRole('button', { name: 'Continue' })).toHaveCount(passed.body.stopReason === 'budget_exhausted' ? 1 : 0)
    expectNoHandleInUrl(page, started.sessionId)
  })

  // Earlier: renders and submits optional shock-land pay-life choices from the browser
  // Earlier: renders and submits required target-permanent choices from the browser
  // Earlier: renders X value cast choices in the playtester panel
  // Earlier: renders and submits required target-player choices from the browser
  // Earlier: renders and submits optional scry choices from the browser
  test('each choice kind is offered with a native control and sent as published', async ({ page }) => {
    test.slow()
    await signInPlaytestUser(page, 'choices')
    const table = await createReadyTable(page)
    const started = await startReadyTable(page, table)

    // The engine deals at random, so the choices come from the real read with its actions replaced.
    let choiceTable: LiveSession | null = null
    await rewriteSessionRead(page, (session) => {
      choiceTable = rewrite(session, { legalActions: choiceActions(session) })
      return choiceTable
    })
    await page.reload()
    await expect(tableRegion(page)).toBeVisible()
    const { sent } = await captureCommands(page, () => ({ status: 200, body: commandBody(choiceTable ?? started) }))
    const actions = legalActions(page)

    await test.step('pay life: native radios', async () => {
      const group = actions.getByRole('group', { name: 'Pay life for Play Hallowed Fountain (optional)' })
      await group.getByRole('radio', { name: 'Pay 2 life', exact: true }).check()
      await actions.getByRole('button', { name: 'Play Hallowed Fountain' }).click()
      await expect.poll(() => sent.length).toBe(1)
      expect(sent[0]?.body).toMatchObject({ actionId: 'play_land:p1:hand:3', expectedStateHash: started.stateHash, choices: { payLife: true } })
    })

    await test.step('target permanent: a select, required', async () => {
      const button = actions.getByRole('button', { name: 'Activate Voltaic Key' })
      const select = actions.getByRole('combobox', { name: 'Target permanent for Activate Voltaic Key' })
      await button.click()
      await expect(actions.getByText('Choose a target permanent.')).toBeVisible()
      await expect(select).toBeFocused()
      const value = await select.locator('option').nth(1).getAttribute('value')
      await select.selectOption(value ?? '')
      await button.click()
      await expect.poll(() => sent.length).toBe(2)
      expect(sent[1]?.body).toMatchObject({ actionId: 'activate:p1:battlefield:4:0', choices: { targetObjectId: value } })
    })

    await test.step('value of X: a number input limited to the published values', async () => {
      const field = actions.getByRole('spinbutton', { name: 'Value of X for Cast Stroke of Genius' })
      await expect(field).toHaveAttribute('min', '0')
      await expect(field).toHaveAttribute('max', '2')
      await expect(actions.getByText('Published values: 0, 1, or 2.')).toBeVisible()
      await field.fill('3')
      await actions.getByRole('button', { name: 'Cast Stroke of Genius' }).click()
      await expect(actions.getByText('X must be one of the published values: 0, 1, or 2.')).toBeVisible()
      await expect(field).toBeFocused()
      expect(sent).toHaveLength(2)
      await field.fill('2')
      await actions.getByRole('button', { name: 'Cast Stroke of Genius' }).click()
      await expect.poll(() => sent.length).toBe(3)
      expect(sent[2]?.body).toMatchObject({ actionId: 'cast:p1:hand:6', choices: { xValue: 2 } })
    })

    await test.step('target player: native radios, required', async () => {
      const group = actions.getByRole('group', { name: 'Target player for Cast Lightning Bolt' })
      await group.getByRole('radio', { name: 'Seat 3 (p3)' }).check()
      await actions.getByRole('button', { name: 'Cast Lightning Bolt' }).click()
      await expect.poll(() => sent.length).toBe(4)
      expect(sent[3]?.body).toMatchObject({ actionId: 'cast:p1:hand:2', choices: { targetPlayerId: 'p3' } })
    })

    await test.step('scry on a pass: native radios, optional', async () => {
      const group = actions.getByRole('group', { name: 'Scry for Pass priority (optional)' })
      await group.getByRole('radio', { name: 'Put on bottom' }).check()
      await actions.getByRole('button', { name: 'Pass priority' }).click()
      await expect.poll(() => sent.length).toBe(5)
      expect(sent[4]?.body).toMatchObject({ actionId: 'pass_priority', choices: { scryBottom: true } })
    })

    await test.step('mana color: native radios, required', async () => {
      const button = actions.getByRole('button', { name: 'Tap Command Tower for mana' })
      const group = actions.getByRole('group', { name: 'Mana color for Tap Command Tower for mana' })
      await expect(group.getByRole('radio')).toHaveCount(2)
      await button.click()
      await expect(actions.getByText('Choose a mana color.')).toBeVisible()
      await expect(group.getByRole('radio', { name: 'Blue' })).toBeFocused()
      expect(sent).toHaveLength(5)
      await group.getByRole('radio', { name: 'Green' }).check()
      await button.click()
      await expect.poll(() => sent.length).toBe(6)
      expect(sent[5]?.body).toMatchObject({ actionId: 'activate_mana:p1:battlefield:0:0', choices: { manaColor: 'green' } })
    })

    await test.step('land to reveal: native radios, optional, first not revealing', async () => {
      const group = actions.getByRole('group', { name: 'Card to reveal for Play Vineglimmer Snarl (optional)' })
      await expect(group.getByRole('radio', { name: "Don't reveal" })).toBeChecked()
      await group.getByRole('radio', { name: 'Island' }).check()
      await actions.getByRole('button', { name: 'Play Vineglimmer Snarl' }).click()
      await expect.poll(() => sent.length).toBe(7)
      expect(sent[6]?.body).toMatchObject({ actionId: 'play_land:p1:hand:5', choices: { revealCardId: 'p1:hand:4' } })
    })

    await test.step('library search: native radios, optional, one per distinct card, first finding nothing', async () => {
      const group = actions.getByRole('group', { name: 'Card to find for Activate Terramorphic Expanse (optional)' })
      await expect(group.getByRole('radio')).toHaveCount(3)
      await expect(group.getByRole('radio', { name: 'Find nothing' })).toBeChecked()
      await group.getByRole('radio', { name: 'Forest' }).check()
      await actions.getByRole('button', { name: 'Activate Terramorphic Expanse' }).click()
      await expect.poll(() => sent.length).toBe(8)
      expect(sent[7]?.body).toMatchObject({ actionId: 'activate:p1:battlefield:5:0', choices: { libraryCardId: 'p1:library:3' } })
    })

    await test.step('attackers: one radio group per creature, each first not attacking', async () => {
      const declaration = actions.getByRole('group', { name: 'Attackers for Declare attackers (optional)' })
      const envoy = declaration.getByRole('group', { name: 'Simic Envoy' })
      const grazer = declaration.getByRole('group', { name: 'Thornback Grazer' })
      await expect(envoy.getByRole('radio', { name: "Don't attack" })).toBeChecked()
      await expect(grazer.getByRole('radio', { name: "Don't attack" })).toBeChecked()
      await envoy.getByRole('radio', { name: 'Seat 2 (p2)' }).check()
      await envoy.getByRole('radio', { name: 'Seat 4 (p4)' }).check()
      await expect(envoy.getByRole('radio', { name: 'Seat 2 (p2)' })).not.toBeChecked()
      await grazer.getByRole('radio', { name: 'Seat 3 (p3)' }).check()
      await actions.getByRole('button', { name: 'Declare attackers' }).click()
      await expect.poll(() => sent.length).toBe(9)
      expect(sent[8]?.body).toMatchObject({
        actionId: 'declare_attackers',
        choices: {
          attackers: [
            { attacker_id: 'p1:battlefield:7', defending_player_id: 'p4' },
            { attacker_id: 'p1:battlefield:8', defending_player_id: 'p3' },
          ],
        },
      })
    })

    await test.step('blockers: one radio group per creature, each first not blocking', async () => {
      const declaration = actions.getByRole('group', { name: 'Blockers for Declare blockers (optional)' })
      const grazer = declaration.getByRole('group', { name: 'Thornback Grazer' })
      await expect(grazer.getByRole('radio', { name: "Don't block" })).toBeChecked()
      await grazer.getByRole('radio', { name: 'p2:battlefield:0' }).check()
      await actions.getByRole('button', { name: 'Declare blockers' }).click()
      await expect.poll(() => sent.length).toBe(10)
      expect(sent[9]?.body).toMatchObject({
        actionId: 'declare_blockers',
        choices: { blockers: [{ blocker_id: 'p1:battlefield:8', attacker_id: 'p2:battlefield:0' }] },
      })
    })

    await test.step('cards to the bottom: native checkboxes, exactly the owed count', async () => {
      const group = actions.getByRole('group', { name: 'Cards to put on the bottom for Put cards from your hand on the bottom' })
      const bottom = actions.getByRole('button', { name: 'Put cards from your hand on the bottom' })
      await group.getByRole('checkbox', { name: 'Forest' }).check()
      await bottom.click()
      await expect(actions.getByText('Choose exactly 2 cards.')).toBeVisible()
      expect(sent).toHaveLength(10)
      await group.getByRole('checkbox', { name: 'Island' }).check()
      await bottom.click()
      await expect.poll(() => sent.length).toBe(11)
      expect(sent[10]?.body).toMatchObject({ actionId: 'bottom_hand', choices: { objectIds: ['p1:hand:0', 'p1:hand:1'] } })
    })

    expectFreshCommandIds(sent)
    for (const entry of sent) {
      expect(Object.keys(entry.body).sort()).toEqual(['actionId', 'choices', 'commandId', 'expectedStateHash'])
    }
  })

  // Earlier: rejects forged playtest actions that need browser input
  // Earlier: renders engine-bound target choices and ignores forged browser target params
  test('forged commands are rejected and change nothing, and the owed card goes to the bottom', async ({ page }) => {
    test.slow()
    await signInPlaytestUser(page, 'forged')
    const table = await createReadyTable(page)
    const started = await startReadyTable(page, table)

    // An unexpected choice on an action that takes none is rejected by reason.
    const forgedKeep = await sendDeckRequest(page, 'POST', `/app-api/playtests/sessions/${started.sessionId}/actions`, {
      commandId: randomUUID(),
      expectedStateHash: started.stateHash,
      actionId: 'keep_hand',
      choices: { targetPlayerId: 'p2' },
    })
    expect(forgedKeep.status).toBe(422)
    expect(forgedKeep.body).toMatchObject({ type: 'urn:grimoire:problem:playtest-action-rejected', reason: 'unexpected_action_args' })

    // Two mulligans owe a card to the bottom.
    expect((await pressAction(page, 'Take a mulligan')).status).toBe(200)
    expect((await pressAction(page, 'Take a mulligan')).status).toBe(200)
    if (await legalActions(page).getByRole('button', { name: 'Keep hand', exact: true }).count() > 0) {
      expect((await pressAction(page, 'Keep hand')).status).toBe(200)
    }
    const cards = legalActions(page).getByRole('group', { name: 'Cards to put on the bottom for Put cards from your hand on the bottom' })
    await expect(cards.getByRole('checkbox').first()).toBeVisible()

    // Forged lists of the wrong length are rejected by reason and change nothing.
    const before = await readSession(page, started.sessionId)
    const hash = (before.body as LiveSession).stateHash
    const players = (before.body as LiveSession)['players'] as { hand: { id: string }[] | null }[]
    const hand = players[0]?.hand ?? []
    expect(hand.length).toBeGreaterThan(2)
    for (const choices of [undefined, { objectIds: [] }, { objectIds: hand.map((card) => card.id) }]) {
      const forgedBottom = await sendDeckRequest(page, 'POST', `/app-api/playtests/sessions/${started.sessionId}/actions`, {
        commandId: randomUUID(),
        expectedStateHash: hash,
        actionId: 'bottom_hand',
        ...(choices === undefined ? {} : { choices }),
      })
      expect(forgedBottom.status).toBe(422)
      expect(forgedBottom.body).toMatchObject({ type: 'urn:grimoire:problem:playtest-action-rejected', reason: 'invalid_bottom_count' })
    }

    const after = await readSession(page, started.sessionId)
    expect((after.body as LiveSession).stateHash).toBe(hash)
    await page.reload()
    await expect(actionLog(page)).not.toContainText('Bottom hand')

    // The browser sends exactly the owed card.
    await cards.getByRole('checkbox').first().check()
    expect((await pressAction(page, 'Put cards from your hand on the bottom')).status).toBe(200)
    await expect(actionLog(page)).toContainText('Bottom hand')
  })

  // Earlier: clears stale playtest sessions after selected opponent deck changes
  test('an opponent edited in a second page makes the next action stale', async ({ page, context }) => {
    test.slow()
    await signInPlaytestUser(page, 'stale')
    const table = await createReadyTable(page)
    await startReadyTable(page, table)

    await inSecondPage(context, async (other) => {
      const changed = await sendDeckRequest(other, 'PUT', `/app-api/decks/${table.opponents[0] ?? ''}/entries`, {
        section: 'mainboard',
        oracleCardId: solRingCardId,
        catalogPrintId: null,
        quantity: 1,
      })
      expect(changed.status).toBe(200)
    })

    const answer = await pressAction(page, 'Keep hand')
    expect(answer.status).toBe(409)
    expect(answer.body.type).toBe('urn:grimoire:problem:playtest-stale')
    await expect(setupNotice(page)).toHaveText(staleMessage)
    await expect(appAnnouncer(page)).toHaveText(staleMessage)
    await expect(page.getByRole('heading', { level: 2, name: 'Set Up The Table' })).toBeFocused()
    for (const name of opponentNames) {
      await expect(opponentPicker(page).getByRole('checkbox', { name })).toBeChecked()
    }
    await expect(readinessRegion(page)).toHaveCount(0)
    expect(await storedHandle(page)).toBeNull()
  })

  // Earlier: clears active playtest sessions after deck mutations
  // Earlier: clears active playtest sessions after commander mutations
  test('the human deck edited, or its commander removed, in a second page makes the next action stale', async ({ page, context }) => {
    test.slow()
    await signInPlaytestUser(page, 'stale-human')
    const table = await createReadyTable(page)
    const second = await importDeck(page, 'Bear Table Two', 'commander', readyImport)

    const expectStale = async () => {
      const answer = await pressAction(page, 'Keep hand')
      expect(answer.status).toBe(409)
      expect(answer.body.type).toBe('urn:grimoire:problem:playtest-stale')
      await expect(setupNotice(page)).toHaveText(staleMessage)
      expect(await storedHandle(page)).toBeNull()
    }

    await test.step('a deck entry', async () => {
      await startReadyTable(page, table)
      await inSecondPage(context, async (other) => {
        const changed = await sendDeckRequest(other, 'PUT', `/app-api/decks/${table.human}/entries`, {
          section: 'mainboard',
          oracleCardId: solRingCardId,
          catalogPrintId: null,
          quantity: 1,
        })
        expect(changed.status).toBe(200)
      })
      await expectStale()
    })

    await test.step('its commander', async () => {
      await startReadyTable(page, { human: second, opponents: table.opponents })
      await inSecondPage(context, async (other) => {
        const workspace = await sendDeckRequest(other, 'GET', `/app-api/decks/${second}`, null)
        const commanderId = (workspace.body as { commanders: { id: string }[] }).commanders[0]?.id ?? ''
        const removed = await sendDeckRequest(other, 'DELETE', `/app-api/decks/${second}/commanders/${commanderId}`, null)
        expect([200, 204]).toContain(removed.status)
      })
      await expectStale()
    })
  })

  test('a reload resumes the same state, and a reload after DELETE returns to setup ended', async ({ page }) => {
    test.slow()
    await signInPlaytestUser(page, 'reload')
    const table = await createReadyTable(page)
    const started = await startReadyTable(page, table)
    const kept = await pressAction(page, 'Keep hand')
    expect(kept.status).toBe(200)

    const [resumed] = await Promise.all([
      page.waitForResponse((response) => new URL(response.url()).pathname === `/app-api/playtests/sessions/${started.sessionId}`),
      page.reload(),
    ])
    expect(resumed.status()).toBe(200)
    expect(((await resumed.json()) as LiveSession).stateHash).toBe(kept.body.session?.stateHash)
    await expect(tableRegion(page)).toBeVisible()
    expect(await storedHandle(page)).toEqual({ deckId: table.human, sessionId: started.sessionId })
    expectNoHandleInUrl(page, started.sessionId)

    expect(await deleteSession(page, started.sessionId)).toBe(204)
    await page.reload()
    await expect(setupNotice(page)).toHaveText(endedMessage)
    await expect(appAnnouncer(page)).toHaveText(endedMessage)
    await expect(tableRegion(page)).toHaveCount(0)
    expect(await storedHandle(page)).toBeNull()
  })

  test('a second tab of the same deck starts at setup', async ({ page, context }) => {
    await signInPlaytestUser(page, 'second-tab')
    const table = await createReadyTable(page)
    const started = await startReadyTable(page, table)

    const second = await context.newPage()
    try {
      await openPlaytest(second, table.human)
      await expect(setupRegion(second)).toBeVisible()
      await expect(tableRegion(second)).toHaveCount(0)
      expect(await storedHandle(second)).toBeNull()
    } finally {
      await second.close()
    }
    expect(await storedHandle(page)).toEqual({ deckId: table.human, sessionId: started.sessionId })
    await expect(tableRegion(page)).toBeVisible()
  })

  test('leaving the route sends DELETE and removes the handle', async ({ page }) => {
    await signInPlaytestUser(page, 'leave')
    const table = await createReadyTable(page)
    const started = await startReadyTable(page, table)

    const [ended] = await Promise.all([
      page.waitForResponse(
        (response) =>
          response.request().method() === 'DELETE' &&
          new URL(response.url()).pathname === `/app-api/playtests/sessions/${started.sessionId}`,
      ),
      page.getByRole('link', { name: 'Back to deck' }).click(),
    ])
    expect(ended.status()).toBe(204)
    await expect(page).toHaveURL(new RegExp(`/decks/${table.human}$`, 'u'))
    expect(await storedHandle(page)).toBeNull()
    expect((await readSession(page, started.sessionId)).status).toBe(404)
  })

  test('signing out ends the session first and removes the handle', async ({ page }) => {
    const email = await signInPlaytestUser(page, 'sign-out')
    const table = await createReadyTable(page)
    const started = await startReadyTable(page, table)
    expect(await storedHandle(page)).not.toBeNull()
    const order: string[] = []
    page.on('request', (request) => {
      const path = new URL(request.url()).pathname
      if (request.method() === 'DELETE' && (path === '/app-api/account/session' || path.startsWith('/app-api/playtests/sessions/'))) {
        order.push(path)
      }
    })

    const [ended] = await Promise.all([
      page.waitForResponse(
        (response) =>
          response.request().method() === 'DELETE' &&
          new URL(response.url()).pathname === `/app-api/playtests/sessions/${started.sessionId}`,
      ),
      page.getByRole('button', { name: 'Sign Out' }).click(),
    ])
    expect(ended.status()).toBe(204)
    await expect(page.getByRole('button', { name: 'Sign Out' })).toHaveCount(0)
    expect(order).toEqual([`/app-api/playtests/sessions/${started.sessionId}`, '/app-api/account/session'])
    expect(await storedHandle(page)).toBeNull()

    // Signed in again, the owner finds the session gone rather than idling toward its expiry.
    await signInPlaytestUserAgain(page, email, 2)
    expect((await readSession(page, started.sessionId)).status).toBe(404)
  })

  test('a server restart loses the session, and the next action returns to setup ended', async ({ page }) => {
    test.slow()
    // Both viewport projects run this journey against the one restartable server, and it is the
    // only traffic there; the lock covers every request, so one project's restart never meets the
    // other's sign-in, imports, or session.
    await withLock('playtest-restart', async () => {
      await signInPlaytestUser(page, 'restart', 'playtest-restart')
      const table = await createReadyTable(page)
      await startReadyTable(page, table, 'playtest-restart')

      await restartServer('playtest-restart')

      const answer = await command(page, () => legalActions(page).getByRole('button', { disabled: false }).first().click())
      expect(answer.status).toBe(404)
      await expect(setupNotice(page)).toHaveText(endedMessage)
      await expect(appAnnouncer(page)).toHaveText(endedMessage)
      expect(await storedHandle(page)).toBeNull()
      for (const name of opponentNames) {
        await expect(opponentPicker(page).getByRole('checkbox', { name })).toBeChecked()
      }
    })
  })

  test('keyboard only: from the picker to a targeted action, with focus and polite announcements', async ({ page }) => {
    test.slow()
    await signInPlaytestUser(page, 'keyboard')
    const table = await createReadyTable(page)
    await openPlaytest(page, table.human)
    await expect(appAnnouncer(page)).toHaveAttribute('aria-live', 'polite')

    for (const name of opponentNames) {
      await tabTo(page, opponentPicker(page).getByRole('checkbox', { name }), 40)
      await page.keyboard.press('Space')
      await expect(opponentPicker(page).getByRole('checkbox', { name })).toBeChecked()
    }
    await tabTo(page, page.getByRole('button', { name: 'Check Readiness' }))
    await page.keyboard.press('Enter')
    await expect(readinessRegion(page)).toContainText('All selected decks are ready.')
    await tabTo(page, page.getByRole('button', { name: 'Start Playtest' }))
    const started = await startPlaytest(page, () => page.keyboard.press('Enter'))
    await expect(page.getByRole('heading', { level: 2, name: 'Table' })).toBeFocused()
    await expect(appAnnouncer(page)).toHaveText('Playtest started. You are seat p1.')

    // The keep is sent to the server; its answer gains a targeted action the engine would offer
    // later, and that action's answer is fulfilled here.
    let keepSent = false
    const sent: Record<string, unknown>[] = []
    await page.route(
      (url) => url.pathname === `/app-api/playtests/sessions/${started.sessionId}/actions`,
      async (route) => {
        sent.push(route.request().postDataJSON() as Record<string, unknown>)
        if (!keepSent) {
          keepSent = true
          const real = await route.fetch()
          const answer = (await real.json()) as { session: LiveSession }
          const targeted = rewrite(answer.session, {
            legalActions: [legalAction('cast:p1:hand:2', 'cast_spell', 'Lightning Bolt', [publishedInputs.targetPlayer]), ...answer.session.legalActions],
          })
          await route.fulfill({ response: real, json: { ...answer, session: targeted } })
          return
        }
        await route.fulfill({ status: 200, contentType: 'application/json', body: commandBody(started) })
      },
    )

    const keep = legalActions(page).getByRole('button', { name: 'Keep hand' })
    await tabTo(page, keep, 40)
    const kept = await command(page, () => page.keyboard.press('Enter'))
    expect(kept.status).toBe(200)
    await expect(page.getByRole('heading', { level: 3, name: 'Your Actions' })).toBeFocused()
    await expectStopAnnouncement(appAnnouncer(page), kept)

    const group = legalActions(page).getByRole('group', { name: 'Target player for Cast Lightning Bolt' })
    await tabTo(page, group.getByRole('radio', { name: 'Seat 2 (p2)' }), 40)
    await page.keyboard.press('Space')
    await page.keyboard.press('ArrowDown')
    await expect(group.getByRole('radio', { name: 'Seat 3 (p3)' })).toBeChecked()
    await tabTo(page, legalActions(page).getByRole('button', { name: 'Cast Lightning Bolt' }))
    const cast = await command(page, () => page.keyboard.press('Enter'))
    expect(cast.status).toBe(200)
    expect(sent.at(-1)).toMatchObject({ actionId: 'cast:p1:hand:2', choices: { targetPlayerId: 'p3' } })
    await expect(appAnnouncer(page)).toHaveText('Your action was applied. Your choice is next.')
    await expect(page.getByRole('heading', { level: 3, name: 'Your Actions' })).toBeFocused()
    await expect(tableNotice(page)).toHaveText('Your action was applied. Your choice is next.')
  })
})
