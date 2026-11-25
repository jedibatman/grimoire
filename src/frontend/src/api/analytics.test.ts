import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'

import { expectedUserHeader, forgetAntiforgeryToken, setExpectedUser } from './client'
import { loadAnalyticsDashboard } from './index'

const dashboardPath = '/app-api/analytics/dashboard'
const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
const traceId = '00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01'

const snapshot = {
  snapshotDate: '2026-11-25',
  snapshotDateDisplay: 'Nov 25, 2026',
  totalValueUsd: '0.30',
  totalValueUsdDisplay: '$0.30',
  totalCopies: 3,
  uniqueCards: 2,
  pricedGroups: 2,
  missingFinishGroups: 0,
  missingPriceGroups: 0,
}

const dashboard = {
  snapshotStatus: 'present',
  history: [snapshot],
  latestSnapshot: snapshot,
  comparisonWindowReady: false,
  movers: [],
  losers: [],
  concentration: [],
  valuation: {
    capturedAt: '2026-11-25T09:00:00Z',
    snapshotDate: '2026-11-25',
    isCurrentDay: true,
    pricing: { status: 'missing', refreshedAt: null, refreshedAtDisplay: null },
    pricesChangedSinceCapture: false,
  },
}

interface Seen {
  method: string
  token: string | null
  expectedUser: string | null
  body: string
}

const seen: Seen[] = []
const server = setupServer()

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => {
  server.resetHandlers()
  seen.length = 0
  forgetAntiforgeryToken()
  setExpectedUser(null)
})
afterAll(() => server.close())

function serve(respond: () => Response) {
  server.use(
    http.get('/app-api/account/antiforgery', () =>
      HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
    ),
    http.all(dashboardPath, async ({ request }) => {
      seen.push({
        method: request.method,
        token: request.headers.get('X-XSRF-TOKEN'),
        expectedUser: request.headers.get(expectedUserHeader),
        body: await request.text(),
      })
      return respond()
    }),
  )
}

function problem(status: number, body: Record<string, unknown>) {
  return HttpResponse.json(
    { title: 'Problem', status, traceId, ...body },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

describe('analytics dashboard adapter', () => {
  it('posts with no body, the antiforgery header, and the expected user, and keeps decimals as strings', async () => {
    setExpectedUser(userId)
    serve(() => HttpResponse.json(dashboard))

    const outcome = await loadAnalyticsDashboard()

    expect(outcome).toEqual({ ok: true, data: dashboard })
    expect(outcome.ok && outcome.data.latestSnapshot.totalValueUsd).toBe('0.30')
    expect(seen).toEqual([{ method: 'POST', token: 'token-1', expectedUser: userId, body: '' }])
  })

  it('reads any 403 as forbidden, with or without the forbidden Problem type', async () => {
    serve(() => problem(403, { type: 'urn:grimoire:problem:forbidden', title: 'Forbidden' }))
    expect(await loadAnalyticsDashboard()).toEqual({
      ok: false,
      problem: { kind: 'forbidden', status: 403, title: 'Forbidden', traceId },
    })

    serve(() => new HttpResponse(null, { status: 403 }))
    expect(await loadAnalyticsDashboard()).toMatchObject({ ok: false, problem: { kind: 'forbidden', status: 403 } })
  })

  it('classifies the analytics-unavailable Problem with its state', async () => {
    serve(() => problem(503, { type: 'urn:grimoire:problem:analytics-unavailable', analyticsState: 'capture-failed' }))

    expect(await loadAnalyticsDashboard()).toMatchObject({
      ok: false,
      problem: { kind: 'analytics-unavailable', status: 503, analyticsState: 'capture-failed', traceId },
    })
  })

  it('keeps the shared classification for other problems', async () => {
    serve(() => problem(500, { type: 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1' }))
    expect(await loadAnalyticsDashboard()).toMatchObject({ ok: false, problem: { kind: 'unexpected', status: 500 } })

    serve(() => problem(409, { type: 'urn:grimoire:problem:principal-changed' }))
    expect(await loadAnalyticsDashboard()).toMatchObject({ ok: false, problem: { kind: 'principal-changed' } })
  })

  it.each([
    ['not an object', []],
    ['an unknown snapshot status', { ...dashboard, snapshotStatus: 'ready' }],
    ['no latest snapshot', { ...dashboard, latestSnapshot: null }],
    ['no movers list', { ...dashboard, movers: undefined }],
    ['no pricing freshness', { ...dashboard, valuation: { ...dashboard.valuation, pricing: null } }],
  ])('treats a success with %s as unreadable', async (_label, body) => {
    serve(() => HttpResponse.json(body))

    expect(await loadAnalyticsDashboard()).toMatchObject({ ok: false, problem: { kind: 'unexpected', status: 200 } })
  })
})
