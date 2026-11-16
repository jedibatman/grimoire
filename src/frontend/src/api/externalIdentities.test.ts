import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'

import { expectedUserHeader, forgetAntiforgeryToken, setExpectedUser } from './client'
import { consumeExternalApproval, previewExternalApproval, unlinkExternalIdentity } from './index'

const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
const identityId = '5b6c7d8e-9f0a-4b1c-8d2e-3f4a5b6c7d8e'

interface Seen {
  method: string
  path: string
  search: string
  token: string | null
  expectedUser: string | null
  body: string
}

const seen: Seen[] = []
const antiforgery = () =>
  HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' })
const server = setupServer(http.get('/app-api/account/antiforgery', antiforgery))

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
    http.all('/app-api/account/*', async ({ request }) => {
      const url = new URL(request.url)
      if (url.pathname === '/app-api/account/antiforgery') {
        return antiforgery()
      }
      seen.push({
        method: request.method,
        path: url.pathname,
        search: url.search,
        token: request.headers.get('X-XSRF-TOKEN'),
        expectedUser: request.headers.get(expectedUserHeader),
        body: await request.text(),
      })
      return respond()
    }),
  )
}

function problem(status: number, type: string) {
  return HttpResponse.json({ type, title: 'Problem', status }, { status, headers: { 'Content-Type': 'application/problem+json' } })
}

describe('approval preview', () => {
  it('sends the token only in the body, without the expected user, and reads only the label', async () => {
    setExpectedUser(userId)
    serve(() => HttpResponse.json({ label: 'GitHub', issuer: 'ignored' }))

    expect(await previewExternalApproval({ token: 'tok' })).toEqual({ ok: true, data: { providerLabel: 'GitHub' } })
    expect(seen[0]).toMatchObject({
      method: 'POST',
      path: '/app-api/account/external-approvals/preview',
      search: '',
      token: 'token-1',
      expectedUser: null,
    })
    expect(JSON.parse(seen[0]?.body ?? '')).toEqual({ token: 'tok' })
  })

  it('reads a missing or blank label as unexpected', async () => {
    serve(() => HttpResponse.json({ label: '  ' }))
    const outcome = await previewExternalApproval({ token: 'tok' })
    expect(outcome.ok ? null : outcome.problem.kind).toBe('unexpected')
  })

  it.each([
    [() => problem(400, 'urn:grimoire:problem:invalid-link'), 'invalid-link'],
    [() => problem(429, 'urn:grimoire:problem:rate-limited'), 'rate-limited'],
    [() => problem(503, 'urn:grimoire:problem:identity-unavailable'), 'identity-unavailable'],
  ])('returns problem %# as a value', async (respond, kind) => {
    serve(respond)
    const outcome = await previewExternalApproval({ token: 'tok' })
    expect(outcome.ok ? null : outcome.problem.kind).toBe(kind)
  })
})

describe('approval consumption', () => {
  it('returns the signed-in user and next path, without the expected user', async () => {
    setExpectedUser(userId)
    serve(() => HttpResponse.json({ userId, next: '/catalog' }))

    expect(await consumeExternalApproval({ token: 'tok' })).toEqual({ ok: true, data: { userId, next: '/catalog' } })
    expect(seen[0]).toMatchObject({
      method: 'POST',
      path: '/app-api/account/external-approvals/consume',
      token: 'token-1',
      expectedUser: null,
    })
    expect(JSON.parse(seen[0]?.body ?? '')).toEqual({ token: 'tok' })
  })

  it('maps an identity owned elsewhere, or a provider already linked', async () => {
    serve(() => problem(409, 'urn:grimoire:problem:external-identity-unavailable'))
    const outcome = await consumeExternalApproval({ token: 'tok' })
    expect(outcome.ok ? null : outcome.problem.kind).toBe('external-identity-unavailable')
  })
})

describe('unlink', () => {
  it('deletes the identity with antiforgery and the expected user', async () => {
    setExpectedUser(userId)
    serve(() => new HttpResponse(null, { status: 204 }))

    expect(await unlinkExternalIdentity({ id: identityId })).toEqual({ ok: true, data: undefined })
    expect(seen[0]).toMatchObject({
      method: 'DELETE',
      path: `/app-api/account/external-identities/${identityId}`,
      token: 'token-1',
      expectedUser: userId,
    })
  })

  it.each([
    [() => problem(409, 'urn:grimoire:problem:last-sign-in-method'), 'last-sign-in-method'],
    [() => problem(403, 'urn:grimoire:problem:reauthentication-required'), 'reauthentication-required'],
    [() => problem(409, 'urn:grimoire:problem:principal-changed'), 'principal-changed'],
    [() => problem(404, 'urn:grimoire:problem:external-identity-not-found'), 'not-found'],
    [() => problem(401, 'urn:grimoire:problem:unauthenticated'), 'unauthenticated'],
    [() => problem(400, 'urn:grimoire:problem:antiforgery'), 'antiforgery'],
  ])('returns problem %# as a value', async (respond, kind) => {
    serve(respond)
    const outcome = await unlinkExternalIdentity({ id: identityId })
    expect(outcome.ok ? null : outcome.problem.kind).toBe(kind)
  })
})
