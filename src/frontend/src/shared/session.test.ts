import { QueryClient } from '@tanstack/vue-query'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { h } from 'vue'
import { createMemoryHistory, createRouter } from 'vue-router'

import { forgetAntiforgeryToken } from '@/api'

import { notices } from './notices'
import { beforeSignOutTimeoutMs, ensureSession, installSession, onBeforeSignOut, signOut } from './session'

const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
const events: string[] = []
let signedIn = true

const server = setupServer(
  http.get('/app-api/account/session', () =>
    HttpResponse.json(
      signedIn
        ? { authenticated: true, userId, email: 'player@example.test', recentAuthenticationExpiresAt: null, providers: [] }
        : { authenticated: false, providers: [] },
    ),
  ),
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  http.delete('/app-api/account/session', () => {
    events.push('sign-out')
    signedIn = false
    return new HttpResponse(null, { status: 204 })
  }),
)

const Placeholder = { render: () => h('h1', 'Page') }

const disposers: (() => void)[] = []

/** Registers a pre-sign-out task, removed again after the test. */
function register(task: () => Promise<unknown>): () => void {
  const dispose = onBeforeSignOut(task)
  disposers.push(dispose)
  return dispose
}

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
beforeEach(async () => {
  events.length = 0
  signedIn = true
  forgetAntiforgeryToken()
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: Placeholder },
      { path: '/users/log-in', name: 'log-in', component: Placeholder },
    ],
  })
  installSession(router, new QueryClient({ defaultOptions: { queries: { retry: false } } }))
  await ensureSession()
})
afterEach(() => {
  disposers.splice(0).forEach((dispose) => dispose())
  vi.useRealTimers()
  server.resetHandlers()
})
afterAll(() => server.close())

describe('sign-out', () => {
  it('finishes registered work while still signed in, then signs out', async () => {
    register(async () => {
      events.push('task started')
      await Promise.resolve()
      events.push('task finished')
    })

    await expect(signOut()).resolves.toBe(true)

    expect(events).toEqual(['task started', 'task finished', 'sign-out'])
    // The outcome is a notice; the progress message "Signing out…" is not.
    expect(notices.value.map(({ tone, text, timed }) => ({ tone, text, timed }))).toEqual([
      { tone: 'success', text: 'You are signed out.', timed: true },
    ])
  })

  it('raises a failure that stays when sign-out does not complete', async () => {
    server.use(
      http.delete('/app-api/account/session', () =>
        HttpResponse.json(
          { type: 'urn:grimoire:problem:identity-unavailable', title: 'Problem', status: 503 },
          { status: 503, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    )

    await expect(signOut()).resolves.toBe(false)

    expect(notices.value.map(({ tone, text, timed }) => ({ tone, text, timed }))).toEqual([
      { tone: 'failure', text: 'Sign-out did not complete. Try again.', timed: false },
    ])
  })

  it('signs out after a failed task, and after the bound when a task never settles', async () => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] })
    register(() => Promise.reject(new Error('lost')))
    register(() => new Promise(() => undefined))

    const signingOut = signOut()
    await vi.advanceTimersByTimeAsync(beforeSignOutTimeoutMs - 1)
    expect(events).toEqual([])
    await vi.advanceTimersByTimeAsync(1)

    await expect(signingOut).resolves.toBe(true)
    expect(events).toEqual(['sign-out'])
  })

  it('does not run a task that was removed', async () => {
    const task = vi.fn(() => Promise.resolve())
    const dispose = register(task)
    dispose()

    await expect(signOut()).resolves.toBe(true)

    expect(task).not.toHaveBeenCalled()
    expect(events).toEqual(['sign-out'])
  })
})
