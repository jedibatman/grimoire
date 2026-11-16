import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'

import { expectedUserHeader, forgetAntiforgeryToken, setExpectedUser } from './client'
import { confirmEmailChange, getAccountSettings, requestEmailChange, signInWithPassword, updateLocale } from './index'

const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'

interface Seen {
  method: string
  path: string
  token: string | null
  expectedUser: string | null
  body: string
}

const seen: Seen[] = []
const server = setupServer(
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
)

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
    http.all('/app-api/account/:rest*', async ({ request }) => {
      const path = new URL(request.url).pathname
      if (path === '/app-api/account/antiforgery') {
        return HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' })
      }
      seen.push({
        method: request.method,
        path,
        token: request.headers.get('X-XSRF-TOKEN'),
        expectedUser: request.headers.get(expectedUserHeader),
        body: await request.text(),
      })
      return respond()
    }),
  )
}

function problem(status: number, type: string, extra: Record<string, unknown> = {}) {
  return HttpResponse.json({ type, title: 'Problem', status, ...extra }, { status, headers: { 'Content-Type': 'application/problem+json' } })
}

describe('settings read', () => {
  it('reads the email and locale', async () => {
    serve(() => HttpResponse.json({ email: 'a@example.test', locale: 'en-GB', identities: [], linkableProviders: [] }))
    expect(await getAccountSettings()).toEqual({
      ok: true,
      data: { email: 'a@example.test', locale: 'en-GB', identities: [], linkableProviders: [] },
    })
    expect(seen[0]).toMatchObject({ method: 'GET', path: '/app-api/account/settings', token: null, expectedUser: null })
  })

  it('reads an unknown locale as the en-US default', async () => {
    serve(() => HttpResponse.json({ email: 'a@example.test', locale: 'fr-FR' }))
    expect(await getAccountSettings()).toEqual({
      ok: true,
      data: { email: 'a@example.test', locale: 'en-US', identities: [], linkableProviders: [] },
    })
  })

  it('reads linked identities and linkable providers, keeping only well-formed entries', async () => {
    const id = '5b6c7d8e-9f0a-4b1c-8d2e-3f4a5b6c7d8e'
    serve(() =>
      HttpResponse.json({
        email: 'a@example.test',
        locale: 'en-US',
        identities: [
          { id, provider: 'github', label: 'GitHub', email: 'octo@example.test' },
          { id: `${id}-2`, provider: 'gitlab', label: '', email: null },
          { provider: 'nameless' },
          'garbage',
        ],
        linkableProviders: [{ slug: 'google', label: 'Google' }, { slug: 'bare' }, { label: 'No slug' }, null],
      }),
    )
    expect(await getAccountSettings()).toEqual({
      ok: true,
      data: {
        email: 'a@example.test',
        locale: 'en-US',
        identities: [
          { id, provider: 'github', label: 'GitHub', email: 'octo@example.test' },
          { id: `${id}-2`, provider: 'gitlab', label: 'gitlab', email: null },
        ],
        linkableProviders: [
          { slug: 'google', label: 'Google' },
          { slug: 'bare', label: 'bare' },
        ],
      },
    })
  })

  it('treats a read without an email as unexpected', async () => {
    serve(() => HttpResponse.json({ locale: 'en-US' }))
    const outcome = await getAccountSettings()
    expect(outcome.ok).toBe(false)
    expect(outcome.ok ? null : outcome.problem.kind).toBe('unexpected')
  })

  it('classifies the recency problem', async () => {
    serve(() => problem(403, 'urn:grimoire:problem:reauthentication-required'))
    const outcome = await getAccountSettings()
    expect(outcome.ok ? null : outcome.problem).toMatchObject({ kind: 'reauthentication-required', status: 403 })
  })

  it('reads an HTML success (the shell) as unexpected, and an HTML error by its status', async () => {
    serve(() => new HttpResponse('<!doctype html>', { status: 200, headers: { 'Content-Type': 'text/html' } }))
    expect((await getAccountSettings()).ok).toBe(false)

    server.resetHandlers()
    serve(() => new HttpResponse('<!doctype html>', { status: 401, headers: { 'Content-Type': 'text/html' } }))
    const outcome = await getAccountSettings()
    expect(outcome.ok ? null : outcome.problem.kind).toBe('unauthenticated')
  })

  it('rejects only on abort', async () => {
    serve(() => HttpResponse.json({ email: 'a@example.test', locale: 'en-US' }))
    const controller = new AbortController()
    controller.abort()
    await expect(getAccountSettings({ signal: controller.signal })).rejects.toThrow()
  })
})

describe('settings mutations', () => {
  it('requests an email change with antiforgery and the expected user', async () => {
    setExpectedUser(userId)
    serve(() => new HttpResponse(null, { status: 202 }))
    expect(await requestEmailChange({ email: 'new@example.test' })).toEqual({ ok: true, data: undefined })
    expect(seen[0]).toMatchObject({ method: 'POST', path: '/app-api/account/email-changes', token: 'token-1', expectedUser: userId })
    expect(JSON.parse(seen[0]?.body ?? '')).toEqual({ email: 'new@example.test' })
  })

  it('saves the locale with antiforgery and the expected user', async () => {
    setExpectedUser(userId)
    serve(() => new HttpResponse(null, { status: 204 }))
    expect((await updateLocale({ locale: 'en-GB' })).ok).toBe(true)
    expect(seen[0]).toMatchObject({ method: 'PUT', path: '/app-api/account/locale', token: 'token-1', expectedUser: userId })
    expect(JSON.parse(seen[0]?.body ?? '')).toEqual({ locale: 'en-GB' })
  })

  it('confirms an email change without the expected user, an exempt endpoint', async () => {
    setExpectedUser(userId)
    serve(() => new HttpResponse(null, { status: 204 }))
    expect((await confirmEmailChange({ token: 'tok' })).ok).toBe(true)
    expect(seen[0]).toMatchObject({ method: 'POST', path: '/app-api/account/email-changes/consume', token: 'token-1', expectedUser: null })
    expect(JSON.parse(seen[0]?.body ?? '')).toEqual({ token: 'tok' })
  })

  it.each([
    [() => problem(400, 'urn:grimoire:problem:validation', { errors: { email: ['did not change'] } }), 'validation'],
    [() => problem(400, 'urn:grimoire:problem:invalid-link'), 'invalid-link'],
    [() => problem(403, 'urn:grimoire:problem:reauthentication-required'), 'reauthentication-required'],
    [() => problem(409, 'urn:grimoire:problem:principal-changed'), 'principal-changed'],
    [() => problem(503, 'urn:grimoire:problem:identity-unavailable'), 'identity-unavailable'],
  ])('returns problem %# as a value', async (respond, kind) => {
    serve(respond)
    const outcome = await requestEmailChange({ email: 'new@example.test' })
    expect(outcome.ok ? null : outcome.problem.kind).toBe(kind)
  })

  it('signs in by password without the expected user, and reads a failure as invalid credentials', async () => {
    setExpectedUser(userId)
    serve(() => problem(401, 'urn:grimoire:problem:invalid-credentials'))
    const outcome = await signInWithPassword({ email: 'a@example.test', password: 'pw', remember: true, returnUrl: '//evil.example' })

    expect(outcome.ok ? null : outcome.problem).toMatchObject({ kind: 'invalid-credentials', status: 401 })
    expect(seen[0]).toMatchObject({ method: 'POST', path: '/app-api/account/password-sessions', token: 'token-1', expectedUser: null })
    // An unsafe return path is not sent.
    expect(JSON.parse(seen[0]?.body ?? '')).toEqual({ email: 'a@example.test', password: 'pw', remember: true })
  })

  it('keeps validation messages by field', async () => {
    serve(() => problem(400, 'urn:grimoire:problem:validation', { errors: { email: ['did not change'] } }))
    const outcome = await requestEmailChange({ email: 'a@example.test' })
    expect(outcome.ok ? null : outcome.problem).toMatchObject({ kind: 'validation', errors: { email: ['did not change'] } })
  })
})
