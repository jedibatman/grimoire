import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'

import { expectedUserHeader, forgetAntiforgeryToken, setExpectedUser } from './client'
import { lookupProductAccess, updateProductAccess, type ProductAccessSubject } from './index'

const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
const accountId = '5b6c7d8e-9f0a-4b1c-8d2e-3f4a5b6c7d8e'

const subject: ProductAccessSubject = {
  userId: accountId,
  email: 'collector@example.test',
  productTier: 'free',
  capabilities: [],
  isAdministrator: false,
}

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

describe('product-access adapter requests', () => {
  it('posts the lookup email in the body, never the URL, with the request protection headers', async () => {
    setExpectedUser(userId)
    serve(() => HttpResponse.json(subject))

    expect(await lookupProductAccess('  Collector@Example.test ')).toEqual({ ok: true, data: subject })
    expect(seen).toEqual([
      {
        method: 'POST',
        path: '/app-api/admin/product-access/lookup',
        token: 'token-1',
        expectedUser: userId,
        contentType: 'application/json',
        body: JSON.stringify({ email: '  Collector@Example.test ' }),
      },
    ])
  })

  it('patches the tier and administrator status for the user id', async () => {
    setExpectedUser(userId)
    const updated = { ...subject, productTier: 'premium', capabilities: ['analytics'], actorAdministratorRemoved: false }
    serve(() => HttpResponse.json(updated))

    expect(await updateProductAccess(accountId, { productTier: 'premium', isAdministrator: false })).toEqual({ ok: true, data: updated })
    expect(seen).toEqual([
      {
        method: 'PATCH',
        path: `/app-api/admin/product-access/users/${accountId}`,
        token: 'token-1',
        expectedUser: userId,
        contentType: 'application/json',
        body: JSON.stringify({ productTier: 'premium', isAdministrator: false }),
      },
    ])
  })

  it('reports a self-demotion', async () => {
    serve(() => HttpResponse.json({ ...subject, userId, isAdministrator: false, actorAdministratorRemoved: true }))

    const outcome = await updateProductAccess(userId, { productTier: 'free', isAdministrator: false })
    expect(outcome).toMatchObject({ ok: true, data: { actorAdministratorRemoved: true } })
  })

  it('reads a success body that is not the subject as unreadable', async () => {
    serve(() => HttpResponse.json({ ...subject, capabilities: 'analytics' }))
    expect(await lookupProductAccess('collector@example.test')).toEqual({
      ok: false,
      problem: { kind: 'unexpected', status: 200, title: null, traceId: null },
    })

    server.resetHandlers()
    // An update answer without the self-demotion flag cannot say whether the console must close.
    serve(() => HttpResponse.json(subject))
    expect((await updateProductAccess(accountId, { productTier: 'free', isAdministrator: false })).ok).toBe(false)
  })
})

describe('product-access Problem types', () => {
  it('reads email validation under its key', async () => {
    serve(() => problem(400, 'urn:grimoire:problem:validation', { errors: { email: ['must have the @ sign and no spaces'] } }))
    expect(await lookupProductAccess('nope')).toMatchObject({
      ok: false,
      problem: { kind: 'validation', errors: { email: ['must have the @ sign and no spaces'] } },
    })
  })

  it('reads update validation under productTier and isAdministrator', async () => {
    serve(() =>
      problem(400, 'urn:grimoire:problem:validation', {
        errors: { isAdministrator: ['must leave at least one internal admin in the system'] },
      }),
    )
    expect(await updateProductAccess(userId, { productTier: 'free', isAdministrator: false })).toMatchObject({
      ok: false,
      problem: { kind: 'validation', errors: { isAdministrator: ['must leave at least one internal admin in the system'] } },
    })
  })

  it('classifies account-not-found as not-found, on lookup and update', async () => {
    serve(() => problem(404, 'urn:grimoire:problem:account-not-found'))
    expect(await lookupProductAccess('missing@example.test')).toEqual({
      ok: false,
      problem: { kind: 'not-found', status: 404, title: 'Problem', traceId: 'trace-1' },
    })
    expect(await updateProductAccess(accountId, { productTier: 'free', isAdministrator: false })).toMatchObject({
      ok: false,
      problem: { kind: 'not-found' },
    })
  })

  it('classifies forbidden by its type', async () => {
    serve(() => problem(403, 'urn:grimoire:problem:forbidden'))
    expect(await lookupProductAccess('collector@example.test')).toEqual({
      ok: false,
      problem: { kind: 'forbidden', status: 403, title: 'Problem', traceId: 'trace-1' },
    })
    expect(await updateProductAccess(accountId, { productTier: 'free', isAdministrator: false })).toMatchObject({
      ok: false,
      problem: { kind: 'forbidden' },
    })
  })

  it('keeps a 403 without the forbidden type as the shared classification', async () => {
    serve(() => problem(403, null))
    expect(await lookupProductAccess('collector@example.test')).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
  })

  it('classifies an oversized body by its payload-too-large type', async () => {
    serve(() => problem(413, 'urn:grimoire:problem:payload-too-large'))
    expect(await lookupProductAccess('a'.repeat(20_000))).toMatchObject({ ok: false, problem: { kind: 'payload-too-large' } })
  })
})
