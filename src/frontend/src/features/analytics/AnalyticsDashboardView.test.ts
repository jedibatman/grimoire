import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest'
import { defineComponent, h } from 'vue'
import { createRouter, createWebHistory, RouterView, type RouterHistory } from 'vue-router'

import { forgetAntiforgeryToken, type AnalyticsDashboard } from '@/api'
import { loadRouteViews } from '@/app/routeViews'
import { announce, announcement } from '@/shared/announcer'
import { notices } from '@/shared/notices'
import { analyticsDeniedMessage, ensureSession, installSession } from '@/shared/session'

import { analyticsRoutes } from './index'
import { analyticsLoadFailureMessage } from './presentation'
import {
  concentration,
  historyDashboard,
  movement,
  singleDashboard,
  snapshot,
  unpricedDashboard,
  userId,
} from './testing/fixtures'

// The dashboard view on a test router: the analytics route as `analyticsRoutes` declares it, a
// stand-in collection page, and session handling installed. The route guard that turns away a
// session without the capability is the app router's, covered in src/app/analytics.test.ts.

const traceId = '00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01'

type Who = 'premium' | 'free' | 'anonymous'

let who: Who = 'premium'
let sessionReads = 0
let dashboardPosts = 0
let answer: () => Response = () => HttpResponse.json(historyDashboard())

function problem(status: number, body: Record<string, unknown> = {}) {
  return HttpResponse.json(
    { title: 'Problem', status, traceId, ...body },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

function serve(dashboard: AnalyticsDashboard): void {
  answer = () => HttpResponse.json(dashboard)
}

const server = setupServer(
  http.get('/app-api/account/session', () => {
    sessionReads += 1
    return HttpResponse.json(
      who === 'anonymous'
        ? { authenticated: false, isAdministrator: false, hasAnalyticsCapability: false, providers: [] }
        : {
            authenticated: true,
            userId,
            email: 'collector@example.test',
            recentAuthenticationExpiresAt: null,
            isAdministrator: false,
            hasAnalyticsCapability: who === 'premium',
            providers: [],
          },
    )
  }),
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  http.post('/app-api/analytics/dashboard', () => {
    dashboardPosts += 1
    return answer()
  }),
)

const histories: RouterHistory[] = []

const Placeholder = defineComponent({
  name: 'CollectionStandIn',
  setup: () => () => h('h1', { tabindex: -1 }, 'Collection Stand-In'),
})

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['analytics'])
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
beforeEach(async () => {
  await announce('')
})
afterEach(() => {
  cleanup()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  forgetAntiforgeryToken()
  who = 'premium'
  sessionReads = 0
  dashboardPosts = 0
  answer = () => HttpResponse.json(historyDashboard())
})
afterAll(() => server.close())

async function renderDashboard() {
  window.history.replaceState(null, '', '/analytics')
  const history = createWebHistory('/')
  histories.push(history)
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const router = createRouter({
    history,
    routes: [
      ...analyticsRoutes,
      { path: '/cards', name: 'collection', component: Placeholder },
      { path: '/:pathMatch(.*)*', name: 'not-found', component: Placeholder },
    ],
  })
  installSession(router, queryClient)
  await ensureSession()
  render(RouterView, { global: { plugins: [router, [VueQueryPlugin, { queryClient }]] } })
  await router.isReady()
  return router
}

function currentUrl(): string {
  return window.location.pathname
}

function status(): string {
  return document.querySelector('.analytics-status')?.textContent?.trim() ?? ''
}

async function loaded(): Promise<void> {
  await screen.findByRole('heading', { level: 2, name: 'Recent Daily Value' })
}

function tile(id: string): HTMLElement {
  return screen.getByTestId(`analytics-tile-${id}`)
}

/** An element's text with its child elements' texts apart, as separate lines or blocks read. */
function text(element: Node): string {
  const parts = [...element.childNodes].map((node) => (node.nodeType === Node.TEXT_NODE ? (node.textContent ?? '') : text(node)))
  return parts.join(' ').replace(/\s+/gu, ' ').trim()
}

function region(name: string): HTMLElement {
  return screen.getByRole('region', { name })
}

/** Each body row's cells as text, row header first. */
function bodyRows(table: HTMLElement): string[][] {
  return within(table)
    .getAllByRole('row')
    .slice(1)
    .map((row) => [...within(row).getAllByRole('rowheader'), ...within(row).getAllByRole('cell')].map(text))
}

describe('analytics route', () => {
  it('is the lazy /analytics route that needs a session and the analytics capability', () => {
    expect(analyticsRoutes).toHaveLength(1)
    const [route] = analyticsRoutes
    expect(route?.path).toBe('/analytics')
    expect(route?.name).toBe('analytics')
    expect(route?.meta).toEqual({ title: 'Analytics', requiresSession: true, requiresAnalytics: true })
    expect(typeof route?.component).toBe('function')
  })
})

describe('analytics dashboard', () => {
  it('announces loading, then the four overview tiles with today’s snapshot status', async () => {
    await renderDashboard()

    const heading = screen.getByRole('heading', { level: 1, name: 'Analytics' })
    expect(heading.getAttribute('tabindex')).toBe('-1')
    expect(screen.getByRole('status').textContent?.trim()).toBe('Loading analytics…')
    await loaded()
    expect(status()).toBe("Analytics loaded. Today's snapshot: Already current.")

    expect(text(tile('latest-value'))).toBe(
      'Latest Value $25.42 Latest snapshot from Nov 25, 2026. MTG prices refreshed Nov 25, 2026, 6:00 AM UTC.',
    )
    expect(text(tile('snapshot-window'))).toBe('Snapshot Window 4 The most recent days with a saved value.')
    expect(text(tile('pricing-coverage'))).toBe('Pricing Coverage 3 Entries with a price in the latest snapshot.')
    expect(text(tile('todays-snapshot'))).toBe(
      "Today's Snapshot Already current Today's value was already saved.",
    )
    expect(screen.queryByText('Prices were refreshed after this snapshot was captured.')).toBeNull()
    expect(dashboardPosts).toBe(1)

    expect(screen.getByText("How your collection's value changes from day to day.")).toBeTruthy()
    expect(within(region('Recent Daily Value')).getByText("Your collection's value on each saved day.")).toBeTruthy()
    expect(within(region('Top Movers')).getByText('Biggest gains between the latest two snapshots.')).toBeTruthy()
    expect(within(region('Top Losers')).getByText('Biggest drops between the latest two snapshots.')).toBeTruthy()
  })

  it('separates thousands in the pricing coverage and the history counts', async () => {
    const large = snapshot({ totalCopies: 11_718, uniqueCards: 5_552, pricedGroups: 5_001, missingFinishGroups: 1_000, missingPriceGroups: 234 })
    serve(historyDashboard({ history: [large], latestSnapshot: large }))
    await renderDashboard()
    await loaded()

    expect(text(tile('pricing-coverage'))).toBe('Pricing Coverage 5,001 Entries with a price in the latest snapshot.')
    const table = within(region('Recent Daily Value')).getByRole('table')
    expect(bodyRows(table)[0]?.slice(2)).toEqual(['11,718', '5,552', '1,234'])
  })

  it.each([
    ['captured', 'Captured now', "Today's value was saved when you opened this page."],
    ['deduplicated', 'Refreshed now', "Today's value was already saved, and was updated just now."],
    ['present', 'Already current', "Today's value was already saved."],
  ] as const)('labels a %s snapshot status “%s”', async (snapshotStatus, label, copy) => {
    serve(historyDashboard({ snapshotStatus }))
    await renderDashboard()
    await loaded()

    expect(text(tile('todays-snapshot'))).toBe(`Today's Snapshot ${label} ${copy}`)
    expect(status()).toBe(`Analytics loaded. Today's snapshot: ${label}.`)
  })

  it('adds the valuation-freshness line when prices were refreshed after the capture', async () => {
    const dashboard = historyDashboard()
    serve({ ...dashboard, valuation: { ...dashboard.valuation, pricesChangedSinceCapture: true } })
    await renderDashboard()
    await loaded()

    expect(text(tile('latest-value'))).toBe(
      'Latest Value $25.42 Latest snapshot from Nov 25, 2026. MTG prices refreshed Nov 25, 2026, 6:00 AM UTC. ' +
        'Prices were refreshed after this snapshot was captured.',
    )
  })

  it('says when MTG prices may be stale', async () => {
    const dashboard = historyDashboard()
    serve({
      ...dashboard,
      valuation: {
        ...dashboard.valuation,
        pricing: { status: 'stale', refreshedAt: '2026-11-23T06:00:00Z', refreshedAtDisplay: 'Nov 23, 2026, 6:00 AM UTC' },
      },
    })
    await renderDashboard()
    await loaded()

    expect(within(tile('latest-value')).getByText('MTG prices last refreshed Nov 23, 2026, 6:00 AM UTC and may be stale.')).toBeTruthy()
  })

  it('lists the history newest first in a captioned table with header cells', async () => {
    await renderDashboard()
    await loaded()

    const table = within(region('Recent Daily Value')).getByRole('table', { name: 'Daily snapshots, newest first' })
    expect(within(table).getAllByRole('columnheader').map(text)).toEqual([
      'Snapshot',
      'Total value',
      'Total copies',
      'Entries',
      'Missing pricing',
    ])
    expect(bodyRows(table)).toEqual([
      ['Nov 25, 2026', '$25.42', '8', '5', '2'],
      ['Nov 24, 2026', '$23.08', '8', '5', '2'],
      ['Nov 23, 2026', '$21.50', '8', '5', '2'],
      ['Nov 16, 2026', '$8.00', '2', '2', '1'],
    ])
  })

  it('shows movers and losers with a signed change that names its direction in text', async () => {
    await renderDashboard()
    await loaded()

    const movers = within(region('Top Movers')).getByRole('table', { name: 'Largest priced gains since the prior snapshot' })
    expect(within(movers).getAllByRole('columnheader').map(text)).toEqual(['Position', 'Change', 'Current value'])
    expect(bodyRows(movers)).toEqual([
      ['Lightning Bolt TLE • 32 • Foil • Near Mint • Compared to Nov 24, 2026', '+$2.85 (increase)', '$12.85'],
    ])
    expect(within(movers).getByText('+$2.85').classList.contains('delta-gain')).toBe(true)

    const losers = within(region('Top Losers')).getByRole('table', { name: 'Largest priced drops since the prior snapshot' })
    expect(bodyRows(losers)).toEqual([
      ['Wastes FIN • 309 • Nonfoil • Near Mint • Compared to Nov 24, 2026', '-$0.51 (decrease)', '$2.19'],
    ])
    expect(within(losers).getByText('-$0.51').classList.contains('delta-loss')).toBe(true)
  })

  it('shows the concentration table with each share as the server displays it', async () => {
    await renderDashboard()
    await loaded()

    const table = within(region('Concentration')).getByRole('table', {
      name: 'Largest positions by share of the latest priced total',
    })
    expect(within(table).getAllByRole('columnheader').map(text)).toEqual(['Position', 'Share of total', 'Current value'])
    expect(bodyRows(table)).toEqual([
      ['Lightning Bolt TLE • 32 • Foil • Near Mint', '50.6%', '$12.85'],
      ['Lightning Bolt TLE • 32 • Nonfoil • Near Mint', '40.8%', '$10.38'],
      ['Wastes FIN • 309 • Nonfoil • Near Mint', '8.6%', '$2.19'],
    ])
  })

  it('links back to the collection', async () => {
    await renderDashboard()
    await loaded()

    expect(screen.getByRole('link', { name: 'Back to collection' }).getAttribute('href')).toBe('/cards')
  })

  it('shows both movement empty messages for a single snapshot, with concentration still listed', async () => {
    serve(singleDashboard())
    await renderDashboard()
    await loaded()

    const waiting = 'Need at least two daily snapshots before movers and losers can stabilize.'
    expect(within(region('Top Movers')).getByText(waiting)).toBeTruthy()
    expect(within(region('Top Losers')).getByText(waiting)).toBeTruthy()
    expect(within(region('Top Movers')).queryByRole('table')).toBeNull()
    expect(within(region('Top Losers')).queryByRole('table')).toBeNull()
    expect(text(tile('snapshot-window'))).toContain('Snapshot Window 1')
    expect(bodyRows(within(region('Concentration')).getByRole('table')).map((row) => row[1])).toEqual(['87.7%', '12.3%'])
  })

  it('says no priced position changed once two snapshots exist', async () => {
    serve(historyDashboard({ movers: [], losers: [] }))
    await renderDashboard()
    await loaded()

    const unchanged = 'No priced positions changed between your latest two snapshots yet.'
    expect(within(region('Top Movers')).getByText(unchanged)).toBeTruthy()
    expect(within(region('Top Losers')).getByText(unchanged)).toBeTruthy()
  })

  it('gives an unpriced collection stable empty states and no signed amounts', async () => {
    serve(unpricedDashboard())
    await renderDashboard()
    await loaded()

    expect(text(tile('latest-value'))).toBe(
      'Latest Value $0.00 Latest snapshot from Nov 25, 2026. Nothing in that snapshot had a price. ' +
        'No successful pricing refresh has completed yet.',
    )
    expect(text(tile('pricing-coverage'))).toBe('Pricing Coverage 0 Entries with a price in the latest snapshot.')
    expect(text(tile('todays-snapshot'))).toContain('Captured now')
    expect(
      within(region('Concentration')).getByText('Add priced positions to see concentration share instead of an empty state.'),
    ).toBeTruthy()
    const page = document.querySelector('.analytics-page')?.textContent ?? ''
    expect(page).not.toContain('+$')
    expect(page).not.toContain('-$')
  })

  it('shows decimal strings exactly as sent and reads a delta’s sign without float math', async () => {
    const total = snapshot({ totalValueUsd: '0.30', totalValueUsdDisplay: '$0.30' })
    serve(
      historyDashboard({
        history: [snapshot({ snapshotDate: '2026-11-24', snapshotDateDisplay: 'Nov 24, 2026', totalValueUsd: '0.10', totalValueUsdDisplay: '$0.10' }), total],
        latestSnapshot: total,
        movers: [movement({ currentValueUsd: '0.30', currentValueUsdDisplay: '$0.30', deltaValueUsd: '0.20', deltaValueUsdDisplay: '+$0.20' })],
        losers: [movement({ deltaValueUsd: '-0.00', deltaValueUsdDisplay: '$0.00', currentValueUsd: '0.10', currentValueUsdDisplay: '$0.10' })],
        concentration: [concentration({ shareOfTotal: '0.3333333333333333333333333333', shareOfTotalDisplay: '33.3%', estimatedValueUsd: '0.10', estimatedValueUsdDisplay: '$0.10' })],
      }),
    )
    await renderDashboard()
    await loaded()

    expect(within(tile('latest-value')).getByText('$0.30')).toBeTruthy()
    expect(bodyRows(within(region('Top Movers')).getByRole('table'))[0]?.slice(1)).toEqual(['+$0.20 (increase)', '$0.30'])
    const unchanged = within(region('Top Losers')).getByText('$0.00')
    expect(unchanged.classList.contains('delta-none')).toBe(true)
    expect(text(unchanged)).toBe('$0.00 (no change)')
    expect(bodyRows(within(region('Concentration')).getByRole('table'))[0]?.slice(1)).toEqual(['33.3%', '$0.10'])
    expect(document.querySelector('.analytics-page')?.textContent).not.toMatch(/0\.3000|0\.1999|33\.33/u)
  })
})

describe('analytics dashboard denial and load failure', () => {
  it('makes no dashboard request for a session without the analytics capability', async () => {
    who = 'free'
    await renderDashboard()
    await waitFor(() => expect(sessionReads).toBeGreaterThan(0))

    expect(screen.getByRole('heading', { level: 1, name: 'Analytics' })).toBeTruthy()
    expect(status()).toBe('')
    expect(screen.queryByTestId('analytics-overview')).toBeNull()
    expect(dashboardPosts).toBe(0)
  })

  it('on a 403, rechecks the session and leaves for the collection with the denial announced', async () => {
    answer = () => problem(403, { type: 'urn:grimoire:problem:forbidden', title: 'Forbidden' })
    await renderDashboard()
    const readsBefore = sessionReads
    who = 'free'

    await waitFor(() => expect(currentUrl()).toBe('/cards'))
    await waitFor(() => expect(announcement.value).toBe(analyticsDeniedMessage))
    expect(sessionReads).toBeGreaterThan(readsBefore)
    expect(screen.queryByText('Analytics')).toBeNull()
    expect(dashboardPosts).toBe(1)
  })

  it('on a 403, leaves even when the recheck still reports the capability', async () => {
    answer = () => problem(403)
    await renderDashboard()

    await waitFor(() => expect(currentUrl()).toBe('/cards'))
    await waitFor(() => expect(announcement.value).toBe(analyticsDeniedMessage))
  })

  it.each([
    ['a 503 analytics-unavailable', () => problem(503, { type: 'urn:grimoire:problem:analytics-unavailable', analyticsState: 'capture-failed' })],
    ['a 503 with collection-unavailable', () => problem(503, { type: 'urn:grimoire:problem:analytics-unavailable', analyticsState: 'collection-unavailable' })],
    ['an unexpected 500', () => problem(500, { type: 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1' })],
    ['a network failure', () => HttpResponse.error()],
    ['an unreadable success', () => HttpResponse.json({ snapshotStatus: 'present' })],
  ])('on %s, leaves for the collection with the load-failure message', async (_label, respond) => {
    answer = respond
    await renderDashboard()

    await waitFor(() => expect(currentUrl()).toBe('/cards'))
    await waitFor(() => expect(announcement.value).toBe(analyticsLoadFailureMessage))
    expect(announcement.value).toBe(
      'Analytics could not be loaded right now. Try again from your collection page.',
    )
    // The collection page does not say why the reader is on it: a failure notice does, and stays.
    expect(notices.value.map(({ tone, text, timed }) => ({ tone, text, timed }))).toEqual([
      { tone: 'failure', text: analyticsLoadFailureMessage, timed: false },
    ])
    expect(dashboardPosts).toBe(1)
  })

  it('on a 401 whose recheck still reads signed in, leaves with the load-failure message', async () => {
    answer = () => problem(401, { type: 'urn:grimoire:problem:unauthenticated' })
    await renderDashboard()

    await waitFor(() => expect(currentUrl()).toBe('/cards'))
    await waitFor(() => expect(announcement.value).toBe(analyticsLoadFailureMessage))
    expect(notices.value.map((notice) => notice.text)).toEqual([analyticsLoadFailureMessage])
  })

  it('on a 401 whose recheck reads signed out, leaves the page to sign-in handling', async () => {
    answer = () => {
      who = 'anonymous'
      return problem(401, { type: 'urn:grimoire:problem:unauthenticated' })
    }
    await renderDashboard()
    await waitFor(() => expect(sessionReads).toBeGreaterThan(1))

    expect(announcement.value).not.toBe(analyticsLoadFailureMessage)
    expect(notices.value).toEqual([])
    expect(currentUrl()).toBe('/analytics')
  })

  it('on a principal change, says nothing and leaves the recheck to session handling', async () => {
    answer = () => problem(409, { type: 'urn:grimoire:problem:principal-changed' })
    await renderDashboard()
    await waitFor(() => expect(dashboardPosts).toBe(1))
    await waitFor(() => expect(status()).toBe(''))

    expect(currentUrl()).toBe('/analytics')
    expect(announcement.value).not.toBe(analyticsLoadFailureMessage)
    expect(notices.value).toEqual([])
  })
})
