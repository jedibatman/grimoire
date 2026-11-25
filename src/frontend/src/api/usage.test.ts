import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'

import { expectedUserHeader, setExpectedUser } from './client'
import { loadAdminUsage, type AdminUsage } from './index'

const usageUrl = '/app-api/admin/analytics/usage'

function usage(): AdminUsage {
  const event = {
    eventName: 'collection_card_created',
    surface: 'card_form',
    deviceClass: 'mobile',
    acquisitionContext: 'pack',
    valueIntent: null,
    occurredAt: '2026-11-24T10:00:00Z',
  }
  const snapshot = {
    captureSource: 'analytics_page',
    snapshotDate: '2026-11-24',
    uniqueCards: 2,
    pricedGroups: 1,
    missingPriceGroups: 0,
    totalValueUsd: '5.00',
    occurredAt: '2026-11-24T09:00:00Z',
  }
  return {
    productEvents: { status: 'ok', count: 2, distinctUsers: 2, latestAt: event.occurredAt, recent: [event] },
    analyticsSnapshots: {
      status: 'ok',
      count: 1,
      distinctUsers: 1,
      latestAt: snapshot.occurredAt,
      recent: [snapshot],
      captureRetries: { waiting: 1, abandoned: 1 },
    },
    recentActivity: [
      { source: 'product_event', occurredAt: event.occurredAt, productEvent: event, analyticsSnapshot: null },
      { source: 'analytics_snapshot', occurredAt: snapshot.occurredAt, productEvent: null, analyticsSnapshot: snapshot },
    ],
  }
}

let seen: { method: string; path: string; token: string | null; expectedUser: string | null }[] = []
const server = setupServer()

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => {
  server.resetHandlers()
  seen = []
  setExpectedUser(null)
})
afterAll(() => server.close())

function serve(respond: () => Response) {
  server.use(
    http.all('/app-api/admin/*', ({ request }) => {
      seen.push({
        method: request.method,
        path: new URL(request.url).pathname,
        token: request.headers.get('X-XSRF-TOKEN'),
        expectedUser: request.headers.get(expectedUserHeader),
      })
      return respond()
    }),
  )
}

function problem(status: number, type: string | null, extra: Record<string, unknown> = {}) {
  return HttpResponse.json(
    { ...(type === null ? {} : { type }), title: 'Problem', status, traceId: 'trace-1', ...extra },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

describe('usage adapter', () => {
  it('reads usage with a plain GET and no request protection', async () => {
    setExpectedUser('3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a')
    serve(() => HttpResponse.json(usage()))

    expect(await loadAdminUsage()).toEqual({ ok: true, data: usage() })
    expect(seen).toEqual([{ method: 'GET', path: usageUrl, token: null, expectedUser: null }])
  })

  it('accepts a source reported as error, with its zeroed fields', async () => {
    const degraded = usage()
    degraded.productEvents = { status: 'error', count: 0, distinctUsers: 0, latestAt: null, recent: [] }
    serve(() => HttpResponse.json(degraded))

    expect(await loadAdminUsage()).toEqual({ ok: true, data: degraded })
  })

  it('reads a body without both sources or the retry counts as unreadable', async () => {
    serve(() => HttpResponse.json({ productEvents: usage().productEvents, recentActivity: [] }))
    expect(await loadAdminUsage()).toEqual({ ok: false, problem: { kind: 'unexpected', status: 200, title: null, traceId: null } })

    server.resetHandlers()
    const noRetries = usage() as unknown as { analyticsSnapshots: Record<string, unknown> }
    delete noRetries.analyticsSnapshots['captureRetries']
    serve(() => HttpResponse.json(noRetries))
    expect((await loadAdminUsage()).ok).toBe(false)

    server.resetHandlers()
    serve(() => HttpResponse.json({ ...usage(), productEvents: { ...usage().productEvents, status: 'partial' } }))
    expect((await loadAdminUsage()).ok).toBe(false)
  })

  it('classifies analytics-unavailable with its state', async () => {
    serve(() => problem(503, 'urn:grimoire:problem:analytics-unavailable', { analyticsState: 'incompatible' }))
    expect(await loadAdminUsage()).toEqual({
      ok: false,
      problem: { kind: 'analytics-unavailable', analyticsState: 'incompatible', status: 503, title: 'Problem', traceId: 'trace-1' },
    })
  })

  it('classifies forbidden by its type', async () => {
    serve(() => problem(403, 'urn:grimoire:problem:forbidden'))
    expect(await loadAdminUsage()).toEqual({
      ok: false,
      problem: { kind: 'forbidden', status: 403, title: 'Problem', traceId: 'trace-1' },
    })
  })
})
