import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'
import { createMemoryHistory, createWebHistory, type RouterHistory } from 'vue-router'

import { forgetAntiforgeryToken } from '@/api'
import { announce } from '@/shared/announcer'
import { holdLinkToken, holdsLinkToken, takeLinkToken } from '@/shared/linkTokenHolder'

import AppShell from './AppShell.vue'
import { stripColdLoadLinkToken } from './linkTokens'
import { createAppRouter } from './router'
import { loadRouteViews } from './routeViews'
import { homeReadHandlers, openAccountMenu } from './shellTesting'

const userA = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
const userB = '7a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d'
const token = 'Zm9vYmFyYmF6cXV4cXV1eGNvcmdlZ3JhdWx0Z2FycGx5'

interface SignedIn {
  user: string
  email: string
  /** Minutes until the ten-minute window closes; negative when it already has. */
  recentFor: number | null
}

let session: SignedIn | null = null
/** How far this browser's clock runs ahead of the server's (negative: behind). */
let browserClockAheadMs = 0
let sendDateHeader = true
let sessionUnavailable = false
let settings = { email: 'a@example.test', locale: 'en-GB' }
let settingsResponse: (() => Response) | null = null
const calls: Array<{ method: string; path: string; body: string; token: string | null; expectedUser: string | null }> = []

function problem(status: number, type: string, extra: Record<string, unknown> = {}, headers: Record<string, string> = {}) {
  return HttpResponse.json(
    { type, title: 'Problem', status, ...extra },
    { status, headers: { 'Content-Type': 'application/problem+json', ...headers } },
  )
}

function signedIn(user = userA, email = 'a@example.test', recentFor: number | null = 9): SignedIn {
  return { user, email, recentFor }
}

const server = setupServer(
  http.get('/app-api/account/session', () => {
    calls.push({ method: 'GET', path: '/app-api/account/session', body: '', token: null, expectedUser: null })
    if (sessionUnavailable) {
      return problem(503, 'urn:grimoire:problem:identity-unavailable')
    }
    if (session === null) {
      return HttpResponse.json({ authenticated: false, providers: [] })
    }
    // The server's own clock, which a skewed browser clock does not share.
    const serverNow = Date.now() - browserClockAheadMs
    return HttpResponse.json(
      {
        authenticated: true,
        userId: session.user,
        email: session.email,
        recentAuthenticationExpiresAt:
          session.recentFor === null ? null : new Date(serverNow + session.recentFor * 60_000).toISOString(),
        providers: [],
      },
      { headers: sendDateHeader ? { Date: new Date(serverNow).toUTCString() } : {} },
    )
  }),
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  http.get('/app-api/account/settings', () => {
    calls.push({ method: 'GET', path: '/app-api/account/settings', body: '', token: null, expectedUser: null })
    if (settingsResponse !== null) {
      return settingsResponse()
    }
    if (session === null) {
      return problem(401, 'urn:grimoire:problem:unauthenticated')
    }
    return HttpResponse.json({ ...settings, identities: [], linkableProviders: [] })
  }),
  http.get('/app-api/catalog/mtg/cards', () =>
    HttpResponse.json({ data: [], meta: { page: 1, page_size: 20, total_entries: 0, total_pages: 0, has_more: false, next_page: null, mode: 'browse' } }),
  ),
  ...homeReadHandlers(),
)

/** Records an unsafe account call and answers it. */
function serveUnsafe(method: 'post' | 'put', path: string, respond: () => Response | Promise<Response>) {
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
await loadRouteViews(['email-change-confirm', 'home', 'log-in', 'magic-link-confirm', 'settings'])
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
  browserClockAheadMs = 0
  sendDateHeader = true
  sessionUnavailable = false
  settings = { email: 'a@example.test', locale: 'en-GB' }
  settingsResponse = null
  forgetAntiforgeryToken()
  takeLinkToken('email-change')
  takeLinkToken('magic-link')
  void announce('')
})
afterAll(() => server.close())

async function renderApp(path: string) {
  window.history.replaceState(null, '', path)
  // As main.ts does: a token leaves the address before the history or router reads it.
  stripColdLoadLinkToken()
  const history = createWebHistory('/')
  histories.push(history)
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const router = createAppRouter(history, queryClient)
  render(AppShell, { global: { plugins: [router, [VueQueryPlugin, { queryClient }]] } })
  await router.isReady()
  return { router, queryClient }
}

function url() {
  return new URL(window.location.href)
}

function announcer() {
  return screen.getByTestId('app-announcer')
}

function unsafeCalls() {
  return calls.filter((call) => call.method !== 'GET')
}

/** The sign-in page's own status line, which says why the user is there. */
async function signInReason(text: string) {
  await waitFor(() => expect(url().pathname).toBe('/users/log-in'))
  await waitFor(() =>
    expect(screen.getAllByRole('status').map((element) => element.textContent?.trim())).toContain(text),
  )
}

async function openSettings() {
  const app = await renderApp('/users/settings')
  const field = await screen.findByLabelText<HTMLInputElement>('Email')
  return { ...app, field }
}

describe('settings route guard', () => {
  it('sends an anonymous browser to sign-in with settings as the return path', async () => {
    await renderApp('/users/settings')

    await waitFor(() => expect(url().pathname).toBe('/users/log-in'))
    expect(url().searchParams.get('returnUrl')).toBe('/users/settings')
    expect(url().searchParams.get('reason')).toBe('sign-in-required')
    expect(calls.some((call) => call.path === '/app-api/account/settings')).toBe(false)
  })

  it('sends a stale session to reauthentication without reading settings', async () => {
    session = signedIn(userA, 'a@example.test', -1)
    await renderApp('/users/settings')

    await signInReason('For your security, sign in again to continue.')
    expect(url().searchParams.get('returnUrl')).toBe('/users/settings')
    expect(url().searchParams.get('reason')).toBe('reauthentication-required')
    expect(screen.getByRole('heading', { level: 1 }).textContent?.trim()).toBe('Confirm It Is You')
    expect(screen.getByLabelText<HTMLInputElement>('Email').value).toBe('a@example.test')
    expect(calls.some((call) => call.path === '/app-api/account/settings')).toBe(false)
  })

  it('lets the server decide when session status has no recency expiry', async () => {
    session = signedIn(userA, 'a@example.test', null)
    await openSettings()
    expect(url().pathname).toBe('/users/settings')
  })

  it.each([
    ['ahead of', 30 * 60_000],
    ['behind', -30 * 60_000],
  ])('reaches settings with a browser clock %s the server while the window is open', async (_label, skew) => {
    browserClockAheadMs = skew
    session = signedIn(userA, 'a@example.test', 9)
    await openSettings()
    expect(url().pathname).toBe('/users/settings')
  })

  it('still sends a stale session to reauthentication with a browser clock behind the server', async () => {
    browserClockAheadMs = -30 * 60_000
    session = signedIn(userA, 'a@example.test', -1)
    await renderApp('/users/settings')

    await signInReason('For your security, sign in again to continue.')
    expect(url().searchParams.get('reason')).toBe('reauthentication-required')
  })

  it('lets the server decide when session status has no Date header', async () => {
    sendDateHeader = false
    session = signedIn(userA, 'a@example.test', -1)
    settingsResponse = () => problem(403, 'urn:grimoire:problem:reauthentication-required')
    await renderApp('/users/settings')

    // The browser does not judge on its own clock; the server's 403 sends the user on.
    await signInReason('For your security, sign in again to continue.')
    expect(calls.some((call) => call.path === '/app-api/account/settings')).toBe(true)
  })

  it('follows a reauthentication-required settings read to sign-in', async () => {
    session = signedIn()
    settingsResponse = () => problem(403, 'urn:grimoire:problem:reauthentication-required')
    await renderApp('/users/settings')

    await signInReason('For your security, sign in again to continue.')
    expect(url().searchParams.get('returnUrl')).toBe('/users/settings')
    expect(url().searchParams.get('reason')).toBe('reauthentication-required')
  })
})

describe('settings page', () => {
  it('shows the email, locale, and identities region under a focusable heading', async () => {
    session = signedIn()
    const { field } = await openSettings()

    const heading = screen.getByRole('heading', { level: 1, name: 'Account Settings' })
    expect(heading.getAttribute('tabindex')).toBe('-1')
    expect(field.value).toBe('a@example.test')
    expect(screen.getByLabelText<HTMLSelectElement>('Locale').value).toBe('en-GB')
    const identities = screen.getByTestId('identities-region')
    expect(identities.getAttribute('aria-labelledby')).toBe('identities-title')
    expect(screen.getByRole('heading', { level: 2, name: 'Linked Identities' }).getAttribute('tabindex')).toBe('-1')
    // No password form, enrollment, or change control anywhere (the baseline has none).
    expect(document.querySelector('input[type="password"]')).toBeNull()
    expect(screen.queryByText(/password/i)).toBeNull()
    expect(within(await openAccountMenu()).getByRole('link', { name: 'Settings' }).getAttribute('href')).toBe('/users/settings')
  })

  it('keeps every live region in the tree, empty, until text arrives', async () => {
    session = signedIn()
    await openSettings()

    const regions = [
      'settings-notice',
      'settings-load-error',
      'email-status',
      'email-error',
      'locale-status',
      'locale-error',
      'identities-status',
      'identities-error',
    ].map((id) => screen.getByTestId(id))
    for (const region of regions) {
      expect(region.textContent?.trim()).toBe('')
      expect(['status', 'alert']).toContain(region.getAttribute('role'))
    }
  })

  it('requests an email change, announces it in place, and keeps focus on the button', async () => {
    session = signedIn()
    serveUnsafe('post', '/app-api/account/email-changes', () => new HttpResponse(null, { status: 202 }))
    const { field } = await openSettings()

    await fireEvent.update(field, ' new@example.test ')
    const button = screen.getByRole('button', { name: 'Change Email' })
    button.focus()
    await fireEvent.click(button)

    await waitFor(() =>
      expect(screen.getByTestId('email-status').textContent?.trim()).toBe(
        'A link to confirm your email change has been sent to the new address.',
      ),
    )
    expect(document.activeElement).toBe(button)
    const request = unsafeCalls()[0]
    expect(request).toMatchObject({ method: 'POST', path: '/app-api/account/email-changes', token: 'token-1', expectedUser: userA })
    expect(JSON.parse(request?.body ?? '')).toEqual({ email: 'new@example.test' })
    // The account email is unchanged until the link is confirmed.
    expect(url().pathname).toBe('/users/settings')
  })

  it('keeps the busy button focusable, announces progress, and ignores a second submit', async () => {
    session = signedIn()
    let release: () => void = () => undefined
    const released = new Promise<void>((resolve) => {
      release = resolve
    })
    serveUnsafe('post', '/app-api/account/email-changes', async () => {
      await released
      return new HttpResponse(null, { status: 202 })
    })
    const { field } = await openSettings()
    await fireEvent.update(field, 'new@example.test')
    const button = screen.getByRole('button', { name: 'Change Email' })
    button.focus()

    await fireEvent.click(button)
    await waitFor(() => expect(button.getAttribute('aria-disabled')).toBe('true'))
    await waitFor(() => expect(announcer().textContent?.trim()).toBe('Sending a confirmation link…'))
    await fireEvent.click(button)
    expect(button.hasAttribute('disabled')).toBe(false)
    release()

    await waitFor(() => expect(button.getAttribute('aria-disabled')).toBeNull())
    expect(unsafeCalls()).toHaveLength(1)
    expect(document.activeElement).toBe(button)
  })

  it('shows a server field error on the email field and focuses it', async () => {
    session = signedIn()
    serveUnsafe('post', '/app-api/account/email-changes', () =>
      problem(400, 'urn:grimoire:problem:validation', { errors: { email: ['did not change'] } }),
    )
    const { field } = await openSettings()

    await fireEvent.click(screen.getByRole('button', { name: 'Change Email' }))

    const error = await screen.findByText('did not change')
    expect(error.id).toBe('settings-email-error')
    expect(field.getAttribute('aria-invalid')).toBe('true')
    expect(field.getAttribute('aria-describedby')).toBe('settings-email-error')
    await waitFor(() => expect(document.activeElement).toBe(field))
    expect(screen.getByTestId('email-status').textContent?.trim()).toBe('')
  })

  it.each([
    [() => problem(429, 'urn:grimoire:problem:rate-limited', {}, { 'Retry-After': '30' }), 'Too many requests. Try again in 30 seconds.'],
    [() => problem(503, 'urn:grimoire:problem:identity-unavailable'), 'Settings are unavailable right now. Nothing was saved. Try again in a moment.'],
    [() => problem(400, 'urn:grimoire:problem:antiforgery'), 'This page expired. Reload it, then try again.'],
  ])('shows a form alert for email problem %#', async (respond, message) => {
    session = signedIn()
    serveUnsafe('post', '/app-api/account/email-changes', respond)
    const { field } = await openSettings()
    await fireEvent.update(field, 'new@example.test')

    await fireEvent.click(screen.getByRole('button', { name: 'Change Email' }))

    await waitFor(() => expect(screen.getByTestId('email-error').textContent?.trim()).toBe(message))
    expect(field.getAttribute('aria-invalid')).toBeNull()
  })

  it('saves the locale and announces it in place', async () => {
    session = signedIn()
    serveUnsafe('put', '/app-api/account/locale', () => new HttpResponse(null, { status: 204 }))
    await openSettings()

    await fireEvent.update(screen.getByLabelText('Locale'), 'en-US')
    const button = screen.getByRole('button', { name: 'Save Locale' })
    button.focus()
    await fireEvent.click(button)

    await waitFor(() => expect(screen.getByTestId('locale-status').textContent?.trim()).toBe('Locale updated successfully.'))
    expect(document.activeElement).toBe(button)
    const request = unsafeCalls()[0]
    expect(request).toMatchObject({ method: 'PUT', path: '/app-api/account/locale', expectedUser: userA })
    expect(JSON.parse(request?.body ?? '')).toEqual({ locale: 'en-US' })
  })

  it('shows a locale field error and focuses the select', async () => {
    session = signedIn()
    serveUnsafe('put', '/app-api/account/locale', () =>
      problem(400, 'urn:grimoire:problem:validation', { errors: { Locale: ['is not supported'] } }),
    )
    await openSettings()

    await fireEvent.click(screen.getByRole('button', { name: 'Save Locale' }))

    const select = screen.getByLabelText('Locale')
    expect((await screen.findByText('is not supported')).id).toBe('settings-locale-error')
    expect(select.getAttribute('aria-invalid')).toBe('true')
    expect(select.getAttribute('aria-describedby')).toBe('settings-locale-error')
    await waitFor(() => expect(document.activeElement).toBe(select))
  })

  it('shows a load failure as an alert, and Try Again restores the page with focus on its heading', async () => {
    session = signedIn()
    settingsResponse = () => problem(503, 'urn:grimoire:problem:identity-unavailable')
    await renderApp('/users/settings')

    await waitFor(() =>
      expect(screen.getByTestId('settings-load-error').textContent?.trim()).toBe(
        'Settings are unavailable right now. Try again in a moment.',
      ),
    )
    expect(screen.queryByLabelText('Email')).toBeNull()
    const retry = screen.getByRole('button', { name: 'Try Again' })
    retry.focus()

    settingsResponse = null
    await fireEvent.click(retry)

    expect(await screen.findByLabelText('Email')).toBeTruthy()
    expect(screen.getByTestId('settings-load-error').textContent?.trim()).toBe('')
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1 })))
  })

  it('reads settings again on return after a failed read, but not after a good one', async () => {
    session = signedIn()
    settingsResponse = () => problem(503, 'urn:grimoire:problem:identity-unavailable')
    const { router } = await renderApp('/users/settings')
    await waitFor(() => expect(screen.getByTestId('settings-load-error').textContent?.trim()).not.toBe(''))
    const reads = () => calls.filter((call) => call.path === '/app-api/account/settings').length
    expect(reads()).toBe(1)

    // The failure is not kept: coming back asks the server again.
    settingsResponse = null
    await router.push('/')
    await router.push('/users/settings')
    expect(await screen.findByLabelText('Email', { exact: true })).toBeTruthy()
    expect(reads()).toBe(2)

    // A good read is kept for the rest of the visit.
    await router.push('/')
    await router.push('/users/settings')
    expect(await screen.findByLabelText('Email', { exact: true })).toBeTruthy()
    expect(reads()).toBe(2)
  })
})

describe('leaving settings says nothing was saved', () => {
  it('goes to reauthentication when a save is refused for recency', async () => {
    session = signedIn()
    serveUnsafe('post', '/app-api/account/email-changes', () => problem(403, 'urn:grimoire:problem:reauthentication-required'))
    const { field } = await openSettings()
    await fireEvent.update(field, 'new@example.test')

    await fireEvent.click(screen.getByRole('button', { name: 'Change Email' }))

    await signInReason('For your security, sign in again to continue. Nothing was saved, so make your change again afterward.')
    expect(url().searchParams.get('reason')).toBe('reauthentication-required-unsaved')
    expect(url().searchParams.get('returnUrl')).toBe('/users/settings')
    expect(unsafeCalls()).toHaveLength(1)
  })

  it('applies nothing to the new user when another tab switched accounts before the save', async () => {
    session = signedIn()
    serveUnsafe('put', '/app-api/account/locale', () => problem(409, 'urn:grimoire:problem:principal-changed'))
    const { field } = await openSettings()

    // Another tab signs in as B; this tab has not noticed yet.
    session = signedIn(userB, 'b@example.test')
    settings = { email: 'b@example.test', locale: 'en-US' }
    await fireEvent.update(screen.getByLabelText('Locale'), 'en-US')
    const save = screen.getByRole('button', { name: 'Save Locale' })
    save.focus()
    await fireEvent.click(save)

    await waitFor(() =>
      expect(announcer().textContent?.trim()).toBe(
        'Your account changed in another tab, so nothing was saved. This page now shows the current account.',
      ),
    )
    // The form for A is gone, not reused: a fresh view shows B, with nothing carried over.
    expect(field.isConnected).toBe(false)
    expect((await screen.findByLabelText<HTMLInputElement>('Email')).value).toBe('b@example.test')
    expect(screen.getByTestId('locale-status').textContent?.trim()).toBe('')
    expect(unsafeCalls()).toHaveLength(1)
    expect(unsafeCalls()[0]?.expectedUser).toBe(userA)
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1 })))
  })

  it('says nothing was saved when a refused save finds the browser signed out', async () => {
    session = signedIn()
    serveUnsafe('post', '/app-api/account/email-changes', () => {
      session = null
      return problem(409, 'urn:grimoire:problem:principal-changed')
    })
    const { field } = await openSettings()
    await fireEvent.update(field, 'new@example.test')

    await fireEvent.click(screen.getByRole('button', { name: 'Change Email' }))

    await signInReason('Your session ended, so nothing was saved. Sign in again to continue.')
    expect(url().searchParams.get('reason')).toBe('session-expired-unsaved')
    expect(url().searchParams.get('returnUrl')).toBe('/users/settings')
    // One announcement: the sign-in page's own status.
    expect(announcer().textContent?.trim()).not.toContain('signed in')
  })

  it('says nothing was saved when a save meets an ended session', async () => {
    session = signedIn()
    serveUnsafe('put', '/app-api/account/locale', () => {
      session = null
      return problem(401, 'urn:grimoire:problem:unauthenticated')
    })
    await openSettings()

    // An unchanged draft: the refused save alone makes the page unsaved.
    await fireEvent.click(screen.getByRole('button', { name: 'Save Locale' }))

    await signInReason('Your session ended, so nothing was saved. Sign in again to continue.')
    expect(url().searchParams.get('reason')).toBe('session-expired-unsaved')
  })

  it('says nothing was saved when the session ends elsewhere while a draft is open', async () => {
    session = signedIn()
    const { field } = await openSettings()
    await fireEvent.update(field, 'draft@example.test')

    session = null
    window.dispatchEvent(new Event('focus'))

    await signInReason('Your session ended, so nothing was saved. Sign in again to continue.')
    expect(url().searchParams.get('reason')).toBe('session-expired-unsaved')
  })

  it('says only that the session ended when no draft was open', async () => {
    session = signedIn()
    await openSettings()

    session = null
    window.dispatchEvent(new Event('focus'))

    await signInReason('Your session ended. Sign in again to continue.')
    expect(url().searchParams.get('reason')).toBe('session-expired')
  })

  it('forgets a refused save once a later save succeeds', async () => {
    session = signedIn()
    let refuse = true
    serveUnsafe('put', '/app-api/account/locale', () => {
      if (refuse) {
        refuse = false
        // Refused as signed out, though a recheck still finds the session.
        return problem(401, 'urn:grimoire:problem:unauthenticated')
      }
      return new HttpResponse(null, { status: 204 })
    })
    await openSettings()
    const save = screen.getByRole('button', { name: 'Save Locale' })

    await fireEvent.click(save)
    await waitFor(() =>
      expect(screen.getByTestId('locale-error').textContent?.trim()).toBe("You're no longer signed in, so nothing was saved."),
    )
    expect(url().pathname).toBe('/users/settings')

    await fireEvent.click(save)
    await waitFor(() => expect(screen.getByTestId('locale-status').textContent?.trim()).toBe('Locale updated successfully.'))

    // Nothing is unsaved now, so an ended session is reported plainly.
    session = null
    window.dispatchEvent(new Event('focus'))

    await signInReason('Your session ended. Sign in again to continue.')
    expect(url().searchParams.get('reason')).toBe('session-expired')
  })

  it('says nothing was saved when another tab switches accounts while a draft is open', async () => {
    session = signedIn()
    const { field } = await openSettings()
    await fireEvent.update(field, 'draft@example.test')
    field.focus()

    session = signedIn(userB, 'b@example.test')
    settings = { email: 'b@example.test', locale: 'en-US' }
    window.dispatchEvent(new Event('focus'))

    await waitFor(() =>
      expect(announcer().textContent?.trim()).toBe(
        'Your account changed in another tab, so nothing was saved. This page now shows the current account.',
      ),
    )
    expect(field.isConnected).toBe(false)
    expect((await screen.findByLabelText<HTMLInputElement>('Email')).value).toBe('b@example.test')
  })
})

describe('email-change confirmation', () => {
  it('takes the token from a cold load, confirms on submit, and returns to settings with a notice', async () => {
    session = signedIn()
    serveUnsafe('post', '/app-api/account/email-changes/consume', () => {
      session = signedIn(userA, 'new@example.test')
      settings = { email: 'new@example.test', locale: 'en-GB' }
      return new HttpResponse(null, { status: 204 })
    })
    await renderApp(`/users/settings/confirm-email/${token}`)

    expect(await screen.findByRole('heading', { level: 1, name: 'Confirm Email Change' })).toBeTruthy()
    expect(url().pathname).toBe('/users/settings/confirm-email')
    expect(JSON.stringify(window.history.state)).not.toContain(token)
    // A prefetch or render consumes nothing: only the button does.
    expect(unsafeCalls()).toHaveLength(0)

    await fireEvent.click(await screen.findByRole('button', { name: 'Confirm Email Change' }))

    const heading = await screen.findByRole('heading', { level: 1, name: 'Account Settings' })
    expect(url().pathname).toBe('/users/settings')
    await waitFor(() => expect(screen.getByTestId('settings-notice').textContent?.trim()).toBe('Email changed successfully.'))
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect((await screen.findByLabelText<HTMLInputElement>('Email')).value).toBe('new@example.test')
    const request = unsafeCalls()[0]
    expect(request).toMatchObject({ path: '/app-api/account/email-changes/consume', expectedUser: null, token: 'token-1' })
    expect(JSON.parse(request?.body ?? '')).toEqual({ token })
    expect(url().href).not.toContain(token)
  })

  it.each([
    ['a stale session', () => signedIn(userA, 'a@example.test', -1)],
    ['an anonymous browser', () => null],
  ])('drops the token for %s and reauthenticates toward settings', async (_label, state) => {
    session = state()
    await renderApp(`/users/settings/confirm-email/${token}`)

    await signInReason('Sign in again, then reopen the link from your email.')
    expect(url().searchParams.get('reason')).toBe('reopen-link')
    expect(url().searchParams.get('returnUrl')).toBe('/users/settings')
    expect(url().href).not.toContain(token)
    expect(JSON.stringify(window.history.state)).not.toContain(token)
    expect(holdsLinkToken('email-change')).toBe(false)
    expect(unsafeCalls()).toHaveLength(0)
  })

  it('asks to reopen the link in place when the holder is empty after a refresh', async () => {
    session = signedIn()
    await renderApp('/users/settings/confirm-email')

    await screen.findByRole('heading', { level: 1, name: 'Confirm Email Change' })
    expect(screen.getByRole('alert').textContent?.trim()).toBe(
      'This link is no longer available here. Reopen it from your email.',
    )
    expect(screen.queryByRole('button', { name: 'Confirm Email Change' })).toBeNull()
    expect(screen.getByRole('link', { name: 'Return To Settings' }).getAttribute('href')).toBe('/users/settings')
    // No forced reauthentication for a fresh session.
    expect(url().pathname).toBe('/users/settings/confirm-email')
    expect(unsafeCalls()).toHaveLength(0)
  })

  it('takes a held token once, so a second visit asks to reopen the link', async () => {
    session = signedIn()
    holdLinkToken('email-change', token)
    const { router } = await renderApp('/users/settings/confirm-email')
    expect(await screen.findByRole('button', { name: 'Confirm Email Change' })).toBeTruthy()

    await router.push('/users/settings')
    await screen.findByRole('heading', { level: 1, name: 'Account Settings' })
    await router.push('/users/settings/confirm-email')

    expect((await screen.findByRole('alert')).textContent?.trim()).toBe(
      'This link is no longer available here. Reopen it from your email.',
    )
    expect(screen.queryByRole('button', { name: 'Confirm Email Change' })).toBeNull()
  })

  it('drops the token and reauthenticates when the submit is refused for recency', async () => {
    session = signedIn()
    serveUnsafe('post', '/app-api/account/email-changes/consume', () =>
      problem(403, 'urn:grimoire:problem:reauthentication-required'),
    )
    holdLinkToken('email-change', token)
    await renderApp('/users/settings/confirm-email')

    await fireEvent.click(await screen.findByRole('button', { name: 'Confirm Email Change' }))

    await signInReason('Sign in again, then reopen the link from your email.')
    expect(url().searchParams.get('reason')).toBe('reopen-link')
    expect(url().searchParams.get('returnUrl')).toBe('/users/settings')
    expect(holdsLinkToken('email-change')).toBe(false)
    expect(unsafeCalls()).toHaveLength(1)
  })

  it('reports an invalid link in a focused alert and offers no second submit', async () => {
    session = signedIn()
    serveUnsafe('post', '/app-api/account/email-changes/consume', () => problem(400, 'urn:grimoire:problem:invalid-link'))
    holdLinkToken('email-change', token)
    await renderApp('/users/settings/confirm-email')
    const button = await screen.findByRole('button', { name: 'Confirm Email Change' })
    button.focus()

    await fireEvent.click(button)

    const alert = screen.getByTestId('email-change-error')
    await waitFor(() => expect(alert.textContent?.trim()).toBe('Email change link is invalid or it has expired.'))
    expect(alert.getAttribute('role')).toBe('alert')
    await waitFor(() => expect(document.activeElement).toBe(alert))
    expect(screen.queryByRole('button', { name: 'Confirm Email Change' })).toBeNull()
    expect(screen.getByRole('link', { name: 'Return To Settings' })).toBeTruthy()
    expect(url().pathname).toBe('/users/settings/confirm-email')
  })

  it('keeps the link usable after the identity gate refuses it', async () => {
    session = signedIn()
    serveUnsafe('post', '/app-api/account/email-changes/consume', () => problem(503, 'urn:grimoire:problem:identity-unavailable'))
    holdLinkToken('email-change', token)
    await renderApp('/users/settings/confirm-email')

    // The alert is in the tree, empty, before anything fails, so its text is announced on arrival.
    const button = await screen.findByRole('button', { name: 'Confirm Email Change' })
    const alert = screen.getByRole('alert')
    expect(alert.textContent?.trim()).toBe('')

    await fireEvent.click(button)

    await waitFor(() =>
      expect(alert.textContent?.trim()).toBe('Email change is unavailable right now. Try again in a moment.'),
    )
    expect(screen.getByRole('alert')).toBe(alert)
    expect(screen.getByRole('button', { name: 'Confirm Email Change' })).toBeTruthy()
  })

  it('moves an in-app token navigation to the confirm route with no token in router state', async () => {
    session = signedIn()
    const { router } = await renderApp('/')
    await router.push(`/users/settings/confirm-email/${token}`)

    expect(await screen.findByRole('heading', { level: 1, name: 'Confirm Email Change' })).toBeTruthy()
    expect(router.currentRoute.value.fullPath).toBe('/users/settings/confirm-email')
    expect(router.currentRoute.value.redirectedFrom).toBeUndefined()
    expect(JSON.stringify(window.history.state)).not.toContain(token)
    expect(screen.getByRole('button', { name: 'Confirm Email Change' })).toBeTruthy()
  })
})

describe('a held link token never outlives its page', () => {
  it('drops an email-change token when the unavailable state replaces the confirm page', async () => {
    session = signedIn()
    sessionUnavailable = true
    await renderApp(`/users/settings/confirm-email/${token}`)

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign-In Is Unavailable' })).toBeTruthy()
    expect(url().pathname).toBe('/users/settings/confirm-email')
    await waitFor(() => expect(holdsLinkToken('email-change')).toBe(false))

    // Identity recovers: the confirm view mounts with nothing to consume.
    sessionUnavailable = false
    await fireEvent.click(screen.getByRole('button', { name: 'Try Again' }))

    expect(await screen.findByRole('heading', { level: 1, name: 'Confirm Email Change' })).toBeTruthy()
    expect(screen.getByRole('alert').textContent?.trim()).toBe(
      'This link is no longer available here. Reopen it from your email.',
    )
    expect(screen.queryByRole('button', { name: 'Confirm Email Change' })).toBeNull()
    expect(unsafeCalls()).toHaveLength(0)
  })

  it.each([
    ['magic-link', '/users/log-in/confirm'],
    ['email-change', '/users/settings/confirm-email'],
  ] as const)('drops a %s token its view never took when the confirm route is left', async (kind, confirmPath) => {
    session = signedIn()
    const history = createMemoryHistory()
    const router = createAppRouter(history, new QueryClient({ defaultOptions: { queries: { retry: false } } }))
    holdLinkToken(kind, token)

    // No view renders here, so nothing takes the token on the confirm route itself.
    await router.push(confirmPath)
    expect(router.currentRoute.value.path).toBe(confirmPath)
    expect(holdsLinkToken(kind)).toBe(true)

    await router.push('/')
    expect(holdsLinkToken(kind)).toBe(false)
    history.destroy()
  })

  it.each([
    ['email-change', '/users/settings/confirm-email', 'magic-link', '/users/log-in', '/users/log-in/confirm'],
    ['magic-link', '/users/log-in/confirm', 'email-change', '/users/settings/confirm-email', '/users/settings/confirm-email'],
  ] as const)(
    'leaving a %s confirm page keeps the %s token the next route just held',
    async (_leftKind, leftPath, nextKind, tokenBase, nextConfirmPath) => {
      session = signedIn()
      const history = createMemoryHistory()
      const router = createAppRouter(history, new QueryClient({ defaultOptions: { queries: { retry: false } } }))
      await router.push(leftPath)
      expect(router.currentRoute.value.path).toBe(leftPath)

      // An in-app link to the other kind's token route: its guard holds the new token.
      await router.push(`${tokenBase}/${token}`)

      expect(router.currentRoute.value.path).toBe(nextConfirmPath)
      expect(holdsLinkToken(nextKind)).toBe(true)
      expect(takeLinkToken(nextKind)).toBe(token)
      history.destroy()
    },
  )
})
