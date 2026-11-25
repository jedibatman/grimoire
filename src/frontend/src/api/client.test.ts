import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'

import {
  expectedUserExemptions,
  expectedUserHeader,
  forgetAntiforgeryToken,
  onPrincipalChanged,
  onSessionExpired,
  sessionFetch,
  setExpectedUser,
} from './client'
import { consumeMagicLink, requestAccess, signOutSession } from './index'

const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
const userA = userId
const userB = '7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d'
const antiforgeryUrl = '/app-api/account/antiforgery'
// No contract endpoint requires the expected-user header yet, so this one stands in for them.
const protectedUrl = '/app-api/account/example-protected'

interface Seen {
  method: string
  path: string
  token: string | null
  expectedUser: string | null
  contentType: string | null
  body: string
}

const server = setupServer()
const seen: Seen[] = []
let tokenFetches = 0
let issued = 0

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => {
  server.resetHandlers()
  seen.length = 0
  tokenFetches = 0
  issued = 0
  forgetAntiforgeryToken()
  setExpectedUser(null)
})
afterAll(() => server.close())

function problem(status: number, type: string, headers: Record<string, string> = {}) {
  return HttpResponse.json(
    { type, title: 'Problem', status },
    { status, headers: { 'Content-Type': 'application/problem+json', ...headers } },
  )
}

/** Issues a fresh token per fetch and records every protected request. */
function serve(respond: (request: Seen, index: number) => Response) {
  server.use(
    http.get(antiforgeryUrl, () => {
      tokenFetches += 1
      issued += 1
      return HttpResponse.json({ token: `token-${String(issued)}`, headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' })
    }),
    http.all('/app-api/*', async ({ request }) => {
      const entry: Seen = {
        method: request.method,
        path: new URL(request.url).pathname,
        token: request.headers.get('X-XSRF-TOKEN'),
        expectedUser: request.headers.get(expectedUserHeader),
        contentType: request.headers.get('Content-Type'),
        body: await request.text(),
      }
      seen.push(entry)
      return respond(entry, seen.length - 1)
    }),
  )
}

function post(path: string, body: unknown = { value: 1 }): Request {
  return new Request(new URL(path, window.location.origin), {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  })
}

describe('antiforgery', () => {
  it('fetches no token for safe requests, so anonymous browsing sets no antiforgery cookie', async () => {
    serve(() => HttpResponse.json({ authenticated: false, providers: [] }))

    await sessionFetch(new Request(new URL('/app-api/account/session', window.location.origin)))

    expect(tokenFetches).toBe(0)
    expect(seen[0]?.token).toBeNull()
  })

  it('fetches the token lazily on the first unsafe call and reuses it', async () => {
    serve(() => new HttpResponse(null, { status: 202 }))

    await requestAccess({ email: 'a@example.test' })
    await requestAccess({ email: 'b@example.test' })

    expect(tokenFetches).toBe(1)
    expect(seen.map((entry) => entry.token)).toEqual(['token-1', 'token-1'])
  })

  it('refetches the token once and resends an identical body after an antiforgery rejection', async () => {
    serve((_request, index) => (index === 0 ? problem(400, 'urn:grimoire:problem:antiforgery') : new HttpResponse(null, { status: 202 })))

    const outcome = await requestAccess({ email: 'reader@example.test', returnUrl: '/catalog?q=bolt' })

    expect(outcome).toEqual({ ok: true, data: undefined })
    expect(seen).toHaveLength(2)
    expect(seen[1]?.body).toBe(seen[0]?.body)
    expect(JSON.parse(seen[1]?.body ?? '')).toEqual({ email: 'reader@example.test', returnUrl: '/catalog?q=bolt' })
    // Same headers apart from the new token: the exempt endpoint carries no expected user either time.
    expect(seen.map(({ method, path, contentType, expectedUser }) => ({ method, path, contentType, expectedUser }))).toEqual([
      { method: 'POST', path: '/app-api/account/access-requests', contentType: 'application/json', expectedUser: null },
      { method: 'POST', path: '/app-api/account/access-requests', contentType: 'application/json', expectedUser: null },
    ])
    expect(seen.map((entry) => entry.token)).toEqual(['token-1', 'token-2'])
    expect(tokenFetches).toBe(2)
  })

  it('returns a second antiforgery rejection without a third request', async () => {
    serve(() => problem(400, 'urn:grimoire:problem:antiforgery'))

    const outcome = await consumeMagicLink({ token: 'abc', remember: false })

    expect(outcome.ok ? null : outcome.problem.kind).toBe('antiforgery')
    expect(seen).toHaveLength(2)
    expect(tokenFetches).toBe(2)
  })

  it('does not retry a validation 400', async () => {
    serve(() => HttpResponse.json(
      { type: 'urn:grimoire:problem:validation', title: 'Invalid', status: 400, errors: { email: ["can't be blank"] } },
      { status: 400, headers: { 'Content-Type': 'application/problem+json' } },
    ))

    const outcome = await requestAccess({ email: '' })

    expect(seen).toHaveLength(1)
    expect(outcome.ok ? null : outcome.problem).toMatchObject({ kind: 'validation', errors: { email: ["can't be blank"] } })
  })
})

describe('expected user', () => {
  it('sends the known session user on unsafe calls that are not exempt', async () => {
    serve(() => new HttpResponse(null, { status: 204 }))
    setExpectedUser(userId)

    await sessionFetch(post(protectedUrl))
    await sessionFetch(new Request(new URL(protectedUrl, window.location.origin)))

    expect(seen[0]?.expectedUser).toBe(userId)
    // Safe methods carry neither header.
    expect(seen[1]).toMatchObject({ method: 'GET', expectedUser: null, token: null })
  })

  it('sends exactly one value, replacing any caller-set header', async () => {
    serve(() => new HttpResponse(null, { status: 204 }))
    setExpectedUser(userId)
    const request = post(protectedUrl)
    request.headers.set(expectedUserHeader, 'someone-else')

    await sessionFetch(request)

    expect(seen[0]?.expectedUser).toBe(userId)
  })

  it('omits the header while the session user is unknown', async () => {
    serve(() => new HttpResponse(null, { status: 204 }))

    await sessionFetch(post(protectedUrl))

    expect(seen[0]?.expectedUser).toBeNull()
    expect(seen[0]?.token).toBe('token-1')
  })

  it.each([...expectedUserExemptions])('omits the header on the exempt endpoint %s', async (endpoint) => {
    serve(() => new HttpResponse(null, { status: 204 }))
    setExpectedUser(userId)
    const [method = '', path = ''] = endpoint.split(' ')

    await sessionFetch(new Request(new URL(path, window.location.origin), { method, body: method === 'DELETE' ? null : '{}' }))

    expect(seen[0]).toMatchObject({ method, path, expectedUser: null, token: 'token-1' })
  })

  it('sends sign-out without the header, with the antiforgery token, even while anonymous', async () => {
    serve(() => new HttpResponse(null, { status: 204 }))

    const outcome = await signOutSession()

    expect(outcome).toEqual({ ok: true, data: undefined })
    expect(seen[0]).toMatchObject({ method: 'DELETE', path: '/app-api/account/session', expectedUser: null, token: 'token-1' })
  })

  it('resends the identical body and headers, expected user included, after an antiforgery rejection', async () => {
    serve((_request, index) => (index === 0 ? problem(400, 'urn:grimoire:problem:antiforgery') : new HttpResponse(null, { status: 204 })))
    setExpectedUser(userA)

    await sessionFetch(post(protectedUrl, { change: 'name', value: 'Bolt' }))

    expect(seen).toHaveLength(2)
    expect(seen[1]?.body).toBe(seen[0]?.body)
    expect(seen.map((entry) => entry.expectedUser)).toEqual([userA, userA])
    expect(seen.map((entry) => entry.contentType)).toEqual(['application/json', 'application/json'])
    // Only the token differs: it was fetched again after the rejection.
    expect(seen.map((entry) => entry.token)).toEqual(['token-1', 'token-2'])
  })

  it('keeps the user the request was made for when the user switches while the token loads', async () => {
    let releaseToken: () => void = () => undefined
    const tokenGate = new Promise<void>((resolve) => {
      releaseToken = resolve
    })
    serve((_request, index) => (index === 0 ? problem(400, 'urn:grimoire:problem:antiforgery') : new HttpResponse(null, { status: 204 })))
    server.use(
      http.get(antiforgeryUrl, async () => {
        tokenFetches += 1
        issued += 1
        const token = `token-${String(issued)}`
        await tokenGate
        return HttpResponse.json({ token, headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' })
      }),
    )
    setExpectedUser(userA)

    const sent = sessionFetch(post(protectedUrl))
    // Session status reports user B while the first token fetch is still pending.
    setExpectedUser(userB)
    releaseToken()
    await sent

    expect(seen.map((entry) => entry.expectedUser)).toEqual([userA, userA])
  })

  it('signals principal-changed without retrying it', async () => {
    serve(() => problem(409, 'urn:grimoire:problem:principal-changed'))
    setExpectedUser(userA)
    let signals = 0
    const stop = onPrincipalChanged(() => {
      signals += 1
    })

    await sessionFetch(post(protectedUrl))
    stop()

    expect(signals).toBe(1)
    expect(seen).toHaveLength(1)
  })

  it('does not signal principal-changed for another 409', async () => {
    serve(() => problem(409, 'urn:grimoire:problem:example-conflict'))
    let signals = 0
    const stop = onPrincipalChanged(() => {
      signals += 1
    })

    await sessionFetch(post(protectedUrl))
    stop()

    expect(signals).toBe(0)
  })

  it('raises neither signal for a refused product event', async () => {
    serve((_, index) =>
      index === 0 ? problem(409, 'urn:grimoire:problem:principal-changed') : problem(401, 'urn:grimoire:problem:unauthenticated'),
    )
    setExpectedUser(userA)
    let signals = 0
    const stopChanged = onPrincipalChanged(() => {
      signals += 1
    })
    const stopExpired = onSessionExpired(() => {
      signals += 1
    })

    const refused = await sessionFetch(post('/app-api/analytics/events'))
    const expired = await sessionFetch(post('/app-api/analytics/events'))
    stopChanged()
    stopExpired()

    expect([refused.status, expired.status]).toEqual([409, 401])
    expect(signals).toBe(0)
  })

  it('never retries principal-changed and does not refetch the token for it', async () => {
    serve(() => problem(409, 'urn:grimoire:problem:principal-changed'))
    setExpectedUser(userId)

    const response = await sessionFetch(post(protectedUrl))

    expect(response.status).toBe(409)
    expect(seen).toHaveLength(1)
    expect(tokenFetches).toBe(1)
  })
})

describe('session-expired signal', () => {
  it('fires on a 401 from any app API except session status', async () => {
    serve(() => problem(401, 'urn:grimoire:problem:unauthenticated'))
    let signals = 0
    const stop = onSessionExpired(() => {
      signals += 1
    })

    await sessionFetch(new Request(new URL('/app-api/catalog/mtg/cards', window.location.origin)))
    await sessionFetch(new Request(new URL('/app-api/account/session', window.location.origin)))
    stop()
    await sessionFetch(new Request(new URL('/app-api/catalog/mtg/cards', window.location.origin)))

    expect(signals).toBe(1)
  })

  it('does not treat a failed password sign-in as session expiry', async () => {
    serve(() => problem(401, 'urn:grimoire:problem:invalid-credentials'))
    let signals = 0
    const stop = onSessionExpired(() => {
      signals += 1
    })

    const response = await sessionFetch(post('/app-api/account/password-sessions', { email: 'a@example.test', password: 'x' }))
    stop()

    expect(response.status).toBe(401)
    expect(signals).toBe(0)
  })

  it('leaves requests outside the app API untouched', async () => {
    server.use(
      http.post('/health/live', ({ request }) => {
        seen.push({ method: request.method, path: '/health/live', token: request.headers.get('X-XSRF-TOKEN'), expectedUser: request.headers.get(expectedUserHeader), contentType: null, body: '' })
        return new HttpResponse(null, { status: 401 })
      }),
    )
    setExpectedUser(userId)
    let signals = 0
    const stop = onSessionExpired(() => {
      signals += 1
    })

    await sessionFetch(post('/health/live'))
    stop()

    expect(seen[0]).toMatchObject({ token: null, expectedUser: null })
    expect(tokenFetches).toBe(0)
    expect(signals).toBe(0)
  })
})
