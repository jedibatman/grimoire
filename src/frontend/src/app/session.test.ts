import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import { forgetAntiforgeryToken } from '@/api'
import { announce } from '@/shared/announcer'
import { holdLinkToken, takeLinkToken } from '@/shared/linkTokenHolder'
import { notices, notify } from '@/shared/notices'
import { fullPageNavigation } from '@/shared/returnNavigation'
import { reportPrincipalChanged } from '@/shared/session'

import AppShell from './AppShell.vue'
import { ownedCountsHandler } from './collectionFixtures'
import { createAppRouter } from './router'
import { loadRouteViews, loadShellSlots } from './routeViews'
import { findSignedIn, homeReadHandlers, openAccountMenu, pressSignOut } from './shellTesting'

const userA = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
const userB = '7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d'

type SessionState = { user: string; email: string | null } | null | 'unavailable'

let session: SessionState = null
// When set, session status waits for it, so a test can look at the page while a check is pending.
let sessionGate: Promise<void> | null = null
const calls: Array<{ method: string; path: string; body: string; token: string | null; expectedUser: string | null }> = []

function problem(status: number, type: string, headers: Record<string, string> = {}) {
  return HttpResponse.json(
    { type, title: 'Problem', status },
    { status, headers: { 'Content-Type': 'application/problem+json', ...headers } },
  )
}

const server = setupServer(
  http.get('/app-api/account/session', async () => {
    calls.push({ method: 'GET', path: '/app-api/account/session', body: '', token: null, expectedUser: null })
    if (sessionGate !== null) {
      await sessionGate
    }
    if (session === 'unavailable') {
      return problem(503, 'urn:grimoire:problem:identity-unavailable')
    }
    return HttpResponse.json(
      session === null
        ? { authenticated: false, providers: [] }
        : { authenticated: true, userId: session.user, email: session.email, recentAuthenticationExpiresAt: null, providers: [] },
    )
  }),
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  http.get('/app-api/catalog/mtg/cards', () => {
    calls.push({ method: 'GET', path: '/app-api/catalog/mtg/cards', body: '', token: null, expectedUser: null })
    return HttpResponse.json({ data: [], meta: { page: 1, page_size: 20, total_entries: 0, total_pages: 0, has_more: false, next_page: null, mode: 'browse' } })
  }),
  ...homeReadHandlers(),
  // The collection's extras read the owner's counts on a signed-in catalog page.
  ownedCountsHandler(),
)

/** Records an unsafe account call and answers it. */
function serveUnsafe(method: 'post' | 'delete', path: string, respond: () => Response) {
  server.use(
    http[method](path, async ({ request }) => {
      calls.push({
        method: request.method,
        path,
        body: await request.text(),
        token: request.headers.get('X-XSRF-TOKEN'),
        expectedUser: request.headers.get('X-Grimoire-Expected-User'),
      })
      return respond()
    }),
  )
}

const histories: RouterHistory[] = []

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['catalog', 'check-email', 'home', 'log-in', 'magic-link-confirm'])
await loadShellSlots()
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
afterEach(() => {
  cleanup()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  calls.length = 0
  session = null
  sessionGate = null
  forgetAntiforgeryToken()
  takeLinkToken('magic-link')
  // The announcer is app-wide state; start each test from silence.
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

function sessionCalls() {
  return calls.filter((call) => call.path === '/app-api/account/session' && call.method === 'GET').length
}

function announcer() {
  return screen.getByTestId('app-announcer')
}

function url() {
  return new URL(window.location.href)
}

/** The notice with this text shows in the Notices region, with this tone, and leaves by itself or stays. */
async function expectNotice(text: string, tone: 'success' | 'failure', leaves: 'timed' | 'stays'): Promise<void> {
  await waitFor(() => expect(notices.value.find((notice) => notice.text === text)).toMatchObject({ tone, timed: leaves === 'timed' }))
  const shown = await within(await screen.findByRole('region', { name: 'Notices' })).findByText(text)
  expect(shown.closest('[data-tone]')?.getAttribute('data-tone')).toBe(tone)
}

function noticeTexts(): string[] {
  return notices.value.map((notice) => notice.text)
}

describe('unified access request', () => {
  it('requests a link with the safe return path and keeps it on check-email', async () => {
    serveUnsafe('post', '/app-api/account/access-requests', () => new HttpResponse(null, { status: 202 }))
    await renderApp('/users/log-in?returnUrl=%2Fcatalog%2Fmtg%2Fcards%3Fq%3Dbolt&reason=sign-in-required')

    expect(await screen.findByText('Sign in to open that page.')).toBeTruthy()
    await fireEvent.update(screen.getByLabelText('Email'), ' reader@example.test ')
    await fireEvent.click(screen.getByRole('button', { name: 'Email Me A Sign-In Link' }))

    const heading = await screen.findByRole('heading', { level: 1, name: 'Check Your Email' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(url().pathname).toBe('/users/check-email')
    expect(url().searchParams.get('returnUrl')).toBe('/catalog/mtg/cards?q=bolt')
    const request = calls.find((call) => call.path === '/app-api/account/access-requests')
    expect(JSON.parse(request?.body ?? '')).toEqual({ email: 'reader@example.test', returnUrl: '/catalog/mtg/cards?q=bolt' })
    expect(request?.token).toBe('token-1')
    expect(request?.expectedUser).toBeNull()
  })

  it('keeps the busy submit button focusable and ignores a second click', async () => {
    let release: () => void = () => undefined
    const released = new Promise<void>((resolve) => {
      release = resolve
    })
    server.use(
      http.post('/app-api/account/access-requests', async () => {
        calls.push({ method: 'POST', path: '/app-api/account/access-requests', body: '', token: null, expectedUser: null })
        await released
        return problem(503, 'urn:grimoire:problem:identity-unavailable')
      }),
    )
    await renderApp('/users/log-in')
    await fireEvent.update(screen.getByLabelText('Email'), 'reader@example.test')
    const button = screen.getByRole('button', { name: 'Email Me A Sign-In Link' })
    button.focus()

    await fireEvent.click(button)
    await waitFor(() => expect(button.getAttribute('aria-disabled')).toBe('true'))
    // Screen readers hear the progress, not only a dimmed button.
    await waitFor(() => expect(announcer().textContent?.trim()).toBe('Sending your sign-in link…'))
    // Progress is spoken only.
    expect(noticeTexts()).toEqual([])
    await fireEvent.click(button)
    // A disabled button would drop focus to the body in a real browser; this one stays focusable.
    expect(button.hasAttribute('disabled')).toBe(false)
    release()

    await waitFor(() => expect(screen.getByRole('alert').textContent?.trim()).toBe('Sign-in is unavailable right now. Try again in a moment.'))
    expect(calls.filter((call) => call.method === 'POST')).toHaveLength(1)
    expect(document.activeElement).toBe(button)
  })

  it('falls back to an editable email when the signed-in status has none', async () => {
    session = { user: userA, email: null }
    await renderApp('/users/log-in')

    expect(await screen.findByRole('heading', { level: 1, name: 'Confirm It Is You' })).toBeTruthy()
    const input = screen.getByLabelText<HTMLInputElement>('Email')
    expect(input.readOnly).toBe(false)
    expect(input.value).toBe('')
  })

  it('applies nothing to the new user when the principal switched between form load and submit', async () => {
    session = { user: userA, email: 'a@example.test' }
    // The server refuses the request made for user A: it is user B now.
    serveUnsafe('post', '/app-api/account/access-requests', () => problem(409, 'urn:grimoire:problem:principal-changed'))
    await renderApp('/users/log-in')
    const loaded = await screen.findByLabelText<HTMLInputElement>('Email')
    expect(loaded.value).toBe('a@example.test')

    session = { user: userB, email: 'b@example.test' }
    await fireEvent.click(screen.getByRole('button', { name: 'Email Me A Sign-In Link' }))

    await waitFor(() =>
      expect(announcer().textContent?.trim()).toBe(
        'Your account changed in another tab, so nothing was saved. This page now shows the current account.',
      ),
    )
    await expectNotice(
      'Your account changed in another tab, so nothing was saved. This page now shows the current account.',
      'failure',
      'stays',
    )
    // The form for A is gone, not reused: a fresh view shows B, with no error or success carried over.
    expect(loaded.isConnected).toBe(false)
    expect(screen.getByLabelText<HTMLInputElement>('Email').value).toBe('b@example.test')
    expect(screen.getByRole('alert').textContent?.trim()).toBe('')
    expect(url().pathname).toBe('/users/log-in')
    expect(calls.filter((call) => call.method === 'POST')).toHaveLength(1)
  })

  it('says nothing was saved when the browser was signed out between form load and submit', async () => {
    session = { user: userA, email: 'a@example.test' }
    serveUnsafe('post', '/app-api/account/access-requests', () => problem(409, 'urn:grimoire:problem:principal-changed'))
    await renderApp('/users/log-in')
    await screen.findByLabelText<HTMLInputElement>('Email')

    session = null
    await fireEvent.click(screen.getByRole('button', { name: 'Email Me A Sign-In Link' }))

    await waitFor(() =>
      expect(announcer().textContent?.trim()).toBe("You're no longer signed in, so nothing was saved."),
    )
    await expectNotice("You're no longer signed in, so nothing was saved.", 'failure', 'stays')
    expect(noticeTexts()).toEqual(["You're no longer signed in, so nothing was saved."])
  })

  it('drops an unsafe return path from the query and the request', async () => {
    serveUnsafe('post', '/app-api/account/access-requests', () => new HttpResponse(null, { status: 202 }))
    await renderApp('/users/log-in?returnUrl=%2F%2Fevil.example')

    await fireEvent.update(screen.getByLabelText('Email'), 'reader@example.test')
    await fireEvent.click(screen.getByRole('button', { name: 'Email Me A Sign-In Link' }))

    await screen.findByRole('heading', { level: 1, name: 'Check Your Email' })
    expect(url().search).toBe('')
    expect(JSON.parse(calls.find((call) => call.method === 'POST')?.body ?? '')).toEqual({ email: 'reader@example.test' })
  })

  it('shows the server field error on the email field and focuses it', async () => {
    serveUnsafe('post', '/app-api/account/access-requests', () =>
      HttpResponse.json(
        { type: 'urn:grimoire:problem:validation', title: 'Invalid', status: 400, errors: { email: ['must have the @ sign and no spaces'] } },
        { status: 400, headers: { 'Content-Type': 'application/problem+json' } },
      ),
    )
    await renderApp('/users/log-in')

    await fireEvent.update(screen.getByLabelText('Email'), 'nope')
    await fireEvent.click(screen.getByRole('button', { name: 'Email Me A Sign-In Link' }))

    const error = await screen.findByText('must have the @ sign and no spaces')
    const input = screen.getByLabelText('Email')
    expect(error.id).toBe('access-email-error')
    expect(input.getAttribute('aria-invalid')).toBe('true')
    expect(input.getAttribute('aria-describedby')).toBe('access-email-error')
    await waitFor(() => expect(document.activeElement).toBe(input))
    expect(url().pathname).toBe('/users/log-in')
  })

  it.each([
    [() => problem(429, 'urn:grimoire:problem:rate-limited', { 'Retry-After': '30' }), 'Too many sign-in requests. Try again in 30 seconds.'],
    [() => problem(503, 'urn:grimoire:problem:identity-unavailable'), 'Sign-in is unavailable right now. Try again in a moment.'],
    [() => problem(400, 'urn:grimoire:problem:antiforgery'), 'This page expired. Reload it, then try again.'],
  ])('shows a form alert for problem %#', async (respond, message) => {
    serveUnsafe('post', '/app-api/account/access-requests', respond)
    await renderApp('/users/log-in')

    await fireEvent.update(screen.getByLabelText('Email'), 'reader@example.test')
    await fireEvent.click(screen.getByRole('button', { name: 'Email Me A Sign-In Link' }))

    await waitFor(() => expect(screen.getByRole('alert').textContent?.trim()).toBe(message))
    expect(url().pathname).toBe('/users/log-in')
  })

  it('reauthenticates a signed-in user with their own email, read-only', async () => {
    session = { user: userA, email: 'a@example.test' }
    await renderApp('/users/log-in?reason=reauthentication-required')

    expect(await screen.findByRole('heading', { level: 1, name: 'Confirm It Is You' })).toBeTruthy()
    const input = screen.getByLabelText<HTMLInputElement>('Email')
    expect(input.value).toBe('a@example.test')
    expect(input.readOnly).toBe(true)
  })

  it.each([
    ['sign-in', null, '/users/log-in', 'Sign In Or Create Your Account'],
    ['continue-authorization', null, '/users/log-in?continue=authorize', 'Continue Authorization'],
    ['reauthentication', { user: userA, email: 'a@example.test' }, '/users/log-in?reason=reauthentication-required', 'Confirm It Is You'],
  ] as const)('offers no password field in %s mode', async (_mode, signedIn, path, heading) => {
    session = signedIn
    await renderApp(path)

    expect(await screen.findByRole('heading', { level: 1, name: heading })).toBeTruthy()
    expect(screen.getByLabelText<HTMLInputElement>('Email').type).toBe('email')
    // Magic link only (the baseline has no password sign-in): no password input or copy anywhere.
    expect(document.querySelector('input[type="password"]')).toBeNull()
    expect(document.querySelector('input[autocomplete~="current-password"], input[autocomplete~="new-password"]')).toBeNull()
    expect(screen.queryByText(/password/i)).toBeNull()
  })
})

describe('magic-link confirmation', () => {
  it('signs in, clears and refetches session status, and follows next', async () => {
    serveUnsafe('post', '/app-api/account/magic-links/consume', () => {
      session = { user: userA, email: 'a@example.test' }
      return HttpResponse.json({ userId: userA, next: '/catalog/mtg/cards' })
    })
    holdLinkToken('magic-link', 'tok_abc')
    const { queryClient } = await renderApp('/users/log-in/confirm')
    queryClient.setQueryData(['left', 'over'], 'stale')
    const before = sessionCalls()

    await fireEvent.click(await screen.findByRole('button', { name: 'Keep me signed in on this device' }))

    expect(await screen.findByRole('heading', { level: 1, name: 'MTG Catalog' })).toBeTruthy()
    expect(url().pathname).toBe('/catalog/mtg/cards')
    expect(JSON.parse(calls.find((call) => call.method === 'POST')?.body ?? '')).toEqual({ token: 'tok_abc', remember: true })
    expect(sessionCalls()).toBeGreaterThan(before)
    expect(queryClient.getQueryData(['left', 'over'])).toBeUndefined()
    expect(await findSignedIn()).toBeTruthy()
  })

  it('shows "You are signed in." on the page an in-app return lands on, raised after the sign-in cleared the notices', async () => {
    serveUnsafe('post', '/app-api/account/magic-links/consume', () => {
      session = { user: userA, email: 'a@example.test' }
      return HttpResponse.json({ userId: userA, next: '/catalog/mtg/cards' })
    })
    holdLinkToken('magic-link', 'tok_abc')
    await renderApp('/users/log-in/confirm')
    const keep = await screen.findByRole('button', { name: 'Keep me signed in on this device' })
    notify({ tone: 'failure', text: 'A failure raised before the sign-in.' })

    await fireEvent.click(keep)
    // The progress message is spoken only.
    await waitFor(() => expect(announcer().textContent?.trim()).toBe('Signing in…'))
    expect(noticeTexts()).toEqual(['A failure raised before the sign-in.'])

    expect(await screen.findByRole('heading', { level: 1, name: 'MTG Catalog' })).toBeTruthy()
    await expectNotice('You are signed in.', 'success', 'timed')
    expect(noticeTexts()).toEqual(['You are signed in.'])
    await waitFor(() => expect(announcer().textContent?.trim()).toBe('You are signed in.'))
  })

  it('leaves by a full-page load when the sign-in returns to the authorization resume path', async () => {
    const assign = vi.spyOn(fullPageNavigation, 'assign').mockImplementation(() => undefined)
    serveUnsafe('post', '/app-api/account/magic-links/consume', () => {
      session = { user: userA, email: 'a@example.test' }
      return HttpResponse.json({ userId: userA, next: '/openid/authorize/continue' })
    })
    holdLinkToken('magic-link', 'tok_abc')
    await renderApp('/users/log-in/confirm')

    await fireEvent.click(await screen.findByRole('button', { name: 'Keep me signed in on this device' }))

    // The page reloads there, so the notice is lost with the rest of the page's memory.
    await waitFor(() => expect(assign).toHaveBeenCalledWith(new URL('/openid/authorize/continue', window.location.origin).href))
    assign.mockRestore()
  })

  it('offers nothing more, and no "Request A New Link", between success and leaving', async () => {
    serveUnsafe('post', '/app-api/account/magic-links/consume', () => {
      session = { user: userA, email: 'a@example.test' }
      return HttpResponse.json({ userId: userA, next: '/catalog/mtg/cards' })
    })
    holdLinkToken('magic-link', 'tok_abc')
    await renderApp('/users/log-in/confirm')
    const keep = await screen.findByRole('button', { name: 'Keep me signed in on this device' })
    let release: () => void = () => undefined
    sessionGate = new Promise<void>((resolve) => {
      release = resolve
    })

    await fireEvent.click(keep)

    expect(await screen.findByText('Signed in. Taking you on…')).toBeTruthy()
    expect(screen.queryByRole('link', { name: 'Request A New Link' })).toBeNull()
    expect(screen.queryByRole('button', { name: /sign/i })).toBeNull()
    sessionGate = null
    release()
    expect(await screen.findByRole('heading', { level: 1, name: 'MTG Catalog' })).toBeTruthy()
  })

  it('sends remember false for a one-time sign-in and refuses an unsafe next', async () => {
    serveUnsafe('post', '/app-api/account/magic-links/consume', () => {
      session = { user: userA, email: 'a@example.test' }
      return HttpResponse.json({ userId: userA, next: '//evil.example' })
    })
    holdLinkToken('magic-link', 'tok_abc')
    await renderApp('/users/log-in/confirm')

    await fireEvent.click(await screen.findByRole('button', { name: 'Sign in only this time' }))

    await waitFor(() => expect(url().pathname).toBe('/'))
    expect(JSON.parse(calls.find((call) => call.method === 'POST')?.body ?? '')).toEqual({ token: 'tok_abc', remember: false })
  })

  it('reports an invalid link in a focused alert and offers no second submit', async () => {
    serveUnsafe('post', '/app-api/account/magic-links/consume', () =>
      problem(400, 'urn:grimoire:problem:invalid-link'),
    )
    holdLinkToken('magic-link', 'tok_abc')
    await renderApp('/users/log-in/confirm')

    const button = await screen.findByRole('button', { name: 'Keep me signed in on this device' })
    button.focus()
    await fireEvent.click(button)

    const alert = await screen.findByRole('alert')
    expect(alert.textContent?.trim()).toBe('This link is invalid or it has expired. Request a new one.')
    await waitFor(() => expect(document.activeElement).toBe(alert))
    expect(screen.queryByRole('button', { name: /sign/i })).toBeNull()
    expect(screen.getByRole('link', { name: 'Request A New Link' }).getAttribute('href')).toBe('/users/log-in')
  })

  it('does not call a malformed-request 400 an invalid link', async () => {
    serveUnsafe('post', '/app-api/account/magic-links/consume', () =>
      problem(400, 'urn:grimoire:problem:validation'),
    )
    holdLinkToken('magic-link', 'tok_abc')
    await renderApp('/users/log-in/confirm')

    await fireEvent.click(await screen.findByRole('button', { name: 'Keep me signed in on this device' }))

    expect((await screen.findByRole('alert')).textContent?.trim()).toBe('Sign-in did not complete. Request a new link.')
  })

  it('keeps the link usable after the identity gate refuses it', async () => {
    serveUnsafe('post', '/app-api/account/magic-links/consume', () => problem(503, 'urn:grimoire:problem:identity-unavailable'))
    holdLinkToken('magic-link', 'tok_abc')
    await renderApp('/users/log-in/confirm')

    await fireEvent.click(await screen.findByRole('button', { name: 'Keep me signed in on this device' }))

    expect((await screen.findByRole('alert')).textContent).toContain('Sign-in is unavailable right now.')
    expect(screen.getByRole('button', { name: 'Keep me signed in on this device' })).toBeTruthy()
  })

  it('offers a single sign-in button during reauthentication', async () => {
    session = { user: userA, email: 'a@example.test' }
    serveUnsafe('post', '/app-api/account/magic-links/consume', () => HttpResponse.json({ userId: userA, next: '/' }))
    holdLinkToken('magic-link', 'tok_abc')
    await renderApp('/users/log-in/confirm')
    await findSignedIn()

    expect(screen.queryByRole('button', { name: 'Keep me signed in on this device' })).toBeNull()
    await fireEvent.click(screen.getByRole('button', { name: 'Sign In' }))

    await waitFor(() => expect(url().pathname).toBe('/'))
    expect(JSON.parse(calls.find((call) => call.method === 'POST')?.body ?? '')).toEqual({ token: 'tok_abc', remember: false })
  })
})

describe('sign-out', () => {
  it('signs out from the header, clears state, and returns to sign-in', async () => {
    session = { user: userA, email: 'a@example.test' }
    serveUnsafe('delete', '/app-api/account/session', () => {
      session = null
      return new HttpResponse(null, { status: 204 })
    })
    const { queryClient } = await renderApp('/catalog/mtg/cards')
    await screen.findByRole('heading', { level: 1, name: 'MTG Catalog' })
    await waitFor(() => expect(queryClient.getQueryCache().findAll({ queryKey: ['catalog'] }).length).toBeGreaterThan(0))

    await pressSignOut()

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign In Or Create Your Account' })).toBeTruthy()
    expect(url().pathname).toBe('/users/log-in')
    const signOut = calls.find((call) => call.method === 'DELETE')
    expect(signOut).toMatchObject({ token: 'token-1', expectedUser: null })
    expect(queryClient.getQueryCache().findAll({ queryKey: ['catalog'] })).toHaveLength(0)
    await waitFor(() => expect(announcer().textContent?.trim()).toBe('You are signed out.'))
    // Raised after the sign-out cleared the notices, and still showing on the sign-in page. The
    // progress message "Signing out…" was spoken only.
    await expectNotice('You are signed out.', 'success', 'timed')
    expect(noticeTexts()).toEqual(['You are signed out.'])
    expect(screen.queryByRole('button', { name: 'Account' })).toBeNull()
  })

  it('moves focus to the heading when signing out from reauthentication on the same route', async () => {
    session = { user: userA, email: 'a@example.test' }
    serveUnsafe('delete', '/app-api/account/session', () => {
      session = null
      return new HttpResponse(null, { status: 204 })
    })
    await renderApp('/users/log-in?reason=reauthentication-required')
    await screen.findByRole('heading', { level: 1, name: 'Confirm It Is You' })
    const signOut = within(await openAccountMenu()).getByRole('button', { name: 'Sign Out' })
    signOut.focus()

    await fireEvent.click(signOut)

    const heading = await screen.findByRole('heading', { level: 1, name: 'Sign In Or Create Your Account' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(signOut.isConnected).toBe(false)
  })

  it('stays put and announces when sign-out fails', async () => {
    session = { user: userA, email: 'a@example.test' }
    serveUnsafe('delete', '/app-api/account/session', () => problem(503, 'urn:grimoire:problem:identity-unavailable'))
    await renderApp('/catalog/mtg/cards')
    await screen.findByRole('heading', { level: 1, name: 'MTG Catalog' })

    await pressSignOut()

    await waitFor(() => expect(announcer().textContent?.trim()).toBe('Sign-out did not complete. Try again.'))
    await expectNotice('Sign-out did not complete. Try again.', 'failure', 'stays')
    expect(noticeTexts()).toEqual(['Sign-out did not complete. Try again.'])
    expect(url().pathname).toBe('/catalog/mtg/cards')
  })
})

describe('session changes from elsewhere', () => {
  it('redirects a session-only view to sign-in when another tab signed out', async () => {
    session = { user: userA, email: 'a@example.test' }
    await renderApp('/catalog/mtg/cards?q=bolt')
    await screen.findByRole('heading', { level: 1, name: 'MTG Catalog' })

    session = null
    window.dispatchEvent(new Event('focus'))

    await waitFor(() => expect(url().pathname).toBe('/users/log-in'))
    expect(url().searchParams.get('reason')).toBe('session-expired')
    expect(url().searchParams.get('returnUrl')).toBe('/catalog/mtg/cards?q=bolt')
    // One announcement: the sign-in page's own status says why, so the app announcer stays quiet.
    await waitFor(() =>
      expect(screen.getByRole('status').textContent?.trim()).toBe('Your session ended. Sign in again to continue.'),
    )
    expect(announcer().textContent?.trim()).toBe('')
  })

  it('redirects after a catalog 401 once session status confirms the browser is anonymous', async () => {
    session = { user: userA, email: 'a@example.test' }
    server.use(
      http.get('/app-api/catalog/mtg/cards', () => {
        session = null
        return problem(401, 'urn:grimoire:problem:unauthenticated')
      }),
    )
    await renderApp('/catalog/mtg/cards')

    await waitFor(() => expect(url().pathname).toBe('/users/log-in'))
    expect(url().searchParams.get('reason')).toBe('session-expired')
  })

  it('remounts the view and announces when the user changes, so no form survives', async () => {
    session = { user: userA, email: 'a@example.test' }
    await renderApp('/users/log-in')
    const before = await screen.findByLabelText<HTMLInputElement>('Email')
    expect(before.value).toBe('a@example.test')
    before.focus()

    session = { user: userB, email: 'b@example.test' }
    window.dispatchEvent(new Event('focus'))

    await waitFor(() => expect(announcer().textContent?.trim()).toBe(
      'The signed-in account changed in another tab. This page now shows the current account.',
    ))
    await expectNotice('The signed-in account changed in another tab. This page now shows the current account.', 'success', 'stays')
    const after = screen.getByLabelText<HTMLInputElement>('Email')
    // The remount itself: the old view's elements left the document and new ones replaced them.
    expect(before.isConnected).toBe(false)
    expect(after).not.toBe(before)
    expect(after.value).toBe('b@example.test')
    expect(calls.some((call) => call.method === 'POST')).toBe(false)
    // Focus was in the replaced form: it moves to the new view's heading, not the body.
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1 })))
  })

  it('drops a half-typed anonymous form when another tab signs in', async () => {
    await renderApp('/users/log-in')
    const draft = await screen.findByLabelText<HTMLInputElement>('Email')
    await fireEvent.update(draft, 'draft@example.test')
    draft.focus()
    const heading = screen.getByRole('heading', { level: 1 })

    session = { user: userA, email: 'a@example.test' }
    window.dispatchEvent(new Event('focus'))

    await waitFor(() => expect(heading.isConnected).toBe(false))
    expect(draft.isConnected).toBe(false)
    expect(screen.getByLabelText<HTMLInputElement>('Email').value).toBe('a@example.test')
    await waitFor(() =>
      expect(announcer().textContent?.trim()).toBe('You are signed in. This page now shows your account.'),
    )
    await expectNotice('You are signed in. This page now shows your account.', 'success', 'timed')
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1 })))
  })

  it("says the browser is no longer signed in on a page that needs no session, and keeps saying it", async () => {
    session = { user: userA, email: 'a@example.test' }
    await renderApp('/')
    await findSignedIn()

    session = null
    window.dispatchEvent(new Event('focus'))

    await waitFor(() => expect(announcer().textContent?.trim()).toBe("You're no longer signed in."))
    await expectNotice("You're no longer signed in.", 'success', 'stays')
    expect(url().pathname).toBe('/')
  })

  it('does not act on a sign-in request that returns after the view was replaced', async () => {
    let release: () => void = () => undefined
    const released = new Promise<void>((resolve) => {
      release = resolve
    })
    server.use(
      http.post('/app-api/account/access-requests', async () => {
        calls.push({ method: 'POST', path: '/app-api/account/access-requests', body: '', token: null, expectedUser: null })
        await released
        return new HttpResponse(null, { status: 202 })
      }),
    )
    await renderApp('/users/log-in')
    await fireEvent.update(await screen.findByLabelText('Email'), 'reader@example.test')
    await fireEvent.click(screen.getByRole('button', { name: 'Email Me A Sign-In Link' }))
    await waitFor(() => expect(calls.some((call) => call.method === 'POST')).toBe(true))
    const heading = screen.getByRole('heading', { level: 1 })

    // Another tab signs in while the request is in flight; the view remounts for that user.
    session = { user: userA, email: 'a@example.test' }
    window.dispatchEvent(new Event('focus'))
    await waitFor(() => expect(heading.isConnected).toBe(false))
    release()

    await waitFor(() =>
      expect(announcer().textContent?.trim()).toBe('You are signed in. This page now shows your account.'),
    )
    await new Promise((resolve) => setTimeout(resolve, 20))
    expect(url().pathname).toBe('/users/log-in')
    expect(screen.getByRole('heading', { level: 1, name: 'Confirm It Is You' })).toBeTruthy()
  })

  it('keeps a signed-in view mounted through one failed recheck, and recovers in place', async () => {
    session = { user: userA, email: 'a@example.test' }
    await renderApp('/catalog/mtg/cards')
    const heading = await screen.findByRole('heading', { level: 1, name: 'MTG Catalog' })

    session = 'unavailable'
    window.dispatchEvent(new Event('focus'))

    const notice = await screen.findByTestId('session-check')
    expect(notice.textContent).toContain('Grimoire could not confirm your session. This page is unchanged.')
    await waitFor(() =>
      expect(announcer().textContent?.trim()).toBe(
        'Grimoire could not confirm your session. This page is unchanged; check again to retry.',
      ),
    )
    // The inline session notice is the visible message: no action notice beside it.
    expect(noticeTexts()).toEqual([])
    expect(heading.isConnected).toBe(true)
    expect(screen.getByRole('button', { name: 'Account' })).toBeTruthy()
    expect(url().pathname).toBe('/catalog/mtg/cards')

    session = { user: userA, email: 'a@example.test' }
    const checkAgain = screen.getByRole('button', { name: 'Check Again' })
    checkAgain.focus()
    await fireEvent.click(checkAgain)

    await waitFor(() => expect(screen.queryByTestId('session-check')).toBeNull())
    expect(heading.isConnected).toBe(true)
    await waitFor(() => expect(document.activeElement).toBe(heading))
  })

  it('refetches on pageshow from the back-forward cache only', async () => {
    session = { user: userA, email: 'a@example.test' }
    await renderApp('/')
    await findSignedIn()
    const before = sessionCalls()

    window.dispatchEvent(Object.assign(new Event('pageshow'), { persisted: false }))
    expect(sessionCalls()).toBe(before)

    session = null
    window.dispatchEvent(Object.assign(new Event('pageshow'), { persisted: true }))
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Account' })).toBeNull())
    expect(sessionCalls()).toBe(before + 1)
  })

  it('leaves check-email for the return path when a link signed this browser in elsewhere', async () => {
    await renderApp('/users/check-email?returnUrl=%2Fcatalog%2Fmtg%2Fcards')
    await screen.findByRole('heading', { level: 1, name: 'Check Your Email' })
    // The shell takes an anonymous baseline on mount.
    await waitFor(() => expect(sessionCalls()).toBe(1))

    session = { user: userA, email: 'a@example.test' }
    window.dispatchEvent(new Event('focus'))

    expect(await screen.findByRole('heading', { level: 1, name: 'MTG Catalog' })).toBeTruthy()
    expect(url().pathname).toBe('/catalog/mtg/cards')
    await waitFor(() => expect(announcer().textContent?.trim()).toBe('You are signed in.'))
    await expectNotice('You are signed in.', 'success', 'timed')
  })

  it('treats principal-changed with no visible switch as a change: remount and announce', async () => {
    session = { user: userA, email: 'a@example.test' }
    await renderApp('/users/log-in')
    const before = await screen.findByLabelText<HTMLInputElement>('Email')
    before.focus()

    await reportPrincipalChanged()

    await waitFor(() => expect(announcer().textContent?.trim()).toBe(
      'Your account changed in another tab, so nothing was saved. Check the page and try again.',
    ))
    await expectNotice('Your account changed in another tab, so nothing was saved. Check the page and try again.', 'failure', 'stays')
    expect(screen.getByLabelText('Email')).not.toBe(before)
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1 })))
  })

  it('announces and remounts once for principal-changed responses that arrive together', async () => {
    session = { user: userA, email: 'a@example.test' }
    await renderApp('/users/log-in')
    await screen.findByLabelText('Email')
    await waitFor(() => expect(sessionCalls()).toBe(1))
    const texts: string[] = []
    const watcher = new MutationObserver(() => {
      const text = announcer().textContent?.trim() ?? ''
      if (text !== '') {
        texts.push(text)
      }
    })
    watcher.observe(announcer(), { childList: true, characterData: true, subtree: true })

    const first = reportPrincipalChanged()
    const second = reportPrincipalChanged()
    expect(second).toBe(first)
    await Promise.all([first, second])
    await waitFor(() => expect(texts).toHaveLength(1))
    await new Promise((resolve) => setTimeout(resolve, 20))
    watcher.disconnect()

    expect(texts).toEqual(['Your account changed in another tab, so nothing was saved. Check the page and try again.'])
    expect(noticeTexts()).toEqual(['Your account changed in another tab, so nothing was saved. Check the page and try again.'])
    expect(sessionCalls()).toBe(2)
  })

  it('still remounts and announces for principal-changed when no status ever succeeded', async () => {
    session = 'unavailable'
    await renderApp('/users/log-in')
    const before = await screen.findByLabelText<HTMLInputElement>('Email')
    before.focus()

    session = { user: userA, email: 'a@example.test' }
    await reportPrincipalChanged()

    await waitFor(() => expect(announcer().textContent?.trim()).toBe(
      'Your account changed in another tab, so nothing was saved. Check the page and try again.',
    ))
    expect(before.isConnected).toBe(false)
    expect(screen.getByLabelText<HTMLInputElement>('Email').value).toBe('a@example.test')
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1 })))
  })

  it('redirects a session-only view for principal-changed with no baseline when the browser is anonymous', async () => {
    session = 'unavailable'
    await renderApp('/catalog/mtg/cards')
    await screen.findByRole('button', { name: 'Try Again' })

    session = null
    await reportPrincipalChanged()

    await waitFor(() => expect(url().pathname).toBe('/users/log-in'))
    // No status had succeeded, so this is the shell's unavailable state resolving: the same
    // redirect the guard makes.
    expect(url().searchParams.get('reason')).toBe('sign-in-required')
    expect(url().searchParams.get('returnUrl')).toBe('/catalog/mtg/cards')
    expect(calls.some((call) => call.path === '/app-api/catalog/mtg/cards')).toBe(false)
  })

  it('says the session could not be confirmed when the principal-changed check fails', async () => {
    session = { user: userA, email: 'a@example.test' }
    await renderApp('/users/log-in')
    const before = await screen.findByLabelText<HTMLInputElement>('Email')

    session = 'unavailable'
    await reportPrincipalChanged()

    const couldNotConfirm = 'Grimoire could not confirm your session, so nothing was saved. Check again to retry.'
    await waitFor(() => expect(announcer().textContent?.trim()).toBe(couldNotConfirm))
    await new Promise((resolve) => setTimeout(resolve, 20))
    // Not overwritten by the inline notice's own announcement or an "account changed" message.
    expect(announcer().textContent?.trim()).toBe(couldNotConfirm)
    expect(screen.getByTestId('session-check')).toBeTruthy()
    // The inline notice does not say that nothing was saved; the action notice does.
    await expectNotice(couldNotConfirm, 'failure', 'stays')
    expect(noticeTexts()).toEqual([couldNotConfirm])
    expect(before.isConnected).toBe(false)
  })
})

describe('action notices', () => {
  function noticeStack() {
    return screen.queryByRole('region', { name: 'Notices' })
  }

  it('renders the stack after main and before the footer, outside the routed view', async () => {
    await renderApp('/')
    await screen.findByRole('heading', { level: 1 })
    expect(noticeStack()).toBeNull()

    notify({ tone: 'failure', text: 'You do not have access to that page.' })

    const stack = await screen.findByRole('region', { name: 'Notices' })
    expect(stack.previousElementSibling).toBe(screen.getByRole('main'))
    expect(stack.nextElementSibling).toBe(screen.getByRole('contentinfo'))
    expect(announcer().closest('[data-testid="notice-stack"]')).toBeNull()
    await waitFor(() => expect(announcer().textContent?.trim()).toBe('You do not have access to that page.'))
  })

  it('still shows a notice raised before a redirect on the page the redirect lands on', async () => {
    session = { user: userA, email: 'a@example.test' }
    const { router } = await renderApp('/')
    const before = await screen.findByRole('heading', { level: 1 })

    notify({ tone: 'failure', text: 'You do not have access to that page.' })
    await router.replace('/catalog/mtg/cards')

    await waitFor(() => expect(before.isConnected).toBe(false))
    expect(url().pathname).toBe('/catalog/mtg/cards')
    const stack = await screen.findByRole('region', { name: 'Notices' })
    expect(stack.textContent).toContain('You do not have access to that page.')
    // The redirect's own focus move is untouched: the notice took no focus.
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1 })))
  })

  it('drops a notice raised for the user before when the signed-in user changes', async () => {
    session = { user: userA, email: 'a@example.test' }
    await renderApp('/users/log-in')
    await screen.findByLabelText<HTMLInputElement>('Email')
    notify({ tone: 'failure', text: 'A failure the user before was told about.' })
    notify({ tone: 'success', text: 'Removed Sol Ring from the deck.', key: 'deck-undo', action: { kind: 'undo', run: () => Promise.resolve() } })
    expect((await screen.findByRole('region', { name: 'Notices' })).textContent).toContain('Removed Sol Ring from the deck.')

    session = { user: userB, email: 'b@example.test' }
    window.dispatchEvent(new Event('focus'))

    // The message about the change itself is raised after the clear.
    await waitFor(() => expect(announcer().textContent?.trim()).toBe(
      'The signed-in account changed in another tab. This page now shows the current account.',
    ))
    expect(screen.queryByText('A failure the user before was told about.')).toBeNull()
    expect(screen.queryByText('Removed Sol Ring from the deck.')).toBeNull()
    expect(screen.queryByRole('button', { name: 'Undo' })).toBeNull()
    // The change's own notice shows, alone.
    await expectNotice('The signed-in account changed in another tab. This page now shows the current account.', 'success', 'stays')
    expect(noticeTexts()).toEqual(['The signed-in account changed in another tab. This page now shows the current account.'])
  })
})

describe('identity unavailable', () => {
  it('does not block public routes', async () => {
    session = 'unavailable'
    await renderApp('/users/log-in')

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign In Or Create Your Account' })).toBeTruthy()
  })

  it('replaces a protected view on the first check, and Try Again restores it with focus on its heading', async () => {
    session = 'unavailable'
    await renderApp('/catalog/mtg/cards')
    const tryAgain = await screen.findByRole('button', { name: 'Try Again' })
    expect(screen.getByRole('heading', { level: 1, name: 'Sign-In Is Unavailable' })).toBeTruthy()

    session = { user: userA, email: 'a@example.test' }
    tryAgain.focus()
    await fireEvent.click(tryAgain)

    const heading = await screen.findByRole('heading', { level: 1, name: 'MTG Catalog' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(announcer().textContent?.trim()).not.toBe('Still unavailable. Try again in a moment.')
  })

  it('Try Again that finds the browser signed out goes to sign-in without mounting the protected view', async () => {
    session = 'unavailable'
    await renderApp('/catalog/mtg/cards?q=bolt')
    const tryAgain = await screen.findByRole('button', { name: 'Try Again' })
    const focusTargets: Element[] = []
    const onFocus = (event: FocusEvent) => {
      if (event.target instanceof Element) {
        focusTargets.push(event.target)
      }
    }
    document.addEventListener('focusin', onFocus)

    session = null
    tryAgain.focus()
    focusTargets.length = 0
    await fireEvent.click(tryAgain)

    const heading = await screen.findByRole('heading', { level: 1, name: 'Sign In Or Create Your Account' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    await new Promise((resolve) => setTimeout(resolve, 20))
    document.removeEventListener('focusin', onFocus)

    expect(url().searchParams.get('reason')).toBe('sign-in-required')
    expect(url().searchParams.get('returnUrl')).toBe('/catalog/mtg/cards?q=bolt')
    expect(calls.some((call) => call.path === '/app-api/catalog/mtg/cards')).toBe(false)
    // Focus moved once, straight to the sign-in heading.
    expect(new Set(focusTargets)).toEqual(new Set([heading]))
  })

  it.each([
    ['focus', () => window.dispatchEvent(new Event('focus'))],
    ['pageshow', () => window.dispatchEvent(Object.assign(new Event('pageshow'), { persisted: true }))],
  ])('leaves the unavailable state for sign-in when a %s recheck finds the browser signed out', async (_name, recheck) => {
    session = 'unavailable'
    await renderApp('/catalog/mtg/cards?q=bolt')
    await screen.findByRole('heading', { level: 1, name: 'Sign-In Is Unavailable' })

    // Identity recovers; this browser has no session.
    session = null
    recheck()

    const heading = await screen.findByRole('heading', { level: 1, name: 'Sign In Or Create Your Account' })
    expect(url().pathname).toBe('/users/log-in')
    expect(url().searchParams.get('reason')).toBe('sign-in-required')
    expect(url().searchParams.get('returnUrl')).toBe('/catalog/mtg/cards?q=bolt')
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(screen.queryByRole('button', { name: 'Try Again' })).toBeNull()
    expect(calls.some((call) => call.path === '/app-api/catalog/mtg/cards')).toBe(false)
  })
})
