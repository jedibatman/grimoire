import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import { forgetAntiforgeryToken } from '@/api'
import { announce } from '@/shared/announcer'
import { takeLinkToken } from '@/shared/linkTokenHolder'
import { fullPageNavigation } from '@/shared/returnNavigation'

import AppShell from './AppShell.vue'
import { createAppRouter } from './router'
import { loadRouteViews } from './routeViews'

// The "Continue authorization" mode of `/users/log-in` (`continue=authorize`): the authorization
// endpoint sent the browser here after keeping the client's request in its own cookie, so every
// sign-in from this page returns to the resume path, `/openid/authorize/continue`, which the SPA
// opens with a full-page `location.assign` through the existing `next` handling.

const userA = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
const continuePath = '/openid/authorize/continue'

let session: { user: string; email: string } | null = null
let providers: Array<{ slug: string; label: string }> = []
const accessRequests: unknown[] = []
const posts: Array<{ action: string; fields: Record<string, string> }> = []
/** The `next` the server's sign-in answers with. */
let signInNext = continuePath

const server = setupServer(
  http.get('/app-api/account/session', () =>
    HttpResponse.json(
      session === null
        ? { authenticated: false, providers }
        : { authenticated: true, userId: session.user, email: session.email, recentAuthenticationExpiresAt: null, providers },
    ),
  ),
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  http.post('/app-api/account/access-requests', async ({ request }) => {
    accessRequests.push(await request.json())
    return new HttpResponse(null, { status: 202 })
  }),
  http.post('/app-api/account/magic-links/consume', () => {
    session = { user: userA, email: 'a@example.test' }
    return HttpResponse.json({ userId: userA, next: signInNext })
  }),
  http.post('/app-api/account/external-approvals/preview', () => HttpResponse.json({ label: 'GitHub' })),
  http.post('/app-api/account/external-approvals/consume', () => {
    session = { user: userA, email: 'a@example.test' }
    return HttpResponse.json({ userId: userA, next: signInNext })
  }),
)

const histories: RouterHistory[] = []

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['check-email', 'external-approval-confirm', 'home', 'log-in', 'magic-link-confirm'])
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
beforeEach(() => {
  // A top-level form post would leave the page; record what it would send instead.
  vi.spyOn(HTMLFormElement.prototype, 'submit').mockImplementation(function (this: HTMLFormElement) {
    posts.push({
      action: `${new URL(this.action).pathname}${new URL(this.action).search}`,
      fields: Object.fromEntries([...new FormData(this).entries()].map(([name, value]) => [name, String(value)])),
    })
  })
})
afterEach(() => {
  vi.restoreAllMocks()
  cleanup()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  session = null
  providers = []
  accessRequests.length = 0
  posts.length = 0
  signInNext = continuePath
  takeLinkToken('magic-link')
  takeLinkToken('external-approval')
  forgetAntiforgeryToken()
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
  return router
}

function url() {
  return new URL(window.location.href)
}

describe('continue authorization', () => {
  it('shows the Continue Authorization copy and returns every link sign-in to the resume path', async () => {
    await renderApp('/users/log-in?continue=authorize')

    const heading = await screen.findByRole('heading', { level: 1, name: 'Continue Authorization' })
    expect(heading.getAttribute('tabindex')).toBe('-1')
    expect(screen.getByText(/Sign in to continue the authorization an application asked for/u)).toBeTruthy()

    await fireEvent.update(screen.getByLabelText('Email'), 'reader@example.test')
    await fireEvent.click(screen.getByRole('button', { name: 'Email Me A Sign-In Link' }))

    expect(await screen.findByRole('heading', { level: 1, name: 'Check Your Email' })).toBeTruthy()
    expect(accessRequests).toEqual([{ email: 'reader@example.test', returnUrl: continuePath }])
    // Check-email keeps the resume path, so a link opened in another tab still resumes here.
    expect(url().pathname).toBe('/users/check-email')
    expect(url().searchParams.get('returnUrl')).toBe(continuePath)
  })

  it('ignores any other return path while continuing an authorization', async () => {
    await renderApp('/users/log-in?continue=authorize&returnUrl=%2Fcatalog')

    await screen.findByRole('heading', { level: 1, name: 'Continue Authorization' })
    await fireEvent.update(screen.getByLabelText('Email'), 'reader@example.test')
    await fireEvent.click(screen.getByRole('button', { name: 'Email Me A Sign-In Link' }))

    await screen.findByRole('heading', { level: 1, name: 'Check Your Email' })
    expect(accessRequests).toEqual([{ email: 'reader@example.test', returnUrl: continuePath }])
  })

  it('starts an external sign-in that returns to the resume path', async () => {
    providers = [{ slug: 'github', label: 'GitHub' }]
    await renderApp('/users/log-in?continue=authorize')

    await fireEvent.click(await screen.findByRole('button', { name: 'Continue With GitHub' }))

    await waitFor(() => expect(posts).toHaveLength(1))
    // The action query keeps the mode even when the server refuses before reading the form.
    expect(posts[0]).toEqual({
      action: '/auth/github?continue=authorize',
      fields: { __RequestVerificationToken: 'token-1', returnUrl: continuePath },
    })
  })

  it('posts an ordinary external sign-in without the continue query', async () => {
    providers = [{ slug: 'github', label: 'GitHub' }]
    await renderApp('/users/log-in')

    await fireEvent.click(await screen.findByRole('button', { name: 'Continue With GitHub' }))

    await waitFor(() => expect(posts).toHaveLength(1))
    expect(posts[0]?.action).toBe('/auth/github')
  })

  it('treats an exact returnUrl of the resume path as Continue Authorization mode', async () => {
    providers = [{ slug: 'github', label: 'GitHub' }]
    await renderApp(`/users/log-in?returnUrl=${encodeURIComponent(continuePath)}`)

    expect(await screen.findByRole('heading', { level: 1, name: 'Continue Authorization' })).toBeTruthy()
    await fireEvent.click(screen.getByRole('button', { name: 'Continue With GitHub' }))
    await waitFor(() => expect(posts).toHaveLength(1))
    expect(posts[0]?.action).toBe('/auth/github?continue=authorize')
  })

  it('keeps Continue Authorization mode through Use A Different Email', async () => {
    await renderApp('/users/log-in?continue=authorize')
    await screen.findByRole('heading', { level: 1, name: 'Continue Authorization' })
    await fireEvent.update(screen.getByLabelText('Email'), 'reader@example.test')
    await fireEvent.click(screen.getByRole('button', { name: 'Email Me A Sign-In Link' }))
    await screen.findByRole('heading', { level: 1, name: 'Check Your Email' })

    const back = screen.getByRole('link', { name: 'Use A Different Email' })
    expect(back.getAttribute('href')).toBe('/users/log-in?continue=authorize')
    await fireEvent.click(back)

    expect(await screen.findByRole('heading', { level: 1, name: 'Continue Authorization' })).toBeTruthy()
    expect(url().search).toBe('?continue=authorize')
  })

  it('shows a refused external sign-in, stays in Continue Authorization mode, and strips only the reason', async () => {
    providers = [{ slug: 'github', label: 'GitHub' }]
    await renderApp('/users/log-in?reason=external-failed&continue=authorize')

    const outcome = await screen.findByTestId('sign-in-outcome')
    expect(outcome.textContent?.trim()).toBe('The external identity could not be used to sign in.')
    expect(outcome.getAttribute('role')).toBe('alert')
    expect(screen.getByRole('heading', { level: 1, name: 'Continue Authorization' })).toBeTruthy()
    await waitFor(() => expect(url().search).toBe('?continue=authorize'))

    // A retry from here still returns to the resume path.
    await fireEvent.click(screen.getByRole('button', { name: 'Continue With GitHub' }))
    await waitFor(() => expect(posts).toHaveLength(1))
    expect(posts[0]?.fields['returnUrl']).toBe(continuePath)
  })

  it('keeps the Continue Authorization copy over the reauthentication copy for a signed-in visitor', async () => {
    session = { user: userA, email: 'a@example.test' }
    await renderApp('/users/log-in?continue=authorize')

    expect(await screen.findByRole('heading', { level: 1, name: 'Continue Authorization' })).toBeTruthy()
    expect(screen.queryByRole('heading', { level: 1, name: 'Confirm It Is You' })).toBeNull()
    expect(screen.getByText(/An application asked you to sign in again/u)).toBeTruthy()
    const input = screen.getByLabelText<HTMLInputElement>('Email')
    expect(input.value).toBe('a@example.test')
    expect(input.readOnly).toBe(true)
    // Reauthentication re-proves the account's own email: no external provider is offered.
    expect(screen.queryByTestId('provider-choices')).toBeNull()

    await fireEvent.click(screen.getByRole('button', { name: 'Email Me A Sign-In Link' }))
    await screen.findByRole('heading', { level: 1, name: 'Check Your Email' })
    expect(accessRequests).toEqual([{ email: 'a@example.test', returnUrl: continuePath }])
  })

  it.each(['', '?continue=other', '?continue=authorize&continue=authorize'])(
    'uses the ordinary copy for /users/log-in%s',
    async (query) => {
      await renderApp(`/users/log-in${query}`)

      expect(await screen.findByRole('heading', { level: 1, name: 'Sign In Or Create Your Account' })).toBeTruthy()
      await fireEvent.update(screen.getByLabelText('Email'), 'reader@example.test')
      await fireEvent.click(screen.getByRole('button', { name: 'Email Me A Sign-In Link' }))
      await screen.findByRole('heading', { level: 1, name: 'Check Your Email' })
      expect(accessRequests).toEqual([{ email: 'reader@example.test' }])
    },
  )
})

// The sign-in pages follow `next` through `followNext`: only the exact resume path leaves the SPA,
// through `window.location.assign` (observed via `fullPageNavigation`, because jsdom's Location
// methods cannot be replaced); any other value is a validated router path, and a refused one is `/`.
const linkToken = 'tok_Sample-Token_value'

const signInPages = [
  {
    page: 'MagicLinkConfirmView',
    path: `/users/log-in/${linkToken}`,
    heading: 'Confirm Sign-In',
    button: 'Sign in only this time',
  },
  {
    page: 'ExternalApprovalConfirmView',
    path: `/users/external-identities/confirm/${linkToken}`,
    heading: 'Approve External Sign-In',
    button: 'Approve And Sign In',
  },
] as const

describe.each(signInPages)('$page resume', ({ path, heading, button }) => {
  async function signInWith(next: string) {
    signInNext = next
    const assign = vi.spyOn(fullPageNavigation, 'assign').mockImplementation(() => undefined)
    const router = await renderApp(path)
    const replace = vi.spyOn(router, 'replace')
    await screen.findByRole('heading', { level: 1, name: heading })
    await fireEvent.click(await screen.findByRole('button', { name: button }))
    return { assign, replace }
  }

  it('opens the resume path with a full-page location.assign', async () => {
    const { assign, replace } = await signInWith(continuePath)

    await waitFor(() => expect(assign).toHaveBeenCalledTimes(1))
    // The resume path itself, resolved against this origin, with nothing added.
    expect(assign).toHaveBeenCalledWith(new URL(continuePath, window.location.origin).href)
    const target = new URL(assign.mock.calls[0]?.[0] ?? '')
    expect([target.origin, target.pathname, target.search, target.hash]).toEqual([
      window.location.origin,
      continuePath,
      '',
      '',
    ])
    expect(replace).not.toHaveBeenCalled()
  })

  it.each([
    '/openid/authorize?client_id=x',
    '//evil.example/openid/authorize/continue',
    '/openid%2Fauthorize%2Fcontinue',
    '/%6Fpenid/authorize/continue',
    '/OpenID/authorize/continue',
    '/openid/authorize/continue?x=1',
  ])('never assigns a forged next %s, and goes home instead', async (next) => {
    const { assign, replace } = await signInWith(next)

    await waitFor(() => expect(replace).toHaveBeenCalledWith('/'))
    expect(assign).not.toHaveBeenCalled()
  })
})
