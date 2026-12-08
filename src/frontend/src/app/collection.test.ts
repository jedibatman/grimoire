import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest'
import { type Component, type FunctionalComponent, h } from 'vue'
import { createWebHistory, RouterView, type RouterHistory } from 'vue-router'

import type { CatalogIndividualPrint, CollectionCardSummary, CollectionItemResponse } from '@/api'

import { collectionCardActionsSlotKey, type CollectionCardActionsSlotProps } from '@/shared/collectionExtensions'
import { notices } from '@/shared/notices'
import { hasUnsavedWork } from '@/shared/unsavedWork'

import AppShell from './AppShell.vue'
import { card, filterOptions, grouped, individualPrint, print, searchPage, summary } from './catalogFixtures'
import { cardSupport } from './rulesSupportFixtures'
import {
  boltGroupId,
  boltOracleId,
  boltPrintId,
  collectionCard,
  collectionPrint,
  counterspellGroupId,
  createResponse,
  itemResponse,
  listMeta,
  listResponse,
  manualCard,
  pikachuGroupId,
  wastesCard,
  wastesGroupId,
} from './collectionFixtures'
import { createAppRouter } from './router'
import { loadRouteViews, loadShellSlots } from './routeViews'

const sessionUrl = '/app-api/account/session'
const antiforgeryUrl = '/app-api/account/antiforgery'
const cardsUrl = '/app-api/collection/cards'
const cardUrl = '/app-api/collection/cards/:id'
const catalogListUrl = '/app-api/catalog/mtg/cards'
const catalogCardUrl = '/app-api/catalog/mtg/cards/:id'
const catalogPrintsUrl = '/app-api/catalog/mtg/cards/:id/prints'
const catalogPrintUrl = '/app-api/catalog/mtg/prints/:id'
const filterOptionsUrl = '/app-api/catalog/mtg/filter-options'
const traceId = '00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01'
const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'

/** A second Lightning Bolt print that offers only nonfoil, for print changes. */
const m10PrintId = '0c5a3f9e-8a4d-4b1c-9f63-2f0a3d7e5b22'
const leaPrint = print()
const m10Print = print({
  id: m10PrintId,
  set_code: 'm10',
  set_name: 'Magic 2010',
  collector_number: '146',
  available_finishes: ['nonfoil'],
})
const catalogPrints: Record<string, CatalogIndividualPrint> = {
  [boltPrintId]: individualPrint({ ...leaPrint, available_finishes: ['nonfoil', 'foil'] }),
  [m10PrintId]: individualPrint(m10Print),
}

interface Call {
  method: string
  path: string
  search: string
  body: unknown
}

let calls: Call[] = []
let groups: CollectionCardSummary[] = []
let prints: Record<string, CollectionItemResponse['print']> = {}

function problem(status: number, body: Record<string, unknown>) {
  return HttpResponse.json(
    { title: 'Problem', status, traceId, ...body },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

const notFound = () => problem(404, { type: 'urn:grimoire:problem:collection-card-not-found' })

async function record(request: Request, path: string): Promise<void> {
  const url = new URL(request.url)
  const text = request.method === 'GET' || request.method === 'DELETE' ? '' : await request.text()
  calls.push({ method: request.method, path, search: url.search, body: text === '' ? null : JSON.parse(text) })
}

function writes(): Call[] {
  return calls.filter((call) => call.method !== 'GET')
}

/** The collection store, served from `groups`; tests replace single handlers to answer problems. */
const server = setupServer(
  http.get(sessionUrl, () =>
    HttpResponse.json({
      authenticated: true,
      userId,
      email: 'collector@example.test',
      recentAuthenticationExpiresAt: null,
      providers: [],
    }),
  ),
  http.get(antiforgeryUrl, () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  http.get(cardsUrl, async ({ request }) => {
    await record(request, cardsUrl)
    const sort = new URL(request.url).searchParams.get('sort') === 'value_desc' ? 'value_desc' : 'name_identity'
    // Like the server, the stats count the groups there are.
    return HttpResponse.json(listResponse(groups, { sort, stats: { ...listMeta().stats, unique_cards: groups.length } }))
  }),
  http.get(cardUrl, async ({ request, params }) => {
    await record(request, `${cardsUrl}/${String(params['id'])}`)
    const found = groups.find((group) => group.id === params['id'])
    return found ? HttpResponse.json(itemResponse(found, prints[found.id])) : notFound()
  }),
  http.post(cardsUrl, async ({ request }) => {
    await record(request, cardsUrl)
    const created = collectionCard({ id: '71000000-0000-4000-8000-0000000000ff' })
    groups = [...groups, created]
    return HttpResponse.json(createResponse(created), { status: 201 })
  }),
  http.patch(cardUrl, async ({ request, params }) => {
    await record(request, `${cardsUrl}/${String(params['id'])}`)
    const found = groups.find((group) => group.id === params['id'])
    return found ? HttpResponse.json(found) : notFound()
  }),
  http.delete(cardUrl, async ({ request, params }) => {
    await record(request, `${cardsUrl}/${String(params['id'])}`)
    const before = groups.length
    groups = groups.filter((group) => group.id !== params['id'])
    return groups.length < before ? new HttpResponse(null, { status: 204 }) : notFound()
  }),
  http.get(catalogPrintUrl, ({ params }) => {
    const found = catalogPrints[String(params['id'])]
    return found
      ? HttpResponse.json({ data: found })
      : problem(404, { type: 'urn:grimoire:problem:catalog-print-not-found' })
  }),
  http.get(filterOptionsUrl, () => HttpResponse.json({ data: filterOptions() })),
  // The catalog detail reads rules support beside the card.
  http.get('/app-api/catalog/mtg/cards/:id/rules-support', () => HttpResponse.json({ data: cardSupport() })),
  // Product events are on; answer them like the server does so they never count as unhandled.
  http.post('/app-api/analytics/events', () => new HttpResponse(null, { status: 204 })),
)
const histories: RouterHistory[] = []

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['catalog', 'catalog-card', 'collection', 'collection-card', 'collection-new', 'log-in'])
await loadShellSlots()
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  // jsdom does not implement scrolling; the router's scrollBehavior calls it on navigation.
  window.scrollTo = () => {}
})
beforeEach(() => {
  groups = [collectionCard(), manualCard(), wastesCard()]
  prints = {}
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

/**
 * Mounts the collection routes with the card-actions slot filled, as the shell would fill it from
 * feature manifests.
 */
async function renderWithCardActions(path: string, actions: readonly Component<CollectionCardActionsSlotProps>[]) {
  window.history.replaceState(null, '', path)
  const history = createWebHistory('/')
  histories.push(history)
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const router = createAppRouter(history, queryClient)
  const provide = { [collectionCardActionsSlotKey as symbol]: actions }

  render(RouterView, { global: { plugins: [router, [VueQueryPlugin, { queryClient }]], provide } })
  await router.isReady()
  return router
}

/** A card-actions component that renders a button naming its props, in order. */
function cardActionsProbe(label: string): FunctionalComponent<CollectionCardActionsSlotProps> {
  const component: FunctionalComponent<CollectionCardActionsSlotProps> = (props) =>
    h(
      'button',
      { type: 'button' },
      [label, props.groupId, String(props.catalogPrintId), String(props.oracleCardId), props.name].join(' '),
    )
  component.props = ['groupId', 'catalogPrintId', 'oracleCardId', 'name']
  return component
}

function collectionStatus() {
  return document.querySelector('.collection-status')?.textContent?.trim() ?? ''
}

function announcement() {
  return screen.getByTestId('app-announcer').textContent?.trim() ?? ''
}

function noticeTexts(): string[] {
  return notices.value.map((notice) => notice.text)
}

/** The notice with this text, as the Notices region shows it. */
async function shownNotice(text: string): Promise<HTMLElement> {
  const shown = await within(await screen.findByRole('region', { name: 'Notices' })).findByText(text)
  return shown.closest<HTMLElement>('[data-tone]') as HTMLElement
}

/** Serves the catalog detail reads for Lightning Bolt, with both prints on the page. */
function serveBoltDetail() {
  server.use(
    http.get(catalogCardUrl, () => HttpResponse.json({ data: card({ featured_print_id: boltPrintId }) })),
    http.get(catalogPrintsUrl, () =>
      HttpResponse.json({ data: grouped([{ base: leaPrint }, { base: m10Print }], [], boltPrintId) }),
    ),
  )
}

/** Serves catalog searches and records each one's `sets[]`. */
function serveCatalogList() {
  const searches: string[][] = []
  server.use(
    http.get(catalogListUrl, ({ request }) => {
      searches.push(new URL(request.url).searchParams.getAll('sets[]'))
      return HttpResponse.json(searchPage([summary()]))
    }),
  )
  return searches
}

describe('collection list', () => {
  it('shows the stats, the add actions, and one row per group with its links', async () => {
    await renderApp('/cards')

    expect(await screen.findByRole('heading', { level: 2, name: 'Grouped Collection' })).toBeTruthy()
    expect(screen.getByRole('heading', { level: 1, name: 'Collection' })).toBeTruthy()
    expect(document.title).toBe('Collection · Grimoire')
    expect(collectionStatus()).toBe('Showing 3 groups, by name.')

    const stats = screen.getByRole('region', { name: 'Collection summary' })
    expect(within(stats).getByText('$2.50')).toBeTruthy()
    expect(within(stats).getByText('Based on MTG prices refreshed Nov 20, 2026.')).toBeTruthy()
    expect(within(stats).getByText('5')).toBeTruthy()

    const adds = screen.getByRole('region', { name: 'Add cards' })
    const links = within(adds).getAllByRole('link').map((link) => link.getAttribute('href'))
    expect(links).toEqual([
      '/catalog/mtg/cards?acquisition_context=single_card',
      '/catalog/mtg/cards?acquisition_context=pack',
      '/cards/new?game=other&acquisition_context=manual',
      '/cards/quick-add',
      '/cards/import',
    ])

    expect(screen.getByRole('link', { name: 'Lightning Bolt' }).getAttribute('href')).toBe(`/cards/${boltGroupId}`)
    expect(screen.getByRole('link', { name: 'Edit Wastes' }).getAttribute('href')).toBe(`/cards/${wastesGroupId}/edit`)
    expect(screen.getByRole('button', { name: 'Delete Pikachu' }).getAttribute('aria-haspopup')).toBe('dialog')
    expect(screen.getByText('Trade binder')).toBeTruthy()
    expect(screen.getByText('3 copies')).toBeTruthy()
    expect(screen.getByText('Unavailable')).toBeTruthy()
    expect(screen.getAllByText('Manual')).toHaveLength(1)
  })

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
    expect(
      screen.getByText('No priced groups yet. Add catalog-backed cards with finish and price data to build a collection value.'),
    ).toBeTruthy()
  })

  it('canonicalizes the address and sorts with the radio group', async () => {
    const router = await renderApp('/cards?sort=bogus&page=2')
    await screen.findByRole('heading', { level: 2, name: 'Grouped Collection' })
    expect(currentUrl()).toBe('/cards')

    const sort = screen.getByRole('group', { name: 'Sort' })
    expect(within(sort).getByRole('radio', { name: 'Name' })).toHaveProperty('checked', true)
    await fireEvent.click(within(sort).getByRole('radio', { name: 'Highest value' }))
    await waitFor(() => expect(currentUrl()).toBe('/cards?sort=value_desc'))
    await waitFor(() => expect(collectionStatus()).toBe('Showing 3 groups, highest value first.'))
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
          : HttpResponse.json(listResponse([], { stats: { ...listMeta().stats, unique_cards: 0 } })),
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

describe('collection delete', () => {
  it('names the copy count, returns focus on Cancel, and sends nothing', async () => {
    await renderApp('/cards')
    const remove = await screen.findByRole('button', { name: 'Delete Wastes' })
    await fireEvent.click(remove)

    const dialog = screen.getByRole('dialog', { name: 'Delete all 3 copies of Wastes?' })
    expect(document.activeElement).toBe(within(dialog).getByRole('heading', { name: 'Delete all 3 copies of Wastes?' }))
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Cancel' }))

    expect(screen.queryByRole('dialog')).toBeNull()
    expect(document.activeElement).toBe(remove)
    expect(writes()).toEqual([])
  })

  it('closes before the refetch, moves focus to the next row, and announces the outcome', async () => {
    await renderApp('/cards')
    await fireEvent.click(await screen.findByRole('button', { name: 'Delete Lightning Bolt' }))
    const dialog = screen.getByRole('dialog', { name: 'Delete 1 copy of Lightning Bolt?' })
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm Delete' }))
    // Whether the dialog is still showing when each list refresh reaches the server.
    const dialogOpenAtRefresh: boolean[] = []
    server.use(
      http.get(cardsUrl, async ({ request }) => {
        dialogOpenAtRefresh.push(screen.queryByRole('dialog') !== null)
        await record(request, cardsUrl)
        return HttpResponse.json(listResponse(groups))
      }),
    )

    await waitFor(() => expect(screen.queryByRole('link', { name: 'Lightning Bolt' })).toBeNull())
    expect(dialogOpenAtRefresh.length).toBeGreaterThan(0)
    expect(dialogOpenAtRefresh.every((open) => !open)).toBe(true)
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(writes()).toEqual([{ method: 'DELETE', path: `${cardsUrl}/${boltGroupId}`, search: '', body: null }])
    // The fallback was the next row at confirm time.
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('link', { name: 'Pikachu' })))
    await waitFor(() => expect(announcement()).toBe('Deleted 1 copy of Lightning Bolt.'))
    const deleted = await shownNotice('Deleted 1 copy of Lightning Bolt.')
    expect(deleted.dataset['tone']).toBe('success')
    expect(within(deleted).queryByRole('link')).toBeNull()
    expect(notices.value).toMatchObject([{ tone: 'success', text: 'Deleted 1 copy of Lightning Bolt.', timed: true }])
    // The notice took no focus: it is still on the fallback row.
    expect(document.activeElement).toBe(screen.getByRole('link', { name: 'Pikachu' }))
    // The delete closed the dialog before the list refetched.
    const deleteIndex = calls.findIndex((call) => call.method === 'DELETE')
    expect(calls.slice(deleteIndex + 1).some((call) => call.method === 'GET' && call.path === cardsUrl)).toBe(true)
  })

  it('moves focus to the previous row after deleting the last row, and to the heading after the only row', async () => {
    groups = [collectionCard(), wastesCard()]
    await renderApp('/cards')
    await fireEvent.click(await screen.findByRole('button', { name: 'Delete Wastes' }))
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm Delete' }))
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('link', { name: 'Lightning Bolt' })))

    await fireEvent.click(screen.getByRole('button', { name: 'Delete Lightning Bolt' }))
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm Delete' }))
    await waitFor(() =>
      expect(document.activeElement).toBe(screen.getByRole('heading', { level: 2, name: 'No Cards Yet' })),
    )
  })

  it('keeps the dialog open on a conflict with the retry message and focus on Confirm', async () => {
    server.use(http.delete(cardUrl, () => problem(409, { type: 'urn:grimoire:problem:collection-conflict' })))
    await renderApp('/cards')
    await fireEvent.click(await screen.findByRole('button', { name: 'Delete Pikachu' }))
    const dialog = screen.getByRole('dialog')
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Confirm Delete' }))

    expect(
      await within(dialog).findByRole('alert'),
    ).toHaveProperty('textContent', 'Someone else changed this collection at the same moment. Try again.')
    expect(document.activeElement).toBe(within(dialog).getByRole('button', { name: 'Confirm Delete' }))
    expect(screen.getByRole('link', { name: 'Pikachu' })).toBeTruthy()
    // The dialog shows its own failure: no notice beside it.
    expect(noticeTexts()).toEqual([])
  })

  it('treats a group already deleted elsewhere as deleted', async () => {
    server.use(http.delete(cardUrl, () => notFound()))
    await renderApp('/cards')
    await fireEvent.click(await screen.findByRole('button', { name: 'Delete Pikachu' }))
    groups = groups.filter((group) => group.id !== pikachuGroupId)
    await fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Confirm Delete' }))

    await waitFor(() => expect(announcement()).toBe('Pikachu was already deleted.'))
    expect((await shownNotice('Pikachu was already deleted.')).dataset['tone']).toBe('success')
    expect(notices.value).toMatchObject([{ tone: 'success', text: 'Pikachu was already deleted.', timed: true }])
    expect(screen.queryByRole('dialog')).toBeNull()
  })
})

describe('collection detail', () => {
  it('shows the group, links to the catalog and the edit form, and drops query parameters', async () => {
    prints[boltGroupId] = collectionPrint()
    await renderApp(`/cards/${boltGroupId}?tab=prices`)

    expect(await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })).toBeTruthy()
    await waitFor(() => expect(currentUrl()).toBe(`/cards/${boltGroupId}`))
    expect(document.title).toBe('Lightning Bolt · Grimoire')
    expect(screen.getByRole('link', { name: 'Catalog details' }).getAttribute('href')).toBe(
      `/catalog/mtg/cards/${boltOracleId}`,
    )
    expect(screen.getByRole('link', { name: 'Edit card' }).getAttribute('href')).toBe(
      `/cards/${boltGroupId}/edit?return_to=show`,
    )
    expect(screen.getByText('Catalog-backed')).toBeTruthy()
    expect(screen.getByText('Foil')).toBeTruthy()
    expect(screen.getByText(boltPrintId)).toBeTruthy()
  })

  it('renders only its own actions when no feature fills the card-actions slot', async () => {
    prints[boltGroupId] = collectionPrint()
    await renderApp(`/cards/${boltGroupId}`)

    await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })
    const actions = document.querySelector('.detail-actions') as HTMLElement
    expect([...actions.children].map((child) => child.textContent?.trim())).toEqual(['Catalog details', 'Edit card'])
  })

  it('renders each card-actions component in order in the action row, with the group, its print, and its Oracle card', async () => {
    prints[boltGroupId] = collectionPrint()
    await renderWithCardActions(`/cards/${boltGroupId}`, [cardActionsProbe('First'), cardActionsProbe('Second')])

    await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })
    const actions = document.querySelector('.detail-actions') as HTMLElement
    expect([...actions.children].map((child) => child.textContent?.trim())).toEqual([
      'Catalog details',
      'Edit card',
      `First ${boltGroupId} ${boltPrintId} ${boltOracleId} Lightning Bolt`,
      `Second ${boltGroupId} ${boltPrintId} ${boltOracleId} Lightning Bolt`,
    ])
    cleanup()

    await renderWithCardActions(`/cards/${pikachuGroupId}`, [cardActionsProbe('First')])
    await screen.findByRole('heading', { level: 1, name: 'Pikachu' })
    expect(within(document.querySelector('.detail-actions') as HTMLElement).getByRole('button').textContent).toBe(
      `First ${pikachuGroupId} null null Pikachu`,
    )
  })

  it('answers Card Not Found for a malformed id without asking the server', async () => {
    await renderApp('/cards/not-a-uuid')

    expect(await screen.findByRole('heading', { level: 1, name: 'Card Not Found' })).toBeTruthy()
    expect(screen.getAllByRole('link', { name: 'Back To Collection' })[0]?.getAttribute('href')).toBe('/cards')
    expect(calls.filter((call) => call.path.startsWith(`${cardsUrl}/`))).toEqual([])
  })

  it('answers Card Not Found for another owner or a missing group', async () => {
    await renderApp('/cards/71000000-0000-4000-8000-0000000000aa')

    expect(await screen.findByRole('heading', { level: 1, name: 'Card Not Found' })).toBeTruthy()
  })
})

describe('collection forms', () => {
  it('creates a manual entry, then returns to the list and announces it', async () => {
    const router = await renderApp('/cards/new?game=pokemon&acquisition_context=manual&extra=1')
    await screen.findByRole('heading', { level: 1, name: 'New Card' })
    await waitFor(() => expect(currentUrl()).toBe('/cards/new?game=pokemon&acquisition_context=manual'))
    expect(screen.getByRole('heading', { level: 2, name: 'Manual add' })).toBeTruthy()
    expect(screen.getByRole('combobox', { name: 'Game' })).toHaveProperty('value', 'pokemon')

    await fireEvent.update(screen.getByRole('textbox', { name: 'Card name' }), 'Pikachu')
    await fireEvent.update(screen.getByRole('textbox', { name: 'Set code' }), 'SVP')
    await fireEvent.update(screen.getByRole('combobox', { name: 'Finish' }), 'nonfoil')
    await fireEvent.click(screen.getByRole('button', { name: 'Save Card' }))

    await waitFor(() => expect(router.currentRoute.value.name).toBe('collection'))
    expect(writes()).toEqual([
      {
        method: 'POST',
        path: cardsUrl,
        search: '',
        body: {
          card: {
            game: 'pokemon',
            name: 'Pikachu',
            set_code: 'SVP',
            collector_number: null,
            quantity: 1,
            finish: 'nonfoil',
            condition: 'near_mint',
            notes: null,
          },
        },
      },
    ])
    await waitFor(() => expect(announcement()).toBe('Card created successfully. View Card is available in Notices.'))
    // The visible text is the message alone; the link opens the group the create answered.
    const created = await shownNotice('Card created successfully.')
    expect(created.dataset['tone']).toBe('success')
    expect(within(created).getByRole('link', { name: 'View Card' }).getAttribute('href')).toBe('/cards/71000000-0000-4000-8000-0000000000ff')
    expect(within(created).queryByRole('link', { name: 'View In Collection' })).toBeNull()
    expect(noticeTexts()).toEqual(['Card created successfully.'])

    await fireEvent.click(within(created).getByRole('link', { name: 'View Card' }))
    await waitFor(() => expect(currentUrl()).toBe('/cards/71000000-0000-4000-8000-0000000000ff'))
    await waitFor(() => expect(noticeTexts()).toEqual([]))
  })

  it('lists field errors in a focused summary whose links focus each field', async () => {
    server.use(
      http.post(cardsUrl, () =>
        problem(400, {
          type: 'urn:grimoire:problem:validation',
          errors: { name: ["can't be blank"], quantity: ['must be greater than 0'] },
        }),
      ),
    )
    await renderApp('/cards/new')
    await screen.findByRole('heading', { level: 1, name: 'New Card' })
    await fireEvent.update(screen.getByRole('spinbutton', { name: 'Quantity' }), '0')
    await fireEvent.click(screen.getByRole('button', { name: 'Save Card' }))

    const summaryBox = await screen.findByRole('group', { name: 'Card Not Saved' })
    await waitFor(() => expect(document.activeElement).toBe(summaryBox))
    const nameLink = within(summaryBox).getByRole('link', { name: "Card name: can't be blank" })
    expect(within(summaryBox).getByRole('link', { name: 'Quantity: must be greater than 0' })).toBeTruthy()

    const name = screen.getByRole('textbox', { name: 'Card name' })
    expect(name.getAttribute('aria-invalid')).toBe('true')
    expect(name.getAttribute('aria-describedby')).toBe('card-name-error')
    await fireEvent.click(nameLink)
    expect(document.activeElement).toBe(name)
    expect(currentUrl()).toBe('/cards/new')
  })

  it('edits a catalog-backed group, sends only the owned fields, and returns to its detail page', async () => {
    prints[boltGroupId] = collectionPrint()
    const router = await renderApp(`/cards/${boltGroupId}/edit?return_to=show`)
    await screen.findByRole('heading', { level: 1, name: 'Edit Card' })
    await screen.findByRole('region', { name: 'Catalog print' })
    expect(screen.queryByRole('textbox', { name: 'Card name' })).toBeNull()
    expect(screen.getByRole('link', { name: 'Cancel' }).getAttribute('href')).toBe(`/cards/${boltGroupId}`)
    expect(screen.getByRole('link', { name: 'Change printing' }).getAttribute('href')).toBe(
      `/catalog/mtg/cards?q=Lightning+Bolt&return_to_card_id=${boltGroupId}&return_to=show`,
    )

    await fireEvent.update(screen.getByRole('spinbutton', { name: 'Quantity' }), '4')
    await fireEvent.update(screen.getByRole('textbox', { name: 'Notes' }), 'Deck box')
    await fireEvent.click(screen.getByRole('button', { name: 'Save Card' }))

    await waitFor(() => expect(router.currentRoute.value.name).toBe('collection-card'))
    expect(writes()).toEqual([
      {
        method: 'PATCH',
        path: `${cardsUrl}/${boltGroupId}`,
        search: '',
        body: {
          card: { catalog_print_id: boltPrintId, quantity: 4, finish: 'foil', condition: 'near_mint', notes: 'Deck box' },
        },
      },
    ])
    await waitFor(() => expect(announcement()).toBe('Card updated successfully.'))
    const updated = await shownNotice('Card updated successfully.')
    expect(updated.dataset['tone']).toBe('success')
    expect(within(updated).queryByRole('link')).toBeNull()
    expect(noticeTexts()).toEqual(['Card updated successfully.'])
  })

  it('keeps quantity, condition, and notes on a print change, and the finish only when offered (OD-1)', async () => {
    groups = [collectionCard({ copy_count: 2, condition: 'light_played', notes: 'Binder' })]
    prints[boltGroupId] = collectionPrint()
    await renderApp(`/cards/${boltGroupId}/edit?catalog_print_id=${m10PrintId}`)

    const printRegion = await screen.findByRole('region', { name: 'Catalog print' })
    expect(within(printRegion).getAllByText('Magic 2010').length).toBeGreaterThan(0)
    expect(screen.getByRole('spinbutton', { name: 'Quantity' })).toHaveProperty('value', '2')
    expect(screen.getByRole('combobox', { name: 'Condition' })).toHaveProperty('value', 'light_played')
    expect(screen.getByRole('textbox', { name: 'Notes' })).toHaveProperty('value', 'Binder')
    // The Magic 2010 print offers only nonfoil, so the foil finish gives way to it.
    expect(screen.getByRole('combobox', { name: 'Finish' })).toHaveProperty('value', 'nonfoil')

    await fireEvent.click(screen.getByRole('button', { name: 'Save Card' }))
    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]?.body).toEqual({
      card: { catalog_print_id: m10PrintId, quantity: 2, finish: 'nonfoil', condition: 'light_played', notes: 'Binder' },
    })
  })

  it('shows the conflict message in the summary and keeps the form', async () => {
    server.use(http.patch(cardUrl, () => problem(409, { type: 'urn:grimoire:problem:collection-conflict' })))
    await renderApp(`/cards/${pikachuGroupId}/edit`)
    await screen.findByRole('textbox', { name: 'Card name' })
    await fireEvent.click(screen.getByRole('button', { name: 'Save Card' }))

    const summaryBox = await screen.findByRole('group', { name: 'Card Not Saved' })
    expect(within(summaryBox).getByText('Someone else changed this collection at the same moment. Try again.')).toBeTruthy()
    expect(screen.getByRole('textbox', { name: 'Card name' })).toHaveProperty('value', 'Pikachu')
  })

  it('replaces the form when a save finds the collection unavailable', async () => {
    server.use(
      http.patch(cardUrl, () =>
        problem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'absent' }),
      ),
    )
    await renderApp(`/cards/${pikachuGroupId}/edit`)
    await screen.findByRole('textbox', { name: 'Card name' })
    await fireEvent.click(screen.getByRole('button', { name: 'Save Card' }))

    expect(await screen.findByRole('heading', { level: 2, name: 'Collection Not Set Up' })).toBeTruthy()
    expect(screen.queryByRole('textbox', { name: 'Card name' })).toBeNull()
  })

  it('sends a print-less MTG group back to the catalog to re-identify it', async () => {
    groups = [
      collectionCard({
        id: counterspellGroupId,
        catalog_print_id: null,
        name: 'Counterspell',
        set_code: '7ED',
        collector_number: '67',
      }),
    ]
    serveCatalogList()
    await renderApp(`/cards/${counterspellGroupId}/edit?return_to=show`)

    await waitFor(() =>
      expect(currentUrl()).toBe(`/catalog/mtg/cards?q=Counterspell&return_to_card_id=${counterspellGroupId}&return_to=show`),
    )
    expect(await screen.findByText('Select the matching printing to continue editing that MTG collection entry.')).toBeTruthy()
    await waitFor(() => expect(announcement()).toBe('Select the matching print before editing that MTG entry.'))
    // The banner on the catalog list says it: no notice beside it.
    expect(noticeTexts()).toEqual([])
  })

  it('locks a print-less MTG group to the print chosen in the catalog, without a name field', async () => {
    groups = [
      collectionCard({
        id: counterspellGroupId,
        catalog_print_id: null,
        name: 'Counterspell',
        set_code: '7ED',
        collector_number: '67',
      }),
    ]
    const path = `/cards/${counterspellGroupId}/edit?catalog_print_id=${m10PrintId}&return_to=show`
    await renderApp(path)

    const printRegion = await screen.findByRole('region', { name: 'Catalog print' })
    expect(within(printRegion).getAllByText('Magic 2010').length).toBeGreaterThan(0)
    expect(screen.getByRole('heading', { level: 1, name: 'Edit Card' })).toBeTruthy()
    expect(screen.queryByRole('textbox', { name: 'Card name' })).toBeNull()
    expect(screen.queryByRole('textbox', { name: 'Set code' })).toBeNull()
    expect(currentUrl()).toBe(path)

    await fireEvent.click(screen.getByRole('button', { name: 'Save Card' }))
    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]?.body).toMatchObject({ card: { catalog_print_id: m10PrintId } })
    expect(writes()[0]?.body).not.toHaveProperty('card.name')
  })
})

describe('collection signed out', () => {
  it.each([
    '/cards?sort=value_desc',
    '/cards/new?game=pokemon&acquisition_context=manual',
    `/cards/${boltGroupId}`,
    `/cards/${boltGroupId}/edit?return_to=show`,
  ])('sends an anonymous visitor at %s to sign-in with the return path, without a collection request', async (path) => {
    server.use(http.get(sessionUrl, () => HttpResponse.json({ authenticated: false, providers: [] })))
    await renderApp(path)

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign In Or Create Your Account' })).toBeTruthy()
    const url = new URL(window.location.href)
    expect(url.pathname).toBe('/users/log-in')
    expect(url.searchParams.get('returnUrl')).toBe(path)
    expect(url.searchParams.get('reason')).toBe('sign-in-required')
    expect(calls.filter((call) => call.path.startsWith(cardsUrl))).toEqual([])
  })
})

describe('collection controls in the catalog', () => {
  it('switches the add context with a radio group and withholds results until a set is chosen', async () => {
    const searches = serveCatalogList()
    await renderApp('/catalog/mtg/cards?acquisition_context=single_card')

    const context = await screen.findByRole('region', { name: 'Single-card add' })
    expect(within(context).getByRole('link', { name: 'Collection' }).getAttribute('href')).toBe('/cards')
    await waitFor(() => expect(searches).toHaveLength(1))

    await fireEvent.click(within(context).getByRole('radio', { name: 'Pack add' }))
    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards?acquisition_context=pack'))
    const pack = await screen.findByRole('region', { name: 'Pack add' })
    expect(
      within(pack).getByText('Choose the opened set to narrow the pack-add search before selecting the exact print.'),
    ).toBeTruthy()
    expect(searches).toHaveLength(1)

    const openedSet = within(pack).getByRole('combobox', { name: 'Opened set' })
    await within(pack).findByRole('option', { name: 'Magic 2010' })
    await fireEvent.update(openedSet, 'M10')
    await waitFor(() => expect(searches.at(-1)).toEqual(['M10']))
    expect(currentUrl()).toContain('acquisition_context=pack')

    await fireEvent.click(within(screen.getByRole('region', { name: 'Pack add' })).getByRole('radio', { name: 'Single-card add' }))
    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards?acquisition_context=single_card'))
  })

  it('offers manual entry while the catalog is not ready', async () => {
    server.use(
      http.get(catalogListUrl, () =>
        problem(503, { type: 'urn:grimoire:problem:catalog-unavailable', catalogState: 'not_ready' }),
      ),
    )
    await renderApp('/catalog/mtg/cards?acquisition_context=single_card')

    expect((await screen.findByRole('link', { name: 'Continue with manual entry' })).getAttribute('href')).toBe(
      '/cards/new?game=other&acquisition_context=manual',
    )
  })

  it('adds a print through the dialog the address opens, then closes it and returns focus', async () => {
    serveBoltDetail()
    await renderApp(`/catalog/mtg/cards/${boltOracleId}`)

    const action = await screen.findByRole('button', { name: 'Add this print' })
    await fireEvent.click(action)
    await waitFor(() =>
      expect(currentUrl()).toBe(`/catalog/mtg/cards/${boltOracleId}?add_print=true&catalog_print_id=${boltPrintId}`),
    )
    const dialog = await screen.findByRole('dialog', { name: 'Lightning Bolt' })
    await within(dialog).findByRole('button', { name: 'Save Card' })
    expect(document.activeElement).toBe(within(dialog).getByRole('heading', { level: 2, name: 'Lightning Bolt' }))
    // Two finishes on this print: a radio group, starting on the default.
    expect(within(dialog).getByRole('radio', { name: 'Nonfoil' })).toHaveProperty('checked', true)
    await fireEvent.click(within(dialog).getByRole('radio', { name: 'Foil' }))
    expect(within(dialog).queryByRole('button', { name: 'Save and add another' })).toBeNull()

    await fireEvent.click(within(dialog).getByRole('button', { name: 'Save Card' }))
    await waitFor(() => expect(currentUrl()).toBe(`/catalog/mtg/cards/${boltOracleId}`))
    expect(writes()).toEqual([
      {
        method: 'POST',
        path: cardsUrl,
        search: '',
        body: { card: { catalog_print_id: boltPrintId, quantity: 1, finish: 'foil', condition: 'near_mint', notes: null } },
      },
    ])
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Add this print' }))
    await waitFor(() =>
      expect(announcement()).toBe('Card created successfully. View In Collection is available in Notices.'),
    )
    // Raised before the route change that closes the dialog, and still showing once it has closed.
    expect(screen.queryByRole('dialog')).toBeNull()
    const added = await shownNotice('Card created successfully.')
    expect(added.dataset['tone']).toBe('success')
    expect(within(added).getByRole('link', { name: 'View In Collection' }).getAttribute('href')).toBe('/cards/71000000-0000-4000-8000-0000000000ff')
    expect(within(added).queryByRole('link', { name: 'View Card' })).toBeNull()
    expect(noticeTexts()).toEqual(['Card created successfully.'])
  })

  it('closes the dialog on Escape by removing both keys, and drops keys that name no print here', async () => {
    serveBoltDetail()
    await renderApp(`/catalog/mtg/cards/${boltOracleId}?add_print=true&catalog_print_id=${m10PrintId}`)

    const dialog = await screen.findByRole('dialog', { name: 'Lightning Bolt' })
    expect(await within(dialog).findByText('Magic 2010 • M10 • #146')).toBeTruthy()
    await fireEvent(dialog, new Event('cancel', { cancelable: true }))
    await waitFor(() => expect(currentUrl()).toBe(`/catalog/mtg/cards/${boltOracleId}`))
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(writes()).toEqual([])
    cleanup()

    await renderApp(
      `/catalog/mtg/cards/${boltOracleId}?add_print=true&catalog_print_id=71000000-0000-4000-8000-0000000000aa`,
    )
    await screen.findByRole('button', { name: 'Add this print' })
    await waitFor(() => expect(currentUrl()).toBe(`/catalog/mtg/cards/${boltOracleId}`))
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('saves and adds another in the pack context, keeping the opened set and clearing the search', async () => {
    serveBoltDetail()
    serveCatalogList()
    await renderApp(`/catalog/mtg/cards/${boltOracleId}?q=bolt&sets[]=LEA&acquisition_context=pack`)

    await fireEvent.click(await screen.findByRole('button', { name: 'Add this pack card' }))
    const dialog = await screen.findByRole('dialog', { name: 'Lightning Bolt' })
    await fireEvent.click(await within(dialog).findByRole('button', { name: 'Save and add another' }))

    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards?sets[]=LEA&acquisition_context=pack'))
    expect(writes()).toHaveLength(1)
    await waitFor(() =>
      expect(announcement()).toBe('Card created successfully. View In Collection is available in Notices.'),
    )
    const added = await shownNotice('Card created successfully.')
    expect(within(added).getByRole('link', { name: 'View In Collection' }).getAttribute('href')).toBe('/cards/71000000-0000-4000-8000-0000000000ff')
  })

  it('keeps every other catalog filter after save and add another, dropping only the search and the page', async () => {
    serveBoltDetail()
    serveCatalogList()
    await renderApp(
      `/catalog/mtg/cards/${boltOracleId}?q=bolt&page=2&sets[]=LEA&rarities[]=common&colors[]=R&types[]=instant&acquisition_context=pack`,
    )

    await fireEvent.click(await screen.findByRole('button', { name: 'Add this pack card' }))
    const dialog = await screen.findByRole('dialog', { name: 'Lightning Bolt' })
    await fireEvent.click(await within(dialog).findByRole('button', { name: 'Save and add another' }))

    await waitFor(() => expect(window.location.pathname).toBe('/catalog/mtg/cards'))
    await waitFor(() =>
      expect([...new URLSearchParams(window.location.search)].sort()).toEqual([
        ['acquisition_context', 'pack'],
        ['colors[]', 'R'],
        ['rarities[]', 'common'],
        ['sets[]', 'LEA'],
        ['types[]', 'instant'],
      ]),
    )
    expect(writes()).toHaveLength(1)
  })

  it('returns a re-identifying group to its edit form locked to the chosen print', async () => {
    serveBoltDetail()
    await renderApp(`/catalog/mtg/cards/${boltOracleId}?return_to_card_id=${counterspellGroupId}&return_to=show`)

    const link = await screen.findByRole('link', { name: 'Add this print' })
    expect(link.getAttribute('href')).toBe(
      `/cards/${counterspellGroupId}/edit?catalog_print_id=${boltPrintId}&return_to=show`,
    )
  })

  it('resets the owned fields when the address changes the dialog print before saving', async () => {
    serveBoltDetail()
    const router = await renderApp(`/catalog/mtg/cards/${boltOracleId}?add_print=true&catalog_print_id=${m10PrintId}`)
    const dialog = await screen.findByRole('dialog', { name: 'Lightning Bolt' })
    const owned = () => ({
      quantity: within(dialog).getByRole('spinbutton', { name: 'Quantity' }),
      condition: within(dialog).getByRole('combobox', { name: 'Condition' }),
      notes: within(dialog).getByRole('textbox', { name: 'Notes' }),
    })
    async function editOwned() {
      const fields = owned()
      await fireEvent.update(fields.quantity, '4')
      await fireEvent.update(fields.condition, 'light_played')
      await fireEvent.update(fields.notes, 'Binder')
      expect(hasUnsavedWork()).toBe(true)
    }
    async function expectFresh(setLine: string) {
      expect(await within(dialog).findByText(setLine)).toBeTruthy()
      await within(dialog).findByRole('button', { name: 'Save Card' })
      await waitFor(() => expect(owned().quantity).toHaveProperty('value', '1'))
      expect(owned().condition).toHaveProperty('value', 'near_mint')
      expect(owned().notes).toHaveProperty('value', '')
      expect(hasUnsavedWork()).toBe(false)
    }

    // Magic 2010 (nonfoil only), edited, then Alpha, which loads fresh.
    await expectFresh('Magic 2010 • M10 • #146')
    await editOwned()
    await router.replace({ query: { add_print: 'true', catalog_print_id: boltPrintId } })
    await expectFresh('Limited Edition Alpha • LEA • #161')
    expect(within(dialog).getByRole('radio', { name: 'Nonfoil' })).toHaveProperty('checked', true)

    // Alpha, edited to foil, then back to Magic 2010, whose print read is already cached.
    await fireEvent.click(within(dialog).getByRole('radio', { name: 'Foil' }))
    await editOwned()
    await router.replace({ query: { add_print: 'true', catalog_print_id: m10PrintId } })
    await expectFresh('Magic 2010 • M10 • #146')

    await fireEvent.click(within(dialog).getByRole('button', { name: 'Save Card' }))
    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(writes()[0]?.body).toEqual({
      card: { catalog_print_id: m10PrintId, quantity: 1, finish: 'nonfoil', condition: 'near_mint', notes: null },
    })
  })

  it('drops an unsupported add context and shows the single-card context', async () => {
    serveCatalogList()
    await renderApp('/catalog/mtg/cards?acquisition_context=PACK')

    const context = await screen.findByRole('region', { name: 'Single-card add' })
    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards'))
    expect(within(context).getByRole('radio', { name: 'Single-card add' })).toHaveProperty('checked', true)
    expect(within(context).getByRole('radio', { name: 'Pack add' })).toHaveProperty('checked', false)
    expect(screen.queryByRole('region', { name: 'Pack add' })).toBeNull()
    expect(within(context).queryByRole('combobox', { name: 'Opened set' })).toBeNull()
  })

  it('keeps the pack and re-identification context from the list to the print action', async () => {
    serveBoltDetail()
    serveCatalogList()
    const listUrl = `/catalog/mtg/cards?sets[]=LEA&acquisition_context=pack&return_to_card_id=${counterspellGroupId}`
    await renderApp(listUrl)

    await screen.findByRole('region', { name: 'Pack add' })
    expect(screen.getByTestId('reidentify-banner').textContent?.trim()).toBe(
      'Select the matching printing to continue editing that MTG collection entry.',
    )
    const result = await screen.findByRole('link', { name: 'Lightning Bolt' })
    const resultUrl = new URL(result.getAttribute('href') ?? '', window.location.origin)
    expect(resultUrl.pathname).toBe(`/catalog/mtg/cards/${boltOracleId}`)
    expect(resultUrl.searchParams.get('acquisition_context')).toBe('pack')
    expect(resultUrl.searchParams.get('return_to_card_id')).toBe(counterspellGroupId)

    await fireEvent.click(result)
    const action = await screen.findByRole('link', { name: 'Add this pack card' })
    expect(window.location.pathname).toBe(`/catalog/mtg/cards/${boltOracleId}`)
    const detailQuery = new URLSearchParams(window.location.search)
    expect(detailQuery.get('acquisition_context')).toBe('pack')
    expect(detailQuery.get('return_to_card_id')).toBe(counterspellGroupId)
    expect(action.getAttribute('href')).toBe(
      `/cards/${counterspellGroupId}/edit?catalog_print_id=${boltPrintId}&acquisition_context=pack`,
    )
  })
})

describe('collection unsaved work', () => {
  it('reports the form dirty only while it holds edits that were not saved', async () => {
    const router = await renderApp(`/cards/${pikachuGroupId}/edit`)
    const name = await screen.findByRole('textbox', { name: 'Card name' })
    expect(hasUnsavedWork()).toBe(false)

    await fireEvent.update(name, 'Raichu')
    expect(hasUnsavedWork()).toBe(true)
    await fireEvent.update(name, 'Pikachu')
    expect(hasUnsavedWork()).toBe(false)
    await fireEvent.update(name, 'Raichu')

    // Hold the refetch the save starts, so the saved form is still on screen when it is checked.
    let release = () => {}
    const held = new Promise<void>((resolve) => {
      release = resolve
    })
    server.use(
      http.get(cardUrl, async ({ params }) => {
        await held
        const found = groups.find((group) => group.id === params['id'])
        return found ? HttpResponse.json(itemResponse(found, prints[found.id])) : notFound()
      }),
    )
    await fireEvent.click(screen.getByRole('button', { name: 'Save Card' }))
    await waitFor(() => expect(writes()).toHaveLength(1))
    expect(screen.getByRole('heading', { level: 1, name: 'Edit Card' })).toBeTruthy()
    expect(hasUnsavedWork()).toBe(false)

    release()
    await waitFor(() => expect(router.currentRoute.value.name).toBe('collection'))
    expect(hasUnsavedWork()).toBe(false)
  })

  it('reports the add-print dialog dirty only while it is open with edits', async () => {
    serveBoltDetail()
    await renderApp(`/catalog/mtg/cards/${boltOracleId}`)
    await fireEvent.click(await screen.findByRole('button', { name: 'Add this print' }))
    const dialog = await screen.findByRole('dialog', { name: 'Lightning Bolt' })
    await within(dialog).findByRole('button', { name: 'Save Card' })
    expect(hasUnsavedWork()).toBe(false)

    await fireEvent.click(within(dialog).getByRole('radio', { name: 'Foil' }))
    expect(hasUnsavedWork()).toBe(true)

    await fireEvent.click(within(dialog).getByRole('button', { name: 'Close' }))
    await waitFor(() => expect(currentUrl()).toBe(`/catalog/mtg/cards/${boltOracleId}`))
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(hasUnsavedWork()).toBe(false)
    expect(writes()).toEqual([])
  })
})

describe('collection pack context and missing prints', () => {
  it('cancels a pack-context form to the pack catalog and keeps the group on a print change', async () => {
    prints[boltGroupId] = collectionPrint()
    await renderApp(`/cards/${boltGroupId}/edit?return_to=show&acquisition_context=pack`)
    await screen.findByRole('region', { name: 'Catalog print' })
    expect(screen.getByRole('link', { name: 'Cancel' }).getAttribute('href')).toBe('/catalog/mtg/cards?acquisition_context=pack')
    // Changing the print keeps the group to return to.
    expect(screen.getByRole('link', { name: 'Change printing' }).getAttribute('href')).toBe(
      `/catalog/mtg/cards?q=Lightning+Bolt&return_to_card_id=${boltGroupId}&return_to=show&acquisition_context=pack`,
    )
    cleanup()

    await renderApp('/cards/new?acquisition_context=pack')
    await screen.findByRole('heading', { level: 1, name: 'New Card' })
    expect(screen.getByRole('link', { name: 'Cancel' }).getAttribute('href')).toBe('/catalog/mtg/cards?acquisition_context=pack')
    cleanup()

    await renderApp(`/cards/${boltGroupId}/edit?return_to=show&acquisition_context=single_card`)
    await screen.findByRole('region', { name: 'Catalog print' })
    expect(screen.getByRole('link', { name: 'Cancel' }).getAttribute('href')).toBe(`/cards/${boltGroupId}`)
  })

  it('answers Print Not Found, without a retry, for a chosen print the catalog does not have', async () => {
    prints[boltGroupId] = collectionPrint()
    const missingPrintId = '71000000-0000-4000-8000-0000000000aa'
    await renderApp(`/cards/${boltGroupId}/edit?catalog_print_id=${missingPrintId}`)

    expect(await screen.findByRole('heading', { level: 1, name: 'Print Not Found' })).toBeTruthy()
    const box = screen.getByTestId('collection-problem')
    expect(within(box).getByRole('heading', { level: 2, name: 'Print Not Found' })).toBeTruthy()
    expect(within(box).queryByRole('button')).toBeNull()
    expect(within(box).getByRole('link', { name: 'Back To Collection' }).getAttribute('href')).toBe('/cards')
    expect(collectionStatus()).toBe('The print could not be shown.')
    expect(screen.queryByRole('button', { name: 'Save Card' })).toBeNull()
  })

  it('answers Print Not Found in the add-print dialog, without a retry or a way off the page', async () => {
    serveBoltDetail()
    server.use(http.get(catalogPrintUrl, () => problem(404, { type: 'urn:grimoire:problem:catalog-print-not-found' })))
    await renderApp(`/catalog/mtg/cards/${boltOracleId}?add_print=true&catalog_print_id=${boltPrintId}`)

    const dialog = await screen.findByRole('dialog', { name: 'Add To Collection' })
    expect(await within(dialog).findByRole('heading', { level: 3, name: 'Print Not Found' })).toBeTruthy()
    const box = within(dialog).getByTestId('collection-problem')
    expect(within(box).queryByRole('button')).toBeNull()
    expect(within(box).queryByRole('link')).toBeNull()
    expect(within(dialog).queryByText('That card is not in your collection. It may have been deleted.')).toBeNull()
    expect(hasUnsavedWork()).toBe(false)
  })
})
