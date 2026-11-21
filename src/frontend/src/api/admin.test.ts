import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest'

import { adminConsole, jobSummary } from '../app/adminFixtures'

import { expectedUserHeader, forgetAntiforgeryToken, onPrincipalChanged, setExpectedUser } from './client'
import {
  cancelAdminJob,
  enqueueCatalogImport,
  enqueuePricingRefresh,
  getAdminJob,
  loadAdminConsole,
  retryAdminJob,
} from './index'

const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'

interface Seen {
  method: string
  path: string
  token: string | null
  expectedUser: string | null
  contentType: string | null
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
    http.all('/app-api/admin/*', async ({ request }) => {
      seen.push({
        method: request.method,
        path: new URL(request.url).pathname,
        token: request.headers.get('X-XSRF-TOKEN'),
        expectedUser: request.headers.get(expectedUserHeader),
        contentType: request.headers.get('Content-Type'),
        body: await request.text(),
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

describe('admin adapter requests', () => {
  it('posts the console read with the antiforgery and expected-user headers', async () => {
    setExpectedUser(userId)
    serve(() => HttpResponse.json(adminConsole()))

    expect(await loadAdminConsole()).toEqual({ ok: true, data: adminConsole() })
    expect(seen).toEqual([
      { method: 'POST', path: '/app-api/admin/operations/console', token: 'token-1', expectedUser: userId, contentType: null, body: '' },
    ])
  })

  it('reads a job with a plain GET', async () => {
    serve(() => HttpResponse.json(jobSummary()))

    expect(await getAdminJob('12')).toEqual({ ok: true, data: jobSummary() })
    expect(seen[0]).toMatchObject({ method: 'GET', path: '/app-api/admin/operations/jobs/12', token: null })
  })

  it('sends the import body as JSON, with the default force', async () => {
    serve(() => HttpResponse.json(jobSummary({ operationLabel: 'Snapshot refresh' }), { status: 202 }))

    const outcome = await enqueueCatalogImport({ source: 'snapshot', fromFile: '/imports/cards.json' })
    expect(outcome.ok).toBe(true)
    expect(seen[0]).toMatchObject({
      method: 'POST',
      path: '/app-api/admin/catalog/mtg/import',
      contentType: 'application/json',
      body: JSON.stringify({ source: 'snapshot', fromFile: '/imports/cards.json', force: false }),
    })
  })

  it('posts pricing, retry, and cancel with no body', async () => {
    serve(() => HttpResponse.json(jobSummary(), { status: 202 }))

    await enqueuePricingRefresh()
    await retryAdminJob('12')
    await cancelAdminJob('12')
    expect(seen.map(({ method, path, body }) => `${method} ${path} ${body}`)).toEqual([
      'POST /app-api/admin/catalog/mtg/pricing-refresh ',
      'POST /app-api/admin/operations/jobs/12/retry ',
      'POST /app-api/admin/operations/jobs/12/cancel ',
    ])
  })

  it('reads a success body that is not the resource as unreadable', async () => {
    serve(() => HttpResponse.json({ refreshHealth: { value: null } }))
    expect(await loadAdminConsole()).toEqual({
      ok: false,
      problem: { kind: 'unexpected', status: 200, title: null, traceId: null },
    })

    server.resetHandlers()
    serve(() => new HttpResponse('<!doctype html>', { headers: { 'Content-Type': 'text/html' } }))
    expect((await getAdminJob('12')).ok).toBe(false)
  })

  it('accepts a degraded section with no value', async () => {
    const degraded = adminConsole({ cardData: { value: null, degraded: true } })
    serve(() => HttpResponse.json(degraded))
    expect(await loadAdminConsole()).toEqual({ ok: true, data: degraded })
  })
})

describe('admin Problem types', () => {
  it('classifies forbidden, job-not-found, and catalog-not-ready by type', async () => {
    serve(() => problem(403, 'urn:grimoire:problem:forbidden'))
    expect(await loadAdminConsole()).toMatchObject({ ok: false, problem: { kind: 'forbidden', status: 403, traceId: 'trace-1' } })

    server.resetHandlers()
    serve(() => problem(404, 'urn:grimoire:problem:job-not-found'))
    expect(await getAdminJob('99')).toMatchObject({ ok: false, problem: { kind: 'job-not-found' } })

    server.resetHandlers()
    serve(() => problem(409, 'urn:grimoire:problem:catalog-not-ready'))
    expect(await enqueuePricingRefresh()).toMatchObject({ ok: false, problem: { kind: 'catalog-not-ready', status: 409 } })
  })

  it('carries the current job on job-ineligible', async () => {
    const current = jobSummary({ state: 'cancelled', stateLabel: 'Cancelled' })
    serve(() => problem(409, 'urn:grimoire:problem:job-ineligible', { job: current }))
    expect(await cancelAdminJob('12')).toEqual({
      ok: false,
      problem: { kind: 'job-ineligible', status: 409, title: 'Problem', traceId: 'trace-1', job: current },
    })
  })

  it('reads job-ineligible without a usable job as job-ineligible with no job', async () => {
    serve(() => problem(409, 'urn:grimoire:problem:job-ineligible', { job: { id: 'twelve' } }))
    expect(await retryAdminJob('12')).toEqual({
      ok: false,
      problem: { kind: 'job-ineligible', status: 409, title: 'Problem', traceId: 'trace-1', job: null },
    })

    server.resetHandlers()
    serve(() => problem(409, 'urn:grimoire:problem:job-ineligible'))
    expect(await cancelAdminJob('12')).toMatchObject({ ok: false, problem: { kind: 'job-ineligible', job: null } })
  })

  it('classifies an oversized import body by its payload-too-large type', async () => {
    serve(() => problem(413, 'urn:grimoire:problem:payload-too-large'))
    expect(await enqueueCatalogImport({ source: 'snapshot', fromFile: `/${'a'.repeat(64)}` })).toEqual({
      ok: false,
      problem: { kind: 'payload-too-large', status: 413, title: 'Problem', traceId: 'trace-1' },
    })
  })

  it('never reads a principal-changed 409 as an ineligible job, and signals it', async () => {
    const listener = vi.fn()
    const stop = onPrincipalChanged(listener)
    serve(() => problem(409, 'urn:grimoire:problem:principal-changed'))
    try {
      expect(await retryAdminJob('12')).toMatchObject({ ok: false, problem: { kind: 'principal-changed' } })
      expect(listener).toHaveBeenCalledTimes(1)
    } finally {
      stop()
    }
  })

  it('does not read a 409 or 404 without an admin type as an admin outcome', async () => {
    serve(() => problem(409, null))
    expect(await cancelAdminJob('12')).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })

    server.resetHandlers()
    serve(() => problem(404, null))
    expect(await getAdminJob('12')).toMatchObject({ ok: false, problem: { kind: 'not-found' } })
  })

  it('reads import validation errors under their camelCase keys', async () => {
    serve(() =>
      problem(400, 'urn:grimoire:problem:validation', {
        errors: { fromFile: ['must be inside the import directory'], setsFromFile: ['must be a file'] },
      }),
    )
    expect(await enqueueCatalogImport({ source: 'snapshot', fromFile: '/elsewhere' })).toMatchObject({
      ok: false,
      problem: {
        kind: 'validation',
        errors: { fromFile: ['must be inside the import directory'], setsFromFile: ['must be a file'] },
      },
    })
  })
})
