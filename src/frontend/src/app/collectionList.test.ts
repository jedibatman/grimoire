import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import type { CollectionCardSummary } from '@/api'

import AppShell from './AppShell.vue'
import { boltGroupId, collectionCard, listMeta, listResponse, manualCard, wastesCard, wastesGroupId } from './collectionFixtures'
import { createAppRouter } from './router'
import { loadRouteViews, loadShellSlots } from './routeViews'

/** The collection list page, split from `collection.test.ts` so changes that edit it do not share one file. */

const cardsUrl = '/app-api/collection/cards'
const traceId = '00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01'
const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'

interface Call {
  method: string
  search: string
}

let calls: Call[] = []
let groups: CollectionCardSummary[] = []

function problem(status: number, body: Record<string, unknown>) {
  return HttpResponse.json(
    { title: 'Problem', status, traceId, ...body },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

const server = setupServer(
  http.get('/app-api/account/session', () =>
    HttpResponse.json({
      authenticated: true,
      userId,
      email: 'collector@example.test',
      recentAuthenticationExpiresAt: null,
      providers: [],
    }),
  ),
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  http.get(cardsUrl, ({ request }) => {
    const url = new URL(request.url)
    calls.push({ method: request.method, search: url.search })
    const sort = url.searchParams.get('sort') === 'value_desc' ? 'value_desc' : 'name_identity'
    // Like the server, the stats count the groups there are.
    return HttpResponse.json(listResponse(groups, { sort, stats: { ...listMeta().stats, unique_cards: groups.length } }))
  }),
  // Product events are on; answer them like the server does so they never count as unhandled.
  http.post('/app-api/analytics/events', () => new HttpResponse(null, { status: 204 })),
)
const histories: RouterHistory[] = []

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['collection'])
await loadShellSlots()
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  // jsdom does not implement scrolling; the router's scrollBehavior calls it on navigation.
  window.scrollTo = () => {}
})
beforeEach(() => {
  groups = [collectionCard(), manualCard(), wastesCard()]
  calls = []
})
afterEach(() => {
  cleanup()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  localStorage.clear()
  sessionStorage.clear()
})
afterAll(() => server.close())

/** Mounts the shell at `path`, like a fresh page load or a refresh of that URL. */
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

function currentUrl() {
  return decodeURI(`${window.location.pathname}${window.location.search}`)
}

/** An element's words, with each run of white space as one space. */
function tileText(element: Element): string {
  return element.textContent?.replace(/\s+/gu, ' ').trim() ?? ''
}

function collectionStatus() {
  return document.querySelector('.collection-status')?.textContent?.trim() ?? ''
}

describe('collection list', () => {
  it('shows the stats, the add actions, and one row per group with its links', async () => {
    await renderApp('/cards')

    expect(await screen.findByRole('heading', { level: 2, name: 'Your Cards' })).toBeTruthy()
    expect(screen.getByRole('heading', { level: 1, name: 'Collection' })).toBeTruthy()
    expect(document.title).toBe('Collection · Grimoire')
    expect(collectionStatus()).toBe('Showing 3 entries, by name.')

    const stats = screen.getByRole('region', { name: 'Collection summary' })
    expect(within(stats).getByText('$2.50')).toBeTruthy()
    expect(within(stats).getByText('Based on MTG prices refreshed Nov 20, 2026.')).toBeTruthy()
    expect(within(stats).getByText('5')).toBeTruthy()
    expect([...stats.querySelectorAll('.stat-tile')].slice(1).map(tileText)).toEqual([
      'Total copies 5 Every copy you own.',
      'Different cards 2 Each card counted once, whatever its printing, finish, or condition.',
    ])
    expect(screen.getByText('Every card you own, with its condition, notes, and value.')).toBeTruthy()
    expect(document.querySelector('.list-header .field-hint')).toBeNull()

    const adds = screen.getByRole('region', { name: 'Add cards' })
    const links = within(adds).getAllByRole('link').map((link) => link.getAttribute('href'))
    expect(links).toEqual([
      '/catalog/mtg/cards?acquisition_context=single_card',
      '/catalog/mtg/cards?acquisition_context=pack',
      '/cards/new?game=other&acquisition_context=manual',
      '/cards/quick-add',
      '/cards/import-export',
    ])
    expect(tileText(within(adds).getByRole('link', { name: /^Manual add/u }))).toBe(
      'Manual add Type the details yourself. For other games, or a card the catalog does not have.',
    )
    const importExport = within(adds).getByRole('link', { name: /^Import And Export/u })
    expect(importExport.textContent?.replace(/\s+/gu, ' ').trim()).toBe(
      'Import And Export Move cards in and out with files. Bring in a ManaBox CSV or a Grimoire backup, or download your collection as either.',
    )

    expect(screen.getByRole('link', { name: 'Lightning Bolt' }).getAttribute('href')).toBe(`/cards/${boltGroupId}`)
    expect(screen.getByRole('link', { name: 'Edit Wastes' }).getAttribute('href')).toBe(`/cards/${wastesGroupId}/edit`)
    expect(screen.getByRole('button', { name: 'Delete Pikachu' }).getAttribute('aria-haspopup')).toBe('dialog')
    expect(screen.getByText('Trade binder')).toBeTruthy()
    expect(screen.getByText('3 copies')).toBeTruthy()
    expect(screen.getByText('Unavailable')).toBeTruthy()
    // Only the entry added by hand is marked; one with a catalog print carries no mark.
    expect([...document.querySelectorAll('.card-row .chips')].map((chips) => [...chips.children].map(tileText))).toEqual([
      ['1 copy', 'Foil', 'Near Mint'],
      ['1 copy', 'Nonfoil', 'Near Mint', 'Manual'],
      ['3 copies', 'Nonfoil', 'Near Mint'],
    ])
  })

  it('reads the summary with thousands separators, and different cards rather than entries', async () => {
    const entries = Array.from({ length: 5_552 }, (_, index) =>
      collectionCard({ id: `71000000-0000-4000-8000-${String(index).padStart(12, '0')}`, copy_count: index === 0 ? 1_000 : 1 }),
    )
    server.use(
      http.get(cardsUrl, () =>
        HttpResponse.json(
          listResponse(entries, {
            stats: { ...listMeta().stats, total_copies: 11_718, unique_cards: 5_552, different_cards: 3_958 },
          }),
        ),
      ),
    )
    await renderApp('/cards')

    const stats = await screen.findByRole('region', { name: 'Collection summary' }, { timeout: 20_000 })
    expect([...stats.querySelectorAll('.stat-label')].map(tileText)).toEqual(['Collection value', 'Total copies', 'Different cards'])
    expect([...stats.querySelectorAll('.stat-value')].map(tileText)).toEqual(['$2.50', '11,718', '3,958'])
    expect(collectionStatus()).toBe('Showing 5,552 entries, by name.')
    expect(document.querySelector('.card-row .chips li')?.textContent?.trim()).toBe('1,000 copies')
  }, 30_000)

  it('shows the empty state with its own heading', async () => {
    server.use(
      http.get(cardsUrl, () =>
        HttpResponse.json(
          listResponse([], {
            stats: {
              total_value_usd: null,
              total_value_usd_display: null,
              total_copies: 0,
              unique_cards: 0,
              different_cards: 0,
              priced_groups: 0,
              missing_finish_groups: 0,
              missing_price_groups: 0,
            },
          }),
        ),
      ),
    )
    await renderApp('/cards')

    expect(await screen.findByRole('heading', { level: 2, name: 'No Cards Yet' })).toBeTruthy()
    expect(collectionStatus()).toBe('Your collection is empty.')
    const empty = screen.getByRole('region', { name: 'No Cards Yet' })
    expect(empty.querySelector('p')?.textContent?.replace(/\s+/gu, ' ').trim()).toBe(
      'Your collection is empty. Use Single-card add or Pack add to find a print in the MTG catalog, Import And Export to bring in a ManaBox export or a Grimoire backup, or Manual add for other games.',
    )
    expect(
      screen.getByText('No prices yet. Add cards from the catalog, with a finish, to see what your collection is worth.'),
    ).toBeTruthy()
  })

  it('canonicalizes the address and sorts with the radio group', async () => {
    const router = await renderApp('/cards?sort=bogus&page=2')
    await screen.findByRole('heading', { level: 2, name: 'Your Cards' })
    expect(currentUrl()).toBe('/cards')

    const sort = screen.getByRole('group', { name: 'Sort' })
    expect(within(sort).getByRole('radio', { name: 'Name' })).toHaveProperty('checked', true)
    await fireEvent.click(within(sort).getByRole('radio', { name: 'Highest value' }))
    await waitFor(() => expect(currentUrl()).toBe('/cards?sort=value_desc'))
    await waitFor(() => expect(collectionStatus()).toBe('Showing 3 entries, highest value first.'))
    expect(calls.some((call) => call.method === 'GET' && call.search === '?sort=value_desc')).toBe(true)
    // A history replace: Back leaves the page rather than undoing the order.
    expect(router.currentRoute.value.query).toEqual({ sort: 'value_desc' })

    await fireEvent.click(screen.getByRole('radio', { name: 'Name' }))
    await waitFor(() => expect(currentUrl()).toBe('/cards'))
  })

  it('shows Collection Not Set Up for an absent collection and checks again', async () => {
    let unavailable = true
    server.use(
      http.get(cardsUrl, () =>
        unavailable
          ? problem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'absent' })
          : HttpResponse.json(listResponse([], { stats: { ...listMeta().stats, unique_cards: 0, different_cards: 0 } })),
      ),
    )
    await renderApp('/cards')

    expect(await screen.findByRole('heading', { level: 2, name: 'Collection Not Set Up' })).toBeTruthy()
    unavailable = false
    await fireEvent.click(screen.getByRole('button', { name: 'Check Again' }))
    expect(await screen.findByRole('heading', { level: 2, name: 'No Cards Yet' })).toBeTruthy()
  })

  it('shows Collection Not Readable for an incompatible collection', async () => {
    server.use(
      http.get(cardsUrl, () =>
        problem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'incompatible' }),
      ),
    )
    await renderApp('/cards')

    expect(await screen.findByRole('heading', { level: 2, name: 'Collection Not Readable' })).toBeTruthy()
  })

  it('shows a retryable error for an unexpected failure', async () => {
    server.use(http.get(cardsUrl, () => problem(500, { type: 'about:blank' })))
    await renderApp('/cards')

    expect(await screen.findByRole('heading', { level: 2, name: 'Collection Could Not Be Shown' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Try Again' })).toBeTruthy()
    expect(collectionStatus()).toBe('The collection could not be shown.')
  })
})
