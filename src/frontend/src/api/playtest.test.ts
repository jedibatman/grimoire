import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'

import {
  advancePlaytestSession,
  applyPlaytestAction,
  checkPlaytestReadiness,
  endPlaytestSession,
  getPlaytestSession,
  getPlaytestSetup,
  newCommandId,
  startPlaytest,
  type PlaytestSession,
} from './playtest'

const deckId = '90000000-0000-4000-8000-000000000001'
const opponents = [
  '90000000-0000-4000-8000-000000000002',
  '90000000-0000-4000-8000-000000000003',
  '90000000-0000-4000-8000-000000000004',
]
const sessionId = 'AbCdEfGhIjKlMnOpQrStUv'
const traceId = '00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01'
const commandId = '7b0f7c1e-2a4d-4c55-9f3b-1d2e3f4a5b6c'

const session = {
  sessionId,
  status: 'waiting',
  sessionFingerprint: 'fp',
  stateHash: 'state-1',
  stopReason: null,
  table: { turnNumber: 1, phase: 'beginning', step: 'upkeep', activePlayerId: 'p1', priorityPlayerId: 'p1', setupPhase: 'mulligans', startingPlayerId: 'p1', combatPhase: 'none', stack: [] },
  commanders: [],
  players: [],
  legalActions: [],
  actionLog: [],
} as PlaytestSession

const readiness = { ready: true, blockers: [], decks: [], facts: {} }

interface Seen {
  method: string
  path: string
  token: string | null
  body: unknown
}

let seen: Seen[] = []

async function record(request: Request): Promise<void> {
  const text = request.method === 'GET' || request.method === 'DELETE' ? '' : await request.text()
  seen.push({
    method: request.method,
    path: new URL(request.url).pathname,
    token: request.headers.get('X-XSRF-TOKEN'),
    body: text === '' ? null : (JSON.parse(text) as unknown),
  })
}

const server = setupServer(
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
)

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => {
  server.resetHandlers()
  seen = []
})
afterAll(() => server.close())

function problem(status: number, body: Record<string, unknown>, headers: Record<string, string> = {}) {
  return HttpResponse.json(
    { title: 'Problem', status, traceId, ...body },
    { status, headers: { 'Content-Type': 'application/problem+json', ...headers } },
  )
}

const type = (name: string) => `urn:grimoire:problem:${name}`

describe('playtest adapter', () => {
  it('reads setup and treats a body of the wrong shape as unexpected', async () => {
    let body: Record<string, unknown> = { deck: { id: deckId }, supported: true, opponentCandidates: [] }
    server.use(http.get('/app-api/playtests/decks/:deckId', () => HttpResponse.json(body)))

    expect(await getPlaytestSetup(deckId)).toMatchObject({ ok: true })
    body = { deck: null }
    expect(await getPlaytestSetup(deckId)).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
  })

  it('sends the opponents in seat order with the antiforgery header, for readiness and start', async () => {
    server.use(
      http.post('/app-api/playtests/decks/:deckId/readiness', async ({ request }) => {
        await record(request)
        return HttpResponse.json(readiness)
      }),
      http.post('/app-api/playtests/decks/:deckId/sessions', async ({ request }) => {
        await record(request)
        return HttpResponse.json(session, { status: 201 })
      }),
    )

    expect(await checkPlaytestReadiness(deckId, opponents)).toEqual({ ok: true, data: readiness })
    expect(await startPlaytest(deckId, opponents)).toEqual({ ok: true, data: session })
    expect(seen).toEqual([
      { method: 'POST', path: `/app-api/playtests/decks/${deckId}/readiness`, token: 'token-1', body: { opponentDeckIds: opponents } },
      { method: 'POST', path: `/app-api/playtests/decks/${deckId}/sessions`, token: 'token-1', body: { opponentDeckIds: opponents } },
    ])
  })

  it('classifies every start Problem by its type', async () => {
    let answer = () => problem(422, { type: type('playtest-not-ready'), readiness: { ...readiness, ready: false } })
    server.use(http.post('/app-api/playtests/decks/:deckId/sessions', () => answer()))

    expect(await startPlaytest(deckId, opponents)).toMatchObject({ ok: false, problem: { kind: 'playtest-not-ready' } })
    answer = () => problem(503, { type: type('playtest-capacity') }, { 'Retry-After': '60' })
    expect(await startPlaytest(deckId, opponents)).toMatchObject({ problem: { kind: 'playtest-capacity', retryAfterSeconds: 60 } })
    answer = () => problem(503, { type: type('playtest-unavailable'), playtestState: 'incompatible' })
    expect(await startPlaytest(deckId, opponents)).toMatchObject({ problem: { kind: 'playtest-unavailable', playtestState: 'incompatible' } })
    answer = () => problem(404, { type: type('deck-not-found') })
    expect(await startPlaytest(deckId, opponents)).toMatchObject({ problem: { kind: 'not-found' } })
    answer = () => problem(400, { type: type('validation'), errors: { opponentDeckIds: ['Choose exactly three opponent decks.'] } })
    expect(await startPlaytest(deckId, opponents)).toMatchObject({
      problem: { kind: 'validation', errors: { opponentDeckIds: ['Choose exactly three opponent decks.'] } },
    })
  })

  it('reads a session by its handle in the request path only, and answers an ended one', async () => {
    let answer = () => HttpResponse.json(session)
    server.use(
      http.get('/app-api/playtests/sessions/:sessionId', async ({ request }) => {
        await record(request)
        return answer()
      }),
    )

    expect(await getPlaytestSession(sessionId)).toEqual({ ok: true, data: session })
    expect(seen[0]?.path).toBe(`/app-api/playtests/sessions/${sessionId}`)
    answer = () => problem(404, { type: type('playtest-session-not-found') })
    expect(await getPlaytestSession(sessionId)).toMatchObject({ ok: false, problem: { kind: 'playtest-session-not-found' } })
  })

  it('sends only the declared choices, and no choices member when there are none', async () => {
    server.use(
      http.post('/app-api/playtests/sessions/:sessionId/actions', async ({ request }) => {
        await record(request)
        return HttpResponse.json({ session, stopReason: 'human_choice', aiSteps: 2, replayed: false, aiFailureReason: null })
      }),
    )

    const outcome = await applyPlaytestAction(sessionId, { commandId, expectedStateHash: 'state-1', actionId: 'keep_hand' })
    expect(outcome).toMatchObject({ ok: true, data: { stopReason: 'human_choice', aiSteps: 2 } })
    await applyPlaytestAction(sessionId, { commandId, expectedStateHash: 'state-1', actionId: 'pass_priority', choices: {} })
    await applyPlaytestAction(sessionId, {
      commandId,
      expectedStateHash: 'state-1',
      actionId: 'cast:p1:hand:6',
      choices: { xValue: 2 },
    })
    expect(seen.map((call) => call.body)).toEqual([
      { commandId, expectedStateHash: 'state-1', actionId: 'keep_hand' },
      { commandId, expectedStateHash: 'state-1', actionId: 'pass_priority' },
      { commandId, expectedStateHash: 'state-1', actionId: 'cast:p1:hand:6', choices: { xValue: 2 } },
    ])
    expect(seen.every((call) => call.token === 'token-1')).toBe(true)
  })

  it('classifies every command Problem by its type', async () => {
    const cases: [Response, Record<string, unknown>][] = [
      [problem(404, { type: type('playtest-session-not-found') }), { kind: 'playtest-session-not-found' }],
      [problem(409, { type: type('playtest-stale'), staleDeckIds: [opponents[0]] }), { kind: 'playtest-stale', staleDeckIds: [opponents[0]] }],
      [problem(409, { type: type('playtest-state-conflict'), current: session }), { kind: 'playtest-state-conflict', current: session }],
      [problem(409, { type: type('playtest-command-reused') }), { kind: 'playtest-command-reused' }],
      [problem(422, { type: type('playtest-action-rejected'), reason: 'illegal_action_id' }), { kind: 'playtest-action-rejected', reason: 'illegal_action_id' }],
      [problem(503, { type: type('decks-unavailable'), decksState: 'absent' }), { kind: 'decks-unavailable' }],
      [problem(503, { type: type('playtest-unavailable'), playtestState: 'absent' }), { kind: 'playtest-unavailable' }],
      [problem(413, { type: type('payload-too-large') }), { kind: 'payload-too-large' }],
    ]
    let current: Response = HttpResponse.error()
    server.use(http.post('/app-api/playtests/sessions/:sessionId/actions', () => current.clone()))

    for (const [answer, expected] of cases) {
      current = answer
      expect(await applyPlaytestAction(sessionId, { commandId, expectedStateHash: 'h', actionId: 'a' })).toMatchObject({
        ok: false,
        problem: expected,
      })
    }
    server.use(http.post('/app-api/playtests/sessions/:sessionId/actions', () => HttpResponse.error()))
    expect(await applyPlaytestAction(sessionId, { commandId, expectedStateHash: 'h', actionId: 'a' })).toMatchObject({
      problem: { kind: 'network' },
    })
    server.use(http.post('/app-api/playtests/sessions/:sessionId/actions', () => HttpResponse.json({ session: {} })))
    expect(await applyPlaytestAction(sessionId, { commandId, expectedStateHash: 'h', actionId: 'a' })).toMatchObject({
      problem: { kind: 'unexpected' },
    })
  })

  it('continues with the command identifier and state hash only', async () => {
    server.use(
      http.post('/app-api/playtests/sessions/:sessionId/advance', async ({ request }) => {
        await record(request)
        return HttpResponse.json({ session, stopReason: 'human_choice', aiSteps: 7, replayed: false, aiFailureReason: null })
      }),
    )
    expect(await advancePlaytestSession(sessionId, { commandId, expectedStateHash: 'state-9' })).toMatchObject({ ok: true })
    expect(seen[0]?.body).toEqual({ commandId, expectedStateHash: 'state-9' })
  })

  it('ends a session with a bodiless DELETE', async () => {
    let answer = () => new HttpResponse(null, { status: 204 })
    server.use(
      http.delete('/app-api/playtests/sessions/:sessionId', async ({ request }) => {
        await record(request)
        return answer()
      }),
    )
    expect(await endPlaytestSession(sessionId)).toEqual({ ok: true, data: undefined })
    expect(seen[0]).toMatchObject({ method: 'DELETE', token: 'token-1' })
    answer = () => problem(404, { type: type('playtest-session-not-found') })
    expect(await endPlaytestSession(sessionId)).toMatchObject({ problem: { kind: 'playtest-session-not-found' } })
  })

  it('makes a fresh UUID for every command', () => {
    const ids = new Set(Array.from({ length: 50 }, () => newCommandId()))
    expect(ids.size).toBe(50)
    for (const id of ids) {
      expect(id).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/u)
    }
  })
})
