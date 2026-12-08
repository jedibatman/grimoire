import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import type { CollectionCardSummary, CollectionListMeta } from '@/api'
// The switch is for tests only, so `src/api/index.ts` does not export it.
import { setProductEventsEnabled } from '@/api/productEvents'

import AppShell from './AppShell.vue'
import { collectionCard, listMeta, listResponse, manualCard, wastesCard } from './collectionFixtures'
import { createAppRouter } from './router'
import { loadRouteViews, loadShellSlots } from './routeViews'
import { componentStyles } from './styleSources'

const cardsUrl = '/app-api/collection/cards'
const eventsUrl = '/app-api/analytics/events'
const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'

/** Each list request's query string, in order. */
let listRequests: string[] = []
let events: Record<string, unknown>[] = []
let groups: CollectionCardSummary[] = []
/** The whole collection's group count, which the stats report whatever the search. */
let total = 0
/** While set, an unsearched list request waits for it before answering. */
let holdUnsearched: Promise<void> | null = null

/** Matches like the server: the name, the set code, or the notes holds the search, case ignored. */
function matches(group: CollectionCardSummary, q: string): boolean {
  const needle = q.toLowerCase()
  return [group.name, group.set_code, group.notes].some((field) => field?.toLowerCase().includes(needle) ?? false)
}

function stats(): CollectionListMeta['stats'] {
  return { ...listMeta().stats, unique_cards: total }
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
)
const histories: RouterHistory[] = []

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['collection', 'home'])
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
  listRequests = []
  events = []
  holdUnsearched = null
})
afterEach(() => {
  vi.useRealTimers()
  cleanup()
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
    total = 412
    await renderApp('/cards')
    await screen.findByRole('heading', { level: 2, name: 'Grouped Collection' })
    expect(collectionStatus()).toBe('Showing 5 groups, by name.')
    const historyLength = window.history.length

    const field = searchField()
    expect(field.type).toBe('search')
    expect(field.maxLength).toBe(200)
    const hint = document.getElementById(field.getAttribute('aria-describedby') ?? '')
    expect(hint?.textContent?.trim()).toBe('Matches card names, set codes, and notes.')

    await fireEvent.update(field, 'bolt')
    await waitFor(() => expect(currentUrl()).toBe('/cards?q=bolt'))
    await waitFor(() => expect(collectionStatus()).toBe('3 of 412 groups match “bolt”, by name.'))
    expect(window.history.length).toBe(historyLength)
    expect(rowNames()).toEqual(['Lightning Bolt', 'Bolt Bend', 'Chain Lightning'])
    expect(marks()).toEqual(['Bolt', 'Bolt', 'bolt'])
    expect(listRequests).toEqual(['', 'q=bolt'])

    const tiles = screen.getByRole('region', { name: 'Collection summary' })
    expect(within(tiles).getByText('412')).toBeTruthy()
  })

  it('marks matches in the set code and the notes, and says when one of one group matches', async () => {
    groups = [wastesCard()]
    total = 1
    await renderApp('/cards?q=fin')
    await waitFor(() => expect(collectionStatus()).toBe('1 of 1 group matches “fin”, by name.'))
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
    await waitFor(() => expect(collectionStatus()).toBe('1 of 1 group matches “bolt”, by name.'))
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
    await screen.findByRole('heading', { level: 2, name: 'Grouped Collection' })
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
    await screen.findByRole('heading', { level: 2, name: 'Grouped Collection' })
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
    await screen.findByRole('heading', { level: 2, name: 'Grouped Collection' })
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
    await waitFor(() => expect(collectionStatus()).toBe('Showing 5 groups, highest value first.'))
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
    expect(screen.queryByRole('heading', { level: 2, name: 'Grouped Collection' })).toBeNull()
  })

  it('counts code points, not UTF-16 units, so 200 characters outside the basic plane are sent', async () => {
    const astral = '\u{1F0A1}'.repeat(200)
    await renderApp(`/cards?q=${encodeURIComponent(astral)}`)
    await waitFor(() => expect(listRequests).toHaveLength(1))
    expect(new URLSearchParams(listRequests[0]).get('q')).toBe(astral)
    await waitFor(() => expect(collectionStatus()).toBe(`No groups match “${astral}”.`))
  })

  it('shows No Matching Cards for a collection with groups but no match, and Clear Search restores every group and focuses the field', async () => {
    await renderApp('/cards?q=zzz&sort=value_desc')
    const panel = await screen.findByRole('heading', { level: 2, name: 'No Matching Cards' })
    expect(collectionStatus()).toBe('No groups match “zzz”.')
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
    await waitFor(() => expect(collectionStatus()).toBe('3 of 5 groups match “bolt”, highest value first.'))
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
    await screen.findByRole('heading', { level: 2, name: 'Grouped Collection' })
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
