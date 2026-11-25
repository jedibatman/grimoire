import type { BrowserContext, Page, Response, Route } from '@playwright/test'

import { sendDeckRequest } from './decks'
import { expect, playtestStorageKey, realProblem, server, signIn, uniqueEmail } from './fixtures'
import type { ServerName } from './stack'

// Playtest e2e helpers. Playtest journeys and the playtest accessibility rows sign in a fresh
// `uniqueEmail` user on the `playtest` server (the restart-loss journey alone uses
// `playtest-restart`) and import their own decks, so no two tests share a deck or a session.
// The server caps live sessions at 3 per user and 16 in all, and 4 workers run in parallel, so
// a test holds at most 2 live sessions and `endStoredSessions` ends what a test leaves behind.
//
// The rules engine deals from a random seed, so only the opening and land play are reached live
// (every deck is the synthetic legendary Grizzly Bears and 99 Islands). Choice controls, budget
// exhaustion, and the capacity and unavailable answers are reached by rewriting real responses
// with `page.route`: a real session read with its legal actions replaced, and real Problem
// bodies with their type and members changed.

export type PlaytestServer = Extract<ServerName, 'playtest' | 'playtest-restart'>

/** A ready Commander deck: the synthetic legendary Grizzly Bears and 99 Islands. */
export const readyImport = 'Commander\n1 Grizzly Bears\n\n99 Island\n'

export const opponentNames = ['Opponent A', 'Opponent B', 'Opponent C'] as const

export function playtestAt(path: string, name: PlaytestServer = 'playtest'): string {
  return new URL(path, server(name)).href
}

/** Signs an existing playtest user in again, reading their `message`th sign-in link. */
export async function signInPlaytestUserAgain(page: Page, email: string, message: number, name: PlaytestServer = 'playtest'): Promise<void> {
  await signIn(page, server(name), { email, message })
}

/** Signs a fresh user in on a playtest server and returns their address. */
export async function signInPlaytestUser(page: Page, label: string, name: PlaytestServer = 'playtest'): Promise<string> {
  const email = uniqueEmail(`playtest-${label}`)
  await signIn(page, server(name), { email })
  return email
}

/** Makes a deck through the browser API as the signed-in user, returning its id. */
export async function importDeck(page: Page, name: string, format: string, importText: string | null): Promise<string> {
  const created = await sendDeckRequest(page, 'POST', '/app-api/decks', { name, format, notes: null, importText })
  expect(created.status, `creating ${name}`).toBe(201)
  return (created.body as { deck: { id: string } }).deck.id
}

export interface ReadyTable {
  human: string
  opponents: string[]
}

/** The human deck ("Bear Table") and three ready opponents, named as `opponentNames`. */
export async function createReadyTable(page: Page): Promise<ReadyTable> {
  const human = await importDeck(page, 'Bear Table', 'commander', readyImport)
  const opponents: string[] = []
  for (const name of opponentNames) {
    opponents.push(await importDeck(page, name, 'commander', readyImport))
  }
  return { human, opponents }
}

/** A Commander deck with no cards: readiness blocks it (no commander, wrong size). */
export function createBlockedDeck(page: Page, name = 'Empty Pile'): Promise<string> {
  return importDeck(page, name, 'commander', null)
}

/** A Modern deck, which the playtester does not offer. */
export function createModernDeck(page: Page, name = 'Modern Islands'): Promise<string> {
  return importDeck(page, name, 'modern', '4 Island\n')
}

export async function openPlaytest(page: Page, deckId: string, name: PlaytestServer = 'playtest'): Promise<void> {
  await page.goto(playtestAt(`/decks/${deckId}/playtest`, name))
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Playtest')
}

export function setupRegion(page: Page) {
  return page.getByRole('region', { name: 'Set Up The Table' })
}

export function opponentPicker(page: Page) {
  return page.getByRole('group', { name: 'Opponents' })
}

export function readinessRegion(page: Page) {
  return page.getByTestId('playtest-readiness')
}

export function setupNotice(page: Page) {
  return page.getByTestId('playtest-setup-notice')
}

export function tableRegion(page: Page) {
  return page.getByTestId('playtest-table')
}

export function tableNotice(page: Page) {
  return page.getByTestId('playtest-table-notice')
}

export function legalActions(page: Page) {
  return page.getByRole('list', { name: 'Legal actions' })
}

export function actionLog(page: Page) {
  return page.getByTestId('playtest-log')
}

export async function selectOpponents(page: Page, names: readonly string[]): Promise<void> {
  for (const name of names) {
    await opponentPicker(page).getByRole('checkbox', { name, exact: true }).check()
  }
}

/** Checks readiness for the current selection and waits for the report. */
export async function checkReadiness(page: Page, expected: 'ready' | 'blocked' = 'ready'): Promise<void> {
  await page.getByRole('button', { name: 'Check Readiness' }).click()
  await expect(readinessRegion(page)).toContainText(
    expected === 'ready' ? 'All selected decks are ready.' : 'The selected table is blocked by',
  )
}

function isPlaytestCall(response: Response, method: string, suffix: RegExp): boolean {
  const url = new URL(response.url())
  return response.request().method() === method && url.pathname.startsWith('/app-api/playtests/') && suffix.test(url.pathname)
}

export interface LiveSession {
  sessionId: string
  stateHash: string
  stopReason: string | null
  status: string
  legalActions: { id: string; type: string }[]
  [member: string]: unknown
}

export interface CommandAnswer {
  status: number
  body: { session?: LiveSession; stopReason?: string | null; aiSteps?: number; type?: string; reason?: string | null }
}

/** Starts the checked table (by clicking Start, unless `trigger` presses it) and returns the started session read. */
export async function startPlaytest(page: Page, trigger?: () => Promise<void>): Promise<LiveSession> {
  const [response] = await Promise.all([
    page.waitForResponse((candidate) => isPlaytestCall(candidate, 'POST', /\/sessions$/u)),
    trigger === undefined ? page.getByRole('button', { name: 'Start Playtest' }).click() : trigger(),
  ])
  expect(response.status()).toBe(201)
  await expect(page.getByRole('heading', { level: 2, name: 'Table' })).toBeFocused()
  return (await response.json()) as LiveSession
}

/** Opens the playtester for a ready table, selects the three opponents, checks, and starts. */
export async function startReadyTable(page: Page, table: ReadyTable, name: PlaytestServer = 'playtest'): Promise<LiveSession> {
  await openPlaytest(page, table.human, name)
  await selectOpponents(page, opponentNames)
  await checkReadiness(page)
  return startPlaytest(page)
}

/** Runs `act` and waits for the command it sends, returning its status and body. */
export async function command(page: Page, act: () => Promise<void>): Promise<CommandAnswer> {
  const [response] = await Promise.all([
    page.waitForResponse((candidate) => isPlaytestCall(candidate, 'POST', /\/(actions|advance)$/u)),
    act(),
  ])
  await expect(page.getByText('Sending your action…')).toBeHidden()
  const text = await response.text()
  return { status: response.status(), body: text === '' ? {} : (JSON.parse(text) as CommandAnswer['body']) }
}

/** Presses the first legal action with this label. */
export function pressAction(page: Page, label: string): Promise<CommandAnswer> {
  return command(page, () => legalActions(page).getByRole('button', { name: label, exact: true }).first().click())
}

/** Actions the driver takes to move the game along, in preference order; none needs a choice. */
const advancingActions = ['Draw a card', 'Pass priority', 'Declare attackers', 'Declare blockers', 'Assign combat damage']

/**
 * Keeps the opening hand, then moves the game along (Continue after a spent budget, else the
 * first advancing action) until the human seat can play an Island, and returns the last answer.
 */
export async function driveToLandPlay(page: Page): Promise<CommandAnswer> {
  let last = await pressAction(page, 'Keep hand')
  expect(last.status).toBe(200)
  for (let step = 0; step < 60; step += 1) {
    const actions = legalActions(page)
    if (await actions.getByRole('button', { name: 'Play Island', exact: true }).count() > 0) {
      return last
    }
    const continueButton = page.getByRole('button', { name: 'Continue', exact: true })
    if (await continueButton.count() > 0) {
      last = await command(page, () => continueButton.click())
    } else {
      const label = await firstPresent(page, advancingActions)
      last = await pressAction(page, label)
    }
    expect(last.status, 'a driver command').toBe(200)
  }
  throw new Error('The human seat could not play a land within 60 commands.')
}

async function firstPresent(page: Page, labels: readonly string[]): Promise<string> {
  for (const label of labels) {
    if (await legalActions(page).getByRole('button', { name: label, exact: true }).count() > 0) {
      return label
    }
  }
  throw new Error(`No advancing action is offered; the actions are: ${await legalActions(page).innerText()}`)
}

/** The `grimoire:playtest` handle this tab holds, or null. */
export async function storedHandle(page: Page): Promise<{ deckId: string; sessionId: string } | null> {
  const raw = await page.evaluate((key) => window.sessionStorage.getItem(key), playtestStorageKey)
  return raw === null ? null : (JSON.parse(raw) as { deckId: string; sessionId: string })
}

/** The address bar never holds a session handle: no 22-character base64url segment anywhere. */
export function expectNoHandleInUrl(page: Page, sessionId?: string): void {
  const url = new URL(page.url())
  const address = `${url.pathname}${url.search}${url.hash}`
  for (const part of address.split(/[/?#&=]/u)) {
    expect(/^[A-Za-z0-9_-]{22}$/u.test(part), `URL part "${part}" looks like a session handle`).toBe(false)
  }
  if (sessionId !== undefined) {
    expect(address).not.toContain(sessionId)
  }
}

/** Local Storage and IndexedDB never hold the handle, and Session Storage holds it only under its key. */
export async function expectHandleOnlyInSessionStorage(page: Page, sessionId: string): Promise<void> {
  const found = await page.evaluate(async (handle) => {
    const local = Object.keys(window.localStorage).some((key) => (window.localStorage.getItem(key) ?? '').includes(handle))
    const databases = typeof indexedDB.databases === 'function' ? await indexedDB.databases() : []
    return { local, databases: databases.length }
  }, sessionId)
  expect(found).toEqual({ local: false, databases: 0 })
}

/** Sends `DELETE` for a session as the signed-in user, outside the page, as another tab would. */
export async function deleteSession(page: Page, sessionId: string): Promise<number> {
  return (await sendDeckRequest(page, 'DELETE', `/app-api/playtests/sessions/${sessionId}`, null)).status
}

/** Reads a session as the signed-in user, outside the page. */
export async function readSession(page: Page, sessionId: string): Promise<{ status: number; body: unknown }> {
  return sendDeckRequest(page, 'GET', `/app-api/playtests/sessions/${sessionId}`, null)
}

/**
 * Ends every session a test's pages still hold, so the server's global cap stays free for
 * other workers. A page signed out, closed, or never on a stack server is skipped.
 */
export async function endStoredSessions(context: BrowserContext): Promise<void> {
  for (const open of context.pages()) {
    try {
      if (open.isClosed() || !/^https?:$/u.test(new URL(open.url()).protocol)) {
        continue
      }
      const handle = await storedHandle(open)
      if (handle !== null) {
        await deleteSession(open, handle.sessionId)
      }
    } catch {
      // Best effort: a session left behind expires on its own.
    }
  }
}

/** A real Problem body from the playtest server (an ended session), to reshape into another. */
export async function playtestProblem(page: Page, overrides: Record<string, unknown>, name: PlaytestServer = 'playtest'): Promise<string> {
  const ended = await realProblem(page.request, playtestAt('/app-api/playtests/sessions/AAAAAAAAAAAAAAAAAAAAAA', name), 404)
  expect(ended['type']).toBe('urn:grimoire:problem:playtest-session-not-found')
  return JSON.stringify({ ...ended, ...overrides })
}

/** Answers every request to `path` (and `method`, when given) with a Problem body. */
export async function fulfillProblem(
  page: Page,
  path: RegExp,
  status: number,
  body: string,
  { method, headers = {} }: { method?: string; headers?: Record<string, string> } = {},
): Promise<void> {
  await page.route(
    (url) => path.test(url.pathname),
    async (route: Route) => {
      if (method !== undefined && route.request().method() !== method) {
        await route.fallback()
        return
      }
      await route.fulfill({ status, contentType: 'application/problem+json', headers, body })
    },
  )
}

// ---- Rewritten sessions ----

interface InputOption {
  id: string
  label: string | null
  value: unknown
  details: Record<string, unknown>
}

export interface PublishedInput {
  key: string
  choice: string | null
  kind: string
  required: boolean
  min: number | null
  max: number | null
  options: InputOption[]
}

function option(id: string, value: unknown, label: string | null, details: Record<string, unknown> = {}): InputOption {
  return { id, label, value, details }
}

/** A declare-attackers row: the attacker and the seat it attacks. */
function attackRow(attackerId: string, name: string, defendingPlayerId: string): InputOption {
  return option(`${attackerId}:attacks:${defendingPlayerId}`, { attacker_id: attackerId, defending_player_id: defendingPlayerId }, name)
}

/** The published inputs, in the shape the session route answers, one per browser choice kind. */
export const publishedInputs = {
  payLife: {
    key: 'pay_life',
    choice: 'payLife',
    kind: 'boolean',
    required: false,
    min: null,
    max: null,
    options: [option('false', false, 'Do not pay 2 life'), option('true', true, 'Pay 2 life')],
  },
  scryBottom: {
    key: 'scry_bottom',
    choice: 'scryBottom',
    kind: 'boolean',
    required: false,
    min: null,
    max: null,
    options: [option('keep_on_top', false, 'Keep on top'), option('put_on_bottom', true, 'Put on bottom')],
  },
  targetPlayer: {
    key: 'target_player_id',
    choice: 'targetPlayerId',
    kind: 'player',
    required: true,
    min: null,
    max: null,
    options: [option('p2', 'p2', 'p2'), option('p3', 'p3', 'p3'), option('p4', 'p4', 'p4')],
  },
  xValue: {
    key: 'x_value',
    choice: 'xValue',
    kind: 'integer',
    required: true,
    min: 0,
    max: 2,
    options: [option('0', 0, '0'), option('1', 1, '1'), option('2', 2, '2')],
  },
  manaColor: {
    key: 'color',
    choice: 'manaColor',
    kind: 'mana_color',
    required: true,
    min: null,
    max: null,
    options: [option('blue', 'blue', 'blue'), option('green', 'green', 'green')],
  },
  revealCard: {
    key: 'reveal_card_id',
    choice: 'revealCardId',
    kind: 'object_id',
    required: false,
    min: null,
    max: null,
    options: [option('p1:hand:1', 'p1:hand:1', 'Forest'), option('p1:hand:4', 'p1:hand:4', 'Island')],
  },
  libraryCard: {
    key: 'library_card_id',
    choice: 'libraryCardId',
    kind: 'library_card',
    required: false,
    min: null,
    max: null,
    options: [
      option('p1:library:3', 'p1:library:3', 'Forest', { card_id: 'forest' }),
      option('p1:library:7', 'p1:library:7', 'Forest', { card_id: 'forest' }),
      option('p1:library:9', 'p1:library:9', 'Island', { card_id: 'island' }),
    ],
  },
  attackers: {
    key: 'attackers',
    choice: 'attackers',
    kind: 'attackers',
    required: false,
    min: 0,
    max: 2,
    options: [
      attackRow('p1:battlefield:7', 'Simic Envoy', 'p2'),
      attackRow('p1:battlefield:7', 'Simic Envoy', 'p3'),
      attackRow('p1:battlefield:7', 'Simic Envoy', 'p4'),
      attackRow('p1:battlefield:8', 'Thornback Grazer', 'p2'),
      attackRow('p1:battlefield:8', 'Thornback Grazer', 'p3'),
      attackRow('p1:battlefield:8', 'Thornback Grazer', 'p4'),
    ],
  },
  blockers: {
    key: 'blockers',
    choice: 'blockers',
    kind: 'blockers',
    required: false,
    min: 0,
    max: 1,
    options: [
      option('p1:battlefield:7:blocks:p2:battlefield:0', { blocker_id: 'p1:battlefield:7', attacker_id: 'p2:battlefield:0' }, 'Simic Envoy'),
      option('p1:battlefield:8:blocks:p2:battlefield:0', { blocker_id: 'p1:battlefield:8', attacker_id: 'p2:battlefield:0' }, 'Thornback Grazer'),
    ],
  },
} satisfies Record<string, PublishedInput>

interface SeatObjects {
  playerId: string
  command: { id: string; name: string }[]
  battlefield: { card: { id: string; name: string } }[]
}

/**
 * A target-permanent input over real object ids of the human seat (its battlefield, else its
 * commander in the command zone), so the select offers objects the table really shows.
 */
export function targetPermanentInput(session: LiveSession): PublishedInput {
  const players = session['players'] as SeatObjects[]
  const human = players.find((player) => player.playerId === 'p1')
  const objects = [...(human?.battlefield.map((permanent) => permanent.card) ?? []), ...(human?.command ?? [])]
  expect(objects.length, 'the human seat has an object to target').toBeGreaterThan(0)
  return {
    key: 'target_object_id',
    choice: 'targetObjectId',
    kind: 'object_id',
    required: true,
    min: null,
    max: null,
    options: objects.map((object) => option(object.id, object.id, object.name)),
  }
}

export function legalAction(id: string, type: string, objectName: string | null, inputs: PublishedInput[] = []) {
  return { id, type, objectName, args: {}, inputs, costs: [] }
}

/** The real session with its legal actions (and any other members) replaced. */
export function rewrite(session: LiveSession, members: Record<string, unknown>): LiveSession {
  return { ...session, ...members } as LiveSession
}

/** A command answer around a session, as the action and continue routes answer. */
export function commandBody(session: LiveSession, stopReason = 'human_choice', aiSteps = 0): string {
  return JSON.stringify({ session: { ...session, stopReason }, stopReason, aiSteps, replayed: false, aiFailureReason: null })
}

/**
 * Answers the session read with the real read rewritten by `change`, so a reload resumes into
 * that state; returns a function that removes the route.
 */
export async function rewriteSessionRead(page: Page, change: (session: LiveSession) => LiveSession): Promise<() => Promise<void>> {
  const matcher = (url: URL) => /^\/app-api\/playtests\/sessions\/[A-Za-z0-9_-]{22}$/u.test(url.pathname)
  const handler = async (route: Route) => {
    if (route.request().method() !== 'GET') {
      await route.fallback()
      return
    }
    const real = await route.fetch()
    const session = (await real.json()) as LiveSession
    await route.fulfill({ response: real, json: change(session) })
  }
  await page.route(matcher, handler)
  return () => page.unroute(matcher, handler)
}

export interface CapturedCommand {
  body: Record<string, unknown>
}

/**
 * Answers every action and continue request with `answer` instead of sending it to the server,
 * recording each request body; returns the records and a function that removes the route.
 */
export async function captureCommands(
  page: Page,
  answer: (body: Record<string, unknown>) => { status: number; body: string; contentType?: string },
): Promise<{ sent: CapturedCommand[]; stop: () => Promise<void> }> {
  const sent: CapturedCommand[] = []
  const matcher = (url: URL) => /^\/app-api\/playtests\/sessions\/[A-Za-z0-9_-]{22}\/(actions|advance)$/u.test(url.pathname)
  const handler = async (route: Route) => {
    const body = route.request().postDataJSON() as Record<string, unknown>
    sent.push({ body })
    const reply = answer(body)
    await route.fulfill({ status: reply.status, contentType: reply.contentType ?? 'application/json', body: reply.body })
  }
  await page.route(matcher, handler)
  return { sent, stop: () => page.unroute(matcher, handler) }
}

/** Every command identifier sent is a fresh UUID. */
export function expectFreshCommandIds(sent: readonly CapturedCommand[]): void {
  const ids = sent.map((entry) => entry.body['commandId'])
  for (const id of ids) {
    expect(id).toEqual(expect.stringMatching(/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/u))
  }
  expect(new Set(ids).size).toBe(ids.length)
}

/**
 * Legal actions offering every browser choice kind: pay life, a target permanent, a value of X,
 * a target player, a scry on a pass, a mana color, a land to reveal, a library search, attackers,
 * and blockers; and a bottom-hand action whose card choice the browser cannot offer. Only the
 * target permanent lists the real session's objects; every other object id is a made-up slot,
 * each used by one card only. The real engine offers a combat declaration alone; here it shares
 * the list so one form shows every kind.
 */
export function choiceActions(session: LiveSession) {
  return [
    legalAction('play_land:p1:hand:3', 'play_land', 'Hallowed Fountain', [publishedInputs.payLife]),
    legalAction('activate:p1:battlefield:4:0', 'activate_ability', 'Voltaic Key', [targetPermanentInput(session)]),
    legalAction('cast:p1:hand:6', 'cast_spell', 'Stroke of Genius', [publishedInputs.xValue]),
    legalAction('cast:p1:hand:2', 'cast_spell', 'Lightning Bolt', [publishedInputs.targetPlayer]),
    legalAction('pass_priority', 'pass_priority', null, [publishedInputs.scryBottom]),
    legalAction('activate_mana:p1:battlefield:0:0', 'activate_mana_ability', 'Command Tower', [publishedInputs.manaColor]),
    legalAction('play_land:p1:hand:5', 'play_land', 'Vineglimmer Snarl', [publishedInputs.revealCard]),
    legalAction('activate:p1:battlefield:5:0', 'activate_ability', 'Terramorphic Expanse', [publishedInputs.libraryCard]),
    legalAction('declare_attackers', 'declare_attackers', null, [publishedInputs.attackers]),
    legalAction('declare_blockers', 'declare_blockers', null, [publishedInputs.blockers]),
    legalAction('bottom_hand', 'bottom_hand', null, [
      {
        key: 'object_ids',
        choice: 'objectIds',
        kind: 'object_ids',
        required: true,
        min: 2,
        max: 2,
        options: [option('p1:hand:0', 'p1:hand:0', 'Island'), option('p1:hand:1', 'p1:hand:1', 'Forest'), option('p1:hand:2', 'p1:hand:2', 'Plains')],
      },
    ]),
  ]
}

/** The polite announcement a command answer earns, by its stop reason. */
export async function expectStopAnnouncement(announcer: ReturnType<Page['getByTestId']>, answer: CommandAnswer): Promise<void> {
  const stopReason = answer.body.stopReason ?? null
  if (stopReason === 'budget_exhausted') {
    await expect(announcer).toContainText('Choose Continue to let them keep going.')
  } else if (stopReason === 'human_choice') {
    await expect(announcer).toContainText('Your choice is next.')
  } else {
    await expect(announcer).not.toBeEmpty()
  }
}

/** Runs `action` in a second page of the same browser context (same user), as another tab would. */
export async function inSecondPage<T>(context: BrowserContext, action: (other: Page) => Promise<T>): Promise<T> {
  const other = await context.newPage()
  try {
    await other.goto(playtestAt('/decks'))
    return await action(other)
  } finally {
    await other.close()
  }
}

/** Sol Ring, colorless: adding it changes a deck's rows, and so its fingerprint. */
export const solRingCardId = '6ad8011d-3471-4369-9d68-b264cc027487'
