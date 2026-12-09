import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import { forgetAntiforgeryToken } from '@/api'
import { announce } from '@/shared/announcer'
import { holdLinkToken, takeLinkToken } from '@/shared/linkTokenHolder'
import { notices, notify } from '@/shared/notices'
import { fullPageNavigation, withoutReason } from '@/shared/returnNavigation'

import AppShell from './AppShell.vue'
import { ownedCountsHandler } from './collectionFixtures'
import { stripColdLoadLinkToken } from './linkTokens'
import { createAppRouter } from './router'
import { loadRouteViews, loadShellSlots } from './routeViews'
import { findSignedIn } from './shellTesting'

const userA = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
const identityId = '5b6c7d8e-9f0a-4b1c-8d2e-3f4a5b6c7d8e'
const token = 'Zm9vYmFyYmF6cXV4cXV1eGNvcmdlZ3JhdWx0Z2FycGx5'

interface Provider {
  slug: string
  label: string
}
interface Identity {
  id: string
  provider: string
  label: string
  email: string | null
}

const github: Provider = { slug: 'github', label: 'GitHub' }
const gitlab: Provider = { slug: 'gitlab', label: 'GitLab' }

/** Minutes until the ten-minute window closes, or null for no session. */
let session: { recentFor: number } | null = null
let providers: Provider[] = []
let identities: Identity[] = []
let linkable: Provider[] = []
/** How the antiforgery token endpoint answers: a token, a 503 problem, or a network failure. */
let antiforgery: 'ok' | 'unavailable' | 'network' = 'ok'
let antiforgeryFetches = 0
const calls: Array<{ method: string; path: string; body: string; token: string | null; expectedUser: string | null }> = []

/** What each top-level form post would have sent: action, method, and fields. */
const posts: Array<{ action: string; method: string; fields: Record<string, string> }> = []

function problem(status: number, type: string, headers: Record<string, string> = {}) {
  return HttpResponse.json(
    { type, title: 'Problem', status },
    { status, headers: { 'Content-Type': 'application/problem+json', ...headers } },
  )
}

const server = setupServer(
  http.get('/app-api/account/session', () => {
    if (session === null) {
      return HttpResponse.json({ authenticated: false, providers })
    }
    const now = Date.now()
    return HttpResponse.json(
      {
        authenticated: true,
        userId: userA,
        email: 'a@example.test',
        recentAuthenticationExpiresAt: new Date(now + session.recentFor * 60_000).toISOString(),
        providers,
      },
      { headers: { Date: new Date(now).toUTCString() } },
    )
  }),
  http.get('/app-api/account/antiforgery', () => {
    antiforgeryFetches += 1
    if (antiforgery === 'network') {
      return HttpResponse.error()
    }
    return antiforgery === 'ok'
      ? HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' })
      : problem(503, 'urn:grimoire:problem:identity-unavailable')
  }),
  http.get('/app-api/account/settings', () =>
    session === null
      ? problem(401, 'urn:grimoire:problem:unauthenticated')
      : HttpResponse.json({ email: 'a@example.test', locale: 'en-US', identities, linkableProviders: linkable }),
  ),
  http.get('/app-api/catalog/mtg/cards', () =>
    HttpResponse.json({ data: [], meta: { page: 1, page_size: 20, total_entries: 0, total_pages: 0, has_more: false, next_page: null, mode: 'browse' } }),
  ),
  // The collection's extras read the owner's counts on a signed-in catalog page.
  ownedCountsHandler(),
)

/** Records an unsafe account call and answers it. */
function serveUnsafe(method: 'post' | 'delete', path: string, respond: () => Response | Promise<Response>) {
  server.use(
    http[method](path, async ({ request }) => {
      calls.push({
        method: request.method,
        path: new URL(request.url).pathname,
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
await loadRouteViews(['catalog', 'check-email', 'external-approval-confirm', 'log-in', 'settings'])
await loadShellSlots()
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
beforeEach(() => {
  // A top-level form post would leave the page; record what it would send instead.
  vi.spyOn(HTMLFormElement.prototype, 'submit').mockImplementation(function (this: HTMLFormElement) {
    posts.push({
      action: new URL(this.action).pathname,
      method: this.method,
      fields: Object.fromEntries([...new FormData(this).entries()].map(([name, value]) => [name, String(value)])),
    })
  })
  vi.spyOn(window, 'confirm').mockReturnValue(true)
})
afterEach(() => {
  vi.restoreAllMocks()
  cleanup()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  calls.length = 0
  posts.length = 0
  session = null
  providers = []
  identities = []
  linkable = []
  antiforgery = 'ok'
  antiforgeryFetches = 0
  forgetAntiforgeryToken()
  takeLinkToken('external-approval')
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

/** The notice with this text shows in the Notices region, with this tone, and leaves by itself or stays. */
async function expectNotice(text: string, tone: 'success' | 'failure', leaves: 'timed' | 'stays'): Promise<void> {
  await waitFor(() => expect(notices.value.find((notice) => notice.text === text)).toMatchObject({ tone, timed: leaves === 'timed' }))
  const shown = await within(await screen.findByRole('region', { name: 'Notices' })).findByText(text)
  expect(shown.closest('[data-tone]')?.getAttribute('data-tone')).toBe(tone)
}

function noticeTexts(): string[] {
  return notices.value.map((notice) => notice.text)
}

function text(testId: string) {
  return screen.getByTestId(testId).textContent?.trim()
}

async function openSettings() {
  const app = await renderApp('/users/settings')
  await screen.findByTestId('identities-region')
  return app
}

describe('identities region', () => {
  it('lists linked identities and the providers still linkable', async () => {
    session = { recentFor: 9 }
    providers = [github, gitlab]
    identities = [{ id: identityId, provider: 'github', label: 'GitHub', email: 'octo@example.test' }]
    linkable = [gitlab]
    await openSettings()

    expect(screen.getByText('octo@example.test')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Unlink GitHub' })).toBeTruthy()
    expect(screen.getByRole('heading', { level: 3, name: 'Available Providers' })).toBeTruthy()
    const link = screen.getByRole('button', { name: 'Link GitLab' })
    expect(link.closest('form')?.getAttribute('action')).toBe('/auth/gitlab/link')
    expect(link.closest('form')?.getAttribute('method')).toBe('post')
    expect(screen.queryByRole('button', { name: 'Link GitHub' })).toBeNull()
    expect(screen.queryByText('No external identities are linked yet.')).toBeNull()
  })

  it('says so when nothing is linked and no provider is configured, the default', async () => {
    session = { recentFor: 9 }
    await openSettings()

    expect(screen.getByText('No external identities are linked yet.')).toBeTruthy()
    expect(screen.getByText('No external sign-in providers are configured.')).toBeTruthy()
    expect(screen.queryByRole('heading', { level: 3 })).toBeNull()
    expect(text('identities-status')).toBe('')
    expect(text('identities-error')).toBe('')
    expect(screen.getByTestId('identities-status').getAttribute('role')).toBe('status')
    expect(screen.getByTestId('identities-error').getAttribute('role')).toBe('alert')
  })

  it('shows an identity without an email by saying none was shared', async () => {
    session = { recentFor: 9 }
    providers = [github]
    identities = [{ id: identityId, provider: 'github', label: 'GitHub', email: null }]
    await openSettings()

    expect(screen.getByText('No email shared by this provider')).toBeTruthy()
    expect(screen.queryByText('No external sign-in providers are configured.')).toBeNull()
  })
})

describe('unlink', () => {
  beforeEach(() => {
    session = { recentFor: 9 }
    providers = [github, gitlab]
    identities = [{ id: identityId, provider: 'github', label: 'GitHub', email: 'octo@example.test' }]
    linkable = [gitlab]
  })

  it('unlinks after confirmation, announces it, offers the provider again, and recovers focus to the heading', async () => {
    serveUnsafe('delete', `/app-api/account/external-identities/${identityId}`, () => new HttpResponse(null, { status: 204 }))
    await openSettings()
    const button = screen.getByRole('button', { name: 'Unlink GitHub' })
    button.focus()

    await fireEvent.click(button)

    await waitFor(() => expect(text('identities-status')).toBe('The external identity was unlinked.'))
    const heading = screen.getByRole('heading', { level: 2, name: 'Linked Identities' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
    expect(button.isConnected).toBe(false)
    expect(screen.getByText('No external identities are linked yet.')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Link GitHub' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Link GitLab' })).toBeTruthy()
    expect(window.confirm).toHaveBeenCalledOnce()
    expect(calls).toEqual([
      expect.objectContaining({ method: 'DELETE', path: `/app-api/account/external-identities/${identityId}`, token: 'token-1', expectedUser: userA }),
    ])
  })

  it('does nothing when the confirmation is declined', async () => {
    vi.mocked(window.confirm).mockReturnValue(false)
    await openSettings()

    await fireEvent.click(screen.getByRole('button', { name: 'Unlink GitHub' }))

    expect(calls).toEqual([])
    expect(screen.getByRole('button', { name: 'Unlink GitHub' })).toBeTruthy()
  })

  it('keeps the busy button focusable, announces progress, and ignores a second click', async () => {
    let release: () => void = () => undefined
    const released = new Promise<void>((resolve) => {
      release = resolve
    })
    serveUnsafe('delete', `/app-api/account/external-identities/${identityId}`, async () => {
      await released
      return new HttpResponse(null, { status: 204 })
    })
    await openSettings()
    const button = screen.getByRole('button', { name: 'Unlink GitHub' })

    await fireEvent.click(button)
    await waitFor(() => expect(button.getAttribute('aria-disabled')).toBe('true'))
    await waitFor(() => expect(announcer().textContent?.trim()).toBe('Unlinking GitHub…'))
    // Progress is spoken only.
    expect(noticeTexts()).toEqual([])
    expect(screen.getByRole('button', { name: 'Link GitLab' }).getAttribute('aria-disabled')).toBe('true')
    await fireEvent.click(button)
    release()

    await waitFor(() => expect(text('identities-status')).toBe('The external identity was unlinked.'))
    expect(calls).toHaveLength(1)
  })

  it('keeps the last sign-in method, with an alert and focus on the button', async () => {
    serveUnsafe('delete', `/app-api/account/external-identities/${identityId}`, () =>
      problem(409, 'urn:grimoire:problem:last-sign-in-method'),
    )
    await openSettings()
    const button = screen.getByRole('button', { name: 'Unlink GitHub' })
    button.focus()

    await fireEvent.click(button)

    await waitFor(() =>
      expect(text('identities-error')).toBe('You must keep at least one sign-in method linked to your account.'),
    )
    expect(text('identities-status')).toBe('')
    expect(document.activeElement).toBe(button)
    expect(screen.getByText('octo@example.test')).toBeTruthy()
  })

  it.each([
    [() => problem(429, 'urn:grimoire:problem:rate-limited', { 'Retry-After': '30' }), 'Too many requests. Try again in 30 seconds.'],
    [() => problem(503, 'urn:grimoire:problem:identity-unavailable'), 'Linked identities are unavailable right now. Nothing was changed. Try again in a moment.'],
    [() => problem(400, 'urn:grimoire:problem:antiforgery'), 'This page expired. Reload it, then try again.'],
    [() => problem(500, 'urn:grimoire:problem:example-other'), 'The external identity could not be unlinked. Try again.'],
  ])('shows an alert for unlink problem %#', async (respond, message) => {
    serveUnsafe('delete', `/app-api/account/external-identities/${identityId}`, respond)
    await openSettings()

    await fireEvent.click(screen.getByRole('button', { name: 'Unlink GitHub' }))

    await waitFor(() => expect(text('identities-error')).toBe(message))
    expect(screen.getByRole('button', { name: 'Unlink GitHub' })).toBeTruthy()
  })

  it('drops an identity another tab already unlinked', async () => {
    serveUnsafe('delete', `/app-api/account/external-identities/${identityId}`, () =>
      problem(404, 'urn:grimoire:problem:external-identity-not-found'),
    )
    await openSettings()

    await fireEvent.click(screen.getByRole('button', { name: 'Unlink GitHub' }))

    await waitFor(() => expect(text('identities-status')).toBe('The external identity was unlinked.'))
    expect(screen.queryByRole('button', { name: 'Unlink GitHub' })).toBeNull()
  })

  it('goes to reauthentication when the server refuses for recency, saying nothing was saved', async () => {
    serveUnsafe('delete', `/app-api/account/external-identities/${identityId}`, () =>
      problem(403, 'urn:grimoire:problem:reauthentication-required'),
    )
    await openSettings()

    await fireEvent.click(screen.getByRole('button', { name: 'Unlink GitHub' }))

    await waitFor(() => expect(url().pathname).toBe('/users/log-in'))
    expect(url().searchParams.get('reason')).toBe('reauthentication-required-unsaved')
    expect(url().searchParams.get('returnUrl')).toBe('/users/settings')
  })

  it('leaves a principal change to session handling, with no alert of its own', async () => {
    serveUnsafe('delete', `/app-api/account/external-identities/${identityId}`, () =>
      problem(409, 'urn:grimoire:problem:principal-changed'),
    )
    await openSettings()

    await fireEvent.click(screen.getByRole('button', { name: 'Unlink GitHub' }))

    await waitFor(() => expect(announcer().textContent).toContain('nothing was saved'))
    // The page was remounted for the checked session; it holds no alert from the refused unlink.
    await screen.findByTestId('identities-region')
    expect(text('identities-error')).toBe('')
    expect(calls).toHaveLength(1)
  })
})

describe('link start', () => {
  beforeEach(() => {
    providers = [github]
    linkable = [github]
  })

  it('posts the link start with the antiforgery field, and removes the field after', async () => {
    session = { recentFor: 9 }
    await openSettings()
    const button = screen.getByRole('button', { name: 'Link GitHub' })

    await fireEvent.click(button)

    await waitFor(() => expect(posts).toHaveLength(1))
    expect(posts[0]).toEqual({
      action: '/auth/github/link',
      method: 'post',
      fields: { __RequestVerificationToken: 'token-1' },
    })
    expect(button.closest('form')?.querySelectorAll('input')).toHaveLength(0)
    // Busy until the page leaves for the provider.
    expect(button.getAttribute('aria-disabled')).toBe('true')
    expect(calls).toEqual([])
  })

  it('goes to reauthentication first when the ten-minute window has closed', async () => {
    session = { recentFor: 9 }
    const { queryClient } = await openSettings()
    // The window closes while the page is open.
    const status = queryClient.getQueryData<{ ok: true; data: { recentAuthenticationDeadline: number } }>(['account', 'session'])
    if (status !== undefined) {
      status.data.recentAuthenticationDeadline = Date.now() - 1
    }

    await fireEvent.click(screen.getByRole('button', { name: 'Link GitHub' }))

    await waitFor(() => expect(url().pathname).toBe('/users/log-in'))
    // Nothing was being saved, so the plain reason, not the unsaved-work one.
    expect(url().searchParams.get('reason')).toBe('reauthentication-required')
    expect(url().searchParams.get('returnUrl')).toBe('/users/settings')
    expect(posts).toEqual([])
  })

  it.each(['unavailable', 'network'] as const)(
    'shows an alert and submits nothing when the antiforgery token fetch fails (%s)',
    async (failure) => {
      session = { recentFor: 9 }
      identities = [{ id: identityId, provider: 'gitlab', label: 'GitLab', email: null }]
      antiforgery = failure
      serveUnsafe('delete', `/app-api/account/external-identities/${identityId}`, () => new HttpResponse(null, { status: 204 }))
      await openSettings()
      const button = screen.getByRole('button', { name: 'Link GitHub' })

      await fireEvent.click(button)

      await waitFor(() =>
        expect(text('identities-error')).toBe('Linking GitHub is unavailable right now. Try again in a moment.'),
      )
      expect(posts).toEqual([])
      expect(button.getAttribute('aria-disabled')).toBeNull()

      // The page still works: an unlink goes through once the token is reachable again.
      antiforgery = 'ok'
      await fireEvent.click(screen.getByRole('button', { name: 'Unlink GitLab' }))
      await waitFor(() => expect(text('identities-status')).toBe('The external identity was unlinked.'))
      expect(calls).toHaveLength(1)
    },
  )
})

describe('provider choices on unified access', () => {
  it('offers nothing when no provider is configured, the default', async () => {
    await renderApp('/users/log-in')
    await screen.findByLabelText('Email')

    expect(screen.queryByTestId('provider-choices')).toBeNull()
    expect(screen.getAllByRole('button').map((button) => button.textContent?.trim())).not.toContain('Continue With GitHub')
  })

  it('offers each configured provider as a form post carrying the antiforgery field and safe return path', async () => {
    providers = [github, gitlab]
    await renderApp('/users/log-in?returnUrl=%2Fcatalog%2Fmtg%2Fcards%3Fq%3Dbolt&reason=sign-in-required')
    const button = await screen.findByRole('button', { name: 'Continue With GitHub' })
    expect(screen.getByRole('button', { name: 'Continue With GitLab' })).toBeTruthy()
    expect(screen.getByRole('heading', { level: 2, name: 'Or Use Another Provider' })).toBeTruthy()

    await fireEvent.click(button)

    await waitFor(() => expect(posts).toHaveLength(1))
    expect(posts[0]).toEqual({
      action: '/auth/github',
      method: 'post',
      fields: { __RequestVerificationToken: 'token-1', returnUrl: '/catalog/mtg/cards?q=bolt' },
    })
    expect(button.closest('form')?.querySelectorAll('input')).toHaveLength(0)
    await waitFor(() => expect(announcer().textContent?.trim()).toBe('Opening GitHub…'))
    // Progress is spoken only.
    expect(noticeTexts()).toEqual([])
  })

  it('never sends an unsafe return path with the start', async () => {
    providers = [github]
    await renderApp('/users/log-in?returnUrl=%2F%2Fevil.example')

    await fireEvent.click(await screen.findByRole('button', { name: 'Continue With GitHub' }))

    await waitFor(() => expect(posts).toHaveLength(1))
    expect(posts[0]?.fields).toEqual({ __RequestVerificationToken: 'token-1' })
  })

  it('hides provider choices during reauthentication, beside the read-only email', async () => {
    providers = [github]
    session = { recentFor: -1 }
    await renderApp('/users/log-in?returnUrl=%2Fusers%2Fsettings&reason=reauthentication-required')

    const field = await screen.findByLabelText<HTMLInputElement>('Email')
    await waitFor(() => expect(screen.getByRole('heading', { level: 1 }).textContent?.trim()).toBe('Confirm It Is You'))
    expect(field.readOnly).toBe(true)
    expect(field.value).toBe('a@example.test')
    expect(screen.queryByTestId('provider-choices')).toBeNull()
  })

  it.each(['unavailable', 'network'] as const)(
    'shows an alert and stays when the antiforgery token fetch fails (%s)',
    async (failure) => {
      providers = [github]
      antiforgery = failure
      serveUnsafe('post', '/app-api/account/access-requests', () => new HttpResponse(null, { status: 202 }))
      await renderApp('/users/log-in')
      const button = await screen.findByRole('button', { name: 'Continue With GitHub' })

      await fireEvent.click(button)

      await waitFor(() =>
        expect(text('access-error')).toBe('Sign-in with GitHub is unavailable right now. Try again in a moment.'),
      )
      expect(posts).toEqual([])
      expect(button.getAttribute('aria-disabled')).toBeNull()

      // The email form still works once the token is reachable again.
      antiforgery = 'ok'
      await fireEvent.update(screen.getByLabelText('Email'), 'a@example.test')
      await fireEvent.click(screen.getByRole('button', { name: 'Email Me A Sign-In Link' }))
      await waitFor(() => expect(url().pathname).toBe('/users/check-email'))
      expect(calls.map((call) => call.path)).toEqual(['/app-api/account/access-requests'])
    },
  )
})

describe('external approval confirmation', () => {
  function servePreview(respond: () => Response | Promise<Response>) {
    serveUnsafe('post', '/app-api/account/external-approvals/preview', respond)
  }
  function serveConsume(respond: () => Response | Promise<Response>) {
    serveUnsafe('post', '/app-api/account/external-approvals/consume', respond)
  }
  const callsTo = (path: string) => calls.filter((call) => call.path === path)

  async function openApproval() {
    const app = await renderApp(`/users/external-identities/confirm/${token}`)
    await screen.findByRole('heading', { level: 1, name: 'Approve External Sign-In' })
    return app
  }

  it('takes the token out of the address, previews the label, and warns before any submit', async () => {
    servePreview(() => HttpResponse.json({ label: 'GitHub' }))
    await openApproval()

    await waitFor(() => expect(screen.getByTestId('external-approval-warning').textContent).toContain('GitHub'))
    expect(screen.getByTestId('external-approval-warning').textContent?.replace(/\s+/gu, ' ').trim()).toBe(
      'Approving lets that GitHub account sign in as you. Approve only if you just tried to sign in with GitHub yourself.',
    )
    expect(screen.getByRole('button', { name: 'Approve And Sign In' })).toBeTruthy()
    expect(url().pathname).toBe('/users/external-identities/confirm')
    expect(window.location.href).not.toContain(token)
    expect(JSON.stringify(window.history.state)).not.toContain(token)
    // The preview carries the token only in its body, without the expected-user header.
    const preview = callsTo('/app-api/account/external-approvals/preview')
    expect(preview).toHaveLength(1)
    expect(JSON.parse(preview[0]?.body ?? '')).toEqual({ token })
    expect(preview[0]).toMatchObject({ token: 'token-1', expectedUser: null })
    expect(callsTo('/app-api/account/external-approvals/consume')).toEqual([])
  })

  it('shows the reopen message when the holder is empty, after a refresh or Back', async () => {
    await renderApp('/users/external-identities/confirm')
    await screen.findByRole('heading', { level: 1, name: 'Approve External Sign-In' })

    expect(screen.getByRole('alert').textContent?.trim()).toBe(
      'This link is no longer available here. Reopen it from your email.',
    )
    expect(screen.queryByRole('button', { name: 'Approve And Sign In' })).toBeNull()
    expect(screen.getByRole('link', { name: 'Go To Sign In' })).toBeTruthy()
    expect(calls).toEqual([])
  })

  it('takes a held token once', async () => {
    holdLinkToken('external-approval', token)
    servePreview(() => HttpResponse.json({ label: 'GitHub' }))
    await renderApp('/users/external-identities/confirm')
    await screen.findByRole('button', { name: 'Approve And Sign In' })
    cleanup()

    await renderApp('/users/external-identities/confirm')
    expect((await screen.findByRole('alert')).textContent?.trim()).toBe(
      'This link is no longer available here. Reopen it from your email.',
    )
  })

  it('shows one uniform alert for an invalid link and offers no submit', async () => {
    servePreview(() => problem(400, 'urn:grimoire:problem:invalid-link'))
    await openApproval()

    await waitFor(() =>
      expect(text('external-approval-error')).toBe('The external identity confirmation link is invalid or expired.'),
    )
    expect(screen.queryByRole('button', { name: 'Approve And Sign In' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Try Again' })).toBeNull()
    expect(screen.getByRole('link', { name: 'Go To Sign In' })).toBeTruthy()
  })

  it('retries a preview the identity gate refused, then moves focus to the heading', async () => {
    let unavailable = true
    servePreview(() =>
      unavailable ? problem(503, 'urn:grimoire:problem:identity-unavailable') : HttpResponse.json({ label: 'GitHub' }),
    )
    await openApproval()
    await waitFor(() => expect(text('external-approval-error')).toBe('Approval is unavailable right now. Try again in a moment.'))
    const retry = screen.getByRole('button', { name: 'Try Again' })
    retry.focus()

    unavailable = false
    await fireEvent.click(retry)

    await screen.findByRole('button', { name: 'Approve And Sign In' })
    expect(text('external-approval-error')).toBe('')
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1 })))
  })

  it('clears the failure during a retry, so a repeat failure is announced again', async () => {
    let release: () => void = () => undefined
    let held = false
    servePreview(async () => {
      if (held) {
        await new Promise<void>((resolve) => {
          release = resolve
        })
      }
      return problem(503, 'urn:grimoire:problem:identity-unavailable')
    })
    await openApproval()
    const message = 'Approval is unavailable right now. Try again in a moment.'
    await waitFor(() => expect(text('external-approval-error')).toBe(message))
    const retry = screen.getByRole('button', { name: 'Try Again' })
    retry.focus()

    held = true
    await fireEvent.click(retry)

    // While the retry runs: no stale failure text, no "Checking" lede, and the button keeps focus.
    await waitFor(() => expect(text('external-approval-error')).toBe(''))
    expect(screen.queryByText('Checking this link…', { selector: 'p' })).toBeNull()
    expect(retry.getAttribute('aria-disabled')).toBe('true')
    expect(document.activeElement).toBe(retry)

    await waitFor(() => expect(callsTo('/app-api/account/external-approvals/preview')).toHaveLength(2))
    release()
    await waitFor(() => expect(text('external-approval-error')).toBe(message))
    expect(retry.isConnected).toBe(true)
  })

  it('leaves by a full-page load when the approval returns to the authorization resume path', async () => {
    const assign = vi.spyOn(fullPageNavigation, 'assign').mockImplementation(() => undefined)
    servePreview(() => HttpResponse.json({ label: 'GitHub' }))
    serveConsume(() => {
      session = { recentFor: 9 }
      return HttpResponse.json({ userId: userA, next: '/openid/authorize/continue' })
    })
    await openApproval()

    await fireEvent.click(await screen.findByRole('button', { name: 'Approve And Sign In' }))

    // The page reloads there, so the notice is lost with the rest of the page's memory.
    await waitFor(() => expect(assign).toHaveBeenCalledWith(new URL('/openid/authorize/continue', window.location.origin).href))
  })

  it('approves, signs the owner in, announces it, and follows next', async () => {
    servePreview(() => HttpResponse.json({ label: 'GitHub' }))
    serveConsume(() => {
      session = { recentFor: 9 }
      return HttpResponse.json({ userId: userA, next: '/catalog/mtg/cards' })
    })
    await openApproval()
    notify({ tone: 'failure', text: 'A failure raised before the sign-in.' })

    await fireEvent.click(await screen.findByRole('button', { name: 'Approve And Sign In' }))

    await waitFor(() => expect(url().pathname).toBe('/catalog/mtg/cards'))
    await waitFor(() =>
      expect(announcer().textContent?.trim()).toBe('The external identity was linked and you are now signed in.'),
    )
    // Raised after the sign-in cleared the notices, and still showing on the page the return lands on.
    await expectNotice('The external identity was linked and you are now signed in.', 'success', 'timed')
    expect(noticeTexts()).toEqual(['The external identity was linked and you are now signed in.'])
    const consume = callsTo('/app-api/account/external-approvals/consume')
    expect(consume).toHaveLength(1)
    expect(JSON.parse(consume[0]?.body ?? '')).toEqual({ token })
    // Consumption is exempt from the expected-user check.
    expect(consume[0]).toMatchObject({ token: 'token-1', expectedUser: null })
    expect(await findSignedIn()).toBeTruthy()
  })

  it.each([
    [() => problem(400, 'urn:grimoire:problem:invalid-link'), 'The external identity confirmation link is invalid or expired.'],
    [
      () => problem(409, 'urn:grimoire:problem:external-identity-unavailable'),
      'That external identity cannot be linked here. It belongs to another account, or this account already links that provider.',
    ],
    [() => problem(400, 'urn:grimoire:problem:antiforgery'), 'This page expired before you approved. Reopen the link from your email.'],
    [() => problem(403, 'urn:grimoire:problem:reauthentication-required'), 'This link is no longer available here. Reopen it from your email.'],
    [() => problem(500, 'urn:grimoire:problem:example-other'), 'The external identity could not be linked. Reopen the link from your email.'],
  ])('a refused approval %# shows its alert, focused, and offers no second submit', async (respond, message) => {
    servePreview(() => HttpResponse.json({ label: 'GitHub' }))
    serveConsume(respond)
    await openApproval()
    const approve = await screen.findByRole('button', { name: 'Approve And Sign In' })
    approve.focus()

    await fireEvent.click(approve)

    await waitFor(() => expect(text('external-approval-error')).toBe(message))
    await waitFor(() => expect(document.activeElement).toBe(screen.getByTestId('external-approval-error')))
    expect(screen.queryByRole('button', { name: 'Approve And Sign In' })).toBeNull()
    expect(screen.getByRole('link', { name: 'Go To Sign In' })).toBeTruthy()
    expect(url().pathname).toBe('/users/external-identities/confirm')
  })

  it.each([
    [() => problem(429, 'urn:grimoire:problem:rate-limited', { 'Retry-After': '12' }), 'Too many attempts. Try again in 12 seconds.'],
    [() => problem(503, 'urn:grimoire:problem:identity-unavailable'), 'Approval is unavailable right now. Try again in a moment.'],
    [() => HttpResponse.error(), 'Grimoire could not reach the server. Check your connection and try again.'],
  ])('a retryable approval problem %# keeps the button and its focus', async (respond, message) => {
    servePreview(() => HttpResponse.json({ label: 'GitHub' }))
    serveConsume(respond)
    await openApproval()
    const approve = await screen.findByRole('button', { name: 'Approve And Sign In' })
    approve.focus()

    await fireEvent.click(approve)

    await waitFor(() => expect(text('external-approval-error')).toBe(message))
    expect(approve.isConnected).toBe(true)
    expect(approve.getAttribute('aria-disabled')).toBeNull()
    expect(document.activeElement).toBe(approve)
  })

  it('ignores a second approve while the first is in flight', async () => {
    let release: () => void = () => undefined
    const released = new Promise<void>((resolve) => {
      release = resolve
    })
    servePreview(() => HttpResponse.json({ label: 'GitHub' }))
    serveConsume(async () => {
      await released
      return problem(400, 'urn:grimoire:problem:invalid-link')
    })
    await openApproval()
    const approve = await screen.findByRole('button', { name: 'Approve And Sign In' })

    await fireEvent.click(approve)
    await waitFor(() => expect(approve.getAttribute('aria-disabled')).toBe('true'))
    await waitFor(() => expect(announcer().textContent?.trim()).toBe('Approving…'))
    // Progress is spoken only.
    expect(noticeTexts()).toEqual([])
    await fireEvent.click(approve)
    release()

    await waitFor(() => expect(text('external-approval-error')).not.toBe(''))
    expect(callsTo('/app-api/account/external-approvals/consume')).toHaveLength(1)
  })

  it('needs no session, so a signed-out browser is not sent to sign-in', async () => {
    servePreview(() => HttpResponse.json({ label: 'GitHub' }))
    await openApproval()
    await screen.findByRole('button', { name: 'Approve And Sign In' })
    expect(url().pathname).toBe('/users/external-identities/confirm')
  })
})

describe('fresh antiforgery token per start', () => {
  it('fetches the token for each start, so one cached before a session change is never posted', async () => {
    providers = [github]
    await renderApp('/users/log-in')
    const button = await screen.findByRole('button', { name: 'Continue With GitHub' })

    await fireEvent.click(button)
    await waitFor(() => expect(posts).toHaveLength(1))
    // Back from the provider restores the page from the back-forward cache.
    window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }))
    await waitFor(() => expect(button.getAttribute('aria-disabled')).toBeNull())
    await fireEvent.click(button)
    await waitFor(() => expect(posts).toHaveLength(2))

    expect(antiforgeryFetches).toBe(2)
  })
})

describe('external outcomes reported by the redirect back', () => {
  it.each([
    ['external-approval-sent', 'status', 'A Grimoire account already uses that email address. Check your email to approve this sign-in.'],
    ['external-email-missing', 'alert', 'The provider did not return an email address, so the account was not created.'],
    ['external-email-unverified', 'alert', 'The provider did not return a verified email address, so the account was not created.'],
    ['external-failed', 'alert', 'The external identity could not be used to sign in.'],
    ['external-unavailable', 'alert', 'That sign-in provider is unavailable right now. Try again in a moment.'],
    ['external-rate-limited', 'alert', 'Too many sign-in attempts. Wait a minute, then try again.'],
  ])('sign-in shows %s once, as a new focused %s, and drops it from the address', async (reason, role, message) => {
    const { router } = await renderApp(`/users/log-in?reason=${reason}`)
    const before = window.history.length

    const outcome = await screen.findByTestId('sign-in-outcome')
    // Inserted already holding its text, then focused: one announcement, not a live-region fill plus focus.
    expect(outcome.textContent?.trim()).toBe(message)
    expect(outcome.getAttribute('role')).toBe(role)
    await waitFor(() => expect(document.activeElement).toBe(outcome))
    expect(text('sign-in-reason')).toBe('')
    expect(text('access-error')).toBe('')
    expect(url().pathname).toBe('/users/log-in')
    expect(url().search).toBe('')
    expect(router.currentRoute.value.query).toEqual({})
    // Replaced, not pushed: Back cannot bring the message back either.
    expect(window.history.length).toBe(before)
  })

  it('leaves the existing sign-in reasons as they were', async () => {
    await renderApp('/users/log-in?reason=sign-in-required&returnUrl=%2Fcatalog%2Fmtg%2Fcards')

    await waitFor(() => expect(text('sign-in-reason')).toBe('Sign in to open that page.'))
    expect(url().searchParams.get('reason')).toBe('sign-in-required')
    expect(document.activeElement).not.toBe(screen.getByTestId('sign-in-reason'))
    expect(screen.queryByTestId('sign-in-outcome')).toBeNull()
  })

  it.each([
    ['external-linked', 'status', 'The external identity was linked to your account.'],
    ['external-already-linked', 'status', 'That identity is already linked to your account.'],
    ['external-identity-taken', 'alert', 'That identity is already linked to another account.'],
    ['external-link-failed', 'alert', 'That identity could not be linked to your account.'],
    ['external-rate-limited', 'alert', 'Too many attempts to link a provider. Wait a minute, then try again.'],
  ])('settings shows %s once, as a new focused %s, and drops it from the address', async (reason, role, message) => {
    session = { recentFor: 9 }
    await renderApp(`/users/settings?reason=${reason}`)

    const outcome = await screen.findByTestId('settings-outcome')
    expect(outcome.textContent?.trim()).toBe(message)
    expect(outcome.getAttribute('role')).toBe(role)
    await waitFor(() => expect(document.activeElement).toBe(outcome))
    expect(text('settings-notice')).toBe('')
    expect(url().pathname).toBe('/users/settings')
    expect(url().search).toBe('')
    await screen.findByTestId('identities-region')
  })

  it('sign-in drops an earlier outcome when a new start or email request begins', async () => {
    providers = [github]
    antiforgery = 'unavailable'
    serveUnsafe('post', '/app-api/account/access-requests', () =>
      problem(503, 'urn:grimoire:problem:identity-unavailable'),
    )
    await renderApp('/users/log-in?reason=external-failed')
    await screen.findByTestId('sign-in-outcome')

    await fireEvent.click(screen.getByRole('button', { name: 'Continue With GitHub' }))

    await waitFor(() =>
      expect(text('access-error')).toBe('Sign-in with GitHub is unavailable right now. Try again in a moment.'),
    )
    expect(screen.queryByTestId('sign-in-outcome')).toBeNull()

    // The email request clears it too.
    cleanup()
    await renderApp('/users/log-in?reason=external-failed')
    await screen.findByTestId('sign-in-outcome')
    antiforgery = 'ok'
    await fireEvent.update(screen.getByLabelText('Email'), 'a@example.test')
    await fireEvent.click(screen.getByRole('button', { name: 'Email Me A Sign-In Link' }))

    await waitFor(() => expect(text('access-error')).not.toBe(''))
    expect(screen.queryByTestId('sign-in-outcome')).toBeNull()
  })

  it('settings drops an earlier link outcome when a new link or unlink begins', async () => {
    session = { recentFor: 9 }
    providers = [github]
    linkable = [github]
    identities = [{ id: identityId, provider: 'gitlab', label: 'GitLab', email: null }]
    antiforgery = 'unavailable'
    await renderApp('/users/settings?reason=external-link-failed')
    await screen.findByTestId('settings-outcome')

    await fireEvent.click(await screen.findByRole('button', { name: 'Link GitHub' }))

    await waitFor(() =>
      expect(text('identities-error')).toBe('Linking GitHub is unavailable right now. Try again in a moment.'),
    )
    expect(screen.queryByTestId('settings-outcome')).toBeNull()

    cleanup()
    antiforgery = 'ok'
    serveUnsafe('delete', `/app-api/account/external-identities/${identityId}`, () =>
      problem(503, 'urn:grimoire:problem:identity-unavailable'),
    )
    await renderApp('/users/settings?reason=external-linked')
    await screen.findByTestId('settings-outcome')

    await fireEvent.click(await screen.findByRole('button', { name: 'Unlink GitLab' }))

    await waitFor(() =>
      expect(text('identities-error')).toBe(
        'Linked identities are unavailable right now. Nothing was changed. Try again in a moment.',
      ),
    )
    expect(screen.queryByTestId('settings-outcome')).toBeNull()
  })

  it('never carries a reason into a return path', async () => {
    session = { recentFor: -1 }
    await renderApp('/users/settings?reason=external-linked')

    await waitFor(() => expect(url().pathname).toBe('/users/log-in'))
    expect(url().searchParams.get('returnUrl')).toBe('/users/settings')
    expect(url().searchParams.get('reason')).toBe('reauthentication-required')
  })

  it.each([
    ['/users/settings?reason=external-linked', '/users/settings'],
    ['/catalog/mtg/cards?q=bolt&reason=x&page=2#top', '/catalog/mtg/cards?q=bolt&page=2#top'],
    ['/catalog/mtg/cards?reasonable=1', '/catalog/mtg/cards?reasonable=1'],
    ['/catalog/mtg/cards', '/catalog/mtg/cards'],
    ['/a/../b?reason=x', '/a/../b'],
  ])('withoutReason(%s) is %s', (path, expected) => {
    expect(withoutReason(path)).toBe(expected)
  })
})
