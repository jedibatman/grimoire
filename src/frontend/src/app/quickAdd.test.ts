import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import type { CatalogOracleCardSummary, CatalogPrint } from '@/api'
// The switch is for tests only, so `src/api/index.ts` does not export it.
import { setProductEventsEnabled } from '@/api/productEvents'
import { clearNotices, notices } from '@/shared/notices'

import AppShell from './AppShell.vue'
import { card, filterOptions, grouped, individualPrint, print, searchPage, summary } from './catalogFixtures'
import { boltOracleId, boltPrintId, collectionCard, createResponse, listResponse } from './collectionFixtures'
import { createAppRouter } from './router'
import { loadRouteViews, loadShellSlots } from './routeViews'
import { cardSupport } from './rulesSupportFixtures'

const cardsUrl = '/app-api/collection/cards'
const eventsUrl = '/app-api/analytics/events'
const undoUrl = '/app-api/collection/undo-add'
const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'

// Lightning Bolt: Magic 2010 #146 (shown) with a variant, and the Alpha print; Counterspell: one print.
const m10PrintId = '0c5a3f9e-8a4d-4b1c-9f63-000000000146'
const m10VariantId = '0c5a3f9e-8a4d-4b1c-9f63-000000001460'
const counterOracleId = '5e2a6b1c-0d3f-4e5a-9b8c-7d6e5f4a3b2c'
const counterPrintId = '5e2a6b1c-0d3f-4e5a-9b8c-000000000001'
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
  available_finishes: ['foil'],
})
const counterPrint = print({
  id: counterPrintId,
  oracle_card_id: counterOracleId,
  name: 'Counterspell',
  face_names: ['Counterspell'],
  set_code: 'mh2',
  set_name: 'Modern Horizons 2',
  collector_number: '267',
  available_finishes: ['nonfoil', 'foil'],
})
const boltPrints = grouped([{ base: m10Print, variations: [m10Variant] }, { base: leaPrint }], [], boltPrintId)
const printRecords = Object.fromEntries([leaPrint, m10Print, m10Variant].map((record) => [record.id, individualPrint(record)]))

function result(display: CatalogPrint, printCount: number): CatalogOracleCardSummary {
  return summary({
    id: display.oracle_card_id,
    name: display.name,
    print_count: printCount,
    display_print_id: display.id,
    display_print: display,
  })
}

/** What the catalog search answers for each search text, set by set. */
function searchResults(q: string, sets: readonly string[]): CatalogOracleCardSummary[] {
  if (sets.includes('MH2')) {
    return q.startsWith('counter') ? [result(counterPrint, 1)] : []
  }
  if (q.startsWith('counter')) {
    return [result(counterPrint, 1)]
  }
  if (q.startsWith('bolt') || q.startsWith('light')) {
    const tenMore = Array.from({ length: 10 }, (_, index) => {
      const suffix = String(index + 10).padStart(12, '0')
      return result(
        print({ id: `b0000000-0000-4000-8000-${suffix}`, oracle_card_id: `a0000000-0000-4000-8000-${suffix}`, name: `Bolt ${index + 10}` }),
        1,
      )
    })
    return [result(m10Print, 3), ...tenMore]
  }
  return []
}

/** The owner's copies of each Oracle card's prints. */
let held: Record<string, Record<string, number>> = {}
/** When set, the owned-counts read waits for it before answering. */
let holdOwned: Promise<void> | null = null
/** Each search's text and sets, in order. */
let searches: { q: string; sets: string[] }[] = []
/** When set for a text, that search waits for it before answering. */
let holdSearch: Record<string, Promise<void>> = {}
let creates: { card: Record<string, unknown> }[] = []
/** When set, answers a create in place of the collection. */
let createAnswer: (() => Response | Promise<Response>) | null = null
/** When set, the next create waits for it before answering. */
let holdCreate: Promise<void> | null = null
/** How many more searches for a text answer a failure before the catalog answers. */
let failSearches: Record<string, number> = {}
let undos: unknown[] = []
/** What the next undo does with the copies it names. */
let undoResult: 'removed' | 'changed' | 'missing' | 'error' = 'removed'
/** When set, the next undo waits for it before answering. */
let holdUndo: Promise<void> | null = null
let events: Record<string, unknown>[] = []

function problemResponse(status: number, type: string, extra: Record<string, unknown> = {}) {
  return HttpResponse.json(
    { type, title: 'Problem', status, ...extra },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

function oracleOf(printId: string): string {
  return printId === counterPrintId ? counterOracleId : boltOracleId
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
  http.get(cardsUrl, () => HttpResponse.json(listResponse([collectionCard()]))),
  http.post(eventsUrl, async ({ request }) => {
    events.push((await request.json()) as Record<string, unknown>)
    return new HttpResponse(null, { status: 204 })
  }),
  http.get('/app-api/collection/owned-counts', async ({ request }) => {
    if (holdOwned) {
      await holdOwned
    }
    const ids = (new URL(request.url).searchParams.get('oracle_card_ids') ?? '').split(',')
    return HttpResponse.json({
      data: [...new Set(ids.map((id) => id.toLowerCase()))].map((id) => {
        const prints = Object.entries(held[id] ?? {})
          .filter(([, copies]) => copies > 0)
          .sort(([left], [right]) => (left < right ? -1 : 1))
          .map(([catalogPrintId, copies]) => ({ catalog_print_id: catalogPrintId, copies }))
        return { oracle_card_id: id, copies: prints.reduce((sum, entry) => sum + entry.copies, 0), prints }
      }),
    })
  }),
  http.post(cardsUrl, async ({ request }) => {
    const body = (await request.json()) as { card: Record<string, unknown> }
    creates.push(body)
    const hold = holdCreate
    holdCreate = null
    if (hold) {
      await hold
    }
    if (createAnswer) {
      return createAnswer()
    }
    const printId = String(body.card['catalog_print_id'])
    const oracle = (held[oracleOf(printId)] ??= {})
    oracle[printId] = (oracle[printId] ?? 0) + 1
    const copyId = `71000000-0000-4000-8000-0000000001${String(creates.length).padStart(2, '0')}`
    const group = collectionCard({ catalog_print_id: printId, copy_count: oracle[printId], quantity: oracle[printId] })
    return HttpResponse.json(createResponse(group, [copyId], oracle[printId]), { status: 201 })
  }),
  http.post(undoUrl, async ({ request }) => {
    const body = (await request.json()) as { copy_ids: string[] }
    undos.push(body)
    const hold = holdUndo
    holdUndo = null
    if (hold) {
      await hold
    }
    if (undoResult === 'error') {
      return problemResponse(409, 'urn:grimoire:problem:collection-conflict')
    }
    const count = body.copy_ids.length
    return HttpResponse.json({
      removed_copies: undoResult === 'removed' ? count : 0,
      changed_copies: undoResult === 'changed' ? count : 0,
      missing_copies: undoResult === 'missing' ? count : 0,
    })
  }),
  http.get('/app-api/catalog/mtg/cards', async ({ request }) => {
    const params = new URL(request.url).searchParams
    const q = params.get('q') ?? ''
    const sets = params.getAll('sets[]')
    searches.push({ q, sets })
    if ((failSearches[q] ?? 0) > 0) {
      failSearches[q] = (failSearches[q] ?? 0) - 1
      return problemResponse(503, 'urn:grimoire:problem:catalog-unavailable', { catalogState: 'absent' })
    }
    const hold = holdSearch[q]
    if (hold) {
      await hold
    }
    return HttpResponse.json(searchPage(searchResults(q, sets)))
  }),
  http.get('/app-api/catalog/mtg/cards/:id', () => HttpResponse.json({ data: card({ featured_print_id: boltPrintId, print_count: 3 }) })),
  http.get('/app-api/catalog/mtg/cards/:id/prints', () => HttpResponse.json({ data: boltPrints })),
  http.get('/app-api/catalog/mtg/prints/:id', ({ params }) => HttpResponse.json({ data: printRecords[String(params['id'])] })),
  http.get('/app-api/catalog/mtg/filter-options', () =>
    HttpResponse.json({
      data: filterOptions({
        sets: [
          ...filterOptions().sets,
          { code: 'mh2', name: 'Modern Horizons 2', icon_svg_uri: null, released_at: '2021-06-18' },
        ],
      }),
    }),
  ),
  http.get('/app-api/catalog/mtg/cards/:id/rules-support', () => HttpResponse.json({ data: cardSupport() })),
)
const histories: RouterHistory[] = []

// Every lazy module these tests render, loaded while Vitest collects this file (see loadRouteViews).
await loadRouteViews(['collection', 'collection-quick-add', 'catalog-card', 'log-in'])
await loadShellSlots()
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  // jsdom does not implement scrolling; the router's scrollBehavior calls it on navigation.
  window.scrollTo = () => {}
})
beforeEach(() => {
  held = { [boltOracleId]: { [m10PrintId]: 4, [boltPrintId]: 1 } }
  holdOwned = null
  searches = []
  holdSearch = {}
  creates = []
  createAnswer = null
  holdCreate = null
  failSearches = {}
  undos = []
  undoResult = 'removed'
  holdUndo = null
  events = []
})
afterEach(() => {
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

async function field(): Promise<HTMLInputElement> {
  return (await screen.findByRole('combobox', { name: 'Card Name' })) as HTMLInputElement
}

function listbox(): HTMLElement | null {
  return document.getElementById('quick-add-options')
}

function text(element: Element): string {
  return (element.textContent ?? '').replace(/\s+/gu, ' ').trim()
}

/** Each option's text, in order. */
function optionTexts(): string[] {
  return [...(listbox()?.querySelectorAll('[role="option"]') ?? [])].map(text)
}

/** The text of the active option, through the field's `aria-activedescendant`. */
function activeOption(input: HTMLInputElement): string | null {
  const id = input.getAttribute('aria-activedescendant')
  const option = id === null ? null : document.getElementById(id)
  return option === null ? null : text(option)
}

/** Types `value` and waits until the first option for it is active. */
async function typeAndWait(input: HTMLInputElement, value: string, first: string): Promise<void> {
  await fireEvent.update(input, value)
  await waitFor(() => expect(activeOption(input)).toBe(first))
}

async function press(input: HTMLElement, key: string, init: KeyboardEventInit = {}): Promise<void> {
  await fireEvent.keyDown(input, { key, ...init })
}

function logRows(): string[] {
  const log = screen.getByRole('region', { name: 'Added This Visit' })
  return [...log.querySelectorAll('li')].map(text)
}

function logSummary(): string {
  const log = screen.getByRole('region', { name: 'Added This Visit' })
  return text(log.querySelector('.log-summary') as Element)
}

function statusLine(): string {
  return text(document.querySelector('.quick-add-status') as Element)
}

function announcement(): string {
  return screen.getByTestId('app-announcer').textContent?.trim() ?? ''
}

async function pause(ms: number): Promise<void> {
  await new Promise((resolve) => setTimeout(resolve, ms))
}

const boltOption = 'Lightning Bolt · M10 #146 (3 prints) Owned: 5'
const counterOption = 'Counterspell · MH2 #267 Not Owned'

describe('Quick Add tile', () => {
  it('links the collection list to Quick Add as a plain link, like Import, and sends no add-context event', async () => {
    setProductEventsEnabled(true)
    await renderApp('/cards')
    const tiles = await screen.findByRole('region', { name: 'Add cards' })
    const tile = within(tiles).getByRole('link', { name: /^Quick Add/u })
    expect(tile.getAttribute('href')).toBe('/cards/quick-add')
    expect(text(tile.querySelector('.add-title') as Element)).toBe('Quick Add')
    expect(text(tile.querySelector('.add-lead') as Element)).toBe('Type a name, press Enter.')
    expect(text(tile.querySelector('.add-body') as Element)).toBe(
      'Add one copy at a time from the keyboard, with finish, condition, and set kept for the next card.',
    )
    await waitFor(() => expect(events.map((event) => event['eventName'])).toEqual(['value_surface_engaged']))

    await fireEvent.click(tile)
    await screen.findByRole('heading', { level: 1, name: 'Quick Add' })
    await pause(50)
    expect(currentUrl()).toBe('/cards/quick-add')
    expect(events.map((event) => event['eventName'])).toEqual(['value_surface_engaged'])
  })
})

describe('Quick Add page', () => {
  it('opens with its settings, an empty log, and one filled action, and submits no product event', async () => {
    setProductEventsEnabled(true)
    await renderApp('/cards/quick-add')
    await screen.findByRole('heading', { level: 1, name: 'Quick Add' })
    expect(document.title).toMatch(/^Quick Add/u)
    expect(screen.getByRole('link', { name: 'Collection', current: true })).toBeTruthy()

    const settings = screen.getByRole('group', { name: 'Settings' })
    const finish = within(settings).getByRole('group', { name: 'Finish' })
    expect((within(finish).getByRole('radio', { name: 'Print Default' }) as HTMLInputElement).checked).toBe(true)
    expect((within(finish).getByRole('radio', { name: 'Foil' }) as HTMLInputElement).checked).toBe(false)
    const condition = within(settings).getByRole('combobox', { name: 'Condition' }) as HTMLSelectElement
    expect([...condition.options].map((option) => option.text)).toEqual([
      'Mint',
      'Near Mint',
      'Light Played',
      'Moderately Played',
      'Heavily Played',
      'Damaged',
    ])
    expect(condition.value).toBe('near_mint')
    const set = within(settings).getByRole('combobox', { name: 'Set' }) as HTMLSelectElement
    await waitFor(() =>
      expect([...set.options].map((option) => option.text)).toEqual([
        'Any Set',
        'LEA · Limited Edition Alpha',
        'M10 · Magic 2010',
        'MH2 · Modern Horizons 2',
      ]),
    )
    expect(set.value).toBe('')

    const input = await field()
    expect(input.getAttribute('aria-expanded')).toBe('false')
    expect(input.getAttribute('aria-controls')).toBe('quick-add-options')
    expect(input.getAttribute('aria-autocomplete')).toBe('list')
    expect(input.hasAttribute('aria-activedescendant')).toBe(false)
    const hint = document.getElementById(String(input.getAttribute('aria-describedby')).split(' ')[0] ?? '')
    expect(text(hint as Element)).toBe('↑↓ choose · Enter add one copy · → pick another print · Shift+Enter open the add dialog')

    expect(logSummary()).toBe('0 copies added')
    expect(text(screen.getByRole('region', { name: 'Added This Visit' }))).toContain('Nothing added yet.')

    const page = screen.getByRole('region', { name: 'Quick Add' })
    const filled = [...page.querySelectorAll('.button')].filter((button) => !button.classList.contains('button-secondary'))
    expect(filled.map(text)).toEqual(['Add One'])
    expect(within(page).getByRole('button', { name: 'Add One' })).toBe(filled[0])

    await pause(50)
    expect(events).toEqual([])
    expect(searches).toEqual([])
  })

  it('sends no search for one character, and searches from two, 250 ms after the last keystroke', async () => {
    await renderApp('/cards/quick-add')
    const input = await field()
    await fireEvent.update(input, 'b')
    await pause(400)
    expect(searches).toEqual([])
    expect(input.getAttribute('aria-expanded')).toBe('false')

    await fireEvent.update(input, 'bo')
    await pause(100)
    await fireEvent.update(input, 'bol')
    await pause(150)
    expect(searches).toEqual([])
    await waitFor(() => expect(searches).toEqual([{ q: 'bol', sets: [] }]))
  })

  it('lists up to 8 cards with their print, print count, and owned count, the first active', async () => {
    await renderApp('/cards/quick-add')
    const input = await field()
    await typeAndWait(input, 'bolt', boltOption)

    expect(input.getAttribute('aria-expanded')).toBe('true')
    expect(listbox()?.getAttribute('role')).toBe('listbox')
    expect(listbox()?.getAttribute('aria-label') ?? listbox()?.getAttribute('aria-labelledby')).toBeTruthy()
    const options = optionTexts()
    expect(options).toHaveLength(8)
    expect(options[0]).toBe(boltOption)
    expect(options[1]).toBe('Bolt 10 · LEA #161 Not Owned')
    const first = listbox()?.querySelector('[role="option"]') as HTMLElement
    expect(input.getAttribute('aria-activedescendant')).toBe(first.id)
    expect(first.getAttribute('aria-selected')).toBe('true')
    // An owned count in an option is plain text, never a link.
    expect(listbox()?.querySelector('a')).toBeNull()

    await press(input, 'ArrowDown')
    expect(activeOption(input)).toBe('Bolt 10 · LEA #161 Not Owned')
    expect(first.getAttribute('aria-selected')).toBe('false')
    await press(input, 'ArrowUp')
    expect(activeOption(input)).toBe(boltOption)
    await press(input, 'ArrowUp')
    expect(activeOption(input)).toBe('Bolt 16 · LEA #161 Not Owned')
  })

  it('shows no owned count in an option while the counts load', async () => {
    let release = () => {}
    holdOwned = new Promise<void>((resolve) => {
      release = resolve
    })
    await renderApp('/cards/quick-add')
    const input = await field()
    await typeAndWait(input, 'counter', 'Counterspell · MH2 #267')
    release()
    await waitFor(() => expect(activeOption(input)).toBe(counterOption))
  })

  it('says when no card matches, and Enter then adds nothing', async () => {
    await renderApp('/cards/quick-add')
    const input = await field()
    await fireEvent.update(input, 'zzz')
    await waitFor(() => expect(screen.getByText('No cards match “zzz”.')).toBeTruthy())
    expect(input.getAttribute('aria-expanded')).toBe('false')
    expect(input.hasAttribute('aria-activedescendant')).toBe(false)

    await press(input, 'Enter')
    await pause(50)
    expect(creates).toEqual([])
    expect(logRows()).toEqual([])
  })

  it('adds cards in a keyboard loop, keeping focus and the selected text in the field, newest first in the log', async () => {
    await renderApp('/cards/quick-add')
    const input = await field()
    input.focus()

    await typeAndWait(input, 'counter', counterOption)
    await press(input, 'Enter')
    await waitFor(() => expect(logRows()).toEqual(['Counterspell · MH2 #267 · Nonfoil · Near Mint Now 1 owned Undo']))
    expect(document.activeElement).toBe(input)
    expect(input.value).toBe('counter')
    expect([input.selectionStart, input.selectionEnd]).toEqual([0, 7])
    await waitFor(() => expect(announcement()).toBe('Added Counterspell (MH2 #267). Now 1 owned.'))

    await typeAndWait(input, 'bolt', boltOption)
    await press(input, 'Enter')
    await waitFor(() =>
      expect(logRows()).toEqual([
        'Lightning Bolt · M10 #146 · Nonfoil · Near Mint Now 5 owned Undo',
        'Counterspell · MH2 #267 · Nonfoil · Near Mint Now 1 owned Undo',
      ]),
    )
    expect(document.activeElement).toBe(input)
    expect(logSummary()).toBe('2 copies added')
    expect(creates).toEqual([
      { card: { catalog_print_id: counterPrintId, quantity: 1, finish: 'nonfoil', condition: 'near_mint', notes: null } },
      { card: { catalog_print_id: m10PrintId, quantity: 1, finish: 'nonfoil', condition: 'near_mint', notes: null } },
    ])
    await waitFor(() => expect(announcement()).toBe('Added Lightning Bolt (M10 #146). Now 5 owned.'))
    // A successful add raises no notice.
    expect(notices.value).toEqual([])
    // The option's owned count follows the add.
    await waitFor(() => expect(activeOption(input)).toBe('Lightning Bolt · M10 #146 (3 prints) Owned: 6'))
  })

  it('adds the active option from the Add One button too', async () => {
    await renderApp('/cards/quick-add')
    const input = await field()
    await typeAndWait(input, 'counter', counterOption)
    await fireEvent.click(screen.getByRole('button', { name: 'Add One' }))
    await waitFor(() => expect(logRows()).toEqual(['Counterspell · MH2 #267 · Nonfoil · Near Mint Now 1 owned Undo']))
    expect(logSummary()).toBe('1 copy added')
    expect(document.activeElement).toBe(input)
  })

  it('waits for the current text’s results on Enter and adds their first option, never one from earlier text', async () => {
    await renderApp('/cards/quick-add')
    const input = await field()
    await typeAndWait(input, 'counter', counterOption)

    let release = () => {}
    holdSearch['bolt'] = new Promise<void>((resolve) => {
      release = resolve
    })
    await fireEvent.update(input, 'bolt')
    // The earlier text's options are no longer active.
    expect(input.hasAttribute('aria-activedescendant')).toBe(false)
    await press(input, 'Enter')
    await waitFor(() => expect(searches.map((search) => search.q)).toEqual(['counter', 'bolt']))
    await pause(50)
    expect(creates).toEqual([])

    release()
    await waitFor(() => expect(creates).toHaveLength(1))
    expect(creates[0]?.card['catalog_print_id']).toBe(m10PrintId)
    await pause(50)
    expect(creates).toHaveLength(1)
  })

  it('keeps the settings in the address, restores them on reload, and limits the search to the set', async () => {
    await renderApp('/cards/quick-add')
    const settings = screen.getByRole('group', { name: 'Settings' })
    await fireEvent.click(within(settings).getByRole('radio', { name: 'Foil' }))
    await waitFor(() => expect(currentUrl()).toBe('/cards/quick-add?finish=foil'))
    await fireEvent.update(within(settings).getByRole('combobox', { name: 'Condition' }), 'light_played')
    await waitFor(() => expect(currentUrl()).toBe('/cards/quick-add?finish=foil&condition=light_played'))
    const set = within(settings).getByRole('combobox', { name: 'Set' }) as HTMLSelectElement
    await waitFor(() => expect(set.options).toHaveLength(4))
    await fireEvent.update(set, 'MH2')
    await waitFor(() => expect(currentUrl()).toBe('/cards/quick-add?finish=foil&condition=light_played&set=MH2'))
    cleanup()

    await renderApp('/cards/quick-add?finish=foil&condition=light_played&set=MH2')
    const reloaded = screen.getByRole('group', { name: 'Settings' })
    expect((within(reloaded).getByRole('radio', { name: 'Foil' }) as HTMLInputElement).checked).toBe(true)
    expect((within(reloaded).getByRole('combobox', { name: 'Condition' }) as HTMLSelectElement).value).toBe('light_played')
    await waitFor(() => expect((within(reloaded).getByRole('combobox', { name: 'Set' }) as HTMLSelectElement).value).toBe('MH2'))

    const input = await field()
    await typeAndWait(input, 'counter', counterOption)
    expect(searches.at(-1)).toEqual({ q: 'counter', sets: ['MH2'] })
    await press(input, 'Enter')
    await waitFor(() => expect(logRows()).toEqual(['Counterspell · MH2 #267 · Foil · Light Played Now 1 owned Undo']))
    expect(creates).toEqual([
      { card: { catalog_print_id: counterPrintId, quantity: 1, finish: 'foil', condition: 'light_played', notes: null } },
    ])
    expect(currentUrl()).toBe('/cards/quick-add?finish=foil&condition=light_played&set=MH2')
  })

  it('drops an unknown set by replace once the set options load, and keeps the address canonical', async () => {
    const { router } = await renderApp('/cards/quick-add?finish=nonfoil&condition=near_mint&set=%20m10%20&extra=1')
    await waitFor(() => expect(currentUrl()).toBe('/cards/quick-add?set=M10'))
    const depth = window.history.length
    await router.push('/cards/quick-add?set=zzz9')
    await waitFor(() => expect(currentUrl()).toBe('/cards/quick-add'))
    expect(window.history.length).toBe(depth + 1)
    expect((screen.getByRole('combobox', { name: 'Set' }) as HTMLSelectElement).value).toBe('')
  })

  it('refuses Foil for a print with no foil finish, before any request', async () => {
    await renderApp('/cards/quick-add?finish=foil')
    const input = await field()
    input.focus()
    await typeAndWait(input, 'bolt', boltOption)
    await press(input, 'Enter')
    await waitFor(() =>
      expect(statusLine()).toBe('M10 #146 has no foil finish. Choose another print, or set Finish to Print Default.'),
    )
    expect(creates).toEqual([])
    expect(logRows()).toEqual([])
    expect(document.activeElement).toBe(input)
  })

  it.each([
    [
      'a conflict',
      () => problemResponse(409, 'urn:grimoire:problem:collection-conflict'),
      'Lightning Bolt (M10 #146) was not added because the collection changed at the same time. Try again.',
    ],
    [
      'an unavailable collection',
      () => problemResponse(503, 'urn:grimoire:problem:collection-unavailable', { collectionState: 'absent' }),
      'Lightning Bolt (M10 #146) was not added because the collection is unavailable.',
    ],
    [
      'any other problem',
      () => problemResponse(400, 'urn:grimoire:problem:validation', { errors: { finish: ['is invalid'] } }),
      'Lightning Bolt (M10 #146) was not added. Try again, or use Full Form.',
    ],
  ])('shows the failure after %s in the status line, with no notice and no log row', async (_, answer, message) => {
    createAnswer = answer
    await renderApp('/cards/quick-add')
    const input = await field()
    await typeAndWait(input, 'bolt', boltOption)
    await press(input, 'Enter')
    await waitFor(() => expect(statusLine()).toBe(message))
    expect(document.querySelector('.quick-add-status')?.getAttribute('role')).toBe('status')
    expect(notices.value).toEqual([])
    expect(logRows()).toEqual([])
  })

  it('lists another print with Right Arrow or Other Prints, adds it with Enter, and Escape returns to the cards', async () => {
    await renderApp('/cards/quick-add')
    const input = await field()
    await typeAndWait(input, 'bolt', boltOption)

    await press(input, 'ArrowRight')
    await waitFor(() =>
      expect(optionTexts()).toEqual(['Lightning Bolt · M10 #146', 'Lightning Bolt · M10 #146★', 'Lightning Bolt · LEA #161']),
    )
    expect(activeOption(input)).toBe('Lightning Bolt · M10 #146')
    await press(input, 'Escape')
    expect(optionTexts()[0]).toBe(boltOption)
    expect(activeOption(input)).toBe(boltOption)

    await fireEvent.click(screen.getByRole('button', { name: 'Other Prints' }))
    await waitFor(() => expect(optionTexts()).toHaveLength(3))
    expect(document.activeElement).toBe(input)
    await press(input, 'ArrowDown')
    await press(input, 'ArrowDown')
    expect(activeOption(input)).toBe('Lightning Bolt · LEA #161')
    await press(input, 'Enter')
    await waitFor(() => expect(logRows()).toEqual(['Lightning Bolt · LEA #161 · Nonfoil · Near Mint Now 2 owned Undo']))
    expect(creates[0]?.card['catalog_print_id']).toBe(boltPrintId)
  })

  it('limits Other Prints to the Set setting', async () => {
    await renderApp('/cards/quick-add?set=M10')
    const input = await field()
    await typeAndWait(input, 'bolt', boltOption)
    expect(searches.at(-1)).toEqual({ q: 'bolt', sets: ['M10'] })
    await press(input, 'ArrowRight')
    await waitFor(() => expect(optionTexts()).toEqual(['Lightning Bolt · M10 #146', 'Lightning Bolt · M10 #146★']))
  })

  it('opens the add dialog for the chosen print with Shift+Enter, and Full Form links to the same place', async () => {
    await renderApp('/cards/quick-add')
    const input = await field()
    await typeAndWait(input, 'bolt', boltOption)
    const target = `/catalog/mtg/cards/${boltOracleId}?add_print=true&catalog_print_id=${m10PrintId}&acquisition_context=single_card`
    expect(screen.getByRole('link', { name: 'Full Form' }).getAttribute('href')).toBe(target)

    await press(input, 'Enter', { shiftKey: true })
    await waitFor(() => expect(currentUrl()).toBe(target))
    const dialog = await screen.findByRole('dialog', { name: 'Lightning Bolt' })
    expect(await within(dialog).findByText('Magic 2010 • M10 • #146')).toBeTruthy()
    expect(creates).toEqual([])
  })

  it('sends the add and its Undo as quick_add events, with no acquisition context', async () => {
    setProductEventsEnabled(true)
    await renderApp('/cards/quick-add')
    const input = await field()
    await typeAndWait(input, 'bolt', boltOption)
    await press(input, 'Enter')
    await waitFor(() => expect(logRows()).toHaveLength(1))
    await fireEvent.click(screen.getByRole('button', { name: 'Undo Lightning Bolt M10 #146' }))
    await waitFor(() => expect(events.map((event) => event['eventName'])).toEqual(['collection_card_created', 'collection_add_undone']))
    expect(events[0]).toMatchObject({
      surface: 'quick_add',
      metadata: { catalogPrintId: m10PrintId, quantity: 5, saveMode: 'add_one' },
    })
    expect(events[0]).not.toHaveProperty('acquisitionContext')
    expect(events[1]).toMatchObject({ surface: 'quick_add' })
    expect(events[1]).not.toHaveProperty('acquisitionContext')
    expect(events[1]).not.toHaveProperty('metadata')
  })

  it.each([
    ['removed', 'Lightning Bolt · M10 #146 Removed', 'Removed the copy of Lightning Bolt (M10 #146).', '0 copies added'],
    [
      'changed',
      'Lightning Bolt · M10 #146 Kept: changed since it was added',
      'The copy of Lightning Bolt (M10 #146) was changed after it was added, so it was kept.',
      '1 copy added',
    ],
    [
      'missing',
      'Lightning Bolt · M10 #146 Already removed',
      'The copy of Lightning Bolt (M10 #146) is no longer in your collection.',
      '0 copies added',
    ],
  ] as const)('marks a log row after an Undo that answers %s, with no Undo and focus in Card Name', async (answer, row, said, total) => {
    undoResult = answer
    await renderApp('/cards/quick-add')
    const input = await field()
    await typeAndWait(input, 'bolt', boltOption)
    await press(input, 'Enter')
    await waitFor(() => expect(logRows()).toHaveLength(1))

    const undo = screen.getByRole('button', { name: 'Undo Lightning Bolt M10 #146' })
    undo.focus()
    await fireEvent.click(undo)
    await waitFor(() => expect(logRows()).toEqual([row]))
    expect(undos).toEqual([{ copy_ids: ['71000000-0000-4000-8000-000000000101'] }])
    expect(document.activeElement).toBe(input)
    await waitFor(() => expect(announcement()).toBe(said))
    expect(logSummary()).toBe(total)
    expect(notices.value).toEqual([])
  })

  it('keeps a log row and its Undo, with focus on it, after an Undo that fails', async () => {
    undoResult = 'error'
    await renderApp('/cards/quick-add')
    const input = await field()
    await typeAndWait(input, 'bolt', boltOption)
    await press(input, 'Enter')
    await waitFor(() => expect(logRows()).toHaveLength(1))

    const undo = screen.getByRole('button', { name: 'Undo Lightning Bolt M10 #146' })
    undo.focus()
    await fireEvent.click(undo)
    await waitFor(() =>
      expect(statusLine()).toBe('The copy of Lightning Bolt (M10 #146) could not be removed. Remove it from the collection page.'),
    )
    expect(document.querySelector('.quick-add-status')?.getAttribute('role')).toBe('status')
    expect(logRows()).toEqual(['Lightning Bolt · M10 #146 · Nonfoil · Near Mint Now 5 owned Undo'])
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Undo Lightning Bolt M10 #146' }))
    expect(undo.hasAttribute('aria-disabled')).toBe(false)
  })

  it('queues an Enter pressed while an earlier add saves, and adds both cards in order', async () => {
    let release = () => {}
    holdCreate = new Promise<void>((resolve) => {
      release = resolve
    })
    await renderApp('/cards/quick-add')
    const input = await field()
    input.focus()
    await typeAndWait(input, 'counter', counterOption)
    await press(input, 'Enter')
    await waitFor(() => expect(creates).toHaveLength(1))

    await typeAndWait(input, 'bolt', boltOption)
    await press(input, 'Enter')
    await pause(50)
    expect(creates).toHaveLength(1)

    release()
    await waitFor(() =>
      expect(logRows()).toEqual([
        'Lightning Bolt · M10 #146 · Nonfoil · Near Mint Now 5 owned Undo',
        'Counterspell · MH2 #267 · Nonfoil · Near Mint Now 1 owned Undo',
      ]),
    )
    expect(creates.map((create) => create.card['catalog_print_id'])).toEqual([counterPrintId, m10PrintId])
    expect(document.activeElement).toBe(input)
    expect([input.selectionStart, input.selectionEnd]).toEqual([0, 4])
  })

  it('adds a queued Enter with the finish and condition set when it was pressed', async () => {
    let release = () => {}
    holdCreate = new Promise<void>((resolve) => {
      release = resolve
    })
    await renderApp('/cards/quick-add')
    const input = await field()
    input.focus()
    await typeAndWait(input, 'counter', counterOption)
    await press(input, 'Enter')
    await waitFor(() => expect(creates).toHaveLength(1))
    await typeAndWait(input, 'bolt', boltOption)
    await press(input, 'Enter')

    const settings = screen.getByRole('group', { name: 'Settings' })
    await fireEvent.click(within(settings).getByRole('radio', { name: 'Foil' }))
    await waitFor(() => expect(currentUrl()).toBe('/cards/quick-add?finish=foil'))
    await fireEvent.update(within(settings).getByRole('combobox', { name: 'Condition' }), 'light_played')
    await waitFor(() => expect(currentUrl()).toBe('/cards/quick-add?finish=foil&condition=light_played'))
    release()

    await waitFor(() => expect(logRows()).toHaveLength(2))
    expect(creates.map(({ card }) => [card['catalog_print_id'], card['finish'], card['condition']])).toEqual([
      [counterPrintId, 'nonfoil', 'near_mint'],
      [m10PrintId, 'nonfoil', 'near_mint'],
    ])
    expect(statusLine()).toBe('')
  })

  it('does not select text typed while an add saves', async () => {
    let release = () => {}
    holdCreate = new Promise<void>((resolve) => {
      release = resolve
    })
    await renderApp('/cards/quick-add')
    const input = await field()
    input.focus()
    await typeAndWait(input, 'counter', counterOption)
    await press(input, 'Enter')
    await waitFor(() => expect(creates).toHaveLength(1))
    await fireEvent.update(input, 'light')
    const end = input.value.length

    release()
    await waitFor(() => expect(logRows()).toHaveLength(1))
    await pause(50)
    expect(input.value).toBe('light')
    expect(document.activeElement).toBe(input)
    expect([input.selectionStart, input.selectionEnd]).toEqual([end, end])
  })

  it('says when the card search fails, and Enter searches again with a new request and then adds', async () => {
    failSearches['counter'] = 1
    await renderApp('/cards/quick-add')
    const input = await field()
    input.focus()
    await fireEvent.update(input, 'counter')
    await waitFor(() =>
      expect(text(document.getElementById('quick-add-results') as Element)).toBe('The card search failed. Press Enter to try again.'),
    )
    expect(document.getElementById('quick-add-results')?.getAttribute('role')).toBe('status')
    expect(input.getAttribute('aria-expanded')).toBe('false')
    expect(searches).toHaveLength(1)

    await press(input, 'Enter')
    await waitFor(() => expect(logRows()).toEqual(['Counterspell · MH2 #267 · Nonfoil · Near Mint Now 1 owned Undo']))
    expect(searches.map((search) => search.q)).toEqual(['counter', 'counter'])
    expect(text(document.getElementById('quick-add-results') as Element)).toBe('')
    expect(activeOption(input)).toBe('Counterspell · MH2 #267 Owned: 1')
  })

  it('adds the second print after Right Arrow and Down Arrow', async () => {
    await renderApp('/cards/quick-add')
    const input = await field()
    await typeAndWait(input, 'bolt', boltOption)
    await press(input, 'ArrowRight')
    await waitFor(() => expect(optionTexts()).toHaveLength(3))
    await press(input, 'ArrowDown')
    expect(activeOption(input)).toBe('Lightning Bolt · M10 #146★')
    await press(input, 'Enter')
    await waitFor(() => expect(creates).toHaveLength(1))
    expect(creates[0]?.card['catalog_print_id']).toBe(m10VariantId)
  })

  it('ignores a held Enter’s repeats, and the next press still adds one copy', async () => {
    await renderApp('/cards/quick-add')
    const input = await field()
    input.focus()
    await typeAndWait(input, 'counter', counterOption)
    await press(input, 'Enter', { repeat: true })
    await press(input, 'Enter', { repeat: true })
    await pause(50)
    expect(creates).toEqual([])

    await press(input, 'Enter')
    await waitFor(() => expect(logRows()).toHaveLength(1))
    await pause(50)
    expect(creates).toHaveLength(1)
  })

  it('clears the status line when an Undo starts, so a repeated failure is said again', async () => {
    undoResult = 'error'
    let release = () => {}
    await renderApp('/cards/quick-add')
    const input = await field()
    await typeAndWait(input, 'bolt', boltOption)
    await press(input, 'Enter')
    await waitFor(() => expect(logRows()).toHaveLength(1))
    const undo = screen.getByRole('button', { name: 'Undo Lightning Bolt M10 #146' })
    const failure = 'The copy of Lightning Bolt (M10 #146) could not be removed. Remove it from the collection page.'
    await fireEvent.click(undo)
    await waitFor(() => expect(statusLine()).toBe(failure))

    holdUndo = new Promise<void>((resolve) => {
      release = resolve
    })
    await fireEvent.click(undo)
    await waitFor(() => expect(undos).toHaveLength(2))
    expect(statusLine()).toBe('')
    release()
    await waitFor(() => expect(statusLine()).toBe(failure))
  })
})

