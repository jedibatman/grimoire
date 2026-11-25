import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'

import { forgetAntiforgeryToken } from './client'
import {
  antiforgeryFormField,
  classifyProblem,
  consumeMagicLink,
  externalStartAction,
  getAccountSession,
  requestAccess,
} from './index'

const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
const server = setupServer(
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
)

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => {
  server.resetHandlers()
  forgetAntiforgeryToken()
})
afterAll(() => server.close())

function problem(status: number, type: string | null, headers: Record<string, string> = {}) {
  return HttpResponse.json(
    { ...(type === null ? {} : { type }), title: 'Problem', status },
    { status, headers: { 'Content-Type': 'application/problem+json', ...headers } },
  )
}

describe('problem mapping', () => {
  it.each([
    [400, 'urn:grimoire:problem:antiforgery', 'antiforgery'],
    [409, 'urn:grimoire:problem:principal-changed', 'principal-changed'],
    [503, 'urn:grimoire:problem:identity-unavailable', 'identity-unavailable'],
    [401, 'urn:grimoire:problem:reauthentication-required', 'reauthentication-required'],
    [429, 'urn:grimoire:problem:rate-limited', 'rate-limited'],
    [401, 'urn:grimoire:problem:unauthenticated', 'unauthenticated'],
    [400, 'urn:grimoire:problem:validation', 'validation'],
    [400, 'urn:grimoire:problem:invalid-link', 'invalid-link'],
    [409, 'urn:grimoire:problem:last-sign-in-method', 'last-sign-in-method'],
    [409, 'urn:grimoire:problem:external-identity-unavailable', 'external-identity-unavailable'],
    [404, 'urn:grimoire:problem:external-identity-not-found', 'not-found'],
    [429, null, 'rate-limited'],
    // Any other 400, such as a malformed body, reads as validation, never antiforgery or invalid-link.
    [400, 'urn:grimoire:problem:example-other', 'validation'],
  ] as const)('maps %i %s to %s', (status, type, kind) => {
    expect(classifyProblem(status, type === null ? {} : { type }).kind).toBe(kind)
  })

  it('keeps the identity gate apart from catalog unavailability', () => {
    expect(classifyProblem(503, { type: 'urn:grimoire:problem:identity-unavailable', catalogState: 'absent' }).kind).toBe(
      'identity-unavailable',
    )
  })

  it.each([
    ['30', 30],
    [' 5 ', 5],
    ['Wed, 21 Oct 2026 07:28:00 GMT', null],
    ['-1', null],
    [null, null],
  ])('reads Retry-After %s as %s seconds', (header, seconds) => {
    const headers = new Headers(header === null ? {} : { 'Retry-After': header })
    expect(classifyProblem(429, { type: 'urn:grimoire:problem:rate-limited' }, headers)).toMatchObject({
      kind: 'rate-limited',
      retryAfterSeconds: seconds,
    })
  })
})

describe('session status', () => {
  it('reads an anonymous browser without user members', async () => {
    server.use(http.get('/app-api/account/session', () => HttpResponse.json({ authenticated: false, providers: [{ slug: 'github', label: 'GitHub' }] })))

    expect(await getAccountSession()).toEqual({
      ok: true,
      data: { authenticated: false, providers: [{ slug: 'github', label: 'GitHub' }] },
    })
  })

  it('reads a signed-in browser with its user id, own email, and recency deadline in browser time', async () => {
    // The server's clock says 10:10:00 and the window closes at 10:15:00: five minutes left,
    // whatever this browser's clock says.
    server.use(
      http.get('/app-api/account/session', () =>
        HttpResponse.json(
          { authenticated: true, userId, email: 'reader@example.test', recentAuthenticationExpiresAt: '2026-11-16T10:15:00Z', providers: [] },
          { headers: { Date: 'Mon, 16 Nov 2026 10:10:00 GMT' } },
        ),
      ),
    )

    const before = Date.now()
    const outcome = await getAccountSession()
    const after = Date.now()

    expect(outcome).toMatchObject({
      ok: true,
      data: { authenticated: true, userId, email: 'reader@example.test', providers: [] },
    })
    const deadline = outcome.ok && outcome.data.authenticated ? outcome.data.recentAuthenticationDeadline : null
    expect(deadline).not.toBeNull()
    expect(deadline).toBeGreaterThanOrEqual(before + 5 * 60_000)
    expect(deadline).toBeLessThanOrEqual(after + 5 * 60_000)
  })

  it.each([
    ['no Date header', { authenticated: true, recentAuthenticationExpiresAt: '2026-11-16T10:15:00Z' }, {}],
    ['no expiry', { authenticated: true, recentAuthenticationExpiresAt: null }, { Date: 'Mon, 16 Nov 2026 10:10:00 GMT' }],
    ['an unreadable Date', { authenticated: true, recentAuthenticationExpiresAt: '2026-11-16T10:15:00Z' }, { Date: 'soon' }],
  ])('leaves the recency deadline unknown with %s', async (_label, body, headers) => {
    server.use(
      http.get('/app-api/account/session', () =>
        HttpResponse.json({ ...body, userId, email: null, providers: [] }, { headers }),
      ),
    )

    const outcome = await getAccountSession()
    expect(outcome.ok && outcome.data.authenticated ? outcome.data.recentAuthenticationDeadline : 'missing').toBeNull()
  })

  it.each([
    ['true', true, { isAdministrator: false, hasAnalyticsCapability: true }],
    ['false', false, { isAdministrator: true, hasAnalyticsCapability: false }],
    ['missing', false, { isAdministrator: false }],
    ['not a boolean', false, { isAdministrator: false, hasAnalyticsCapability: 'true' }],
  ])('reads the analytics capability apart from administrator status when it is %s', async (_label, expected, flags) => {
    server.use(
      http.get('/app-api/account/session', () =>
        HttpResponse.json({ authenticated: true, userId, email: null, recentAuthenticationExpiresAt: null, providers: [], ...flags }),
      ),
    )

    const outcome = await getAccountSession()
    expect(outcome.ok && outcome.data.authenticated ? outcome.data.hasAnalyticsCapability : 'missing').toBe(expected)
    expect(outcome.ok && outcome.data.authenticated ? outcome.data.isAdministrator : 'missing').toBe(flags.isAdministrator)
  })

  it('carries no analytics capability on an anonymous status', async () => {
    server.use(
      http.get('/app-api/account/session', () =>
        HttpResponse.json({ authenticated: false, isAdministrator: false, hasAnalyticsCapability: false, providers: [] }),
      ),
    )

    expect(await getAccountSession()).toEqual({ ok: true, data: { authenticated: false, providers: [] } })
  })

  it('treats a signed-in status without a user id as unreadable', async () => {
    server.use(http.get('/app-api/account/session', () => HttpResponse.json({ authenticated: true, providers: [] })))

    expect(await getAccountSession()).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
  })

  it('reports the closed identity gate', async () => {
    server.use(http.get('/app-api/account/session', () => problem(503, 'urn:grimoire:problem:identity-unavailable')))

    expect(await getAccountSession()).toMatchObject({ ok: false, problem: { kind: 'identity-unavailable', status: 503 } })
  })
})

describe('access requests', () => {
  it.each([
    ['/catalog?q=bolt', { email: 'reader@example.test', returnUrl: '/catalog?q=bolt' }],
    ['/users/log-in/abc123', { email: 'reader@example.test' }],
    ['//evil.example', { email: 'reader@example.test' }],
    [null, { email: 'reader@example.test' }],
  ])('sends returnUrl %s only when it is safe', async (returnUrl, expected) => {
    let body: unknown = null
    server.use(
      http.post('/app-api/account/access-requests', async ({ request }) => {
        body = await request.json()
        return new HttpResponse(null, { status: 202 })
      }),
    )

    expect(await requestAccess({ email: 'reader@example.test', returnUrl })).toEqual({ ok: true, data: undefined })
    expect(body).toEqual(expected)
  })

  it('carries Retry-After on a rate limit', async () => {
    server.use(http.post('/app-api/account/access-requests', () => problem(429, 'urn:grimoire:problem:rate-limited', { 'Retry-After': '42' })))

    expect(await requestAccess({ email: 'reader@example.test' })).toMatchObject({
      ok: false,
      problem: { kind: 'rate-limited', retryAfterSeconds: 42 },
    })
  })
})

describe('magic-link consumption', () => {
  it('returns the signed-in user and next path', async () => {
    let body: unknown = null
    server.use(
      http.post('/app-api/account/magic-links/consume', async ({ request }) => {
        body = await request.json()
        return HttpResponse.json({ userId, next: '/catalog' })
      }),
    )

    expect(await consumeMagicLink({ token: 'abc', remember: true })).toEqual({ ok: true, data: { userId, next: '/catalog' } })
    expect(body).toEqual({ token: 'abc', remember: true })
  })
})

describe('form-post helpers', () => {
  it('builds the external start actions', () => {
    expect(externalStartAction('github')).toBe('/auth/github')
    expect(externalStartAction('github', 'link')).toBe('/auth/github/link')
    expect(externalStartAction('a/b')).toBe('/auth/a%2Fb')
    expect(externalStartAction('github', 'sign-in', { continueAuthorization: true })).toBe(
      '/auth/github?continue=authorize',
    )
    expect(externalStartAction('github', 'sign-in', { continueAuthorization: false })).toBe('/auth/github')
    // A link start never carries the authorization mode.
    expect(externalStartAction('github', 'link', { continueAuthorization: true })).toBe('/auth/github/link')
  })

  it('returns the antiforgery form field', async () => {
    expect(await antiforgeryFormField()).toEqual({ name: '__RequestVerificationToken', value: 'token-1' })
  })

  it('returns null when no token can be fetched, and does not cache the failure', async () => {
    server.use(http.get('/app-api/account/antiforgery', () => problem(503, 'urn:grimoire:problem:identity-unavailable')))
    expect(await antiforgeryFormField()).toBeNull()

    server.resetHandlers()
    expect(await antiforgeryFormField()).toEqual({ name: '__RequestVerificationToken', value: 'token-1' })
  })
})
