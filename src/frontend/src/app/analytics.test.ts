import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'
import { defineComponent, h } from 'vue'
import { createWebHistory, type RouterHistory } from 'vue-router'

import { forgetAntiforgeryToken } from '@/api'
import { announce } from '@/shared/announcer'
import { notices } from '@/shared/notices'
import { analyticsDeniedMessage, reportAnalyticsDenied } from '@/shared/session'

import AppShell from './AppShell.vue'
import { listResponse } from './collectionFixtures'
import { createAppRouter } from './router'
import { loadRouteViews } from './routeViews'

// The analytics route guard and denial handling. Each test replaces the analytics route with a
// stand-in that has the same route meta, so no dashboard view loads.

const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
const otherUserId = '9b2c4d6e-8f0a-4b1c-9d2e-3f4a5b6c7d8e'

type Who = 'premium' | 'free' | 'anonymous'

let who: Who = 'premium'
let signedInUserId = userId
let sessionReads = 0
/** Every analytics request, as `METHOD path`. */
let analyticsRequests: string[] = []

function sessionBody(current: Who) {
  return current === 'anonymous'
    ? { authenticated: false, isAdministrator: false, hasAnalyticsCapability: false, providers: [] }
    : {
        authenticated: true,
        userId: signedInUserId,
        email: 'collector@example.test',
        recentAuthenticationExpiresAt: null,
        isAdministrator: false,
        hasAnalyticsCapability: current === 'premium',
        providers: [],
      }
}

const server = setupServer(
  http.get('/app-api/account/session', () => {
    sessionReads += 1
    return HttpResponse.json(sessionBody(who))
  }),
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  http.get('/app-api/collection/cards', () => HttpResponse.json(listResponse([]))),
  http.post('/app-api/analytics/events', () => new HttpResponse(null, { status: 204 })),
  http.all('/app-api/analytics/*', ({ request }) => {
    analyticsRequests.push(`${request.method} ${new URL(request.url).pathname}`)
    return HttpResponse.json({}, { status: 500 })
  }),
)
const histories: RouterHistory[] = []

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['collection', 'log-in'])
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
afterEach(async () => {
  cleanup()
  // The announcer outlives the view; start each test with it empty.
  await announce('')
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  forgetAntiforgeryToken()
  who = 'premium'
  signedInUserId = userId
  sessionReads = 0
  analyticsRequests = []
})
afterAll(() => server.close())

const StandIn = defineComponent({
  name: 'AnalyticsStandIn',
  setup: () => () => h('h1', { tabindex: -1 }, 'Analytics Stand-In'),
})

async function renderApp(path: string) {
  window.history.replaceState(null, '', path)
  const history = createWebHistory('/')
  histories.push(history)
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const router = createAppRouter(history, queryClient)
  router.addRoute({
    path: '/analytics',
    name: 'analytics',
    component: StandIn,
    meta: { title: 'Analytics', requiresSession: true, requiresAnalytics: true },
  })
  render(AppShell, { global: { plugins: [router, [VueQueryPlugin, { queryClient }]] } })
  await router.isReady()
  return router
}

function currentUrl() {
  return decodeURIComponent(`${window.location.pathname}${window.location.search}`)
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

async function standInReady() {
  await screen.findByRole('heading', { level: 1, name: 'Analytics Stand-In' })
}

describe('analytics routing', () => {
  it('shows the header Analytics link only with the analytics capability', async () => {
    await renderApp('/cards')
    const premiumNavigation = await screen.findByRole('navigation', { name: 'Primary Navigation' })
    expect((await within(premiumNavigation).findByRole('link', { name: 'Analytics' })).getAttribute('href')).toBe('/analytics')
    cleanup()

    who = 'free'
    await renderApp('/cards')
    const freeNavigation = await screen.findByRole('navigation', { name: 'Primary Navigation' })
    await within(freeNavigation).findByRole('link', { name: 'Collection' })
    expect(within(freeNavigation).queryByRole('link', { name: 'Analytics' })).toBeNull()
  })

  it('opens an analytics route for a user with the analytics capability', async () => {
    await renderApp('/analytics')

    await standInReady()
    expect(currentUrl()).toBe('/analytics')
    expect(announcer().textContent).not.toBe(analyticsDeniedMessage)
    expect(notices.value).toEqual([])
  })

  it('sends a signed-in user without the capability to the collection with the denial, and no analytics request', async () => {
    who = 'free'
    await renderApp('/analytics')

    await waitFor(() => expect(announcer().textContent).toBe(analyticsDeniedMessage))
    expect(analyticsDeniedMessage).toBe('Analytics is not enabled for your account yet. Ask an administrator to turn it on.')
    await expectNotice(analyticsDeniedMessage, 'failure', 'stays')
    expect(currentUrl()).toBe('/cards')
    expect(screen.queryByText('Analytics Stand-In')).toBeNull()
    expect(analyticsRequests).toEqual([])
  })

  it('sends an anonymous visitor to sign-in with the analytics path kept', async () => {
    who = 'anonymous'
    await renderApp('/analytics')

    await waitFor(() => expect(window.location.pathname).toBe('/users/log-in'))
    const query = new URLSearchParams(window.location.search)
    expect(query.get('returnUrl')).toBe('/analytics')
    expect(query.get('reason')).toBe('sign-in-required')
    expect(analyticsRequests).toEqual([])
  })

  it('on a focus recheck that finds the same user without the capability, leaves for the collection with the denial', async () => {
    await renderApp('/analytics')
    await standInReady()

    who = 'free'
    window.dispatchEvent(new Event('focus'))

    await waitFor(() => expect(currentUrl()).toBe('/cards'))
    await waitFor(() => expect(announcer().textContent).toBe(analyticsDeniedMessage))
    await expectNotice(analyticsDeniedMessage, 'failure', 'stays')
    expect(screen.queryByText('Analytics Stand-In')).toBeNull()
  })

  it('on a switch to a user without the capability, leaves the analytics route rather than remount it', async () => {
    await renderApp('/analytics')
    await standInReady()

    who = 'free'
    signedInUserId = otherUserId
    window.dispatchEvent(new Event('focus'))

    await waitFor(() => expect(currentUrl()).toBe('/cards'))
    await waitFor(() =>
      expect(announcer().textContent).toBe('The signed-in account changed in another tab. This page now shows the current account.'),
    )
    await expectNotice('The signed-in account changed in another tab. This page now shows the current account.', 'success', 'stays')
    expect(screen.queryByText('Analytics Stand-In')).toBeNull()
  })

  it('on a reported 403, rechecks the session and leaves for the collection with the denial', async () => {
    await renderApp('/analytics')
    await standInReady()
    const readsBefore = sessionReads

    who = 'free'
    await reportAnalyticsDenied()

    expect(sessionReads).toBeGreaterThan(readsBefore)
    await waitFor(() => expect(currentUrl()).toBe('/cards'))
    await waitFor(() => expect(announcer().textContent).toBe(analyticsDeniedMessage))
    await expectNotice(analyticsDeniedMessage, 'failure', 'stays')
  })

  it('on a reported 403, leaves even when the recheck still reports the capability, because the server refused', async () => {
    await renderApp('/analytics')
    await standInReady()

    await reportAnalyticsDenied()

    await waitFor(() => expect(currentUrl()).toBe('/cards'))
    await waitFor(() => expect(announcer().textContent).toBe(analyticsDeniedMessage))
    await expectNotice(analyticsDeniedMessage, 'failure', 'stays')
  })

  it('a reported 403 off an analytics route leaves the page where it is', async () => {
    await renderApp('/cards')
    await waitFor(() => expect(sessionReads).toBeGreaterThan(0))

    await reportAnalyticsDenied()

    expect(currentUrl()).toBe('/cards')
    expect(announcer().textContent).not.toBe(analyticsDeniedMessage)
    expect(notices.value).toEqual([])
  })
})
