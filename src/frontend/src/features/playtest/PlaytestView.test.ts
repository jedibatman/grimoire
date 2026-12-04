import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest'

import './testing/matchers'

import { loadRouteViews } from '@/app/routeViews'
import { announcement } from '@/shared/announcer'
import { reportPrincipalChanged, resetSession, signOut } from '@/shared/session'

import {
  commandUnconfirmedMessage,
  endedMessage,
  readinessFailedMessage,
  staleMessage,
  startedMessage,
} from './presentation'
import {
  action,
  blockedReport,
  choiceSession,
  combatSession,
  deckId,
  inputs,
  mainPhase,
  manaSession,
  opponentIds,
  otherDeckId,
  otherSessionId,
  resolutionSession,
  session,
  sessionId,
  setup,
  spareOpponentId,
} from './testing/fixtures'
import {
  calls,
  currentUrl,
  destroyHistories,
  playtestPath,
  playtestProblem,
  renderPlaytestRoute,
  resetStore,
  server,
  storeHandle,
  storedHandle,
  store,
} from './testing/harness'

// The earlier app's page-level playtest tests are carried here, by name ("Earlier: ..."), where
// they are about the page; the e2e journeys in e2e/playtest-*.e2e.ts carry the rest against the
// real rules engine. Choice kinds are driven from fixtures with the inputs the engine publishes,
// because the server's seed is random and no request chooses it (design Decision 8, OD-2).

const sessionPath = `/app-api/playtests/sessions/${sessionId}`
const actionsPath = `${sessionPath}/actions`
const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/u

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['playtest'])
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
beforeEach(() => {
  resetStore()
})
afterEach(() => {
  cleanup()
  destroyHistories()
  server.resetHandlers()
})
afterAll(() => server.close())

function opponentBox(name: string): HTMLInputElement {
  return screen.getByRole('checkbox', { name }) as HTMLInputElement
}

async function openSetup() {
  const rendered = await renderPlaytestRoute()
  await screen.findByRole('heading', { level: 2, name: 'Set Up The Table' })
  return rendered
}

async function selectTable(names = ['Opponent A', 'Opponent B', 'Opponent C']): Promise<void> {
  for (const name of names) {
    await fireEvent.click(opponentBox(name))
  }
}

async function checkReadiness(): Promise<void> {
  await fireEvent.click(screen.getByRole('button', { name: 'Check Readiness' }))
  await screen.findByRole('heading', { level: 3, name: 'Readiness' })
}

/** Setup, a ready table, and Start: the table on screen with its handle stored. */
async function startTable() {
  const rendered = await openSetup()
  await selectTable()
  await checkReadiness()
  await fireEvent.click(screen.getByRole('button', { name: 'Start Playtest' }))
  await screen.findByRole('heading', { level: 2, name: 'Table' })
  return rendered
}

/** A table resumed from a stored handle, showing `live`. */
async function resumeTable(live = session()) {
  store.sessions.set(live.sessionId, live)
  storeHandle({ deckId, sessionId: live.sessionId })
  const rendered = await renderPlaytestRoute()
  await screen.findByRole('heading', { level: 2, name: 'Table' })
  return rendered
}

function actionsRegion(): HTMLElement {
  return screen.getByRole('region', { name: 'Your Actions' })
}

function answerAction(answer: () => Response | Promise<Response>): void {
  server.use(http.post('/app-api/playtests/sessions/:sessionId/actions', answer))
}

describe('playtest setup', () => {
  // Earlier: renders non-Commander decks as outside the current playtester target
  it('states that only Commander decks are supported and offers no picker or table', async () => {
    store.setup = setup({ deck: { ...setup().deck, format: 'modern' }, supported: false })
    await renderPlaytestRoute()

    expect(await screen.findByTestId('playtest-commander-only')).toHaveTextContent('The playtester supports Commander decks only.')
    expect(screen.queryByRole('group', { name: 'Opponents' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Start Playtest' })).toBeNull()
    expect(screen.queryByRole('region', { name: 'Table' })).toBeNull()
  })

  // Earlier: renders playtester opponent selection and grouped readiness blockers
  it('picks at most three opponents in seat order and groups table and deck blockers', async () => {
    store.readiness = blockedReport()
    await openSetup()

    expect(screen.getByText(/0 \/ 3 opponents selected/u)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Check Readiness' })).toBeDisabled()
    await selectTable(['Opponent C', 'Opponent A', 'Opponent B'])
    expect(screen.getByText(/3 \/ 3 opponents selected/u)).toBeInTheDocument()
    expect(opponentBox('Opponent D')).toBeDisabled()
    const seats = within(screen.getByRole('list', { name: 'Selected seats' })).getAllByRole('listitem')
    expect(seats.map((seat) => seat.textContent?.trim())).toEqual([
      'Seat 2 (p2): Opponent C',
      'Seat 3 (p3): Opponent A',
      'Seat 4 (p4): Opponent B',
    ])

    await checkReadiness()
    expect(calls('POST', `/app-api/playtests/decks/${deckId}/readiness`).at(-1)?.body).toEqual({
      opponentDeckIds: [opponentIds[2], opponentIds[0], opponentIds[1]],
    })
    const panel = screen.getByTestId('playtest-readiness')
    expect(panel).toHaveTextContent('The selected table is blocked by 5 problems.')
    expect(within(screen.getByRole('region', { name: 'Table blockers' })).getByText('Ruleset missing')).toBeInTheDocument()
    expect(within(screen.getByRole('region', { name: 'Seat 1 (p1): Bear Tribe' })).getByText('Commander missing')).toBeInTheDocument()
    expect(within(screen.getByRole('region', { name: 'Seat 1 (p1): Bear Tribe' })).getByText('Deck size')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Start Playtest' })).toBeDisabled()
  })

  // Earlier: surfaces unsupported playtester cards as grouped selected-deck blockers
  it('groups unsupported cards under the deck that holds them, with the count', async () => {
    store.readiness = blockedReport()
    await openSetup()
    await selectTable()
    await checkReadiness()

    const deck = screen.getByRole('region', { name: 'Seat 3 (p3): Opponent B' })
    expect(within(deck).getByText('Unsupported cards (2)')).toBeInTheDocument()
    expect(screen.getByTestId('playtest-readiness')).toHaveTextContent('Unsupported cards2')
  })

  it('drops the readiness report when the selection changes, and asks again only on request', async () => {
    await openSetup()
    await selectTable()
    await checkReadiness()
    expect(screen.getByRole('button', { name: 'Start Playtest' })).toBeEnabled()

    await fireEvent.click(opponentBox('Opponent A'))
    expect(screen.queryByTestId('playtest-readiness')).toBeNull()
    expect(screen.getByRole('button', { name: 'Start Playtest' })).toBeDisabled()
    await fireEvent.click(opponentBox('Opponent D'))
    expect(calls('POST', `/app-api/playtests/decks/${deckId}/readiness`)).toHaveLength(1)
  })

  it('shows the validation message, and the catalog and decks unavailable messages, for a readiness check', async () => {
    let answer = () =>
      playtestProblem('validation', 400, { errors: { opponentDeckIds: ['Every selected deck must use the Commander format.'] } })
    server.use(http.post('/app-api/playtests/decks/:deckId/readiness', () => answer()))
    await openSetup()
    await selectTable()
    await fireEvent.click(screen.getByRole('button', { name: 'Check Readiness' }))
    expect(await screen.findByTestId('playtest-readiness-problem')).toHaveTextContent('Every selected deck must use the Commander format.')

    answer = () => playtestProblem('catalog-unavailable', 503, { catalogState: 'not_ready' })
    await fireEvent.click(screen.getByRole('button', { name: 'Check Readiness' }))
    await waitFor(() => expect(screen.getByTestId('playtest-readiness-problem')).toHaveTextContent('The card catalog is unavailable'))

    answer = () => playtestProblem('decks-unavailable', 503, { decksState: 'incompatible' })
    await fireEvent.click(screen.getByRole('button', { name: 'Check Readiness' }))
    await waitFor(() => expect(screen.getByTestId('playtest-readiness-problem')).toHaveTextContent('Decks are unavailable'))
  })

  it('shows deck-not-found for a missing deck and for a malformed identifier without a request', async () => {
    server.use(http.get('/app-api/playtests/decks/:deckId', () => playtestProblem('deck-not-found', 404)))
    await renderPlaytestRoute()
    expect(await screen.findByRole('heading', { level: 2, name: 'Deck Not Found' })).toBeInTheDocument()
    cleanup()
    destroyHistories()

    store.calls = []
    await renderPlaytestRoute('/decks/not-a-deck/playtest')
    expect(await screen.findByRole('heading', { level: 2, name: 'Deck Not Found' })).toBeInTheDocument()
    expect(calls('GET')).toEqual([])
  })

  it('shows playtest-unavailable and decks-unavailable setup answers as the page', async () => {
    let answer = () => playtestProblem('playtest-unavailable', 503, { playtestState: 'absent' })
    server.use(http.get('/app-api/playtests/decks/:deckId', () => answer()))
    await renderPlaytestRoute()
    expect(await screen.findByRole('heading', { level: 2, name: 'Playtesting Not Set Up' })).toBeInTheDocument()

    answer = () => playtestProblem('decks-unavailable', 503, { decksState: 'absent' })
    await fireEvent.click(screen.getByRole('button', { name: 'Check Again' }))
    expect(await screen.findByRole('heading', { level: 2, name: 'Decks Unavailable' })).toBeInTheDocument()
  })
})

describe('starting a playtest', () => {
  // Earlier: starts a playtest when the selected table is ready
  it('starts a ready table, stores only the handle, and renders the p1 view', async () => {
    await startTable()

    expect(calls('POST', `/app-api/playtests/decks/${deckId}/sessions`)[0]?.body).toEqual({ opponentDeckIds: [...opponentIds] })
    expect(storedHandle()).toEqual({ deckId, sessionId })
    expect(Object.keys(window.sessionStorage)).toEqual(['grimoire:playtest'])
    expect(currentUrl()).toBe(playtestPath)
    expect(announcement.value).toBe(startedMessage)
    expect(screen.getByRole('heading', { level: 2, name: 'Table' })).toHaveFocus()

    const human = screen.getByTestId('playtest-human')
    expect(within(human).getByRole('heading', { name: 'Hand (7)' })).toBeInTheDocument()
    expect(within(human).getAllByText('Island')).toHaveLength(2)
    expect(within(human).getByText('Grizzly Bears')).toBeInTheDocument()
    expect(screen.getByTestId('playtest-phase')).toHaveTextContent('Opening hands (mulligans)')
    expect(within(actionsRegion()).getByRole('button', { name: 'Keep hand' })).toBeInTheDocument()
    expect(within(actionsRegion()).getByRole('button', { name: 'Take a mulligan' })).toBeInTheDocument()
    expect(screen.getByTestId('playtest-log')).toHaveTextContent('No actions yet.')
  })

  // Earlier: keeps opponent hidden-zone card names out of the playtester HTML
  it('shows opponents only by public information', async () => {
    await startTable()
    const opponents = screen.getByTestId('playtest-opponents')
    expect(within(opponents).getByRole('heading', { name: 'Seat 2 (p2), Opponent A' })).toBeInTheDocument()
    expect(within(opponents).getAllByText(/Hand 7 hidden/u)).toHaveLength(3)
    expect(opponents).not.toHaveTextContent('Island')
  })

  it('shows the readiness a not-ready start answers', async () => {
    await openSetup()
    await selectTable()
    await checkReadiness()
    store.readiness = blockedReport()
    await fireEvent.click(screen.getByRole('button', { name: 'Start Playtest' }))

    expect(await screen.findByText('Ruleset missing')).toBeInTheDocument()
    expect(screen.getByTestId('playtest-setup-notice')).toHaveTextContent('The table is not ready.')
    expect(screen.getByRole('button', { name: 'Start Playtest' })).toBeDisabled()
    // Start disabled itself under focus, so focus moves to the report that says why.
    await waitFor(() => expect(screen.getByRole('heading', { level: 3, name: 'Readiness' })).toHaveFocus())
    expect(storedHandle()).toBeNull()
  })

  it('keys each start failure on its Problem type', async () => {
    const answers: [() => Response, string][] = [
      [() => playtestProblem('playtest-capacity', 503, {}, { 'Retry-After': '120' }), 'Try again in 2 minutes.'],
      [
        () => playtestProblem('validation', 400, { errors: { opponentDeckIds: ['One selected opponent deck is no longer available.'] } }),
        'One selected opponent deck is no longer available.',
      ],
      [() => playtestProblem('decks-unavailable', 503, { decksState: 'absent' }), 'Decks are unavailable'],
      [() => playtestProblem('catalog-unavailable', 503, { catalogState: 'absent' }), 'The card catalog is unavailable'],
      [() => HttpResponse.json({ type: 'about:blank' }, { status: 500 }), 'The playtest could not start.'],
    ]
    let current = answers[0]?.[0] ?? (() => HttpResponse.error())
    server.use(http.post('/app-api/playtests/decks/:deckId/sessions', () => current()))
    await openSetup()
    await selectTable()
    await checkReadiness()

    for (const [answer, text] of answers) {
      current = answer
      await fireEvent.click(screen.getByRole('button', { name: 'Start Playtest' }))
      await waitFor(() => expect(screen.getByTestId('playtest-setup-notice')).toHaveTextContent(text))
      expect(announcement.value).toContain(text)
      expect(storedHandle()).toBeNull()
    }
  })

  it('replaces the page when playtesting is unavailable at start', async () => {
    server.use(http.post('/app-api/playtests/decks/:deckId/sessions', () => playtestProblem('playtest-unavailable', 503, { playtestState: 'incompatible' })))
    await openSetup()
    await selectTable()
    await checkReadiness()
    await fireEvent.click(screen.getByRole('button', { name: 'Start Playtest' }))
    expect(await screen.findByRole('heading', { level: 2, name: 'Playtesting Not Readable' })).toBeInTheDocument()
  })
})

describe('taking actions', () => {
  // Earlier: starts a playtest when the selected table is ready (the keep and its log line)
  it('sends a fresh commandId with the state hash, renders the answer, and announces the AI stop politely', async () => {
    await startTable()
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Keep hand' }))

    await within(actionsRegion()).findByRole('button', { name: 'Play Island' })
    const first = calls('POST', actionsPath)[0]?.body as Record<string, unknown>
    expect(first).toEqual({ commandId: expect.stringMatching(uuid) as unknown, expectedStateHash: 'state-1', actionId: 'keep_hand' })
    expect(announcement.value).toBe('Your action was applied, then 3 AI steps. Your choice is next.')
    expect(screen.getByTestId('playtest-table-notice')).toHaveTextContent('Your choice is next.')
    expect(screen.getByRole('heading', { level: 3, name: 'Your Actions' })).toHaveFocus()
    expect(screen.getByTestId('playtest-log')).toHaveTextContent('Seat 1 (p1): Keep hand')
    expect(screen.getByTestId('playtest-log')).toHaveTextContent('Seat 2 (p2): Keep hand')

    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Play Island' }))
    await waitFor(() => expect(calls('POST', actionsPath)).toHaveLength(2))
    const second = calls('POST', actionsPath)[1]?.body as Record<string, unknown>
    expect(second['commandId']).toMatch(uuid)
    expect(second['commandId']).not.toBe(first['commandId'])
    expect(second['expectedStateHash']).toBe('state-2')
  })

  it('disables the action controls while a command is pending and sends nothing more', async () => {
    let release: () => void = () => undefined
    const held = new Promise<void>((resolve) => {
      release = resolve
    })
    let sent = 0
    answerAction(async () => {
      sent += 1
      await held
      return HttpResponse.json({ session: choiceSession(), stopReason: 'human_choice', aiSteps: 0, replayed: false, aiFailureReason: null })
    })
    await resumeTable(choiceSession())

    const pass = within(actionsRegion()).getByRole('button', { name: 'Pass priority' })
    await fireEvent.click(pass)
    await waitFor(() => expect(pass).toHaveAttribute('aria-disabled', 'true'))
    expect(screen.getByText('Sending your action…')).toBeInTheDocument()
    expect(within(actionsRegion()).getByRole('radio', { name: 'Pay 2 life' })).toBeDisabled()
    expect(within(actionsRegion()).getByRole('combobox', { name: 'Target permanent for Activate Voltaic Key' })).toBeDisabled()
    expect(within(actionsRegion()).getByRole('spinbutton', { name: 'Value of X for Cast Stroke of Genius' })).toBeDisabled()
    await fireEvent.click(pass)
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Play Hallowed Fountain' }))
    release()
    await waitFor(() => expect(pass).not.toHaveAttribute('aria-disabled'))
    expect(sent).toBe(1)
  })

  // Earlier: renders and submits optional shock-land pay-life choices from the browser
  it('offers an optional pay-life choice as a radio group and sends only what was chosen', async () => {
    await resumeTable(choiceSession())
    const group = within(actionsRegion()).getByRole('group', { name: 'Pay life for Play Hallowed Fountain (optional)' })
    expect(within(group).getAllByRole('radio').map((radio) => radio.parentElement?.textContent?.trim())).toEqual([
      'Do not pay 2 life',
      'Pay 2 life',
    ])

    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Play Hallowed Fountain' }))
    await waitFor(() => expect(calls('POST', actionsPath)).toHaveLength(1))
    expect(calls('POST', actionsPath)[0]?.body).not.toHaveProperty('choices')
  })

  it('sends the chosen pay-life value', async () => {
    await resumeTable(choiceSession())
    await fireEvent.click(within(actionsRegion()).getByRole('radio', { name: 'Pay 2 life' }))
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Play Hallowed Fountain' }))
    await waitFor(() => expect(calls('POST', actionsPath)).toHaveLength(1))
    expect(calls('POST', actionsPath)[0]?.body).toMatchObject({ actionId: 'play_land:p1:hand:3', choices: { payLife: true } })
  })

  // Earlier: renders and submits required target-permanent choices from the browser
  it('offers a required target permanent as a select of the published options only', async () => {
    await resumeTable(choiceSession())
    const select = within(actionsRegion()).getByRole('combobox', { name: 'Target permanent for Activate Voltaic Key' })
    // Two permanents of one name are told apart by their controller.
    expect(within(select).getAllByRole('option').map((option) => option.textContent?.trim())).toEqual([
      'Choose…',
      'Voltaic Key',
      'Sol Ring, controlled by Seat 1 (p1)',
      'Sol Ring, controlled by Seat 2 (p2)',
    ])

    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Activate Voltaic Key' }))
    expect(await within(actionsRegion()).findByText('Choose a target permanent.')).toBeInTheDocument()
    expect(select).toHaveFocus()
    expect(select).toHaveAccessibleDescription('Choose a target permanent.')
    expect(announcement.value).toBe('Choose a target permanent.')
    expect(calls('POST', actionsPath)).toHaveLength(0)

    await fireEvent.update(select, 'p1:battlefield:5')
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Activate Voltaic Key' }))
    await waitFor(() => expect(calls('POST', actionsPath)).toHaveLength(1))
    expect(calls('POST', actionsPath)[0]?.body).toMatchObject({ choices: { targetObjectId: 'p1:battlefield:5' } })
  })

  // Earlier: renders X value cast choices in the playtester panel
  it('limits the X number input to the published values', async () => {
    await resumeTable(choiceSession())
    const x = within(actionsRegion()).getByRole('spinbutton', { name: 'Value of X for Cast Stroke of Genius' })
    expect(x).toHaveAttribute('min', '0')
    expect(x).toHaveAttribute('max', '2')
    expect(screen.getByText('Published values: 0, 1, or 2.')).toBeInTheDocument()

    await fireEvent.update(x, '3')
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Cast Stroke of Genius' }))
    expect(await within(actionsRegion()).findByText('X must be one of the published values: 0, 1, or 2.')).toBeInTheDocument()
    expect(x).toHaveAccessibleDescription('Published values: 0, 1, or 2. X must be one of the published values: 0, 1, or 2.')
    expect(announcement.value).toBe('X must be one of the published values: 0, 1, or 2.')
    expect(calls('POST', actionsPath)).toHaveLength(0)

    await fireEvent.update(x, '2')
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Cast Stroke of Genius' }))
    await waitFor(() => expect(calls('POST', actionsPath)).toHaveLength(1))
    expect(calls('POST', actionsPath)[0]?.body).toMatchObject({ choices: { xValue: 2 } })
  })

  // Earlier: renders and submits required target-player choices from the browser
  it('offers a required target player as a radio group of the published seats', async () => {
    await resumeTable(resolutionSession('targetPlayer'))
    const group = within(actionsRegion()).getByRole('group', { name: 'Target player for Pass priority' })
    expect(within(group).getAllByRole('radio').map((radio) => radio.parentElement?.textContent?.trim())).toEqual([
      'Seat 2 (p2)',
      'Seat 3 (p3)',
    ])
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Pass priority' }))
    expect(await within(actionsRegion()).findByText('Choose a target player.')).toBeInTheDocument()

    await fireEvent.click(within(group).getByRole('radio', { name: 'Seat 3 (p3)' }))
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Pass priority' }))
    await waitFor(() => expect(calls('POST', actionsPath)).toHaveLength(1))
    expect(calls('POST', actionsPath)[0]?.body).toMatchObject({ actionId: 'pass_priority', choices: { targetPlayerId: 'p3' } })
  })

  // Earlier: renders and submits optional scry choices from the browser
  it('offers an optional scry choice as a radio group', async () => {
    await resumeTable(resolutionSession('scryBottom'))
    await fireEvent.click(within(actionsRegion()).getByRole('radio', { name: 'Put on bottom' }))
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Pass priority' }))
    await waitFor(() => expect(calls('POST', actionsPath)).toHaveLength(1))
    expect(calls('POST', actionsPath)[0]?.body).toMatchObject({ choices: { scryBottom: true } })
  })

  it('offers a required mana color as a radio group of the published colors', async () => {
    await resumeTable(manaSession())
    const group = within(actionsRegion()).getByRole('group', { name: 'Mana color for Tap Command Tower for mana' })
    expect(within(group).getAllByRole('radio').map((radio) => radio.parentElement?.textContent?.trim())).toEqual(['Blue', 'Green'])
    expect(within(group).getAllByRole('radio').some((radio) => (radio as HTMLInputElement).checked)).toBe(false)

    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Tap Command Tower for mana' }))
    expect(await within(actionsRegion()).findByText('Choose a mana color.')).toBeInTheDocument()
    expect(within(group).getByRole('radio', { name: 'Blue' })).toHaveFocus()
    expect(group).toHaveAccessibleDescription('Choose a mana color.')
    expect(announcement.value).toBe('Choose a mana color.')
    expect(calls('POST', actionsPath)).toHaveLength(0)

    await fireEvent.click(within(group).getByRole('radio', { name: 'Green' }))
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Tap Command Tower for mana' }))
    await waitFor(() => expect(calls('POST', actionsPath)).toHaveLength(1))
    expect(calls('POST', actionsPath)[0]?.body).toEqual({
      commandId: expect.stringMatching(uuid) as unknown,
      expectedStateHash: 'state-mana',
      actionId: 'activate_mana:p1:battlefield:0:0',
      choices: { manaColor: 'green' },
    })
  })

  it('offers an optional land to reveal, first as not revealing, and sends only a chosen card', async () => {
    await resumeTable(manaSession())
    const group = within(actionsRegion()).getByRole('group', { name: 'Card to reveal for Play Vineglimmer Snarl (optional)' })
    const radios = within(group).getAllByRole('radio') as HTMLInputElement[]
    expect(radios.map((radio) => radio.parentElement?.textContent?.trim())).toEqual(["Don't reveal", 'Forest', 'Island'])
    expect(radios.map((radio) => radio.checked)).toEqual([true, false, false])

    // Choosing a card and then not revealing again sends no reveal.
    await fireEvent.click(within(group).getByRole('radio', { name: 'Forest' }))
    await fireEvent.click(within(group).getByRole('radio', { name: "Don't reveal" }))
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Play Vineglimmer Snarl' }))
    await waitFor(() => expect(calls('POST', actionsPath)).toHaveLength(1))
    expect(calls('POST', actionsPath)[0]?.body).toMatchObject({ actionId: 'play_land:p1:hand:2' })
    expect(calls('POST', actionsPath)[0]?.body).not.toHaveProperty('choices')
  })

  it('sends the chosen land to reveal', async () => {
    await resumeTable(manaSession())
    const group = within(actionsRegion()).getByRole('group', { name: 'Card to reveal for Play Vineglimmer Snarl (optional)' })
    await fireEvent.click(within(group).getByRole('radio', { name: 'Island' }))
    expect(within(group).getByRole('radio', { name: "Don't reveal" })).not.toBeChecked()
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Play Vineglimmer Snarl' }))
    await waitFor(() => expect(calls('POST', actionsPath)).toHaveLength(1))
    expect(calls('POST', actionsPath)[0]?.body).toMatchObject({ actionId: 'play_land:p1:hand:2', choices: { revealCardId: 'p1:hand:4' } })
  })

  it('offers attackers as one radio group per creature, each first not attacking, and sends only the chosen rows', async () => {
    await resumeTable(combatSession())
    const declaration = within(actionsRegion()).getByRole('group', { name: 'Attackers for Declare attackers (optional)' })
    const creatures = within(declaration).getAllByRole('group')
    expect(creatures.map((group) => group.querySelector('legend')?.textContent?.trim())).toEqual(['Grizzly Bears (1)', 'Grizzly Bears (2)'])
    for (const group of creatures) {
      const radios = within(group).getAllByRole('radio') as HTMLInputElement[]
      expect(radios.map((radio) => radio.parentElement?.textContent?.trim())).toEqual(["Don't attack", 'Seat 2 (p2)', 'Seat 3 (p3)'])
      expect(radios.map((radio) => radio.checked)).toEqual([true, false, false])
    }

    // A creature takes one row at most: choosing Seat 2 and then Seat 3 leaves only Seat 3.
    const first = within(declaration).getByRole('group', { name: 'Grizzly Bears (1)' })
    await fireEvent.click(within(first).getByRole('radio', { name: 'Seat 2 (p2)' }))
    await fireEvent.click(within(first).getByRole('radio', { name: 'Seat 3 (p3)' }))
    expect(within(first).getByRole('radio', { name: 'Seat 2 (p2)' })).not.toBeChecked()
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Declare attackers' }))
    await waitFor(() => expect(calls('POST', actionsPath)).toHaveLength(1))
    expect(calls('POST', actionsPath)[0]?.body).toEqual({
      commandId: expect.stringMatching(uuid) as unknown,
      expectedStateHash: 'state-combat',
      actionId: 'declare_attackers',
      choices: { attackers: [{ attacker_id: 'p1:battlefield:7', defending_player_id: 'p3' }] },
    })
  })

  it('declares no attackers when every creature stays home', async () => {
    await resumeTable(combatSession())
    const declaration = within(actionsRegion()).getByRole('group', { name: 'Attackers for Declare attackers (optional)' })
    const second = within(declaration).getByRole('group', { name: 'Grizzly Bears (2)' })
    await fireEvent.click(within(second).getByRole('radio', { name: 'Seat 2 (p2)' }))
    await fireEvent.click(within(second).getByRole('radio', { name: "Don't attack" }))
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Declare attackers' }))
    await waitFor(() => expect(calls('POST', actionsPath)).toHaveLength(1))
    expect(calls('POST', actionsPath)[0]?.body).toMatchObject({ actionId: 'declare_attackers' })
    expect(calls('POST', actionsPath)[0]?.body).not.toHaveProperty('choices')
  })

  it('offers blockers per creature, naming each attacker and its controller, and sends the chosen block', async () => {
    await resumeTable(combatSession())
    const declaration = within(actionsRegion()).getByRole('group', { name: 'Blockers for Declare blockers (optional)' })
    const blocker = within(declaration).getByRole('group', { name: 'Grizzly Bears' })
    const radios = within(blocker).getAllByRole('radio') as HTMLInputElement[]
    expect(radios.map((radio) => radio.parentElement?.textContent?.trim())).toEqual([
      "Don't block",
      'Ember Imp, controlled by Seat 2 (p2)',
      'Ember Imp, controlled by Seat 3 (p3)',
    ])
    await fireEvent.click(within(blocker).getByRole('radio', { name: 'Ember Imp, controlled by Seat 3 (p3)' }))
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Declare blockers' }))
    await waitFor(() => expect(calls('POST', actionsPath)).toHaveLength(1))
    expect(calls('POST', actionsPath)[0]?.body).toMatchObject({
      actionId: 'declare_blockers',
      choices: { blockers: [{ blocker_id: 'p1:battlefield:7', attacker_id: 'p3:battlefield:0' }] },
    })
  })

  it('offers a library search as one radio per distinct card, first finding nothing, and sends the chosen card', async () => {
    await resumeTable(combatSession())
    const group = within(actionsRegion()).getByRole('group', { name: 'Card to find for Activate Terramorphic Expanse (optional)' })
    const radios = within(group).getAllByRole('radio') as HTMLInputElement[]
    expect(radios.map((radio) => radio.parentElement?.textContent?.trim())).toEqual(['Find nothing', 'Forest', 'Island'])
    expect(radios.map((radio) => radio.checked)).toEqual([true, false, false])
    await fireEvent.click(within(group).getByRole('radio', { name: 'Island' }))
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Activate Terramorphic Expanse' }))
    await waitFor(() => expect(calls('POST', actionsPath)).toHaveLength(1))
    expect(calls('POST', actionsPath)[0]?.body).toMatchObject({
      actionId: 'activate:p1:battlefield:2:0',
      choices: { libraryCardId: 'p1:library:9' },
    })
  })

  it('offers a Snarl with no land to reveal as a plain action', async () => {
    await resumeTable(manaSession({
      legalActions: [action({ id: 'play_land:p1:hand:2', type: 'play_land', objectName: 'Vineglimmer Snarl', inputs: [{ ...inputs.revealCard, options: [] }] })],
    }))
    expect(within(actionsRegion()).queryByRole('group')).toBeNull()
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Play Vineglimmer Snarl' }))
    await waitFor(() => expect(calls('POST', actionsPath)).toHaveLength(1))
    expect(calls('POST', actionsPath)[0]?.body).not.toHaveProperty('choices')
  })

  // Earlier: renders engine-bound target choices and ignores forged browser target params
  it('labels an engine-bound target and sends no choice for it', async () => {
    await resumeTable(choiceSession())
    const bolt = within(actionsRegion()).getByRole('button', { name: 'Cast Lightning Bolt targeting Seat 2 (p2)' })
    await fireEvent.click(bolt)
    await waitFor(() => expect(calls('POST', actionsPath)).toHaveLength(1))
    expect(calls('POST', actionsPath)[0]?.body).toEqual({
      commandId: expect.stringMatching(uuid) as unknown,
      expectedStateHash: 'state-choices',
      actionId: 'cast:p1:hand:2:target:p2',
    })
  })

  it('renders an action whose required input has no browser choice as disabled, with why', async () => {
    await resumeTable(choiceSession())
    const box = within(actionsRegion()).getByRole('button', { name: 'Activate Puzzle Box' })
    expect(box).toBeDisabled()
    expect(box).toHaveAccessibleDescription('This action needs a choice the playtester cannot offer yet.')
  })

  // Earlier: rejects forged playtest actions that need browser input (the page half; the
  // forged request itself is the e2e journey's)
  it('puts exactly the owed hand cards on the bottom, and sends nothing for a wrong count', async () => {
    await resumeTable(choiceSession())
    const group = within(actionsRegion()).getByRole('group', { name: 'Cards to put on the bottom for Put cards from your hand on the bottom' })
    const boxes = within(group).getAllByRole('checkbox') as HTMLInputElement[]
    expect(boxes.map((box) => box.parentElement?.textContent?.trim())).toEqual(['Island', 'Forest', 'Plains'])
    const bottom = within(actionsRegion()).getByRole('button', { name: 'Put cards from your hand on the bottom' })

    await fireEvent.click(within(group).getByRole('checkbox', { name: 'Forest' }))
    await fireEvent.click(bottom)
    expect(await within(actionsRegion()).findByText('Choose exactly 2 cards.')).toBeInTheDocument()
    await waitFor(() => expect(announcement.value).toBe('Choose exactly 2 cards.'))
    expect(calls('POST', actionsPath)).toHaveLength(0)

    await fireEvent.click(within(group).getByRole('checkbox', { name: 'Island' }))
    await fireEvent.click(bottom)
    await waitFor(() => expect(calls('POST', actionsPath)).toHaveLength(1))
    expect(calls('POST', actionsPath)[0]?.body).toMatchObject({ actionId: 'bottom_hand', choices: { objectIds: ['p1:hand:0', 'p1:hand:1'] } })
  })

  it('offers Continue only after budget_exhausted, and sends it as an advance', async () => {
    store.next = (current) => ({ session: mainPhase({ sessionId: current.sessionId, stopReason: 'budget_exhausted', stateHash: 'state-3' }), stopReason: 'budget_exhausted', aiSteps: 25 })
    await resumeTable(mainPhase())
    expect(screen.queryByRole('button', { name: 'Continue' })).toBeNull()

    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Pass priority' }))
    const proceed = await within(actionsRegion()).findByRole('button', { name: 'Continue' })
    expect(announcement.value).toBe('The AI seats used their step budget (25 AI steps). Choose Continue to let them keep going.')

    store.next = (current) => ({ session: mainPhase({ sessionId: current.sessionId, stateHash: 'state-4' }), stopReason: 'human_choice', aiSteps: 4 })
    await fireEvent.click(proceed)
    await waitFor(() => expect(calls('POST', `${sessionPath}/advance`)).toHaveLength(1))
    expect(calls('POST', `${sessionPath}/advance`)[0]?.body).toEqual({ commandId: expect.stringMatching(uuid) as unknown, expectedStateHash: 'state-3' })
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Continue' })).toBeNull())
    for (const stopReason of ['human_choice', 'game_over', 'no_legal_actions', 'ai_failed', null]) {
      expect(screen.queryByRole('button', { name: 'Continue' }), String(stopReason)).toBeNull()
    }
  })

  it('announces an AI failure while keeping the applied action', async () => {
    answerAction(() =>
      HttpResponse.json({ session: mainPhase({ stopReason: 'ai_failed' }), stopReason: 'ai_failed', aiSteps: 2, replayed: false, aiFailureReason: 'insufficient_mana' }),
    )
    await resumeTable()
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Keep hand' }))
    await waitFor(() => expect(announcement.value).toBe('An AI seat could not act (Insufficient mana). Your action and the AI steps before it were applied.'))
    expect(within(actionsRegion()).getByRole('button', { name: 'Play Island' })).toBeInTheDocument()
  })
})

describe('command problems', () => {
  // Earlier: clears stale playtest sessions after selected opponent deck changes; and, as a
  // stale answer on the next action, clears active playtest sessions after deck mutations and
  // after commander mutations (the workspace is another route now, design Decision 13).
  it('removes the handle on a stale answer and returns to setup with the opponents still selected', async () => {
    answerAction(() => playtestProblem('playtest-stale', 409, { staleDeckIds: [opponentIds[0]] }))
    await resumeTable()
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Keep hand' }))

    expect(await screen.findByRole('heading', { level: 2, name: 'Set Up The Table' })).toHaveFocus()
    expect(screen.getByTestId('playtest-setup-notice')).toHaveTextContent(staleMessage)
    expect(announcement.value).toBe(staleMessage)
    expect(storedHandle()).toBeNull()
    expect(opponentBox('Opponent A')).toBeChecked()
    expect(opponentBox('Opponent C')).toBeChecked()
    expect(opponentBox('Opponent D')).not.toBeChecked()
  })

  it('removes the handle on an ended answer and offers to check readiness again', async () => {
    answerAction(() => playtestProblem('playtest-session-not-found', 404))
    await resumeTable()
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Keep hand' }))

    expect(await screen.findByTestId('playtest-setup-notice')).toHaveTextContent(endedMessage)
    expect(announcement.value).toBe(endedMessage)
    expect(storedHandle()).toBeNull()
    expect(screen.getByRole('button', { name: 'Check Readiness' })).toBeEnabled()
  })

  it('shows the current table of a state conflict', async () => {
    answerAction(() => playtestProblem('playtest-state-conflict', 409, { current: mainPhase({ stateHash: 'state-moved' }) }))
    await resumeTable()
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Keep hand' }))

    expect(await within(actionsRegion()).findByRole('button', { name: 'Play Island' })).toBeInTheDocument()
    expect(announcement.value).toBe('The playtest moved on before your action arrived. Review the table and try again.')
    expect(storedHandle()).toEqual({ deckId, sessionId })

    server.resetHandlers()
    store.sessions.set(sessionId, mainPhase({ stateHash: 'state-moved' }))
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Play Island' }))
    await waitFor(() => expect(calls('POST', actionsPath)).toHaveLength(1))
    expect(calls('POST', actionsPath)[0]?.body).toMatchObject({ expectedStateHash: 'state-moved' })
  })

  it('shows the message for each rejected reason, a reused command, and the other failures, keeping the table', async () => {
    const cases: [() => Response, string][] = [
      [() => playtestProblem('playtest-action-rejected', 422, { reason: 'unexpected_action_args' }), 'That action rejected an unexpected input.'],
      [() => playtestProblem('playtest-action-rejected', 422, { reason: 'nothing_to_advance' }), 'There is nothing for the AI seats to continue.'],
      [() => playtestProblem('playtest-action-rejected', 422, { reason: 'some_new_code' }), 'The rules rejected that action.'],
      [() => playtestProblem('playtest-command-reused', 409), 'That action was already sent as a different request.'],
      [() => playtestProblem('decks-unavailable', 503, { decksState: 'absent' }), 'Decks are unavailable just now'],
      [() => HttpResponse.json({ type: 'about:blank' }, { status: 500 }), 'The action could not be sent.'],
    ]
    let current = cases[0]?.[0] ?? (() => HttpResponse.error())
    answerAction(() => current())
    await resumeTable()

    for (const [answer, text] of cases) {
      current = answer
      await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Keep hand' }))
      await waitFor(() => expect(screen.getByTestId('playtest-table-notice')).toHaveTextContent(text))
      expect(announcement.value).toContain(text)
      expect(storedHandle()).toEqual({ deckId, sessionId })
      expect(screen.getByRole('heading', { level: 2, name: 'Table' })).toBeInTheDocument()
    }
  })

  it('replaces the page when playtesting becomes unavailable', async () => {
    answerAction(() => playtestProblem('playtest-unavailable', 503, { playtestState: 'absent' }))
    await resumeTable()
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Keep hand' }))
    expect(await screen.findByRole('heading', { level: 2, name: 'Playtesting Not Set Up' })).toBeInTheDocument()
  })

  it('removes the handle on a principal-changed answer', async () => {
    answerAction(() => playtestProblem('principal-changed', 409))
    await resumeTable()
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Keep hand' }))
    await waitFor(() => expect(storedHandle()).toBeNull())
  })
})

describe('the stored handle', () => {
  // Earlier: does not persist playtest sessions across deck page remounts. Not kept: a reload
  // now resumes a live session (Behavior Changes, "Browser reload").
  it('resumes the same table on reload, with the handle only in Session Storage', async () => {
    await resumeTable(mainPhase({ stateHash: 'state-live' }))
    expect(calls('GET', sessionPath)).toHaveLength(1)
    expect(within(actionsRegion()).getByRole('button', { name: 'Play Island' })).toBeInTheDocument()
    expect(currentUrl()).toBe(playtestPath)
    expect(currentUrl()).not.toContain(sessionId)
    expect(window.localStorage.length).toBe(0)

    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Play Island' }))
    await waitFor(() => expect(calls('POST', actionsPath)[0]?.body).toMatchObject({ expectedStateHash: 'state-live' }))
  })

  it('removes the handle, shows setup, and announces the end when the stored session is gone', async () => {
    storeHandle({ deckId, sessionId })
    await renderPlaytestRoute()

    expect(await screen.findByTestId('playtest-setup-notice')).toHaveTextContent(endedMessage)
    await waitFor(() => expect(announcement.value).toBe(endedMessage))
    expect(storedHandle()).toBeNull()
  })

  it('keeps the handle when the resume read fails in transport, and resumes on retry', async () => {
    storeHandle({ deckId, sessionId })
    let fail = true
    server.use(http.get('/app-api/playtests/sessions/:sessionId', () => (fail ? HttpResponse.error() : HttpResponse.json(session()))))
    await renderPlaytestRoute()
    expect(await screen.findByRole('heading', { level: 2, name: 'Playtest Could Not Be Shown' })).toBeInTheDocument()
    expect(storedHandle()).toEqual({ deckId, sessionId })

    fail = false
    const retry = screen.getByRole('button', { name: 'Try Again' })
    retry.focus()
    await fireEvent.click(retry)
    const table = await screen.findByRole('heading', { level: 2, name: 'Table' })
    await waitFor(() => expect(table).toHaveFocus())
  })

  it('ends a handle stored for another deck instead of resuming it', async () => {
    store.sessions.set(otherSessionId, session({ sessionId: otherSessionId }))
    storeHandle({ deckId: otherDeckId, sessionId: otherSessionId })
    await openSetup()

    await waitFor(() => expect(calls('DELETE', `/app-api/playtests/sessions/${otherSessionId}`)).toHaveLength(1))
    expect(calls('GET', `/app-api/playtests/sessions/${otherSessionId}`)).toHaveLength(0)
    expect(storedHandle()).toBeNull()
  })

  it('removes a malformed entry', async () => {
    window.sessionStorage.setItem('grimoire:playtest', JSON.stringify({ deckId, sessionId, extra: 1 }))
    await openSetup()
    expect(storedHandle()).toBeNull()
    expect(calls('GET').filter((call) => call.path.startsWith('/app-api/playtests/sessions/'))).toEqual([])
  })

  it('ends the session with a DELETE and removes the handle on a route leave', async () => {
    const { router } = await startTable()
    await router.push(`/decks/${deckId}`)

    await waitFor(() => expect(calls('DELETE', sessionPath)).toHaveLength(1))
    expect(storedHandle()).toBeNull()
  })

  it('removes the handle on sign-out without ending the session from the old user', async () => {
    await startTable()
    await resetSession()
    expect(storedHandle()).toBeNull()
    expect(calls('DELETE')).toHaveLength(0)
  })

  it('ends the session with its own DELETE before signing out from this page', async () => {
    const order: string[] = []
    server.use(
      http.delete('/app-api/playtests/sessions/:sessionId', ({ params }) => {
        order.push(`playtest ${String(params['sessionId'])}`)
        return new HttpResponse(null, { status: 204 })
      }),
      http.delete('/app-api/account/session', () => {
        order.push('sign-out')
        return new HttpResponse(null, { status: 204 })
      }),
    )
    await startTable()

    await expect(signOut()).resolves.toBe(true)

    expect(order).toEqual([`playtest ${sessionId}`, 'sign-out'])
    expect(storedHandle()).toBeNull()
  })

  it('removes the handle when a principal change is reported', async () => {
    await startTable()
    await reportPrincipalChanged()
    expect(storedHandle()).toBeNull()
  })

  it('starts at setup when Session Storage holds nothing, as a second tab does', async () => {
    store.sessions.set(sessionId, session())
    await openSetup()
    expect(calls('GET', sessionPath)).toHaveLength(0)
    expect(store.sessions.has(sessionId)).toBe(true)
    expect(screen.getByRole('checkbox', { name: 'Opponent D' })).toBeInTheDocument()
    expect(spareOpponentId).toBeTruthy()
  })
})

describe('leaving mid-request, lost answers, focus, and announcements', () => {
  /** Holds the next answer until `release` runs; `arrived` turns true once the request is in. */
  function held() {
    const gate = { arrived: false, release: () => {} }
    const wait = () =>
      new Promise<void>((resolve) => {
        gate.arrived = true
        gate.release = resolve
      })
    return { gate, wait }
  }

  it('ends a session whose start answers after the owner left, and stores and announces nothing', async () => {
    const { gate, wait } = held()
    server.use(
      http.post('/app-api/playtests/decks/:deckId/sessions', async () => {
        await wait()
        store.sessions.set(sessionId, session())
        return HttpResponse.json(session(), { status: 201 })
      }),
    )
    const { router } = await openSetup()
    await selectTable()
    await checkReadiness()
    await fireEvent.click(screen.getByRole('button', { name: 'Start Playtest' }))
    await waitFor(() => expect(gate.arrived).toBe(true))

    await router.push('/decks')
    gate.release()

    await waitFor(() => expect(calls('DELETE', sessionPath)).toHaveLength(1))
    expect(storedHandle()).toBeNull()
    expect(announcement.value).not.toBe(startedMessage)
  })

  it('a sign-out waits for a start in flight and ends what it opened before signing out', async () => {
    const { gate, wait } = held()
    const order: string[] = []
    server.use(
      http.post('/app-api/playtests/decks/:deckId/sessions', async () => {
        await wait()
        store.sessions.set(sessionId, session())
        return HttpResponse.json(session(), { status: 201 })
      }),
      http.delete('/app-api/playtests/sessions/:sessionId', ({ params }) => {
        order.push(`playtest ${String(params['sessionId'])}`)
        return new HttpResponse(null, { status: 204 })
      }),
      http.delete('/app-api/account/session', () => {
        order.push('sign-out')
        return new HttpResponse(null, { status: 204 })
      }),
    )
    await openSetup()
    await selectTable()
    await checkReadiness()
    await fireEvent.click(screen.getByRole('button', { name: 'Start Playtest' }))
    await waitFor(() => expect(gate.arrived).toBe(true))

    const signingOut = signOut()
    gate.release()

    await expect(signingOut).resolves.toBe(true)
    expect(order).toEqual([`playtest ${sessionId}`, 'sign-out'])
    expect(storedHandle()).toBeNull()
  })

  it('announces nothing for a command that answers after the owner left', async () => {
    const { gate, wait } = held()
    answerAction(async () => {
      await wait()
      return playtestProblem('playtest-session-not-found', 404)
    })
    const { router } = await resumeTable()
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Keep hand' }))
    await waitFor(() => expect(gate.arrived).toBe(true))

    await router.push(`/decks/${deckId}`)
    await waitFor(() => expect(calls('DELETE', sessionPath)).toHaveLength(1))
    gate.release()
    await new Promise((resolve) => setTimeout(resolve, 20))

    expect(announcement.value).not.toBe(endedMessage)
    expect(storedHandle()).toBeNull()
    expect(currentUrl()).toBe(`/decks/${deckId}`)
  })

  it('reads the session again when a command answer is lost, and sends nothing more', async () => {
    answerAction(() => HttpResponse.error())
    await resumeTable()
    // The lost command did apply on the server.
    store.sessions.set(sessionId, mainPhase())
    await fireEvent.click(within(actionsRegion()).getByRole('button', { name: 'Keep hand' }))

    await waitFor(() => expect(screen.getByTestId('playtest-table-notice')).toHaveTextContent(commandUnconfirmedMessage))
    expect(announcement.value).toBe(commandUnconfirmedMessage)
    expect(within(actionsRegion()).getByRole('button', { name: 'Play Island' })).toBeInTheDocument()
    expect(calls('GET', sessionPath)).toHaveLength(2)
    expect(storedHandle()).toEqual({ deckId, sessionId })
  })

  it('moves focus to the problem heading when a problem replaces the focused control', async () => {
    answerAction(() => playtestProblem('playtest-unavailable', 503, { playtestState: 'absent' }))
    await resumeTable()
    const keep = within(actionsRegion()).getByRole('button', { name: 'Keep hand' })
    keep.focus()
    await fireEvent.click(keep)

    const heading = await screen.findByRole('heading', { level: 2, name: 'Playtesting Not Set Up' })
    await waitFor(() => expect(heading).toHaveFocus())
  })

  it('announces the readiness verdict, and a check that failed', async () => {
    await openSetup()
    await selectTable()
    await checkReadiness()
    await waitFor(() => expect(announcement.value).toBe('All selected decks are ready.'))

    server.use(http.post('/app-api/playtests/decks/:deckId/readiness', () => HttpResponse.error()))
    await fireEvent.click(opponentBox('Opponent C'))
    await fireEvent.click(opponentBox('Opponent D'))
    await fireEvent.click(screen.getByRole('button', { name: 'Check Readiness' }))
    await waitFor(() => expect(announcement.value).toBe(readinessFailedMessage))
    expect(screen.getByTestId('playtest-readiness-problem')).toHaveTextContent(readinessFailedMessage)
  })
})
