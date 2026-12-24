import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import type { Component } from 'vue'

import type { CatalogOracleCardSummary, CollectionCardSummary, CollectionListMeta } from '@/api'
// The switch is for tests only, so `src/api/index.ts` does not export it.
import { setProductEventsEnabled } from '@/api/productEvents'
import { clearNotices, notices } from '@/shared/notices'

import AppShell from './AppShell.vue'
import { card, filterOptions, grouped, individualPrint, print, searchPage, summary } from './catalogFixtures'
import {
  boltOracleId,
  boltPrintId,
  collectionCard,
  createResponse,
  listMeta,
  listResponse,
  manualCard,
  wastesCard,
} from './collectionFixtures'
import { extensionLoaders } from './features'
import { createAppRouter } from './router'
import { loadRouteViews, loadShellSlots } from './routeViews'
import { cardSupport } from './rulesSupportFixtures'
import { componentStyles } from './styleSources'

const cardsUrl = '/app-api/collection/cards'
const eventsUrl = '/app-api/analytics/events'
const ownedCountsUrl = '/app-api/collection/owned-counts'
const undoUrl = '/app-api/collection/undo-add'
const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'

// Lightning Bolt in the catalog: a Magic 2010 family with a variant, and the featured Alpha print.
const fireIceOracleId = '9b2d7c41-5e3f-4a8b-b1c6-7d8e9f0a1b2c'
const m10PrintId = '0c5a3f9e-8a4d-4b1c-9f63-000000000146'
const m10VariantId = '0c5a3f9e-8a4d-4b1c-9f63-000000001460'
const leaPrint = print({ available_finishes: ['nonfoil', 'foil'] })
const m10Print = print({
  id: m10PrintId,
  set_code: 'm10',
  set_name: 'Magic 2010',
  collector_number: '146',
  standard_release_root_code: 'm10',
})
const m10Variant = print({
  id: m10VariantId,
  set_code: 'm10',
  set_name: 'Magic 2010',
  collector_number: '146★',
  standard_release_root_code: 'm10',
  is_variation: true,
  variation_of_print_id: m10PrintId,
})
const boltPrints = grouped([{ base: m10Print, variations: [m10Variant] }, { base: leaPrint }], [], boltPrintId)
const printRecords = Object.fromEntries([leaPrint, m10Print, m10Variant].map((record) => [record.id, individualPrint(record)]))

/** Catalog results: Lightning Bolt, Fire // Ice, 17 more with a display print, and one without. */
function catalogResults(): CatalogOracleCardSummary[] {
  const others = Array.from({ length: 17 }, (_, index) => {
    const suffix = String(index + 10).padStart(12, '0')
    return summary({ id: `a0000000-0000-4000-8000-${suffix}`, name: `Card ${index + 10}`, display_print_id: `b0000000-0000-4000-8000-${suffix}` })
  })
  return [
    summary({ display_print_id: m10PrintId }),
    summary({ id: fireIceOracleId, name: 'Fire // Ice', display_print_id: '0c5a3f9e-8a4d-4b1c-9f63-00000000f1ce' }),
    ...others,
    summary({ id: 'a0000000-0000-4000-8000-0000000000ff', name: 'Printless', display_print_id: null }),
  ]
}

/** The owner's copies of each Lightning Bolt print, as the collection holds them. */
let held: Record<string, number> = {}
/** The identifiers each owned-counts request named, in order. */
let ownedRequests: string[][] = []
/** When set, answers the owned-counts read in place of the collection. */
let ownedAnswer: (() => Response | Promise<Response>) | null = null
let creates: unknown[] = []
/** When set, answers a create in place of the collection. */
let createAnswer: (() => Response | Promise<Response>) | null = null
let undos: unknown[] = []
/** What the next undo does with the copies it names. */
let undoResult: 'removed' | 'changed' | 'missing' | 'error' = 'removed'
/** Each added copy's print, so an undo can take it away again. */
let addedCopies: Record<string, string> = {}
/** While set, an undo waits for it before answering. */
let holdUndo: Promise<void> | null = null

function problemResponse(status: number, type: string, extra: Record<string, unknown> = {}) {
  return HttpResponse.json(
    { type, title: 'Problem', status, ...extra },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

const collectionUnavailable = () =>
  problemResponse(503, 'urn:grimoire:problem:collection-unavailable', { collectionState: 'absent' })

/** Each list request's query string, in order. */
let listRequests: string[] = []
let events: Record<string, unknown>[] = []
let groups: CollectionCardSummary[] = []
/** The whole collection's group count, which the stats report whatever the search. */
let total = 0
/** The whole collection's copy count, reported the same way. */
let copies = 0
/** While set, an unsearched list request waits for it before answering. */
let holdUnsearched: Promise<void> | null = null

/** Matches like the server: the name, the set code, or the notes holds the search, case ignored. */
function matches(group: CollectionCardSummary, q: string): boolean {
  const needle = q.toLowerCase()
  return [group.name, group.set_code, group.notes].some((field) => field?.toLowerCase().includes(needle) ?? false)
}

function stats(): CollectionListMeta['stats'] {
  // Like the server, never more different cards than entries.
  const { different_cards: different, ...rest } = listMeta().stats
  return { ...rest, total_copies: copies, unique_cards: total, different_cards: Math.min(different, total) }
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
  http.get(cardsUrl, async ({ request }) => {
    const params = new URL(request.url).searchParams
    listRequests.push(params.toString())
    if (params.get('q') === null && holdUnsearched) {
      await holdUnsearched
    }
    const sort = params.get('sort') === 'value_desc' ? 'value_desc' : 'name_identity'
    const q = params.get('q')
    const data = q === null ? groups : groups.filter((group) => matches(group, q))
    return HttpResponse.json(listResponse(data, { sort, stats: stats() }))
  }),
  // Home reads the deck list beside the collection list.
  http.get('/app-api/decks', () => HttpResponse.json({ decks: [] })),
  http.post(eventsUrl, async ({ request }) => {
    events.push((await request.json()) as Record<string, unknown>)
    return new HttpResponse(null, { status: 204 })
  }),
  http.get(ownedCountsUrl, ({ request }) => {
    const ids = (new URL(request.url).searchParams.get('oracle_card_ids') ?? '').split(',')
    ownedRequests.push(ids)
    if (ownedAnswer) {
      return ownedAnswer()
    }
    const prints = Object.entries(held)
      .filter(([, copies]) => copies > 0)
      .sort(([left], [right]) => (left < right ? -1 : 1))
      .map(([catalogPrintId, copies]) => ({ catalog_print_id: catalogPrintId, copies }))
    return HttpResponse.json({
      data: [...new Set(ids.map((id) => id.toLowerCase()))].map((id) =>
        id === boltOracleId
          ? { oracle_card_id: id, copies: prints.reduce((sum, entry) => sum + entry.copies, 0), prints }
          : { oracle_card_id: id, copies: 0, prints: [] },
      ),
    })
  }),
  http.post(cardsUrl, async ({ request }) => {
    const body = (await request.json()) as { card: { catalog_print_id: string } }
    creates.push(body)
    if (createAnswer) {
      return createAnswer()
    }
    const printId = body.card.catalog_print_id
    held[printId] = (held[printId] ?? 0) + 1
    const copyId = `71000000-0000-4000-8000-0000000001${String(creates.length).padStart(2, '0')}`
    addedCopies[copyId] = printId
    const group = collectionCard({ catalog_print_id: printId, copy_count: held[printId], quantity: held[printId] })
    return HttpResponse.json(createResponse(group, [copyId], held[printId]), { status: 201 })
  }),
  http.post(undoUrl, async ({ request }) => {
    const body = (await request.json()) as { copy_ids: string[] }
    undos.push(body)
    if (holdUndo) {
      await holdUndo
    }
    if (undoResult === 'error') {
      return problemResponse(409, 'urn:grimoire:problem:collection-conflict')
    }
    const removed = undoResult === 'removed' ? body.copy_ids.length : 0
    if (removed > 0) {
      for (const copyId of body.copy_ids) {
        const printId = addedCopies[copyId] as string
        held[printId] = (held[printId] ?? 1) - 1
      }
    }
    return HttpResponse.json({
      removed_copies: removed,
      changed_copies: undoResult === 'changed' ? body.copy_ids.length : 0,
      missing_copies: undoResult === 'missing' ? body.copy_ids.length : 0,
    })
  }),
  http.get('/app-api/catalog/mtg/cards', () => HttpResponse.json(searchPage(catalogResults()))),
  http.get('/app-api/catalog/mtg/cards/:id', () => HttpResponse.json({ data: card({ featured_print_id: boltPrintId }) })),
  http.get('/app-api/catalog/mtg/cards/:id/prints', () => HttpResponse.json({ data: boltPrints })),
  http.get('/app-api/catalog/mtg/prints/:id', ({ params }) => HttpResponse.json({ data: printRecords[String(params['id'])] })),
  http.get('/app-api/catalog/mtg/filter-options', () => HttpResponse.json({ data: filterOptions() })),
  http.get('/app-api/catalog/mtg/cards/:id/rules-support', () => HttpResponse.json({ data: cardSupport() })),
)
const histories: RouterHistory[] = []

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['collection', 'home', 'catalog', 'catalog-card', 'catalog-print', 'collection-quick-add', 'log-in'])
await loadShellSlots()
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  // jsdom does not implement scrolling; the router's scrollBehavior calls it on navigation.
  window.scrollTo = () => {}
})
beforeEach(() => {
  groups = [
    collectionCard(),
    collectionCard({ id: '71000000-0000-4000-8000-000000000010', name: 'Bolt Bend', set_code: 'WAR', notes: null }),
    collectionCard({ id: '71000000-0000-4000-8000-000000000011', name: 'Chain Lightning', set_code: 'LEG', notes: 'A bolt substitute' }),
    manualCard(),
    wastesCard(),
  ]
  total = groups.length
  copies = listMeta().stats.total_copies
  listRequests = []
  events = []
  holdUnsearched = null
  held = { [m10PrintId]: 4, [boltPrintId]: 1 }
  ownedRequests = []
  ownedAnswer = null
  creates = []
  createAnswer = null
  undos = []
  undoResult = 'removed'
  addedCopies = {}
  holdUndo = null
})
afterEach(() => {
  vi.useRealTimers()
  cleanup()
  clearNotices()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  setProductEventsEnabled(false)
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
  return { router, queryClient }
}

function currentUrl(): string {
  return decodeURI(`${window.location.pathname}${window.location.search}`)
}

function collectionStatus(): string {
  return document.querySelector('.collection-status')?.textContent?.trim() ?? ''
}

function searchField(): HTMLInputElement {
  return screen.getByRole('searchbox', { name: 'Search Your Collection' }) as HTMLInputElement
}

/** The names of the listed groups, in order. */
function rowNames(): string[] {
  return [...document.querySelectorAll('.card-row-name')].map((name) => name.textContent?.trim() ?? '')
}

/** The text of every search mark on the page, in order. */
function marks(): string[] {
  return [...document.querySelectorAll('mark.search-match')].map((mark) => mark.textContent ?? '')
}

async function pause(ms: number): Promise<void> {
  await new Promise((resolve) => setTimeout(resolve, ms))
}

describe('collection search', () => {
  it('searches the collection: the URL by replace, the matching groups marked, and the whole collection in the tiles', async () => {
    total = 5_412
    copies = 11_718
    await renderApp('/cards')
    await screen.findByRole('heading', { level: 2, name: 'Your Cards' })
    expect(collectionStatus()).toBe('Showing 5 entries, by name.')
    const historyLength = window.history.length

    const field = searchField()
    expect(field.type).toBe('search')
    expect(field.maxLength).toBe(200)
    const hint = document.getElementById(field.getAttribute('aria-describedby') ?? '')
    expect(hint?.textContent?.trim()).toBe('Matches card names, set codes, and notes.')

    await fireEvent.update(field, 'bolt')
    await waitFor(() => expect(currentUrl()).toBe('/cards?q=bolt'))
    await waitFor(() => expect(collectionStatus()).toBe('3 of 5,412 entries match “bolt”, by name.'))
    expect(window.history.length).toBe(historyLength)
    expect(rowNames()).toEqual(['Lightning Bolt', 'Bolt Bend', 'Chain Lightning'])
    expect(marks()).toEqual(['Bolt', 'Bolt', 'bolt'])
    expect(listRequests).toEqual(['', 'q=bolt'])

    const tiles = screen.getByRole('region', { name: 'Collection summary' })
    expect([...tiles.querySelectorAll('.stat-value')].map((value) => value.textContent?.trim())).toEqual(['$2.50', '11,718', '2'])
  })

  it('marks matches in the set code and the notes, and says when one of one entry matches', async () => {
    groups = [wastesCard()]
    total = 1
    await renderApp('/cards?q=fin')
    await waitFor(() => expect(collectionStatus()).toBe('1 of 1 entry matches “fin”, by name.'))
    expect(marks()).toEqual(['FIN'])
    expect(document.querySelector('.card-row-printing')?.textContent?.trim()).toBe('FIN • 309')

    await fireEvent.update(searchField(), 'binder')
    await waitFor(() => expect(marks()).toEqual(['binder']))
    expect(document.querySelector('.card-row-notes')?.textContent?.trim()).toBe('Trade binder')
  })

  it('keeps markup in a group as text, with only the search marked', async () => {
    groups = [collectionCard({ name: '<b>Bolt</b>', notes: '<img src=x onerror=alert(1)> bolt & co' })]
    total = 1
    await renderApp('/cards?q=bolt')
    await waitFor(() => expect(marks()).toEqual(['Bolt', 'bolt']))
    const row = document.querySelector('.card-row') as HTMLElement
    expect(row.querySelector('b, img')).toBeNull()
    expect(row.querySelector('.card-row-name')?.textContent?.trim()).toBe('<b>Bolt</b>')
    expect(row.querySelector('.card-row-notes')?.textContent?.trim()).toBe('<img src=x onerror=alert(1)> bolt & co')
  })

  it('shows a matching group without a mark where lowering would change the length', async () => {
    groups = [collectionCard({ name: 'İstanbul Bolt' })]
    total = 1
    await renderApp('/cards?q=bolt')
    await waitFor(() => expect(collectionStatus()).toBe('1 of 1 entry matches “bolt”, by name.'))
    expect(rowNames()).toEqual(['İstanbul Bolt'])
    expect(marks()).toEqual([])
  })

  it('opens a searched address with the field filled, the trimmed search sent, and the URL canonical', async () => {
    await renderApp('/cards?q=%20m10%20')
    await waitFor(() => expect(currentUrl()).toBe('/cards?q=m10'))
    expect(searchField().value).toBe('m10')
    await waitFor(() => expect(listRequests).toEqual(['q=m10']))
  })

  it('writes the URL 300 milliseconds after the last keystroke, not 299, and sends one request', async () => {
    const { router } = await renderApp('/cards')
    await screen.findByRole('heading', { level: 2, name: 'Your Cards' })
    const replace = vi.spyOn(router, 'replace')
    const field = searchField()

    // Only the timers the debounce reads are faked, so promises and the mocked server still run.
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] })
    await fireEvent.update(field, 'b')
    await fireEvent.update(field, 'bo')
    await vi.advanceTimersByTimeAsync(200)
    await fireEvent.update(field, 'bolt')
    await vi.advanceTimersByTimeAsync(299)
    expect(replace).not.toHaveBeenCalled()
    await vi.advanceTimersByTimeAsync(1)
    expect(replace).toHaveBeenCalledTimes(1)
    expect(replace).toHaveBeenLastCalledWith({ name: 'collection', query: { q: 'bolt' } })
    vi.useRealTimers()

    await waitFor(() => expect(currentUrl()).toBe('/cards?q=bolt'))
    await waitFor(() => expect(rowNames()).toHaveLength(3))
    expect(listRequests).toEqual(['', 'q=bolt'])
  })

  it('applies the search at once on Enter, by replace', async () => {
    await renderApp('/cards')
    await screen.findByRole('heading', { level: 2, name: 'Your Cards' })
    const historyLength = window.history.length
    const field = searchField()
    await fireEvent.update(field, 'wastes')
    const started = performance.now()
    await fireEvent.submit(field.form as HTMLFormElement)
    await waitFor(() => expect(currentUrl()).toBe('/cards?q=wastes'))
    // Well inside the 300 millisecond debounce.
    expect(performance.now() - started).toBeLessThan(200)
    await waitFor(() => expect(rowNames()).toEqual(['Wastes']))
    expect(window.history.length).toBe(historyLength)
  })

  it('carries text typed inside the debounce into a sort change, with no later replace', async () => {
    const { router } = await renderApp('/cards')
    await screen.findByRole('heading', { level: 2, name: 'Your Cards' })
    const historyLength = window.history.length
    const replace = vi.spyOn(router, 'replace')

    await fireEvent.update(searchField(), 'wastes')
    await fireEvent.click(screen.getByRole('radio', { name: 'Highest value' }))
    await waitFor(() => expect(currentUrl()).toBe('/cards?q=wastes&sort=value_desc'))
    // Past the debounce: the pending search was dropped, not written again over the sort.
    await pause(400)
    expect(replace).toHaveBeenCalledTimes(1)
    expect(currentUrl()).toBe('/cards?q=wastes&sort=value_desc')
    expect(window.history.length).toBe(historyLength)
    await waitFor(() => expect(rowNames()).toEqual(['Wastes']))
  })

  it('removes the search when the field is cleared, keeping the sort', async () => {
    await renderApp('/cards?q=bolt&sort=value_desc')
    await waitFor(() => expect(rowNames()).toHaveLength(3))
    await fireEvent.update(searchField(), '')
    await waitFor(() => expect(currentUrl()).toBe('/cards?sort=value_desc'))
    await waitFor(() => expect(collectionStatus()).toBe('Showing 5 entries, highest value first.'))
  })

  it('sends no request for a search over 200 code points and says why', async () => {
    const long = 'b'.repeat(201)
    await renderApp(`/cards?q=${long}`)
    await waitFor(() => expect(collectionStatus()).toBe('Search text can be at most 200 characters.'))
    const field = searchField()
    expect(field.value).toBe(long)
    expect(field.getAttribute('aria-invalid')).toBe('true')
    await pause(50)
    expect(listRequests).toEqual([])
    expect(screen.queryByRole('heading', { level: 2, name: 'Your Cards' })).toBeNull()
  })

  it('counts code points, not UTF-16 units, so 200 characters outside the basic plane are sent', async () => {
    const astral = '\u{1F0A1}'.repeat(200)
    await renderApp(`/cards?q=${encodeURIComponent(astral)}`)
    await waitFor(() => expect(listRequests).toHaveLength(1))
    expect(new URLSearchParams(listRequests[0]).get('q')).toBe(astral)
    await waitFor(() => expect(collectionStatus()).toBe(`No entries match “${astral}”.`))
  })

  it('shows No Matching Cards for a collection with groups but no match, and Clear Search restores every group and focuses the field', async () => {
    await renderApp('/cards?q=zzz&sort=value_desc')
    const panel = await screen.findByRole('heading', { level: 2, name: 'No Matching Cards' })
    expect(collectionStatus()).toBe('No entries match “zzz”.')
    expect(screen.queryByRole('heading', { level: 2, name: 'No Cards Yet' })).toBeNull()
    const clear = within(panel.closest('section') as HTMLElement).getByRole('button', { name: 'Clear Search' })
    expect(clear.classList.contains('button-secondary')).toBe(true)

    await fireEvent.click(clear)
    await waitFor(() => expect(currentUrl()).toBe('/cards?sort=value_desc'))
    await waitFor(() => expect(rowNames()).toHaveLength(5))
    expect(document.activeElement).toBe(searchField())
    expect(searchField().value).toBe('')
  })

  it('never shows No Cards Yet while the unsearched list loads after Clear Search, and dims the list instead', async () => {
    await renderApp('/cards?q=zzz&sort=value_desc')
    await screen.findByRole('heading', { level: 2, name: 'No Matching Cards' })

    // Record every moment the empty state or the no-match panel is on the page.
    const seen = new Set<string>()
    const observer = new MutationObserver(() => {
      for (const heading of document.querySelectorAll('h2')) {
        seen.add(heading.textContent?.trim() ?? '')
      }
    })
    observer.observe(document.body, { childList: true, subtree: true, characterData: true })
    let release: () => void = () => {}
    holdUnsearched = new Promise((resolve) => {
      release = resolve
    })

    await fireEvent.click(screen.getByRole('button', { name: 'Clear Search' }))
    await waitFor(() => expect(listRequests).toContain('sort=value_desc'))
    await waitFor(() => expect(document.querySelector('.card-rows.is-refreshing')).not.toBeNull())
    expect(collectionStatus()).toBe('Loading collection…')
    expect(seen.has('No Cards Yet')).toBe(false)
    expect(screen.queryByRole('heading', { level: 2, name: 'No Cards Yet' })).toBeNull()
    expect(screen.queryByRole('heading', { level: 2, name: 'No Matching Cards' })).toBeNull()

    release()
    await waitFor(() => expect(rowNames()).toHaveLength(5))
    observer.disconnect()
    expect(seen.has('No Cards Yet')).toBe(false)
  })

  it('keeps the empty state for an empty collection, searched or not', async () => {
    groups = []
    total = 0
    await renderApp('/cards?q=bolt')
    expect(await screen.findByRole('heading', { level: 2, name: 'No Cards Yet' })).toBeTruthy()
    expect(collectionStatus()).toBe('Your collection is empty.')
    expect(screen.queryByRole('heading', { level: 2, name: 'No Matching Cards' })).toBeNull()
  })

  it('keeps the search across a sort change and the sort across a search, with the field text kept', async () => {
    await renderApp('/cards?q=bolt')
    await waitFor(() => expect(rowNames()).toHaveLength(3))

    await fireEvent.click(screen.getByRole('radio', { name: 'Highest value' }))
    await waitFor(() => expect(currentUrl()).toBe('/cards?q=bolt&sort=value_desc'))
    await waitFor(() => expect(collectionStatus()).toBe('3 of 5 entries match “bolt”, highest value first.'))
    expect(searchField().value).toBe('bolt')
    expect(listRequests).toContain('sort=value_desc&q=bolt')

    await fireEvent.click(screen.getByRole('radio', { name: 'Name' }))
    await waitFor(() => expect(currentUrl()).toBe('/cards?q=bolt'))
    expect(searchField().value).toBe('bolt')

    await fireEvent.update(searchField(), 'wastes')
    await fireEvent.submit(searchField().form as HTMLFormElement)
    await waitFor(() => expect(currentUrl()).toBe('/cards?q=wastes'))
  })

  it('keeps Home’s list key for the unsearched list and appends the search to a searched one', async () => {
    const { router, queryClient } = await renderApp('/cards')
    await screen.findByRole('heading', { level: 2, name: 'Your Cards' })
    const keys = () =>
      queryClient
        .getQueryCache()
        .findAll({ queryKey: ['collection', userId, 'list'] })
        .map((query) => query.queryKey)
    expect(keys()).toEqual([['collection', userId, 'list', 'name_identity']])

    await router.replace('/cards?q=bolt')
    await waitFor(() => expect(rowNames()).toHaveLength(3))
    expect(keys()).toEqual([
      ['collection', userId, 'list', 'name_identity'],
      ['collection', userId, 'list', 'name_identity', 'bolt'],
    ])

    // Home reads the unsearched entry the list already holds.
    await router.push('/')
    await screen.findByRole('heading', { level: 1, name: 'Home' })
    expect(listRequests).toEqual(['', 'q=bolt'])
  })

  it('sends one value_surface_engaged on entering a searched address, and none while typing', async () => {
    setProductEventsEnabled(true)
    await renderApp('/cards?q=bolt')
    await waitFor(() => expect(rowNames()).toHaveLength(3))
    await fireEvent.update(searchField(), 'wastes')
    await waitFor(() => expect(currentUrl()).toBe('/cards?q=wastes'))
    await waitFor(() => expect(rowNames()).toEqual(['Wastes']))
    await pause(50)
    expect(events.filter((event) => event['eventName'] === 'value_surface_engaged')).toEqual([
      expect.objectContaining({ surface: 'collection_index', valueIntent: 'collection_overview' }),
    ])
  })
})

describe('collection search marks', () => {
  /** The declarations of the rule whose whole selector is `selector`, after a rule, a brace, or a comment. */
  function rule(css: string, selector: string): string {
    const escaped = selector.replace(/[.*+?^${}()|[\]\\]/gu, '\\$&')
    return new RegExp(`(^|[{}/])\\s*${escaped}\\s*\\{([^}]*)\\}`, 'u').exec(css)?.[2] ?? ''
  }
  const css = componentStyles.find(([path]) => path === '/src/features/collection/HighlightedText.vue')?.[1] ?? ''

  it('fills a mark with the accent and the text colour drawn on it, like a filled button', () => {
    const mark = rule(css, '.search-match')
    expect(mark).toMatch(/background:\s*var\(--accent\);/u)
    expect(mark).toMatch(/color:\s*var\(--on-accent\);/u)
  })

  it('uses the system Mark colours in forced colours', () => {
    const forced = /@media\s*\(forced-colors:\s*active\)\s*\{([\s\S]*?\})\s*\}/u.exec(css)?.[1] ?? ''
    const mark = rule(forced, '.search-match')
    expect(mark).toMatch(/forced-color-adjust:\s*none;/u)
    expect(mark).toMatch(/background:\s*Mark;/u)
    expect(mark).toMatch(/color:\s*MarkText;/u)
  })
})

/** The catalog list's result items, in order, once they render. */
async function catalogItems(): Promise<HTMLElement[]> {
  const results = await screen.findByRole('list', { name: '' })
  return within(results).getAllByRole('listitem')
}

/** The Prints region of a catalog detail page, once its rows render. */
async function printsRegion(): Promise<HTMLElement> {
  const prints = await screen.findByRole('region', { name: 'Prints' })
  await waitFor(() => expect(prints.querySelectorAll('a.print-row')).toHaveLength(3))
  return prints
}

/** The list item holding the print row that links to `printId`. */
function printItem(prints: HTMLElement, printId: string): HTMLElement {
  const row = prints.querySelector(`a.print-row[href^="/catalog/mtg/prints/${printId}"]`)
  return row?.parentElement as HTMLElement
}

/** The owned count a print row or result shows: its own text, not the button's. */
function ownedText(item: HTMLElement): string | null {
  return item.querySelector(':scope > .print-ownership .owned-count, :scope .owned-count')?.textContent?.trim() ?? null
}

function noticesRegion(): HTMLElement {
  return screen.getByRole('region', { name: 'Notices' })
}

function noticeTexts(): string[] {
  return notices.value.map((notice) => `${notice.tone}: ${notice.text}${notice.action?.kind === 'undo' ? ' [Undo]' : ''}`)
}

describe('catalog owned counts', () => {
  it('shows each result’s count from one request for the page, linking a held card to the collection search', async () => {
    await renderApp('/catalog/mtg/cards?q=bolt')
    const items = await catalogItems()
    expect(items).toHaveLength(20)

    const [boltItem, fireIceItem] = items as [HTMLElement, HTMLElement]
    const owned = await within(boltItem).findByRole('link', { name: 'Owned: 5, Lightning Bolt in your collection' })
    expect(owned.textContent?.trim()).toBe('Owned: 5')
    // The router writes a space in a query value as `+`, as the collection search's own address does.
    expect(owned.getAttribute('href')).toBe('/cards?q=Lightning+Bolt')
    await waitFor(() => expect(ownedText(fireIceItem)).toBe('Not Owned'))
    expect(within(fireIceItem).queryByRole('link', { name: /Owned/u })).toBeNull()
    // A result with no display print shows no count.
    expect((items.at(-1) as HTMLElement).querySelector('.result-extras')).toBeNull()

    expect(ownedRequests).toEqual([catalogResults().flatMap((result) => (result.display_print_id ? [result.id] : []))])
  })

  it('separates thousands in a held count, shown and spoken', async () => {
    held = { [m10PrintId]: 1_233, [boltPrintId]: 1 }
    await renderApp('/catalog/mtg/cards?q=bolt')
    const [boltItem] = await catalogItems()
    const owned = await within(boltItem as HTMLElement).findByRole('link', { name: 'Owned: 1,234, Lightning Bolt in your collection' })
    expect(owned.textContent?.trim()).toBe('Owned: 1,234')
  })

  it('separates thousands in Quick Add: the owned count, the added row, and what is announced', async () => {
    held = { [m10PrintId]: 1_234 }
    server.use(
      http.get('/app-api/catalog/mtg/cards', () =>
        HttpResponse.json(searchPage([summary({ display_print_id: m10PrintId, display_print: m10Print })])),
      ),
    )
    await renderApp('/cards/quick-add')
    const input = await screen.findByRole('combobox', { name: 'Card Name' })
    await fireEvent.update(input, 'bolt')
    await waitFor(() => expect(document.querySelector('.option-owned')?.textContent?.trim()).toBe('Owned: 1,234'))

    await fireEvent.keyDown(input, { key: 'Enter' })
    await waitFor(() => expect(document.querySelector('.log-result')?.textContent?.trim()).toBe('Now 1,235 owned'))
    await waitFor(() =>
      expect(screen.getByTestId('app-announcer').textContent?.trim()).toBe('Added Lightning Bolt (M10 #146). Now 1,235 owned.'),
    )
    expect(document.querySelector('.log-summary')?.textContent?.trim()).toBe('1 copy added')
  })

  it('opens the collection search for the card from a held count', async () => {
    const { router } = await renderApp('/catalog/mtg/cards?q=bolt')
    const [boltItem] = await catalogItems()
    await fireEvent.click(await within(boltItem as HTMLElement).findByRole('link', { name: /^Owned: 5/u }))

    await waitFor(() => expect(router.currentRoute.value.name).toBe('collection'))
    expect(router.currentRoute.value.query).toEqual({ q: 'Lightning Bolt' })
    await waitFor(() => expect(searchField().value).toBe('Lightning Bolt'))
  })

  it.each([
    ['the collection-unavailable outcome', collectionUnavailable],
    ['a server error', () => problemResponse(500, 'about:blank')],
  ])('shows no count and no Add One after %s', async (_, answer) => {
    ownedAnswer = answer
    await renderApp('/catalog/mtg/cards?q=bolt')
    await catalogItems()
    await waitFor(() => expect(ownedRequests).toHaveLength(1))
    await pause(50)
    expect(document.body.textContent).not.toMatch(/Owned/u)
    cleanup()

    await renderApp(`/catalog/mtg/cards/${boltOracleId}`)
    await printsRegion()
    await waitFor(() => expect(ownedRequests).toHaveLength(2))
    await pause(50)
    expect(document.body.textContent).not.toMatch(/Owned/u)
    expect(screen.queryByRole('button', { name: /^Add One/u })).toBeNull()
  })

  it('shows nothing while the counts load', async () => {
    let release = () => {}
    const loading = new Promise<void>((resolve) => {
      release = resolve
    })
    ownedAnswer = async () => {
      await loading
      ownedAnswer = null
      return HttpResponse.json({ data: [{ oracle_card_id: boltOracleId, copies: 0, prints: [] }] })
    }
    await renderApp(`/catalog/mtg/cards/${boltOracleId}`)
    await printsRegion()
    await waitFor(() => expect(ownedRequests).toHaveLength(1))
    expect(document.body.textContent).not.toMatch(/Owned/u)
    expect(screen.queryByRole('button', { name: /^Add One/u })).toBeNull()

    release()
    await waitFor(() => expect(screen.getAllByText('Not Owned')).toHaveLength(4))
  })

  it('shows each print row’s own count outside its link, from one request, and the row still opens its print', async () => {
    const { router } = await renderApp(`/catalog/mtg/cards/${boltOracleId}`)
    const prints = await printsRegion()

    await waitFor(() => expect(ownedText(printItem(prints, m10PrintId))).toBe('Owned: 4'))
    expect(ownedText(printItem(prints, boltPrintId))).toBe('Owned: 1')
    expect(ownedText(printItem(prints, m10VariantId))).toBe('Not Owned')
    for (const count of prints.querySelectorAll('.owned-count')) {
      expect(count.closest('a.print-row')).toBeNull()
    }
    expect(within(printItem(prints, m10PrintId)).getByRole('link', { name: 'Owned: 4, Lightning Bolt in your collection' }).getAttribute('href')).toBe(
      '/cards?q=Lightning+Bolt',
    )
    const featured = document.querySelector('.featured-panel') as HTMLElement
    await waitFor(() => expect(ownedText(featured)).toBe('Owned: 1'))
    expect(within(featured).getByRole('button', { name: 'Add One LEA #161' })).toBeTruthy()
    expect(ownedRequests).toEqual([[boltOracleId]])

    await fireEvent.click(prints.querySelector(`a.print-row[href^="/catalog/mtg/prints/${m10PrintId}"]`) as HTMLElement)
    await waitFor(() => expect(router.currentRoute.value.name).toBe('catalog-print'))
    expect(router.currentRoute.value.params['id']).toBe(m10PrintId)
  })

  it('shows a signed-out visitor no count and sends no request', async () => {
    server.use(http.get('/app-api/account/session', () => HttpResponse.json({ authenticated: false, providers: [] })))
    const { router, queryClient } = await renderApp('/catalog/mtg/cards?q=bolt')
    await waitFor(() => expect(router.currentRoute.value.name).toBe('log-in'))

    for (const [load, props] of [
      [extensionLoaders.catalogResultExtras[0], { oracleCardId: boltOracleId, name: 'Lightning Bolt', displayPrintId: m10PrintId }],
      [extensionLoaders.catalogPrintExtras[0], { printId: m10PrintId, oracleCardId: boltOracleId, name: 'Lightning Bolt' }],
    ] as const) {
      const loaded = await (load as () => Promise<Component | { default: Component }>)()
      const component = 'default' in loaded ? loaded.default : loaded
      const { container } = render(component, { props, global: { plugins: [router, [VueQueryPlugin, { queryClient }]] } })
      await pause(50)
      expect(container.textContent?.trim()).toBe('')
    }
    expect(ownedRequests).toEqual([])
  })
})

describe('Add One from catalog detail', () => {
  /** Presses Add One on the print row for `printId`, once its count shows. */
  async function addOne(prints: HTMLElement, printId: string, label: string): Promise<void> {
    const button = await within(printItem(prints, printId)).findByRole('button', { name: `Add One ${label}` })
    await fireEvent.click(button)
  }

  async function pressUndo(): Promise<void> {
    await fireEvent.click(await within(noticesRegion()).findByRole('button', { name: 'Undo' }))
  }

  it('adds one copy, says how many the owner now has with Undo, and Undo removes exactly that copy', async () => {
    setProductEventsEnabled(true)
    await renderApp(`/catalog/mtg/cards/${boltOracleId}?acquisition_context=single_card`)
    const prints = await printsRegion()
    await addOne(prints, m10PrintId, 'M10 #146')

    await waitFor(() => expect(noticeTexts()).toEqual(['success: Added 1 Lightning Bolt (M10 #146). You now own 5. [Undo]']))
    expect(notices.value[0]?.key).toBe('collection-add-one')
    expect(creates).toEqual([
      { card: { catalog_print_id: m10PrintId, quantity: 1, finish: 'nonfoil', condition: 'near_mint', notes: null } },
    ])
    await waitFor(() => expect(ownedText(printItem(prints, m10PrintId))).toBe('Owned: 5'))

    await pressUndo()
    await waitFor(() => expect(noticeTexts()).toEqual(['success: Removed the copy of Lightning Bolt (M10 #146).']))
    expect(undos).toEqual([{ copy_ids: ['71000000-0000-4000-8000-000000000101'] }])
    await waitFor(() => expect(ownedText(printItem(prints, m10PrintId))).toBe('Owned: 4'))

    // Analytics: "Submit an Add One and its Undo".
    await waitFor(() => expect(events.map((event) => event['eventName'])).toEqual(['collection_card_created', 'collection_add_undone']))
    expect(events[0]).toMatchObject({
      surface: 'catalog_show',
      acquisitionContext: 'single_card',
      metadata: { catalogPrintId: m10PrintId, quantity: 5, saveMode: 'add_one' },
    })
    expect(events[1]).toMatchObject({ surface: 'catalog_show', acquisitionContext: 'single_card' })
    expect(events[1]).not.toHaveProperty('metadata')
  })

  it.each([
    ['changed', 'failure: The copy of Lightning Bolt (M10 #146) was changed after it was added, so it was kept.'],
    ['missing', 'success: The copy of Lightning Bolt (M10 #146) is no longer in your collection.'],
    ['error', 'failure: The copy of Lightning Bolt (M10 #146) could not be removed. Remove it from the collection page.'],
  ] as const)('reports an Undo that answers %s in place of the notice, without Undo', async (result, text) => {
    setProductEventsEnabled(true)
    undoResult = result
    await renderApp(`/catalog/mtg/cards/${boltOracleId}`)
    await addOne(await printsRegion(), m10PrintId, 'M10 #146')
    await waitFor(() => expect(notices.value).toHaveLength(1))

    await pressUndo()
    await waitFor(() => expect(noticeTexts()).toEqual([text]))
    await pause(50)
    expect(events.map((event) => event['eventName'])).toEqual(['collection_card_created'])
  })

  it('separates thousands in how many the owner now has', async () => {
    held = { [m10PrintId]: 1_233 }
    await renderApp(`/catalog/mtg/cards/${boltOracleId}`)
    await addOne(await printsRegion(), m10PrintId, 'M10 #146')
    await waitFor(() =>
      expect(noticeTexts()).toEqual(['success: Added 1 Lightning Bolt (M10 #146). You now own 1,234. [Undo]']),
    )
  })

  it('offers Undo for the last Add One only', async () => {
    await renderApp(`/catalog/mtg/cards/${boltOracleId}`)
    const prints = await printsRegion()
    await addOne(prints, m10PrintId, 'M10 #146')
    await waitFor(() => expect(notices.value).toHaveLength(1))
    await addOne(prints, boltPrintId, 'LEA #161')

    await waitFor(() => expect(noticeTexts()).toEqual(['success: Added 1 Lightning Bolt (LEA #161). You now own 2. [Undo]']))
    await pressUndo()
    await waitFor(() => expect(noticeTexts()).toEqual(['success: Removed the copy of Lightning Bolt (LEA #161).']))
    expect(undos).toEqual([{ copy_ids: ['71000000-0000-4000-8000-000000000102'] }])
  })

  it('keeps a newer Add One’s notice when an earlier Undo answers after it', async () => {
    let release = () => {}
    holdUndo = new Promise<void>((resolve) => {
      release = resolve
    })
    await renderApp(`/catalog/mtg/cards/${boltOracleId}`)
    const prints = await printsRegion()
    await addOne(prints, m10PrintId, 'M10 #146')
    await waitFor(() => expect(notices.value).toHaveLength(1))
    await pressUndo()
    await waitFor(() => expect(undos).toHaveLength(1))

    await addOne(prints, boltPrintId, 'LEA #161')
    await waitFor(() => expect(noticeTexts()).toEqual(['success: Added 1 Lightning Bolt (LEA #161). You now own 2. [Undo]']))
    release()

    await waitFor(() =>
      expect(noticeTexts()).toEqual([
        'success: Added 1 Lightning Bolt (LEA #161). You now own 2. [Undo]',
        'success: Removed the copy of Lightning Bolt (M10 #146).',
      ]),
    )
    expect(notices.value[0]?.key).toBe('collection-add-one')
    expect(notices.value[1]?.key).toBeUndefined()
  })

  it.each([
    [
      'a conflict',
      () => problemResponse(409, 'urn:grimoire:problem:collection-conflict'),
      'Lightning Bolt (M10 #146) was not added because the collection changed at the same time. Try again.',
    ],
    ['an unavailable collection', collectionUnavailable, 'Lightning Bolt (M10 #146) was not added because the collection is unavailable.'],
    [
      'any other problem',
      () => problemResponse(400, 'urn:grimoire:problem:validation', { errors: { finish: ['is invalid'] } }),
      'Lightning Bolt (M10 #146) was not added. Try again, or use Add this print for the full form.',
    ],
  ])('names the print in a failure notice after %s', async (_, answer, text) => {
    createAnswer = answer
    await renderApp(`/catalog/mtg/cards/${boltOracleId}`)
    await addOne(await printsRegion(), m10PrintId, 'M10 #146')

    await waitFor(() => expect(noticeTexts()).toEqual([`failure: ${text}`]))
  })

  it('marks Add One busy while it saves, keeps its label, and ignores another press', async () => {
    let release = () => {}
    const saving = new Promise<void>((resolve) => {
      release = resolve
    })
    createAnswer = async () => {
      await saving
      return HttpResponse.json(createResponse(collectionCard({ catalog_print_id: m10PrintId, copy_count: 5 }), ['71000000-0000-4000-8000-0000000001aa'], 5), {
        status: 201,
      })
    }
    await renderApp(`/catalog/mtg/cards/${boltOracleId}`)
    const prints = await printsRegion()
    const button = await within(printItem(prints, m10PrintId)).findByRole('button', { name: 'Add One M10 #146' })
    expect(button.classList.contains('button-secondary')).toBe(true)

    await fireEvent.click(button)
    await waitFor(() => expect(button.getAttribute('aria-disabled')).toBe('true'))
    expect(button.textContent?.trim()).toBe('Add One')
    await fireEvent.click(button)
    await pause(50)
    expect(creates).toHaveLength(1)

    release()
    await waitFor(() => expect(button.hasAttribute('aria-disabled')).toBe(false))
    expect(noticeTexts()).toEqual(['success: Added 1 Lightning Bolt (M10 #146). You now own 5. [Undo]'])
  })
})
