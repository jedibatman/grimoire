import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import { forgetAntiforgeryToken } from '@/api'
import { announce } from '@/shared/announcer'
import { holdLinkToken, takeLinkToken } from '@/shared/linkTokenHolder'

import AppShell from './AppShell.vue'
import { ownedCountsHandler } from './collectionFixtures'
import { createAppRouter } from './router'
import { loadRouteViews, loadShellSlots } from './routeViews'
import { pressSignOut } from './shellTesting'

/**
 * The browser fetches a new antiforgery token after every sign-in, sign-out, or user switch.
 *
 * The server here binds each token to the user the session had when the token was issued and
 * refuses a token bound to anyone else, as the real server does. The client's single
 * rejection-retry would still get a stale-token request through, so the page alone cannot show a
 * regression: each test checks the exact order of token fetches and unsafe sends instead. A
 * fresh token must be fetched before the next unsafe request, and that request must be sent once.
 */

const userA = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
const userB = '7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d'
const names = new Map<string | null, string>([
  [null, 'anonymous'],
  [userA, 'A'],
  [userB, 'B'],
])

/** The session user id, or `null` when anonymous. */
let session: string | null = null
/** Every issued token and the user it is bound to. */
const issued = new Map<string, string | null>()
/** Token fetches and unsafe sends, in the order the server saw them. */
const log: string[] = []

const sessionEmails = new Map<string, string>([
  [userA, 'a@example.test'],
  [userB, 'b@example.test'],
])

function problem(status: number, type: string) {
  return HttpResponse.json({ type, title: 'Problem', status }, { status, headers: { 'Content-Type': 'application/problem+json' } })
}

const server = setupServer(
  http.get('/app-api/account/session', () =>
    HttpResponse.json(
      session === null
        ? { authenticated: false, providers: [] }
        : { authenticated: true, userId: session, email: sessionEmails.get(session) ?? null, recentAuthenticationExpiresAt: null, providers: [] },
    ),
  ),
  http.get('/app-api/account/antiforgery', () => {
    const token = `token-${String(issued.size + 1)}`
    issued.set(token, session)
    log.push(`fetch ${token} for ${names.get(session) ?? '?'}`)
    return HttpResponse.json({ token, headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' })
  }),
  http.get('/app-api/catalog/mtg/cards', () =>
    HttpResponse.json({ data: [], meta: { page: 1, page_size: 20, total_entries: 0, total_pages: 0, has_more: false, next_page: null, mode: 'browse' } }),
  ),
  // The collection's extras read the owner's counts on a signed-in catalog page.
  ownedCountsHandler(),
)

/** Serves an unsafe endpoint that refuses a token not bound to the current session user. */
function serveUnsafe(method: 'post' | 'delete', path: string, respond: () => Response) {
  server.use(
    http[method](path, ({ request }) => {
      const token = request.headers.get('X-XSRF-TOKEN')
      const bound = token !== null && issued.has(token) && issued.get(token) === session
      log.push(`${request.method} ${path} with ${token ?? 'no token'}: ${bound ? 'accepted' : 'rejected'}`)
      return bound ? respond() : problem(400, 'urn:grimoire:problem:antiforgery')
    }),
  )
}

function tokenFetches() {
  return log.filter((entry) => entry.startsWith('fetch ')).length
}

const histories: RouterHistory[] = []

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['catalog', 'check-email', 'log-in', 'magic-link-confirm'])
await loadShellSlots()
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
afterEach(() => {
  cleanup()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  session = null
  issued.clear()
  log.length = 0
  forgetAntiforgeryToken()
  takeLinkToken('magic-link')
  void announce('')
})
afterAll(() => server.close())

async function renderApp(path: string) {
  window.history.replaceState(null, '', path)
  const history = createWebHistory('/')
  histories.push(history)
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const router = createAppRouter(history, queryClient)
  render(AppShell, { global: { plugins: [router, [VueQueryPlugin, { queryClient }]] } })
  await router.isReady()
  return { router, queryClient }
}

describe('antiforgery token rotation', () => {
  it('fetches a new token after a magic-link sign-in instead of reusing the anonymous one', async () => {
    serveUnsafe('post', '/app-api/account/magic-links/consume', () => {
      session = userA
      return HttpResponse.json({ userId: userA, next: '/catalog/mtg/cards' })
    })
    serveUnsafe('delete', '/app-api/account/session', () => {
      session = null
      return new HttpResponse(null, { status: 204 })
    })
    holdLinkToken('magic-link', 'tok_abc')
    await renderApp('/users/log-in/confirm')

    await fireEvent.click(await screen.findByRole('button', { name: 'Keep me signed in on this device' }))
    await screen.findByRole('heading', { level: 1, name: 'MTG Catalog' })
    expect(tokenFetches()).toBe(1)

    // The next unsafe request after sign-in.
    await pressSignOut()
    await screen.findByRole('heading', { level: 1, name: 'Sign In Or Create Your Account' })

    expect(log).toEqual([
      'fetch token-1 for anonymous',
      'POST /app-api/account/magic-links/consume with token-1: accepted',
      'fetch token-2 for A',
      'DELETE /app-api/account/session with token-2: accepted',
    ])
    expect(tokenFetches()).toBe(2)
  })

  it('fetches a new token after sign-out instead of reusing the signed-in one', async () => {
    session = userA
    serveUnsafe('delete', '/app-api/account/session', () => {
      session = null
      return new HttpResponse(null, { status: 204 })
    })
    serveUnsafe('post', '/app-api/account/access-requests', () => new HttpResponse(null, { status: 202 }))
    await renderApp('/catalog/mtg/cards')
    await screen.findByRole('heading', { level: 1, name: 'MTG Catalog' })

    await pressSignOut()
    await screen.findByRole('heading', { level: 1, name: 'Sign In Or Create Your Account' })
    expect(tokenFetches()).toBe(1)

    // The next unsafe request after sign-out.
    await fireEvent.update(screen.getByLabelText('Email'), 'reader@example.test')
    await fireEvent.click(screen.getByRole('button', { name: 'Email Me A Sign-In Link' }))
    await screen.findByRole('heading', { level: 1, name: 'Check Your Email' })

    expect(log).toEqual([
      'fetch token-1 for A',
      'DELETE /app-api/account/session with token-1: accepted',
      'fetch token-2 for anonymous',
      'POST /app-api/account/access-requests with token-2: accepted',
    ])
    expect(tokenFetches()).toBe(2)
  })

  it('fetches a new token after session status reports a different user', async () => {
    session = userA
    let refuse = true
    serveUnsafe('post', '/app-api/account/access-requests', () =>
      refuse ? problem(503, 'urn:grimoire:problem:identity-unavailable') : new HttpResponse(null, { status: 202 }),
    )
    await renderApp('/users/log-in')
    expect((await screen.findByLabelText<HTMLInputElement>('Email')).value).toBe('a@example.test')

    // A request as A caches a token bound to A; the refusal keeps the page in place.
    await fireEvent.click(screen.getByRole('button', { name: 'Email Me A Sign-In Link' }))
    await waitFor(() =>
      expect(screen.getByRole('alert').textContent?.trim()).toBe('Sign-in is unavailable right now. Try again in a moment.'),
    )
    expect(tokenFetches()).toBe(1)

    // Another tab signs in as B; a focus recheck finds the switch and remounts the view.
    session = userB
    window.dispatchEvent(new Event('focus'))
    await waitFor(() => expect(screen.getByLabelText<HTMLInputElement>('Email').value).toBe('b@example.test'))
    expect(tokenFetches()).toBe(1)

    // The next unsafe request after the switch.
    refuse = false
    await fireEvent.click(screen.getByRole('button', { name: 'Email Me A Sign-In Link' }))
    await screen.findByRole('heading', { level: 1, name: 'Check Your Email' })

    expect(log).toEqual([
      'fetch token-1 for A',
      'POST /app-api/account/access-requests with token-1: accepted',
      'fetch token-2 for B',
      'POST /app-api/account/access-requests with token-2: accepted',
    ])
    expect(tokenFetches()).toBe(2)
  })
})
