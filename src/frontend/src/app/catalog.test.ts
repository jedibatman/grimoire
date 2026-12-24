import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import { type Component, type FunctionalComponent, h } from 'vue'
import { createWebHistory, RouterView, type RouterHistory } from 'vue-router'

import type { CatalogGroupedPrints, CatalogIndividualPrint, CatalogOracleCardDetail } from '@/api'
import {
  catalogPrintExtrasSlotKey,
  type CatalogPrintExtrasSlotProps,
  catalogResultExtrasSlotKey,
  type CatalogResultExtrasSlotProps,
} from '@/shared/catalogExtensions'

import AppShell from './AppShell.vue'
import {
  card,
  face,
  filterOptions,
  grouped,
  individualPrint,
  print,
  searchPage,
  summary,
} from './catalogFixtures'
import { ownedCountsHandler } from './collectionFixtures'
import { createAppRouter } from './router'
import { loadRouteViews, loadShellSlots } from './routeViews'
import { cardSupport } from './rulesSupportFixtures'
import { homeReadHandlers } from './shellTesting'
import { componentStyles } from './styleSources'

const listUrl = '/app-api/catalog/mtg/cards'
const cardUrl = '/app-api/catalog/mtg/cards/:id'
const printsUrl = '/app-api/catalog/mtg/cards/:id/prints'
const printUrl = '/app-api/catalog/mtg/prints/:id'
const filterOptionsUrl = '/app-api/catalog/mtg/filter-options'
const rulesSupportUrl = '/app-api/catalog/mtg/cards/:id/rules-support'
const traceId = '00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01'

const boltId = '6f1c1e4e-31a2-4d6c-9a49-6a2b1f0b7c11'
const fireIceId = '9b2d7c41-5e3f-4a8b-b1c6-7d8e9f0a1b2c'
const heraldId = '60000000-0000-4000-8000-000000000002'

const bolt = summary()
const fireIce = summary({
  id: fireIceId,
  name: 'Fire // Ice',
  face_names: ['Fire', 'Ice'],
  face_count: 2,
  color_identity_symbols: [],
  card_faces: [face({ name: 'Fire' }), face({ index: 1, name: 'Ice' })],
})

// Lightning Bolt: an Alpha print (featured) and a Magic 2010 family with a rare variant.
const leaPrint = print({ id: 'print-lea', set_code: 'lea', set_name: 'Limited Edition Alpha', rarity: 'common' })
const m10Print = print({
  id: 'print-m10',
  set_code: 'm10',
  set_name: 'Magic 2010',
  collector_number: '146',
  released_at: '2009-07-17',
  released_at_display: 'Jul 17, 2009',
  standard_release_root_code: 'm10',
  rarity: 'common',
  prices_display: { usd: '$1.25', eur: '€0.90' },
})
const m10Variant = print({
  id: 'print-m10-variant',
  set_code: 'm10',
  set_name: 'Magic 2010',
  collector_number: '146★',
  released_at: '2009-07-17',
  released_at_display: 'Jul 17, 2009',
  standard_release_root_code: 'm10',
  rarity: 'rare',
  is_variation: true,
  variation_of_print_id: 'print-m10',
})
const boltCard = card({ featured_print_id: 'print-lea', keywords: [] })
const boltPrints = grouped([{ base: m10Print, variations: [m10Variant] }, { base: leaPrint }], [], 'print-lea')

const fireIceCard = card({
  id: fireIceId,
  name: 'Fire // Ice',
  face_names: ['Fire', 'Ice'],
  face_count: 2,
  featured_print_id: 'print-fire-ice',
  card_faces: [
    face({ name: 'Fire', type_line: 'Instant', image_uri: 'https://cards.scryfall.io/normal/front/fire.jpg' }),
    face({ index: 1, name: 'Ice', type_line: 'Instant', image_uri: 'https://cards.scryfall.io/normal/front/ice.jpg' }),
  ],
})
const fireIcePrint = print({
  id: 'print-fire-ice',
  oracle_card_id: fireIceId,
  name: 'Fire // Ice',
  set_code: 'apc',
  set_name: 'Apocalypse',
  card_faces: fireIceCard.card_faces,
})

const heraldCard = card({
  id: heraldId,
  name: 'Horizon Herald',
  face_names: ['Horizon Herald'],
  featured_print_id: 'print-herald',
  is_released: false,
  released_at: '2027-02-01',
  released_at_display: 'Feb 1, 2027',
  release_status: 'preview',
  card_faces: [face({ name: 'Horizon Herald', type_line: 'Creature — Human Scout' })],
})
const heraldPrint = print({
  id: 'print-herald',
  oracle_card_id: heraldId,
  name: 'Horizon Herald',
  set_code: 'tdm',
  set_name: 'Tomorrow Set',
  released_at: '2027-02-01',
  released_at_display: 'Feb 1, 2027',
  is_released: false,
  release_status: 'preview',
})

interface Catalog {
  cards: Record<string, CatalogOracleCardDetail>
  prints: Record<string, CatalogGroupedPrints>
  printRecords: Record<string, CatalogIndividualPrint>
}

const defaultCatalog: Catalog = {
  cards: { [boltId]: boltCard, [fireIceId]: fireIceCard, [heraldId]: heraldCard },
  prints: {
    [boltId]: boltPrints,
    [fireIceId]: grouped([{ base: fireIcePrint }]),
    [heraldId]: grouped([{ base: heraldPrint }]),
  },
  printRecords: {
    'print-lea': individualPrint(leaPrint),
    'print-m10': individualPrint(m10Print, { flavor_name: 'Bolt of the Kaiju' }),
    'print-m10-variant': individualPrint(m10Variant),
    'print-fire-ice': individualPrint(fireIcePrint),
    'print-herald': individualPrint(heraldPrint),
  },
}

// Lightning Bolt with one special print beside its families: a memorabilia printing.
const specialPrint = print({
  id: 'print-30a',
  set_code: '30a',
  set_name: '30th Anniversary Edition',
  collector_number: '157',
  released_at: '2022-11-28',
  released_at_display: 'Nov 28, 2022',
  set_type: 'memorabilia',
  standard_release_root_code: null,
  is_standard_family_print: false,
  is_special_print: true,
})
const withSpecial: Catalog = {
  ...defaultCatalog,
  prints: {
    ...defaultCatalog.prints,
    [boltId]: grouped([{ base: m10Print, variations: [m10Variant] }, { base: leaPrint }], [specialPrint], 'print-lea'),
  },
  printRecords: { ...defaultCatalog.printRecords, 'print-30a': individualPrint(specialPrint) },
}

type ListRequest = {
  q: string | null
  page: string | null
  sets: string[]
  rarities: string[]
  colors: string[]
  types: string[]
  keywords: string[]
}

/** A recorded search request: no text, page, or filters unless given. */
function listRequest(overrides: Partial<ListRequest> = {}): ListRequest {
  return { q: null, page: null, sets: [], rarities: [], colors: [], types: [], keywords: [], ...overrides }
}

const sessionUrl = '/app-api/account/session'
const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
const notFound = () => HttpResponse.json({ title: 'Not Found', status: 404, type: 'urn:grimoire:problem:catalog-card-not-found' }, { status: 404, headers: { 'Content-Type': 'application/problem+json' } })

/** Every catalog detail request, as `kind id`, in order. */
let detailRequests: string[] = []

// The catalog requires a session; every test starts signed in unless it overrides this.
const server = setupServer(
  http.get(sessionUrl, () =>
    HttpResponse.json({
      authenticated: true,
      userId,
      email: 'reader@example.test',
      recentAuthenticationExpiresAt: null,
      providers: [],
    }),
  ),
  // Product events are on; answer them like the server does so they never count as unhandled.
  http.post('/app-api/analytics/events', () => new HttpResponse(null, { status: 204 })),
  ...homeReadHandlers(),
  // The collection's extras read the owner's counts on every signed-in catalog page.
  ownedCountsHandler(),
)
const histories: RouterHistory[] = []

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['catalog', 'catalog-card', 'home', 'log-in'])
await loadShellSlots()
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  // jsdom does not implement scrolling; the router's scrollBehavior calls it on navigation.
  window.scrollTo = () => {}
})
afterEach(() => {
  cleanup()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  localStorage.clear()
  sessionStorage.clear()
  detailRequests = []
  vi.restoreAllMocks()
})
afterAll(() => server.close())

function problem(status: number, body: Record<string, unknown>) {
  return HttpResponse.json(
    { title: 'Problem', status, traceId, ...body },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

function unavailable(catalogState: string, catalogReason?: string) {
  return problem(503, {
    type: 'urn:grimoire:problem:catalog-unavailable',
    catalogState,
    ...(catalogReason === undefined ? {} : { catalogReason }),
  })
}

/** Serves a search response and records every search request's query state. */
function serveList(respond: (request: ListRequest) => Response | Promise<Response>) {
  const requests: ListRequest[] = []
  server.use(
    http.get(listUrl, ({ request }) => {
      const params = new URL(request.url).searchParams
      const entry = {
        q: params.get('q'),
        page: params.get('page'),
        sets: params.getAll('sets[]'),
        rarities: params.getAll('rarities[]'),
        colors: params.getAll('colors[]'),
        types: params.getAll('types[]'),
        keywords: params.getAll('keywords[]'),
      }
      requests.push(entry)
      return respond(entry)
    }),
  )
  return requests
}

/** Serves the card, prints, and print reads from `catalog`, recording each request, and a covered rules support read. */
function serveDetail(catalog: Catalog = defaultCatalog) {
  server.use(
    http.get(rulesSupportUrl, ({ params }) => HttpResponse.json({ data: cardSupport({ oracle_card_id: String(params['id']) }) })),
    http.get(printsUrl, ({ params }) => {
      const id = String(params['id'])
      detailRequests.push(`prints ${id}`)
      const prints = catalog.prints[id]
      return prints ? HttpResponse.json({ data: prints }) : notFound()
    }),
    http.get(cardUrl, ({ params }) => {
      const id = String(params['id'])
      detailRequests.push(`card ${id}`)
      const found = catalog.cards[id]
      return found ? HttpResponse.json({ data: found }) : notFound()
    }),
    http.get(printUrl, ({ params }) => {
      const id = String(params['id'])
      detailRequests.push(`print ${id}`)
      const found = catalog.printRecords[id]
      return found
        ? HttpResponse.json({ data: found })
        : problem(404, { type: 'urn:grimoire:problem:catalog-print-not-found' })
    }),
  )
}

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
 * Mounts the catalog routes with the extension slots filled, as the shell would fill them from
 * feature manifests. The shell itself provides only what the manifests declare, so these mount
 * the router view without it.
 */
async function renderWithExtensions(
  path: string,
  extensions: {
    result?: readonly Component<CatalogResultExtrasSlotProps>[]
    print?: readonly Component<CatalogPrintExtrasSlotProps>[]
  },
) {
  window.history.replaceState(null, '', path)
  const history = createWebHistory('/')
  histories.push(history)
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const router = createAppRouter(history, queryClient)
  const provide = {
    [catalogResultExtrasSlotKey as symbol]: extensions.result ?? [],
    [catalogPrintExtrasSlotKey as symbol]: extensions.print ?? [],
  }

  render(RouterView, { global: { plugins: [router, [VueQueryPlugin, { queryClient }]], provide } })
  await router.isReady()
  return router
}

/** A slot component that renders a button naming its props in order, so a test can find it and read them. */
function probe<Props extends object>(label: string, keys: readonly (keyof Props & string)[]): FunctionalComponent<Props> {
  const component: FunctionalComponent<Props> = (props) =>
    h('button', { type: 'button', 'data-probe': label }, [label, ...keys.map((key) => String(props[key]))].join(' '))
  component.props = [...keys]
  return component
}

/** The page's status line; the rules support region on a detail page has its own. */
function status() {
  const [page] = screen.getAllByRole('status', { name: '' }).filter((element) => element.closest('#rules-support') === null)
  return page?.textContent?.trim() ?? ''
}

function catalogStatus() {
  return document.querySelector('.catalog-status')?.textContent?.trim() ?? ''
}

describe('catalog list route', () => {
  it('renders results with stable-id links, query state, and pagination', async () => {
    const requests = serveList(() =>
      HttpResponse.json(
        searchPage([bolt, fireIce], { page: 2, has_more: true, next_page: 3, total_entries: 42, total_pages: 3, mode: 'search' }),
      ),
    )

    await renderApp('/catalog/mtg/cards?q=bolt&page=2')

    const results = await screen.findByRole('list', { name: '' })
    expect(screen.getByRole('heading', { level: 1, name: 'MTG Catalog' })).toBeTruthy()
    expect(screen.getByRole('heading', { level: 2, name: 'Results For “bolt”' })).toBeTruthy()
    expect(screen.getByText('42 cards · Page 2 of 3')).toBeTruthy()
    expect(catalogStatus()).toBe('Showing 2 cards for “bolt” on page 2.')
    expect(within(results).getByRole('link', { name: 'Lightning Bolt' }).getAttribute('href')).toBe(
      `/catalog/mtg/cards/${boltId}?q=bolt&page=2`,
    )
    expect(within(results).getByText('2 faces')).toBeTruthy()
    expect(within(results).getByRole('img', { name: 'one red mana' })).toBeTruthy()
    expect(within(results).getAllByText('Colorless')).toHaveLength(1)

    const pages = screen.getByRole('navigation', { name: 'Catalog pages' })
    expect(within(pages).getByRole('link', { name: 'Previous Page' }).getAttribute('href')).toBe('/catalog/mtg/cards?q=bolt')
    expect(within(pages).getByRole('link', { name: 'Next Page' }).getAttribute('href')).toBe(
      '/catalog/mtg/cards?q=bolt&page=3',
    )
    expect((screen.getByLabelText('Search card names') as HTMLInputElement).value).toBe('bolt')
    expect(screen.getByLabelText('Search card names').getAttribute('maxlength')).toBe('200')
    expect(requests).toEqual([listRequest({ q: 'bolt', page: '2' })])
    expect(document.body.textContent).not.toMatch(/probe|bootstrap|migration (is )?complete/i)
    expect(document.title).toBe('MTG Catalog · Grimoire')
  })

  it('redirects /catalog to the MTG card list and keeps the query', async () => {
    const requests = serveList(() => HttpResponse.json(searchPage([bolt], { mode: 'search' })))

    await renderApp('/catalog?q=bolt')

    await screen.findByRole('link', { name: 'Lightning Bolt' })
    expect(currentUrl()).toBe('/catalog/mtg/cards?q=bolt')
    expect(requests).toHaveLength(1)
  })

  it('reconstructs the same query state when the URL is refreshed', async () => {
    const requests = serveList(() => HttpResponse.json(searchPage([bolt], { page: 3, mode: 'search' })))
    const path = '/catalog/mtg/cards?q=bolt&page=3&sets[]=LEA&colors[]=R'

    await renderApp(path)
    await screen.findByRole('link', { name: 'Lightning Bolt' })
    cleanup()

    await renderApp(path)
    await screen.findByRole('link', { name: 'Lightning Bolt' })

    const expected = listRequest({ q: 'bolt', page: '3', sets: ['LEA'], colors: ['R'] })
    expect(requests).toEqual([expected, expected])
    expect(currentUrl()).toBe(path)
  })

  it('submits a search to history, pages with focus on the results heading, and omits defaults', async () => {
    const requests = serveList(({ q }) =>
      HttpResponse.json(searchPage(q ? [bolt] : [bolt, fireIce], { has_more: true, next_page: 2, mode: q ? 'search' : 'browse' })),
    )

    const router = await renderApp('/catalog/mtg/cards')
    await screen.findByRole('link', { name: 'Fire // Ice' })
    expect(screen.getByRole('heading', { level: 2, name: 'Browse Cards' })).toBeTruthy()

    await fireEvent.update(screen.getByLabelText('Search card names'), '  bolt  ')
    await fireEvent.click(screen.getByRole('button', { name: 'Search' }))
    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards?q=bolt'))
    await fireEvent.click(await screen.findByRole('link', { name: 'Next Page' }))
    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards?q=bolt&page=2'))
    await screen.findByRole('link', { name: 'Previous Page' })
    await waitFor(() =>
      expect(document.activeElement).toBe(screen.getByRole('heading', { level: 2, name: 'Results For “bolt”' })),
    )

    // Submitting pushed history, so Back returns to the browse list.
    router.back()
    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards?q=bolt'))
    router.back()
    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards'))

    await waitFor(() => expect(requests.length).toBeGreaterThanOrEqual(3))
    expect(requests.slice(0, 3)).toEqual([
      listRequest(),
      listRequest({ q: 'bolt' }),
      listRequest({ q: 'bolt', page: '2' }),
    ])
  })

  it('replaces the address after typing pauses, without adding history', async () => {
    const requests = serveList(({ q }) => HttpResponse.json(searchPage(q ? [bolt] : [bolt, fireIce], { mode: q ? 'search' : 'browse' })))
    const router = await renderApp('/catalog/mtg/cards?page=2')
    await screen.findByRole('link', { name: 'Fire // Ice' })
    const pushes = vi.spyOn(router, 'push')

    const search = screen.getByLabelText('Search card names')
    search.focus()
    await fireEvent.update(search, 'bo')
    await fireEvent.update(search, 'bolt')
    expect(currentUrl()).toBe('/catalog/mtg/cards?page=2')

    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards?q=bolt'), { timeout: 2000 })
    await waitFor(() => expect(screen.queryByRole('link', { name: 'Fire // Ice' })).toBeNull())
    expect(pushes).not.toHaveBeenCalled()
    expect(document.activeElement).toBe(search)
    expect(requests.map((request) => request.q)).toEqual([null, 'bolt'])
  })

  it('canonicalizes default, malformed, and plain-key query values without an extra request', async () => {
    const requests = serveList(() => HttpResponse.json(searchPage([bolt])))

    await renderApp('/catalog/mtg/cards?q=%20%20&page=1')
    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards'))
    await screen.findByRole('link', { name: 'Lightning Bolt' })

    cleanup()
    await renderApp('/catalog/mtg/cards?page=zero&sets=lea&sets[]=LEA&colors[]=%20r')
    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards?sets[]=LEA&colors[]=R'))
    await screen.findByRole('link', { name: 'Lightning Bolt' })

    expect(requests).toEqual([
      listRequest(),
      listRequest({ sets: ['LEA'], colors: ['R'] }),
    ])
  })

  it('applies filters from the dialog, shows removable chips, and fetches once per burst', async () => {
    const requests = serveList(() => HttpResponse.json(searchPage([bolt])))
    server.use(http.get(filterOptionsUrl, () => HttpResponse.json({ data: filterOptions() })))

    await renderApp('/catalog/mtg/cards?page=3')
    await screen.findByRole('link', { name: 'Lightning Bolt' })

    const filtersButton = screen.getByRole('button', { name: 'Filters' })
    expect(filtersButton.getAttribute('aria-haspopup')).toBe('dialog')
    filtersButton.focus()
    await fireEvent.click(filtersButton)
    const dialog = await screen.findByRole('dialog', { name: 'Filters' })
    await within(dialog).findByRole('checkbox', { name: /Limited Edition Alpha/ })

    await fireEvent.click(within(dialog).getByRole('checkbox', { name: /Limited Edition Alpha/ }))
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Red' }))
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Mythic rare' }))

    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards?sets[]=LEA&rarities[]=mythic_rare&colors[]=R'))
    expect(within(dialog).getByRole('button', { name: 'Red' }).getAttribute('aria-pressed')).toBe('true')
    expect(within(dialog).getByRole('checkbox', { name: /Limited Edition Alpha/ })).toHaveProperty('checked', true)
    await waitFor(() => expect(requests).toHaveLength(2))
    // The three toggles fetched once, after the burst settled, with all three filters.
    expect(requests[1]).toEqual(listRequest({ sets: ['LEA'], rarities: ['mythic_rare'], colors: ['R'] }))

    await fireEvent.click(within(dialog).getByRole('button', { name: 'Done' }))
    expect(document.activeElement).toBe(filtersButton)
    expect(screen.getByRole('button', { name: 'Filters, 3 active' })).toBeTruthy()

    const chips = screen.getByRole('group', { name: 'Active filters' })
    expect(within(chips).getByRole('link', { name: 'Remove filter: Limited Edition Alpha' }).getAttribute('href')).toBe(
      '/catalog/mtg/cards?rarities[]=mythic_rare&colors[]=R',
    )
    expect(within(chips).getByRole('link', { name: 'Remove filter: Mythic rare' })).toBeTruthy()
    await fireEvent.click(within(chips).getByRole('link', { name: 'Remove filter: Red' }))
    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards?sets[]=LEA&rarities[]=mythic_rare'))
    await fireEvent.click(within(screen.getByRole('group', { name: 'Active filters' })).getByRole('link', { name: 'Clear filters' }))
    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards'))
    expect(screen.queryByRole('group', { name: 'Active filters' })).toBeNull()
  })

  it('filters by an offered type and a color together, then clears back to browse results', async () => {
    const requests = serveList(({ types, colors }) =>
      types.length > 0 || colors.length > 0
        ? HttpResponse.json(searchPage([bolt], { mode: 'browse' }))
        : HttpResponse.json(searchPage([bolt, fireIce], { mode: 'browse' })),
    )
    server.use(http.get(filterOptionsUrl, () => HttpResponse.json({ data: filterOptions() })))

    await renderApp('/catalog/mtg/cards')
    await screen.findByRole('link', { name: 'Fire // Ice' })

    await fireEvent.click(screen.getByRole('button', { name: 'Filters' }))
    const dialog = await screen.findByRole('dialog', { name: 'Filters' })
    await fireEvent.update(within(dialog).getByRole('searchbox', { name: 'Search card types' }), 'inst')
    expect(within(dialog).queryByRole('checkbox', { name: 'creature' })).toBeNull()
    await fireEvent.click(await within(dialog).findByRole('checkbox', { name: 'instant' }))
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Red' }))

    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards?colors[]=R&types[]=instant'))
    expect(within(dialog).getByRole('checkbox', { name: 'instant' })).toHaveProperty('checked', true)
    expect(within(dialog).getByRole('button', { name: 'Red' }).getAttribute('aria-pressed')).toBe('true')
    // The burst fetched once, with both filters.
    await waitFor(() => expect(requests).toHaveLength(2))
    expect(requests[1]).toEqual(listRequest({ colors: ['R'], types: ['instant'] }))
    await waitFor(() => expect(screen.queryByRole('link', { name: 'Fire // Ice' })).toBeNull())
    expect(screen.getByRole('link', { name: 'Lightning Bolt' })).toBeTruthy()

    await fireEvent.click(within(dialog).getByRole('button', { name: 'Done' }))
    const chips = screen.getByRole('group', { name: 'Active filters' })
    expect(
      within(chips)
        .getAllByRole('link')
        .map((chip) => chip.getAttribute('aria-label') ?? chip.textContent?.trim()),
    ).toEqual(['Remove filter: Red', 'Remove filter: Instant', 'Clear filters'])
    expect(screen.getByRole('button', { name: 'Filters, 2 active' })).toBeTruthy()

    await fireEvent.click(within(chips).getByRole('link', { name: 'Clear filters' }))
    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards'))
    expect(screen.queryByRole('group', { name: 'Active filters' })).toBeNull()
    expect(await screen.findByRole('link', { name: 'Fire // Ice' })).toBeTruthy()
    expect(screen.getByRole('heading', { level: 2, name: 'Browse Cards' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Filters' })).toBeTruthy()
  })

  it('ends a filter burst whose toggles never changed the address, so the next change fetches at once', async () => {
    const requests = serveList(() => HttpResponse.json(searchPage([bolt], { has_more: true, next_page: 2 })))
    server.use(http.get(filterOptionsUrl, () => HttpResponse.json({ data: filterOptions() })))

    await renderApp('/catalog/mtg/cards')
    await screen.findByRole('link', { name: 'Lightning Bolt' })
    await fireEvent.click(screen.getByRole('button', { name: 'Filters' }))
    const dialog = await screen.findByRole('dialog', { name: 'Filters' })
    const red = within(dialog).getByRole('button', { name: 'Red' })

    // On and off before either address change lands: the first is cancelled by the second, and
    // the second asks for the address the page already has.
    red.click()
    red.click()
    await waitFor(() => expect(red.getAttribute('aria-pressed')).toBe('false'))
    expect(currentUrl()).toBe('/catalog/mtg/cards')
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Done' }))

    const timers = vi.spyOn(globalThis, 'setTimeout')
    await fireEvent.click(screen.getByRole('link', { name: 'Next Page' }))
    await waitFor(() => expect(requests.at(-1)).toEqual(listRequest({ page: '2' })))
    // Paging is not a filter toggle: it never waited out the filter debounce.
    expect(timers.mock.calls.filter(([, delay]) => delay === 300)).toEqual([])
    expect(requests).toEqual([listRequest(), listRequest({ page: '2' })])
  })

  it('offers a retry when filter options cannot be loaded', async () => {
    serveList(() => HttpResponse.json(searchPage([bolt])))
    let fail = true
    server.use(
      http.get(filterOptionsUrl, () => (fail ? problem(500, {}) : HttpResponse.json({ data: filterOptions() }))),
    )

    await renderApp('/catalog/mtg/cards')
    await screen.findByRole('link', { name: 'Lightning Bolt' })
    await fireEvent.click(screen.getByRole('button', { name: 'Filters' }))
    const dialog = screen.getByRole('dialog', { name: 'Filters' })

    expect(await within(dialog).findByText(/Filter options could not be loaded/)).toBeTruthy()
    fail = false
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Retry' }))
    expect(await within(dialog).findByRole('checkbox', { name: /Magic 2010/ })).toBeTruthy()
  })

  it('shows the too-long message without a request, counting astral characters once', async () => {
    const requests = serveList(() => HttpResponse.json(searchPage([bolt], { mode: 'search' })))

    await renderApp(`/catalog/mtg/cards?q=${encodeURIComponent('🜁'.repeat(201))}`)

    expect(await screen.findByRole('heading', { level: 2, name: 'Search Text Too Long' })).toBeTruthy()
    expect(catalogStatus()).toBe('The search text is too long.')
    // The field holding the text is marked invalid and described by the message.
    const field = screen.getByLabelText('Search card names')
    expect(field.getAttribute('aria-invalid')).toBe('true')
    expect(field.getAttribute('aria-describedby')?.split(' ')).toEqual(['catalog-search-hint', 'catalog-search-error'])
    expect(document.getElementById('catalog-search-error')?.textContent?.trim()).toBe(
      'Search text can be at most 200 characters. Shorten the search and try again.',
    )
    expect(screen.getByRole('link', { name: 'Start Over' }).getAttribute('href')).toBe('/catalog/mtg/cards')
    expect(requests).toEqual([])

    cleanup()
    await renderApp(`/catalog/mtg/cards?q=${encodeURIComponent('🜁'.repeat(200))}`)
    await screen.findByRole('link', { name: 'Lightning Bolt' })
    expect(requests).toHaveLength(1)
    const accepted = screen.getByLabelText('Search card names')
    expect(accepted.hasAttribute('aria-invalid')).toBe(false)
    expect(accepted.getAttribute('aria-describedby')).toBe('catalog-search-hint')
    expect(document.getElementById('catalog-search-error')).toBeNull()
  })

  it('shows the No image state for an image the shell policy would block', async () => {
    serveList(() =>
      HttpResponse.json(
        searchPage([
          summary({ card_faces: [face({ image_uri: 'https://img.test/bolt.jpg', thumbnail_uri: null, modal_image_uri: null })] }),
        ]),
      ),
    )

    await renderApp('/catalog/mtg/cards')

    const results = await screen.findByRole('list', { name: '' })
    expect(within(results).getByText('No image', { selector: 'p.no-image' })).toBeTruthy()
    expect(results.querySelector('img[src*="img.test"]')).toBeNull()
  })

  it('announces loading until the response arrives', async () => {
    let release: () => void = () => {}
    const gate = new Promise<void>((resolve) => {
      release = resolve
    })
    serveList(async () => {
      await gate
      return HttpResponse.json(searchPage([bolt]))
    })

    await renderApp('/catalog/mtg/cards')

    await waitFor(() => expect(catalogStatus()).toBe('Loading catalog…'))
    expect(document.querySelector('.catalog-status')?.getAttribute('aria-live')).toBe('polite')
    release()
    await screen.findByRole('link', { name: 'Lightning Bolt' })
    expect(catalogStatus()).toBe('Showing 1 card on page 1.')
  })

  it.each([
    [1, '1 card · Page 1 of 1'],
    [31_402, '31,402 cards · Page 1 of 1'],
  ])('counts %i matches as cards, with a thousands separator', async (total, text) => {
    serveList(() => HttpResponse.json(searchPage([bolt], { total_entries: total, total_pages: 1 })))

    await renderApp('/catalog/mtg/cards')

    expect(await screen.findByText(text)).toBeTruthy()
  })

  it('renders an empty result as empty, not as unavailable', async () => {
    serveList(() => HttpResponse.json(searchPage([], { mode: 'search' })))

    await renderApp('/catalog/mtg/cards?q=zzz')

    expect(await screen.findByRole('heading', { level: 2, name: 'No Cards Found' })).toBeTruthy()
    expect(screen.getByText('No cards matched that search. Adjust the text or filters.')).toBeTruthy()
    expect(screen.queryByRole('navigation', { name: 'Catalog pages' })).toBeNull()
  })

  it.each([
    ['absent', 'catalog_shape_absent', 'Catalog Not Set Up', /no catalog shape record.*Run migrate.*pnpm reset --discard-data/],
    [
      'incompatible',
      'catalog_shape_incompatible',
      'Catalog Shape Out Of Date',
      /names a different catalog version.*Run migrate.*pnpm reset --discard-data/,
    ],
    ['incompatible', 'catalog_privilege_denied', 'Catalog Not Readable', /could not confirm.*Run migrate.*pnpm reset --discard-data/],
    ['incompatible', 'catalog_marker_unverified', 'Catalog Not Readable', /could not confirm.*Run migrate/],
    ['incompatible', undefined, 'Catalog Not Readable', /could not confirm.*Run migrate/],
  ])('explains the %s catalog state (reason %s) with the migrate action', async (catalogState, reason, heading, body) => {
    serveList(() => unavailable(catalogState, reason))

    await renderApp('/catalog/mtg/cards')

    expect(await screen.findByRole('heading', { level: 2, name: heading })).toBeTruthy()
    expect(screen.getByText(body)).toBeTruthy()
    expect(screen.getByText(traceId)).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Check Again' })).toBeTruthy()
    expect(screen.queryByRole('heading', { name: /Results|Browse Cards|No Cards Found/ })).toBeNull()
    // Only an imported catalog is fixed by bootstrapping; these states never suggest it.
    expect(document.body.textContent).not.toMatch(/probe|bootstrap|inspect/i)
  })

  it('explains the not_ready catalog state with the bootstrap command', async () => {
    serveList(() => unavailable('not_ready', 'catalog_import_not_ready'))

    await renderApp('/catalog/mtg/cards')

    expect(await screen.findByRole('heading', { level: 2, name: 'Catalog Not Imported Yet' })).toBeTruthy()
    expect(screen.getByText(/no completed card import is recorded yet\. Run pnpm catalog:bootstrap/)).toBeTruthy()
    expect(screen.getByText(traceId)).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Check Again' })).toBeTruthy()
    expect(screen.queryByRole('heading', { name: /Results|Browse Cards|No Cards Found/ })).toBeNull()
    expect(document.body.textContent).not.toMatch(/probe|inspect/i)
  })

  it('renders validation problems with the server message', async () => {
    serveList(() =>
      problem(400, { type: 'urn:grimoire:problem:validation', errors: { page: ['The page is not valid.'] } }),
    )

    await renderApp('/catalog/mtg/cards?q=bolt')

    expect(await screen.findByRole('heading', { level: 2, name: 'Search Not Accepted' })).toBeTruthy()
    expect(screen.getByText('The page is not valid.')).toBeTruthy()
    expect(screen.getByRole('link', { name: 'Return To Catalog' }).getAttribute('href')).toBe('/catalog/mtg/cards')
  })

  it('asks the user to sign in again when the catalog API answers 401', async () => {
    serveList(() => problem(401, { type: 'urn:grimoire:problem:unauthenticated' }))
    // Session status still says signed in, so the shell does not redirect on its own.

    await renderApp('/catalog/mtg/cards?q=bolt')

    expect(await screen.findByRole('heading', { level: 2, name: 'Sign In Required' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: /Retry|Try Again/ })).toBeNull()
    const signIn = new URL(screen.getByRole('link', { name: 'Sign In' }).getAttribute('href') ?? '', window.location.origin)
    expect(signIn.pathname).toBe('/users/log-in')
    expect(signIn.searchParams.get('returnUrl')).toBe('/catalog/mtg/cards?q=bolt')
    expect(signIn.searchParams.get('reason')).toBe('session-expired')
  })

  it('sends an anonymous browser to sign-in with a safe return path, without a catalog request', async () => {
    const requests = serveList(() => HttpResponse.json(searchPage([bolt])))
    server.use(http.get(sessionUrl, () => HttpResponse.json({ authenticated: false, providers: [] })))

    await renderApp('/catalog/mtg/cards?q=bolt&sets[]=LEA')

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign In Or Create Your Account' })).toBeTruthy()
    const url = new URL(window.location.href)
    expect(url.pathname).toBe('/users/log-in')
    expect(url.searchParams.get('returnUrl')).toBe('/catalog/mtg/cards?q=bolt&sets[]=LEA')
    expect(url.searchParams.get('reason')).toBe('sign-in-required')
    expect(requests).toEqual([])
  })

  it('shows identity unavailable instead of redirecting, and retries in place', async () => {
    let gateOpen = false
    const requests = serveList(() => HttpResponse.json(searchPage([bolt])))
    server.use(
      http.get(sessionUrl, () =>
        gateOpen
          ? HttpResponse.json({ authenticated: true, userId, email: null, recentAuthenticationExpiresAt: null, providers: [] })
          : problem(503, { type: 'urn:grimoire:problem:identity-unavailable' }),
      ),
    )

    await renderApp('/catalog/mtg/cards')

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign-In Is Unavailable' })).toBeTruthy()
    expect(requests).toEqual([])

    gateOpen = true
    await fireEvent.click(screen.getByRole('button', { name: 'Try Again' }))

    expect(await screen.findByRole('link', { name: 'Lightning Bolt' })).toBeTruthy()
    expect(currentUrl()).toBe('/catalog/mtg/cards')
    expect(requests).toHaveLength(1)
  })

  it('replaces an unexpected error with results after a keyboard-operable retry', async () => {
    let fail = true
    serveList(() => (fail ? problem(500, { type: 'https://tools.ietf.org/html/rfc9110#section-15.6.1' }) : HttpResponse.json(searchPage([bolt]))))

    await renderApp('/catalog/mtg/cards')

    const retry = await screen.findByRole('button', { name: 'Retry' })
    expect(screen.getByRole('heading', { level: 2, name: 'Catalog Request Failed' })).toBeTruthy()
    expect(retry.getAttribute('type')).toBe('button')
    retry.focus()

    fail = false
    await fireEvent.click(retry)

    await screen.findByRole('link', { name: 'Lightning Bolt' })
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull()
    // The focused Retry button is gone; focus lands on the results, not the page body.
    expect(document.activeElement).toBe(screen.getByRole('region', { name: 'Catalog results' }))
  })

  it('keeps focus in the results region after Start Over replaces the empty state', async () => {
    serveList(({ q }) =>
      q === 'zzz' ? HttpResponse.json(searchPage([], { mode: 'search' })) : HttpResponse.json(searchPage([bolt])),
    )

    await renderApp('/catalog/mtg/cards?q=zzz')

    const startOver = await screen.findByRole('link', { name: 'Start Over' })
    startOver.focus()
    await fireEvent.click(startOver)

    await screen.findByRole('link', { name: 'Lightning Bolt' })
    expect(document.activeElement).toBe(screen.getByRole('region', { name: 'Catalog results' }))
  })

  it('treats a bare 404 on the list as an unexpected failure, not a missing card', async () => {
    serveList(() => problem(404, {}))

    await renderApp('/catalog/mtg/cards')

    expect(await screen.findByRole('heading', { level: 2, name: 'Catalog Request Failed' })).toBeTruthy()
    expect(screen.queryByRole('heading', { name: 'Card Not Found' })).toBeNull()
  })

  it('keeps the retry button mounted and focused through a failed network retry', async () => {
    const outcomes: Array<'fail' | 'ok'> = ['fail', 'fail', 'ok']
    let release: () => void = () => {}
    serveList(async () => {
      const next = outcomes.shift()
      if (outcomes.length === 1) {
        // Hold the first retry open so the in-flight state can be observed.
        await new Promise<void>((resolve) => {
          release = resolve
        })
      }
      return next === 'ok' ? HttpResponse.json(searchPage([bolt])) : HttpResponse.error()
    })

    await renderApp('/catalog/mtg/cards')

    expect(await screen.findByRole('heading', { level: 2, name: 'Server Unreachable' })).toBeTruthy()
    const retry = screen.getByRole('button', { name: 'Retry' })
    retry.focus()

    await fireEvent.click(retry)
    await waitFor(() => expect(retry.textContent).toContain('Checking…'))
    expect(retry.isConnected).toBe(true)
    expect(document.activeElement).toBe(retry)
    expect(catalogStatus()).toBe('Checking the catalog again…')

    release()
    await waitFor(() => expect(retry.textContent).toContain('Retry'))
    expect(document.activeElement).toBe(retry)

    await fireEvent.click(retry)
    await screen.findByRole('link', { name: 'Lightning Bolt' })
    expect(screen.queryByRole('heading', { name: 'Server Unreachable' })).toBeNull()
  })

  it('renders an HTML shell returned for an API call as an error, not results', async () => {
    serveList(() => HttpResponse.html('<!doctype html><div id="app"></div>'))

    await renderApp('/catalog/mtg/cards')

    expect(await screen.findByRole('heading', { level: 2, name: 'Catalog Request Failed' })).toBeTruthy()
    expect(screen.queryByRole('heading', { name: /Results|Browse Cards|No Cards Found/ })).toBeNull()
  })
})

describe('catalog extension slots', () => {
  const boltWithPrint = summary({ display_print_id: 'print-lea' })

  it('renders the list and a detail page with no extras and no wrapper when no feature fills a slot', async () => {
    // The shell fills the slots from the collection's manifest, so this mounts the views without it.
    serveList(() => HttpResponse.json(searchPage([boltWithPrint, fireIce])))
    await renderWithExtensions('/catalog/mtg/cards?q=bolt', {})

    const results = await screen.findByRole('list', { name: '' })
    for (const item of within(results).getAllByRole('listitem')) {
      expect([...item.children].map((child) => child.className)).toEqual(['result-art', 'result-name', 'result-stats'])
    }
    cleanup()

    serveDetail()
    await renderWithExtensions(`/catalog/mtg/cards/${boltId}`, {})
    const prints = await screen.findByRole('region', { name: 'Prints' })
    await waitFor(() => expect(within(prints).getAllByRole('link')).toHaveLength(3))
    for (const row of within(prints).getAllByRole('link')) {
      const siblings = [...(row.parentElement?.children ?? [])].filter((child) => child !== row)
      expect(siblings.every((child) => child.matches('ul.print-variations')), row.getAttribute('href') ?? '').toBe(true)
    }
    // The featured panel holds its own pieces and nothing else: no print action is provided either.
    const featured = document.querySelector('.featured-panel') as HTMLElement
    await waitFor(() => expect(featured.querySelector('.featured-facts')).not.toBeNull())
    expect([...featured.children].map((child) => child.className)).toEqual(['eyebrow', 'featured-image-button', 'featured-facts'])
  })

  it('shows the collection’s owned counts and Add One through the shell, outside every catalog link', async () => {
    serveList(() => HttpResponse.json(searchPage([boltWithPrint, fireIce])))
    await renderApp('/catalog/mtg/cards?q=bolt')

    const results = await screen.findByRole('list', { name: '' })
    const [boltItem, fireIceItem] = within(results).getAllByRole('listitem') as [HTMLElement, HTMLElement]
    await waitFor(() => expect(boltItem.querySelector('.result-extras')?.textContent?.trim()).toBe('Not Owned'))
    expect(boltItem.querySelector('.result-extras')?.closest('a')).toBeNull()
    expect(fireIceItem.querySelector('.result-extras')).toBeNull()
    cleanup()

    serveDetail()
    await renderApp(`/catalog/mtg/cards/${boltId}`)
    const prints = await screen.findByRole('region', { name: 'Prints' })
    await waitFor(() => expect(within(prints).getAllByRole('button', { name: /^Add One / })).toHaveLength(3))
    expect(within(prints).getAllByText('Not Owned')).toHaveLength(3)
    expect(
      within(prints)
        .getAllByRole('button', { name: /^Add One / })
        .map((button) => button.getAttribute('aria-label')),
    ).toEqual(['Add One M10 #146', 'Add One M10 #146★', 'Add One LEA #161'])
    for (const control of prints.querySelectorAll('.print-ownership')) {
      expect(control.closest('a')).toBeNull()
    }
    const featured = document.querySelector('.featured-panel') as HTMLElement
    await waitFor(() => expect(within(featured).getByRole('button', { name: 'Add One LEA #161' })).toBeTruthy())
  })

  it('renders each result-extras component in order after the stats, only for a result with a display print', async () => {
    serveList(() => HttpResponse.json(searchPage([boltWithPrint, fireIce])))
    const keys = ['oracleCardId', 'name', 'displayPrintId'] as const
    await renderWithExtensions('/catalog/mtg/cards?q=bolt', {
      result: [probe<CatalogResultExtrasSlotProps>('First', keys), probe<CatalogResultExtrasSlotProps>('Second', keys)],
    })

    const results = await screen.findByRole('list', { name: '' })
    const [boltItem, fireIceItem] = within(results).getAllByRole('listitem')
    expect(within(boltItem as HTMLElement).getAllByRole('button').map((button) => button.textContent)).toEqual([
      `First ${boltId} Lightning Bolt print-lea`,
      `Second ${boltId} Lightning Bolt print-lea`,
    ])
    const stats = (boltItem as HTMLElement).querySelector('.result-stats')
    for (const button of within(boltItem as HTMLElement).getAllByRole('button')) {
      expect(stats?.compareDocumentPosition(button)).toBe(Node.DOCUMENT_POSITION_FOLLOWING)
      expect(button.closest('a')).toBeNull()
    }
    expect(within(fireIceItem as HTMLElement).queryAllByRole('button')).toEqual([])
    expect([...(fireIceItem as HTMLElement).children].map((child) => child.className)).toEqual([
      'result-art',
      'result-name',
      'result-stats',
    ])
  })

  it('renders a print-extras provider once per print row, outside its link, and once on the featured print', async () => {
    serveDetail()
    await renderWithExtensions(`/catalog/mtg/cards/${boltId}`, {
      print: [probe<CatalogPrintExtrasSlotProps>('Print', ['printId', 'oracleCardId', 'name'])],
    })

    const prints = await screen.findByRole('region', { name: 'Prints' })
    await waitFor(() => expect(within(prints).getAllByRole('button')).toHaveLength(3))
    for (const row of within(prints).getAllByRole('link')) {
      const printId = row.getAttribute('href')?.split('/').pop()?.split('?')[0]
      const item = row.parentElement as HTMLElement
      const own = [...item.children].filter((child) => child.matches('button'))
      expect(own.map((button) => button.textContent)).toEqual([`Print ${printId} ${boltId} Lightning Bolt`])
      expect(row.compareDocumentPosition(own[0] as Node)).toBe(Node.DOCUMENT_POSITION_FOLLOWING)
    }
    for (const button of screen.getAllByRole('button').filter((element) => element.matches('[data-probe]'))) {
      expect(button.closest('a')).toBeNull()
    }

    const featured = document.querySelector('.featured-panel') as HTMLElement
    await waitFor(() =>
      expect(within(featured).getAllByRole('button').filter((button) => button.matches('[data-probe]')).map((button) => button.textContent)).toEqual([
        `Print print-lea ${boltId} Lightning Bolt`,
      ]),
    )
  })

  it('renders a print-extras provider once per special-print row, outside its link', async () => {
    serveDetail(withSpecial)
    await renderWithExtensions(`/catalog/mtg/cards/${boltId}`, {
      print: [probe<CatalogPrintExtrasSlotProps>('Print', ['printId', 'oracleCardId', 'name'])],
    })

    await screen.findByText('Art and memorabilia (1)')
    const group = document.querySelector('.special-prints') as HTMLElement
    const rows = [...group.querySelectorAll('a.print-row')]
    expect(rows.map((row) => row.getAttribute('href'))).toEqual(['/catalog/mtg/prints/print-30a'])
    const item = rows[0]?.parentElement as HTMLElement
    const own = [...item.children].filter((child) => child.matches('[data-probe]'))
    expect(own.map((button) => button.textContent)).toEqual([`Print print-30a ${boltId} Lightning Bolt`])
    expect(group.querySelectorAll('[data-probe]')).toHaveLength(1)
    expect(own[0]?.closest('a')).toBeNull()
  })

  it('gives the featured print-extras the print the print route shows', async () => {
    serveDetail(withSpecial)
    await renderWithExtensions('/catalog/mtg/prints/print-30a', {
      print: [probe<CatalogPrintExtrasSlotProps>('Print', ['printId', 'oracleCardId', 'name'])],
    })

    await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })
    const featured = document.querySelector('.featured-panel') as HTMLElement
    await waitFor(() =>
      expect([...featured.querySelectorAll('[data-probe]')].map((button) => button.textContent)).toEqual([
        `Print print-30a ${boltId} Lightning Bolt`,
      ]),
    )
  })

  it('lets clicks on the result-extras strip reach the card link, and hides a strip with nothing in it', () => {
    // The declarations of the rule whose whole selector is `selector`, after a rule or a comment.
    const css = componentStyles.find(([path]) => path === '/src/features/catalog/CatalogListView.vue')?.[1] ?? ''
    const rule = (selector: string) =>
      new RegExp(`(^|[}/])\\s*${selector.replace(/[.*+?^${}()|[\]\\]/gu, '\\$&')}\\s*\\{([^}]*)\\}`, 'u').exec(css)?.[2] ?? ''
    expect(rule('.result-stats dt')).toMatch(/color:/u)
    expect(rule('.result-extras')).toMatch(/pointer-events:\s*none;/u)
    expect(rule('.result-extras > *')).toMatch(/pointer-events:\s*auto;/u)
    expect(rule('.result-extras:empty')).toMatch(/display:\s*none;/u)
  })
})

describe('catalog Oracle detail route', () => {
  it('loads a card, its prints, and its featured print on direct load', async () => {
    serveDetail()

    await renderApp(`/catalog/mtg/cards/${boltId}`)

    expect(await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })).toBeTruthy()
    await waitFor(() => expect(status()).toBe('Showing Lightning Bolt.'))
    // The second prints read is the collection's print extras, which read the set, number, and
    // finishes of each print under their own key.
    await waitFor(() =>
      expect([...detailRequests].sort()).toEqual([`card ${boltId}`, 'print print-lea', `prints ${boltId}`, `prints ${boltId}`]),
    )
    expect(screen.getByRole('link', { name: 'Back To Search' }).getAttribute('href')).toBe('/catalog/mtg/cards')
    expect(screen.getByRole('heading', { level: 2, name: 'Lightning Bolt' })).toBeTruthy()
    expect(screen.getByText('Instant')).toBeTruthy()
    expect(screen.getByRole('heading', { level: 3, name: 'Oracle Text' })).toBeTruthy()
    expect(screen.getByText('Lightning Bolt deals 3 damage to any target.')).toBeTruthy()
    expect(screen.getByText('Released • Aug 5, 1993').getAttribute('data-tone')).toBe('released')

    const legality = screen.getByRole('region', { name: 'Legality' })
    expect(within(legality).getByRole('rowheader', { name: 'Modern' })).toBeTruthy()
    expect(within(legality).getByText('Legal')).toBeTruthy()

    const prints = screen.getByRole('region', { name: 'Prints' })
    const shown = within(prints).getByRole('link', { current: true })
    expect(shown.getAttribute('href')).toBe('/catalog/mtg/prints/print-lea')
    expect(shown.textContent).toContain('Shown')
    // Magic 2010 repeats (base and variant), so its rows show collector numbers.
    expect(within(prints).getByText('Magic 2010 #146')).toBeTruthy()
    expect(within(prints).getByText('Magic 2010 #146★')).toBeTruthy()
    expect(within(prints).getByText('Variant')).toBeTruthy()
    expect(screen.queryByRole('region', { name: 'Release Pending' })).toBeNull()
    expect(document.title).toBe('Lightning Bolt · Grimoire')
  })

  it('shows the print the search’s set filter matched and keeps the search context', async () => {
    serveDetail()

    await renderApp(`/catalog/mtg/cards/${boltId}?q=bolt&sets[]=M10`)

    await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })
    const prints = screen.getByRole('region', { name: 'Prints' })
    await waitFor(() =>
      expect(within(prints).getByRole('link', { current: true }).getAttribute('href')).toBe(
        '/catalog/mtg/prints/print-m10?q=bolt&sets[]=M10',
      ),
    )
    // The variant is in the shown print's family.
    expect(within(prints).getByText('Magic 2010 #146★').closest('a')?.getAttribute('data-related')).toBe('true')
    expect(await screen.findByText('Printed as Bolt of the Kaiju')).toBeTruthy()
    const prices = screen.getByRole('region', { name: 'Market Prices' })
    expect(within(prices).getByText('$1.25')).toBeTruthy()
    expect(within(prices).getByText('€0.90')).toBeTruthy()
    expect(screen.getByRole('link', { name: 'Back To Search' }).getAttribute('href')).toBe(
      '/catalog/mtg/cards?q=bolt&sets[]=M10',
    )
  })

  it('switches faces and enlarges the image in a dialog that returns focus', async () => {
    serveDetail()

    await renderApp(`/catalog/mtg/cards/${fireIceId}`)

    await screen.findByRole('heading', { level: 1, name: 'Fire // Ice' })
    const faces = await screen.findByRole('group', { name: 'Card face' })
    expect(screen.getByRole('heading', { level: 2, name: 'Fire' })).toBeTruthy()
    await fireEvent.click(within(faces).getByRole('button', { name: 'Ice' }))
    expect(within(faces).getByRole('button', { name: 'Ice' }).getAttribute('aria-pressed')).toBe('true')
    expect(screen.getByRole('heading', { level: 2, name: 'Ice' })).toBeTruthy()

    const enlarge = screen.getByRole('button', { name: 'Enlarge image of Ice' })
    enlarge.focus()
    await fireEvent.click(enlarge)
    const dialog = screen.getByRole('dialog', { name: 'Ice' })
    expect(within(dialog).getByRole('img', { name: 'Ice enlarged print image' }).getAttribute('src')).toBe(
      'https://cards.scryfall.io/large/front/bolt.jpg',
    )
    expect(within(dialog).getByText('Apocalypse • APC • #161')).toBeTruthy()
    await fireEvent.click(within(dialog).getByRole('button', { name: 'Close Enlarged Image' }))
    expect(dialog.hasAttribute('open')).toBe(false)
    expect(document.activeElement).toBe(enlarge)
  })

  it('explains a card with no released print and omits legality', async () => {
    serveDetail()

    await renderApp(`/catalog/mtg/cards/${heraldId}`)

    await screen.findByRole('heading', { level: 1, name: 'Horizon Herald' })
    expect(await screen.findByRole('region', { name: 'Release Pending' })).toBeTruthy()
    expect(screen.queryByRole('region', { name: 'Legality' })).toBeNull()
    expect(screen.getByText('Preview • Feb 1, 2027').getAttribute('data-tone')).toBe('pending')
  })

  it('replaces legality with a notice when the catalog data may predate the card’s first release', async () => {
    // Catalog data from the Alpha release day itself: Scryfall may not have updated legality yet.
    serveDetail({
      ...defaultCatalog,
      cards: {
        ...defaultCatalog.cards,
        [boltId]: card({ featured_print_id: 'print-lea', catalog_data_as_of: '1993-08-05T20:00:00+00:00', catalog_data_as_of_display: 'Aug 5, 1993' }),
      },
    })

    await renderApp(`/catalog/mtg/cards/${boltId}`)

    await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })
    const legality = await screen.findByRole('region', { name: 'Legality' })
    expect(
      within(legality).getByText(
        "Legality isn't shown because the catalog data, from Aug 5, 1993, may predate this card's release on Aug 5, 1993. A catalog refresh will update it.",
      ),
    ).toBeTruthy()
    expect(within(legality).queryByRole('table')).toBeNull()
    expect(within(legality).queryByText(/Catalog data as of/u)).toBeNull()
    expect(screen.queryByRole('region', { name: 'Release Pending' })).toBeNull()
  })

  it('shows the same notice on the print route, which reads the card', async () => {
    serveDetail({
      ...defaultCatalog,
      cards: {
        ...defaultCatalog.cards,
        [boltId]: card({ featured_print_id: 'print-lea', catalog_data_as_of: '1990-01-01T00:00:00+00:00', catalog_data_as_of_display: 'Jan 1, 1990' }),
      },
    })

    await renderApp('/catalog/mtg/prints/print-m10')

    const legality = await screen.findByRole('region', { name: 'Legality' })
    expect(within(legality).getByText(/from Jan 1, 1990, may predate this card's release on Aug 5, 1993\./u)).toBeTruthy()
    expect(within(legality).queryByRole('table')).toBeNull()
  })

  it('dates the legality list when the catalog data postdates the first release', async () => {
    serveDetail({
      ...defaultCatalog,
      cards: {
        ...defaultCatalog.cards,
        [boltId]: card({ featured_print_id: 'print-lea', catalog_data_as_of: '2026-06-14T23:30:00+00:00', catalog_data_as_of_display: 'Jun 14, 2026' }),
      },
    })

    await renderApp(`/catalog/mtg/cards/${boltId}`)

    const legality = await screen.findByRole('region', { name: 'Legality' })
    expect(within(legality).getByRole('table')).toBeTruthy()
    expect(within(legality).getByText('Catalog data as of Jun 14, 2026.')).toBeTruthy()
    expect(within(legality).queryByText(/isn't shown/u)).toBeNull()
  })

  it('dates the legality list when no released print carries a release date', async () => {
    const undated = print({ id: 'print-lea', released_at: null, released_at_display: null })
    serveDetail({
      ...defaultCatalog,
      cards: {
        ...defaultCatalog.cards,
        [boltId]: card({ featured_print_id: 'print-lea', catalog_data_as_of: '2026-06-14T23:30:00+00:00', catalog_data_as_of_display: 'Jun 14, 2026' }),
      },
      prints: { ...defaultCatalog.prints, [boltId]: grouped([{ base: undated }]) },
      printRecords: { ...defaultCatalog.printRecords, 'print-lea': individualPrint(undated) },
    })

    await renderApp(`/catalog/mtg/cards/${boltId}`)

    const legality = await screen.findByRole('region', { name: 'Legality' })
    expect(within(legality).getByRole('table')).toBeTruthy()
    expect(within(legality).getByText('Catalog data as of Jun 14, 2026.')).toBeTruthy()
  })

  it('shows the legality list without a date when the catalog data date is unknown', async () => {
    serveDetail()

    await renderApp(`/catalog/mtg/cards/${boltId}`)

    const legality = await screen.findByRole('region', { name: 'Legality' })
    expect(within(legality).getByRole('table')).toBeTruthy()
    expect(within(legality).queryByText(/Catalog data as of|isn't shown/u)).toBeNull()
  })

  it('does not render unsafe image references', async () => {
    serveDetail({
      ...defaultCatalog,
      prints: {
        ...defaultCatalog.prints,
        [boltId]: grouped([
          {
            base: print({
              id: 'print-lea',
              card_faces: [face({ image_uri: 'http://img.test/a.jpg', thumbnail_uri: null, modal_image_uri: null })],
            }),
          },
        ]),
      },
      cards: {
        ...defaultCatalog.cards,
        [boltId]: card({
          featured_print_id: 'print-lea',
          card_faces: [face({ image_uri: 'javascript:alert(1)', thumbnail_uri: null, modal_image_uri: null })],
        }),
      },
    })

    await renderApp(`/catalog/mtg/cards/${boltId}`)

    await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })
    expect(await screen.findByText('No image available', { selector: 'p.no-image' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: /Enlarge image/ })).toBeNull()
    expect(document.querySelector('img[src^="http:"], img[src^="javascript:"]')).toBeNull()
  })

  it.each([
    ['an unknown card id', () => problem(404, { type: 'urn:grimoire:problem:catalog-card-not-found' })],
    ['a malformed card id', () => problem(400, { type: 'urn:grimoire:problem:validation', errors: { id: ['bad'] } })],
  ])('renders not-found for %s', async (_case, respond) => {
    server.use(
      http.get(cardUrl, respond),
      http.get(printsUrl, respond),
    )

    await renderApp('/catalog/mtg/cards/not-a-card')

    expect(await screen.findByRole('heading', { level: 2, name: 'Card Not Found' })).toBeTruthy()
    expect(screen.getByRole('heading', { level: 1, name: 'Card Detail' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull()
  })

  it('renders the incompatible catalog state on the detail route', async () => {
    server.use(
      http.get(cardUrl, () => unavailable('incompatible', 'catalog_shape_incompatible')),
      http.get(printsUrl, () => unavailable('incompatible', 'catalog_shape_incompatible')),
    )

    await renderApp(`/catalog/mtg/cards/${boltId}`)

    expect(await screen.findByRole('heading', { level: 2, name: 'Catalog Shape Out Of Date' })).toBeTruthy()
    expect(await screen.findByRole('button', { name: 'Check Again' })).toBeTruthy()
  })

  it('moves focus to the card heading after a successful detail retry', async () => {
    let fail = true
    serveDetail()
    server.use(
      http.get(cardUrl, () => (fail ? problem(500, {}) : HttpResponse.json({ data: boltCard }))),
    )

    await renderApp(`/catalog/mtg/cards/${boltId}`)

    const retry = await screen.findByRole('button', { name: 'Retry' })
    retry.focus()
    fail = false
    await fireEvent.click(retry)

    const heading = await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })
    await waitFor(() => expect(document.activeElement).toBe(heading))
  })

  it('navigates from a result to its detail, focuses the heading, and returns to the same list', async () => {
    const requests = serveList(() => HttpResponse.json(searchPage([bolt], { page: 2, mode: 'search' })))
    serveDetail()

    await renderApp('/catalog/mtg/cards?q=bolt&page=2')
    await fireEvent.click(await screen.findByRole('link', { name: 'Lightning Bolt' }))

    const heading = await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })
    expect(currentUrl()).toBe(`/catalog/mtg/cards/${boltId}?q=bolt&page=2`)
    await waitFor(() => expect(document.activeElement).toBe(heading))

    const back = screen.getByRole('link', { name: 'Back To Search' })
    expect(back.getAttribute('href')).toBe('/catalog/mtg/cards?q=bolt&page=2')
    await fireEvent.click(back)
    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards?q=bolt&page=2'))
    await waitFor(() =>
      expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1, name: 'MTG Catalog' })),
    )
    expect(requests.every((request) => request.q === 'bolt' && request.page === '2')).toBe(true)
  })

  it('returns to the same search text, filters, and page through a refresh and a print-family link', async () => {
    const requests = serveList(() =>
      HttpResponse.json(searchPage([bolt], { page: 2, total_entries: 21, total_pages: 2, mode: 'search' })),
    )
    serveDetail()
    const list = '/catalog/mtg/cards?q=bolt&page=2&sets[]=M10'
    const context = '?q=bolt&page=2&sets[]=M10'

    // Open the result from the filtered, paged search.
    await renderApp(list)
    await fireEvent.click(await screen.findByRole('link', { name: 'Lightning Bolt' }))
    await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })
    const detail = `/catalog/mtg/cards/${boltId}${context}`
    expect(currentUrl()).toBe(detail)

    // Refresh the detail URL: a fresh mount at the same address.
    cleanup()
    await renderApp(detail)
    await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })
    expect(currentUrl()).toBe(detail)
    const prints = screen.getByRole('region', { name: 'Prints' })
    // The set filter still picks the Magic 2010 print after the refresh.
    await waitFor(() =>
      expect(within(prints).getByRole('link', { current: true }).getAttribute('href')).toBe(
        `/catalog/mtg/prints/print-m10${context}`,
      ),
    )

    // Follow a print-family link: the print URL keeps the search text, page, and filters.
    await fireEvent.click(within(prints).getByRole('link', { name: 'Magic 2010 #146★, M10, Variant' }))
    await waitFor(() => expect(currentUrl()).toBe(`/catalog/mtg/prints/print-m10-variant${context}`))
    await waitFor(() => expect(status()).toBe('Showing Lightning Bolt, Magic 2010.'))

    // Back To Search rebuilds the exact list URL and asks for the same results.
    const back = screen.getByRole('link', { name: 'Back To Search' })
    expect(back.getAttribute('href')).toBe(list)
    await fireEvent.click(back)
    await waitFor(() => expect(currentUrl()).toBe(list))
    await screen.findByRole('link', { name: 'Lightning Bolt' })
    expect(screen.getByRole('heading', { level: 2, name: 'Results For “bolt”' })).toBeTruthy()
    expect((screen.getByLabelText('Search card names') as HTMLInputElement).value).toBe('bolt')
    expect(screen.getByRole('button', { name: 'Filters, 1 active' })).toBeTruthy()
    expect(catalogStatus()).toBe('Showing 1 card for “bolt” on page 2.')

    const expected = listRequest({ q: 'bolt', page: '2', sets: ['M10'] })
    expect(requests.length).toBeGreaterThanOrEqual(2)
    expect(requests.every((request) => JSON.stringify(request) === JSON.stringify(expected))).toBe(true)
  })
})

describe('catalog keyword filters', () => {
  it('shows a chip per URL keyword, keeps them through a result, its print-family links, and back, and clears them', async () => {
    const requests = serveList(() => HttpResponse.json(searchPage([bolt], { mode: 'search' })))
    serveDetail()
    const list = '/catalog/mtg/cards?keywords[]=Flying&keywords[]=Investigate'

    await renderApp(list)
    const chips = within(await screen.findByRole('group', { name: 'Active filters' }))
    expect(
      chips
        .getAllByRole('link')
        .map((chip) => chip.getAttribute('aria-label') ?? chip.textContent?.trim()),
    ).toEqual(['Remove filter: Keyword: Flying', 'Remove filter: Keyword: Investigate', 'Clear filters'])
    expect(screen.getByRole('button', { name: 'Filters, 2 active' })).toBeTruthy()

    await fireEvent.click(await screen.findByRole('link', { name: 'Lightning Bolt' }))
    await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })
    const context = '?keywords[]=Flying&keywords[]=Investigate'
    expect(currentUrl()).toBe(`/catalog/mtg/cards/${boltId}${context}`)

    // Every print-family link keeps the keywords, and the print page's Back To Search rebuilds the list.
    const prints = screen.getByRole('region', { name: 'Prints' })
    const printLinks = await within(prints).findAllByRole('link')
    expect(printLinks.length).toBeGreaterThan(1)
    for (const link of printLinks) {
      expect(link.getAttribute('href')).toMatch(new RegExp(`^/catalog/mtg/prints/[^?]+${context.replace(/[?[\]]/gu, '\\$&')}$`, 'u'))
    }
    await fireEvent.click(within(prints).getByRole('link', { name: 'Magic 2010 #146★, M10, Variant' }))
    await waitFor(() => expect(currentUrl()).toBe(`/catalog/mtg/prints/print-m10-variant${context}`))

    const back = screen.getByRole('link', { name: 'Back To Search' })
    expect(back.getAttribute('href')).toBe(list)
    await fireEvent.click(back)
    await waitFor(() => expect(currentUrl()).toBe(list))

    const restored = within(await screen.findByRole('group', { name: 'Active filters' }))
    await fireEvent.click(restored.getByRole('link', { name: 'Remove filter: Keyword: Flying' }))
    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards?keywords[]=Investigate'))
    await fireEvent.click(
      within(screen.getByRole('group', { name: 'Active filters' })).getByRole('link', { name: 'Clear filters' }),
    )
    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards'))

    expect(requests[0]).toEqual(listRequest({ keywords: ['Flying', 'Investigate'] }))
    await waitFor(() => expect(requests.at(-1)).toEqual(listRequest()))
  })
})

describe('catalog print families', () => {
  function specialGroup(): HTMLDetailsElement {
    const group = screen.getByText('Art and memorabilia (1)').closest('details')
    expect(group).not.toBeNull()
    return group as HTMLDetailsElement
  }

  function shownLink(): HTMLElement {
    return within(screen.getByRole('region', { name: 'Prints' })).getByRole('link', { current: true, hidden: true })
  }

  it('opens a variation and a special print from the Oracle detail as the featured print', async () => {
    serveDetail(withSpecial)

    const router = await renderApp(`/catalog/mtg/cards/${boltId}?q=bolt`)
    await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })
    await waitFor(() => expect(status()).toBe('Showing Lightning Bolt.'))

    // Special prints sit in their own group, collapsed until opened.
    const group = specialGroup()
    expect(group.open).toBe(false)
    expect(within(group).getByRole('link', { name: '30th Anniversary Edition, 30A', hidden: true })).toBeTruthy()
    expect(shownLink().getAttribute('href')).toBe('/catalog/mtg/prints/print-lea?q=bolt')

    // A variation nested under its base print.
    const variations = screen.getByRole('list', { name: 'Variations of Magic 2010' })
    await fireEvent.click(within(variations).getByRole('link', { name: 'Magic 2010 #146★, M10, Variant' }))
    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/prints/print-m10-variant?q=bolt'))
    await waitFor(() => expect(status()).toBe('Showing Lightning Bolt, Magic 2010.'))
    expect(shownLink().getAttribute('href')).toBe('/catalog/mtg/prints/print-m10-variant?q=bolt')
    expect(shownLink().getAttribute('aria-label')).toBe('Magic 2010 #146★, M10, Variant, Shown')
    expect(screen.getByText('Released • Jul 17, 2009')).toBeTruthy()
    expect(screen.getByText(/This print is a variant of another local print/)).toBeTruthy()
    expect(document.title).toBe('Lightning Bolt — Magic 2010 · Grimoire')

    // Back on the Oracle detail, the special group is collapsed again; open it and pick its print.
    router.back()
    await waitFor(() => expect(currentUrl()).toBe(`/catalog/mtg/cards/${boltId}?q=bolt`))
    await waitFor(() => expect(status()).toBe('Showing Lightning Bolt.'))
    expect(specialGroup().open).toBe(false)
    specialGroup().open = true
    await fireEvent.click(within(specialGroup()).getByRole('link', { name: '30th Anniversary Edition, 30A' }))
    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/prints/print-30a?q=bolt'))
    await waitFor(() => expect(status()).toBe('Showing Lightning Bolt, 30th Anniversary Edition.'))
    const shown = shownLink()
    expect(shown.getAttribute('href')).toBe('/catalog/mtg/prints/print-30a?q=bolt')
    expect(shown.getAttribute('aria-label')).toBe('30th Anniversary Edition, 30A, Shown')
    expect(specialGroup().contains(shown)).toBe(true)
    expect(screen.getByText('Released • Nov 28, 2022')).toBeTruthy()
    expect(document.title).toBe('Lightning Bolt — 30th Anniversary Edition · Grimoire')
    expect(screen.getByRole('link', { name: 'Back To Search' }).getAttribute('href')).toBe('/catalog/mtg/cards?q=bolt')
  })
})

describe('catalog print detail route', () => {
  it('loads the print, then its Oracle card, and marks it shown among the prints', async () => {
    serveDetail()

    await renderApp('/catalog/mtg/prints/print-m10-variant?q=bolt')

    expect(await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })).toBeTruthy()
    await waitFor(() => expect(status()).toBe('Showing Lightning Bolt, Magic 2010.'))
    expect(detailRequests.slice(0, 1)).toEqual(['print print-m10-variant'])
    expect(detailRequests).toEqual(expect.arrayContaining([`card ${boltId}`, `prints ${boltId}`]))
    expect(screen.getByText('Released • Jul 17, 2009')).toBeTruthy()
    expect(screen.getByText(/This print is a variant of another local print/)).toBeTruthy()
    const prints = screen.getByRole('region', { name: 'Prints' })
    expect(within(prints).getByRole('link', { current: true }).getAttribute('href')).toBe(
      '/catalog/mtg/prints/print-m10-variant?q=bolt',
    )
    expect(within(prints).getByText('Magic 2010 #146').closest('a')?.getAttribute('data-related')).toBe('true')
    expect(screen.getByRole('link', { name: 'Back To Search' }).getAttribute('href')).toBe('/catalog/mtg/cards?q=bolt')
    expect(document.title).toBe('Lightning Bolt — Magic 2010 · Grimoire')
  })

  it('moves between prints of the same card from the print list', async () => {
    serveDetail()

    await renderApp('/catalog/mtg/prints/print-lea')
    await screen.findByText('Released • Aug 5, 1993')

    await fireEvent.click(screen.getByRole('link', { name: 'Magic 2010 #146, M10' }))

    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/prints/print-m10'))
    expect(await screen.findByText('Released • Jul 17, 2009')).toBeTruthy()
  })

  it.each([
    ['an unknown print id', () => problem(404, { type: 'urn:grimoire:problem:catalog-print-not-found' })],
    ['a malformed print id', () => problem(400, { type: 'urn:grimoire:problem:validation', errors: { id: ['bad'] } })],
  ])('renders print not-found for %s without reading a card', async (_case, respond) => {
    server.use(http.get(printUrl, respond))

    await renderApp('/catalog/mtg/prints/not-a-print')

    expect(await screen.findByRole('heading', { level: 2, name: 'Print Not Found' })).toBeTruthy()
    expect(screen.getByRole('heading', { level: 1, name: 'Print Detail' })).toBeTruthy()
    expect(status()).toBe('The print could not be shown.')
  })
})

describe('catalog collection URL context', () => {
  const returnCardId = '0b9f3c1e-6d2a-4c11-9b7e-2f5a8d4c6e10'

  it('drops unsupported collection values and keeps the rest on the address and links', async () => {
    const requests = serveList(() => HttpResponse.json(searchPage([bolt], { mode: 'search' })))

    await renderApp(`/catalog/mtg/cards?q=bolt&acquisition_context=PACK&return_to=show&return_to_card_id=${returnCardId}&add_print=true`)

    await waitFor(() =>
      expect(currentUrl()).toBe(`/catalog/mtg/cards?q=bolt&return_to_card_id=${returnCardId}&return_to=show`),
    )
    const link = await screen.findByRole('link', { name: 'Lightning Bolt' })
    expect(link.getAttribute('href')).toBe(`/catalog/mtg/cards/${boltId}?q=bolt&return_to_card_id=${returnCardId}&return_to=show`)
    expect(requests).toEqual([listRequest({ q: 'bolt' })])
  })

  it('makes no search request in the pack context until an opened set is chosen', async () => {
    server.use(http.get(filterOptionsUrl, () => HttpResponse.json({ data: filterOptions() })))
    const requests = serveList(() => HttpResponse.json(searchPage([bolt])))

    const router = await renderApp('/catalog/mtg/cards?acquisition_context=pack')

    await waitFor(() => expect(catalogStatus()).toBe('Choose the opened set to see results.'))
    expect(screen.queryByRole('link', { name: 'Lightning Bolt' })).toBeNull()
    expect(requests).toEqual([])

    await router.replace({ name: 'catalog', query: { 'sets[]': 'LEA', acquisition_context: 'pack' } })
    await screen.findByRole('link', { name: 'Lightning Bolt' })
    expect(requests).toEqual([listRequest({ sets: ['LEA'] })])
  })

  it('carries the context from detail links but never the add-print keys', async () => {
    serveDetail()

    await renderApp(
      `/catalog/mtg/cards/${boltId}?acquisition_context=single_card&add_print=true&catalog_print_id=7d1e2f3a-4b5c-4d6e-8f70-81a2b3c4d5e6`,
    )

    await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })
    expect(screen.getByRole('link', { name: 'Back To Search' }).getAttribute('href')).toBe(
      '/catalog/mtg/cards?acquisition_context=single_card',
    )
    const prints = screen.getByRole('region', { name: 'Prints' })
    await waitFor(() =>
      expect(within(prints).getByRole('link', { current: true }).getAttribute('href')).toBe(
        '/catalog/mtg/prints/print-lea?acquisition_context=single_card',
      ),
    )
  })
})

describe('browser storage', () => {
  it('stores nothing in Web Storage, cookies, or the URL fragment across catalog flows', async () => {
    const setItem = vi.spyOn(Storage.prototype, 'setItem')
    serveList(() => HttpResponse.json(searchPage([bolt], { mode: 'search' })))
    serveDetail()

    await renderApp('/')
    await fireEvent.click(within(await screen.findByRole('navigation', { name: 'Primary Navigation' })).getByRole('link', { name: 'Catalog' }))
    await fireEvent.update(await screen.findByLabelText('Search card names'), 'bolt')
    await fireEvent.click(screen.getByRole('button', { name: 'Search' }))
    await waitFor(() => expect(currentUrl()).toBe('/catalog/mtg/cards?q=bolt'))
    await fireEvent.click(await screen.findByRole('link', { name: 'Lightning Bolt' }))
    await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })

    expect(setItem).not.toHaveBeenCalled()
    expect(localStorage.length).toBe(0)
    expect(sessionStorage.length).toBe(0)
    expect(document.cookie).toBe('')
    expect(window.location.hash).toBe('')
  })
})
