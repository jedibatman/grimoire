import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import type { CollectionCardSummary } from '@/api'
// The switch is for tests only, so `src/api/index.ts` does not export it.
import { setProductEventsEnabled } from '@/api/productEvents'
import AppShell from '@/app/AppShell.vue'
import { card, filterOptions, grouped, individualPrint, print, searchPage, summary } from '@/app/catalogFixtures'
import { cardSupport } from '@/app/rulesSupportFixtures'
import {
  boltGroupId,
  boltOracleId,
  boltPrintId,
  collectionCard,
  collectionPrint,
  createResponse,
  itemResponse,
  listResponse,
  manualCard,
  ownedCountsHandler,
} from '@/app/collectionFixtures'
import { createAppRouter } from '@/app/router'
import { loadRouteViews, loadShellSlots } from '@/app/routeViews'
import { announce } from '@/shared/announcer'
import { notices } from '@/shared/notices'

const eventsUrl = '/app-api/analytics/events'
const cardsUrl = '/app-api/collection/cards'
const cardUrl = '/app-api/collection/cards/:id'
const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'
/** The group a create answers: the save brought it to four copies. */
const createdId = '71000000-0000-4000-8000-0000000000ff'
const initialWidth = window.innerWidth

let premium = false
let groups: CollectionCardSummary[] = []
let events: Record<string, unknown>[] = []
let eventStatus = 204
const histories: RouterHistory[] = []

const server = setupServer(
  http.get('/app-api/account/session', () =>
    HttpResponse.json({
      authenticated: true,
      userId,
      email: 'collector@example.test',
      recentAuthenticationExpiresAt: null,
      isAdministrator: false,
      hasAnalyticsCapability: premium,
      providers: [],
    }),
  ),
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  http.post(eventsUrl, async ({ request }) => {
    events.push((await request.json()) as Record<string, unknown>)
    return eventStatus === 204
      ? new HttpResponse(null, { status: 204 })
      : HttpResponse.json(
          { type: 'urn:grimoire:problem:analytics-unavailable', title: 'Unavailable', status: eventStatus },
          { status: eventStatus, headers: { 'Content-Type': 'application/problem+json' } },
        )
  }),
  http.get(cardsUrl, ({ request }) => {
    const sort = new URL(request.url).searchParams.get('sort') === 'value_desc' ? 'value_desc' : 'name_identity'
    return HttpResponse.json(listResponse(groups, { sort }))
  }),
  http.get(cardUrl, ({ params }) => {
    const found = groups.find((group) => group.id === params['id'])
    return found
      ? HttpResponse.json(itemResponse(found, found.catalog_print_id ? collectionPrint() : undefined))
      : HttpResponse.json({ type: 'urn:grimoire:problem:collection-card-not-found' }, { status: 404 })
  }),
  http.post(cardsUrl, () => {
    const created = manualCard({ id: createdId, copy_count: 4, quantity: 1 })
    groups = [...groups, created]
    return HttpResponse.json(createResponse(created), { status: 201 })
  }),
  http.patch(cardUrl, ({ params }) => {
    const found = groups.find((group) => group.id === params['id'])
    return HttpResponse.json({ ...found, copy_count: 6 })
  }),
  http.get('/app-api/catalog/mtg/cards', () => HttpResponse.json(searchPage([summary()]))),
  http.get('/app-api/catalog/mtg/cards/:id', () =>
    HttpResponse.json({ data: card({ featured_print_id: boltPrintId }) }),
  ),
  http.get('/app-api/catalog/mtg/cards/:id/prints', () =>
    HttpResponse.json({ data: grouped([{ base: print() }], [], boltPrintId) }),
  ),
  http.get('/app-api/catalog/mtg/prints/:id', () =>
    HttpResponse.json({ data: individualPrint({ ...print(), available_finishes: ['nonfoil', 'foil'] }) }),
  ),
  http.get('/app-api/catalog/mtg/filter-options', () => HttpResponse.json({ data: filterOptions() })),
  // The catalog detail reads rules support beside the card.
  http.get('/app-api/catalog/mtg/cards/:id/rules-support', () => HttpResponse.json({ data: cardSupport() })),
  // The collection's extras read the owner's counts on the catalog pages.
  ownedCountsHandler(),
)

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['catalog', 'catalog-card', 'collection', 'collection-card', 'collection-new'])
await loadShellSlots()
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
beforeEach(() => {
  premium = false
  groups = [collectionCard(), manualCard()]
  events = []
  eventStatus = 204
  setWidth(700)
  setProductEventsEnabled(true)
})
afterEach(async () => {
  cleanup()
  await announce('')
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  setProductEventsEnabled(false)
  setWidth(initialWidth)
})
afterAll(() => server.close())

function setWidth(width: number): void {
  Object.defineProperty(window, 'innerWidth', { configurable: true, writable: true, value: width })
}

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

function currentUrl(): string {
  return decodeURI(`${window.location.pathname}${window.location.search}`)
}

/** The notice with this text, as the Notices region shows it. */
async function shownNotice(text: string): Promise<HTMLElement> {
  const shown = await within(await screen.findByRole('region', { name: 'Notices' })).findByText(text)
  return shown.closest<HTMLElement>('[data-tone]') as HTMLElement
}

function announcement(): string {
  return screen.getByTestId('app-announcer').textContent?.trim() ?? ''
}

/** Lets pending posts land, so a test can check that nothing more was sent. */
async function settle(): Promise<void> {
  await new Promise((resolve) => setTimeout(resolve, 50))
}

const overview = {
  eventName: 'value_surface_engaged',
  surface: 'collection_index',
  valueIntent: 'collection_overview',
  deviceClass: 'tablet',
}
const highestValue = {
  eventName: 'value_surface_engaged',
  surface: 'collection_index',
  valueIntent: 'highest_value_sort',
  deviceClass: 'tablet',
  metadata: { sort: 'value_desc' },
}

/** Opens `/cards`, sorts by highest value, then creates a card through Manual add and saves it. */
async function sortThenCreate() {
  const router = await renderApp('/cards')
  await screen.findByRole('heading', { level: 2, name: 'Your Cards' })
  await fireEvent.click(screen.getByRole('radio', { name: 'Highest value' }))
  await waitFor(() => expect(currentUrl()).toBe('/cards?sort=value_desc'))

  await fireEvent.click(screen.getByRole('link', { name: /Manual add/u }))
  await screen.findByRole('heading', { level: 1, name: 'New Card' })
  await fireEvent.update(screen.getByRole('textbox', { name: 'Card name' }), 'Pikachu')
  await fireEvent.update(screen.getByRole('combobox', { name: 'Finish' }), 'nonfoil')
  await fireEvent.click(screen.getByRole('button', { name: 'Save Card' }))
  await waitFor(() => expect(router.currentRoute.value.name).toBe('collection'))
  await screen.findByRole('heading', { level: 2, name: 'Your Cards' })
  await waitFor(() => expect(announcement()).toBe('Card created successfully. View Card is available in Notices.'))
  const link = within(await shownNotice('Card created successfully.')).getByRole('link', { name: 'View Card' })
  expect(link.getAttribute('href')).toBe(`/cards/${createdId}`)
  expect(notices.value.map((notice) => notice.text)).toEqual(['Card created successfully.'])
  return router
}

describe('collection index events', () => {
  it('records entering the route once, not its query changes, and the highest-value sort', async () => {
    await renderApp('/cards?sort=bogus')
    await screen.findByRole('heading', { level: 2, name: 'Your Cards' })
    await waitFor(() => expect(currentUrl()).toBe('/cards'))
    await waitFor(() => expect(events).toEqual([overview]))

    await fireEvent.click(screen.getByRole('radio', { name: 'Highest value' }))
    await waitFor(() => expect(currentUrl()).toBe('/cards?sort=value_desc'))
    await fireEvent.click(screen.getByRole('radio', { name: 'Name' }))
    await waitFor(() => expect(currentUrl()).toBe('/cards'))
    await fireEvent.click(screen.getByRole('button', { name: 'Review highest value' }))
    await waitFor(() => expect(currentUrl()).toBe('/cards?sort=value_desc'))
    await settle()

    expect(events).toEqual([overview, highestValue, highestValue])
  })

  it('records each add tile with its context', async () => {
    const router = await renderApp('/cards')
    const adds = await screen.findByRole('region', { name: 'Add cards' })
    await fireEvent.click(within(adds).getByRole('link', { name: /Pack add/u }))
    await waitFor(() => expect(router.currentRoute.value.name).toBe('catalog'))

    await router.push('/cards')
    await fireEvent.click(within(await screen.findByRole('region', { name: 'Add cards' })).getByRole('link', { name: /Manual add/u }))
    await waitFor(() => expect(router.currentRoute.value.name).toBe('collection-new'))
    await settle()

    expect(events).toEqual([
      overview,
      { eventName: 'collection_add_context_selected', surface: 'collection_index', acquisitionContext: 'pack', deviceClass: 'tablet' },
      overview,
      { eventName: 'collection_add_context_selected', surface: 'collection_index', acquisitionContext: 'manual', deviceClass: 'tablet' },
    ])
  })

  it.each([
    [500, 'mobile'],
    [1280, 'desktop'],
    [0, 'unknown'],
  ] as const)('reports a %s-pixel viewport as %s', async (width, deviceClass) => {
    setWidth(width)
    await renderApp('/cards')
    await waitFor(() => expect(events).toEqual([{ ...overview, deviceClass }]))
  })
})

describe('collection card events', () => {
  it('records entering a card detail page with its id, but not a query change', async () => {
    await renderApp(`/cards/${boltGroupId.toUpperCase()}?tab=prices`)
    await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })
    await waitFor(() => expect(currentUrl()).toBe(`/cards/${boltGroupId.toUpperCase()}`))
    await settle()

    expect(events).toEqual([
      {
        eventName: 'value_surface_engaged',
        surface: 'card_show',
        valueIntent: 'card_detail',
        deviceClass: 'tablet',
        metadata: { cardId: boltGroupId },
      },
    ])
  })

  it('records nothing for a malformed card id', async () => {
    await renderApp('/cards/not-a-card')
    await screen.findByRole('heading', { level: 1, name: 'Card Not Found' })
    await settle()

    expect(events).toEqual([])
  })

  it('records the scenario: entering, sorting, creating at 700 pixels, and returning', async () => {
    await sortThenCreate()
    await waitFor(() => expect(events).toHaveLength(5))

    expect(events).toEqual([
      overview,
      highestValue,
      { eventName: 'collection_add_context_selected', surface: 'collection_index', acquisitionContext: 'manual', deviceClass: 'tablet' },
      {
        eventName: 'collection_card_created',
        surface: 'card_form',
        acquisitionContext: 'manual',
        deviceClass: 'tablet',
        metadata: { cardId: createdId, catalogPrintId: null, quantity: 4, saveMode: 'save' },
      },
      overview,
    ])
  })

  it('records an update with the group copy count and the route context', async () => {
    const router = await renderApp(`/cards/${boltGroupId}/edit?return_to=show&acquisition_context=pack`)
    await screen.findByRole('region', { name: 'Catalog print' })
    await fireEvent.update(screen.getByRole('spinbutton', { name: 'Quantity' }), '3')
    await fireEvent.click(screen.getByRole('button', { name: 'Save Card' }))
    await waitFor(() => expect(router.currentRoute.value.name).toBe('collection-card'))
    await waitFor(() => expect(events).toHaveLength(2))
    // The answer holds three more copies than were sent, so the edit combined with them.
    const updated = 'Updated Lightning Bolt. Combined with 3 matching copies you already had, for 6 copies in all.'
    await waitFor(() => expect(announcement()).toBe(updated))
    expect(within(await shownNotice(updated)).queryByRole('link')).toBeNull()

    expect(events[0]).toEqual({
      eventName: 'repeat_maintenance_saved',
      surface: 'card_form',
      acquisitionContext: 'pack',
      deviceClass: 'tablet',
      metadata: { cardId: boltGroupId, catalogPrintId: boltPrintId, quantity: 6 },
    })
    expect(events[1]).toMatchObject({ valueIntent: 'card_detail', metadata: { cardId: boltGroupId } })
  })

  it('records nothing for a save the server refuses', async () => {
    server.use(
      http.post(cardsUrl, () =>
        HttpResponse.json(
          { type: 'urn:grimoire:problem:validation', title: 'Invalid', status: 400, errors: { name: ['is required'] } },
          { status: 400, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    )
    await renderApp('/cards/new?game=other&acquisition_context=manual')
    await screen.findByRole('heading', { level: 1, name: 'New Card' })
    await fireEvent.update(screen.getByRole('combobox', { name: 'Finish' }), 'nonfoil')
    await fireEvent.click(screen.getByRole('button', { name: 'Save Card' }))
    await screen.findByRole('group', { name: 'Card Not Saved' })
    await settle()

    expect(events).toEqual([])
  })
})

describe('catalog events', () => {
  it('records an add context change and a pack set selection', async () => {
    await renderApp('/catalog/mtg/cards?acquisition_context=single_card')
    const context = await screen.findByRole('region', { name: 'Single-card add' })
    await fireEvent.click(within(context).getByRole('radio', { name: 'Pack add' }))
    const pack = await screen.findByRole('region', { name: 'Pack add' })
    await within(pack).findByRole('option', { name: 'Magic 2010' })
    await fireEvent.update(within(pack).getByRole('combobox', { name: 'Opened set' }), 'M10')
    await waitFor(() => expect(currentUrl()).toContain('sets[]=M10'))
    await fireEvent.update(within(pack).getByRole('combobox', { name: 'Opened set' }), '')
    await settle()

    expect(events).toEqual([
      {
        eventName: 'collection_add_context_selected',
        surface: 'catalog_index',
        acquisitionContext: 'pack',
        deviceClass: 'tablet',
        metadata: { from: 'catalog_index' },
      },
      { eventName: 'pack_set_selected', surface: 'catalog_index', deviceClass: 'tablet', metadata: { setCode: 'M10' } },
    ])
  })

  it('records an add-print create with the catalog context and the submitted save mode', async () => {
    await renderApp(`/catalog/mtg/cards/${boltOracleId}?sets[]=LEA&acquisition_context=pack`)
    await fireEvent.click(await screen.findByRole('button', { name: 'Add this pack card' }))
    const dialog = await screen.findByRole('dialog', { name: 'Lightning Bolt' })
    await fireEvent.click(await within(dialog).findByRole('button', { name: 'Save and add another' }))
    await waitFor(() => expect(window.location.pathname).toBe('/catalog/mtg/cards'))
    await waitFor(() => expect(events).toHaveLength(1))
    await waitFor(() => expect(announcement()).toBe('Card created successfully. View In Collection is available in Notices.'))
    expect(
      within(await shownNotice('Card created successfully.')).getByRole('link', { name: 'View In Collection' }).getAttribute('href'),
    ).toBe(`/cards/${createdId}`)

    expect(events).toEqual([
      {
        eventName: 'collection_card_created',
        surface: 'catalog_show',
        acquisitionContext: 'pack',
        deviceClass: 'tablet',
        metadata: { cardId: createdId, catalogPrintId: null, quantity: 4, saveMode: 'save_and_add_another' },
      },
    ])
  })

  it('records an add-print create without a context as a plain save', async () => {
    await renderApp(`/catalog/mtg/cards/${boltOracleId}`)
    await fireEvent.click(await screen.findByRole('button', { name: 'Add this print' }))
    const dialog = await screen.findByRole('dialog', { name: 'Lightning Bolt' })
    await fireEvent.click(await within(dialog).findByRole('button', { name: 'Save Card' }))
    await waitFor(() => expect(events).toHaveLength(1))
    // Raised before the route change that closes the dialog, and still showing once it has closed.
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    const added = await shownNotice('Card created successfully.')
    expect(within(added).getByRole('link', { name: 'View In Collection' }).getAttribute('href')).toBe(`/cards/${createdId}`)
    expect(within(added).queryByRole('link', { name: 'View Card' })).toBeNull()

    expect(events[0]).toEqual({
      eventName: 'collection_card_created',
      surface: 'catalog_show',
      deviceClass: 'tablet',
      metadata: { cardId: createdId, catalogPrintId: null, quantity: 4, saveMode: 'save' },
    })
  })
})

describe('event delivery', () => {
  it('sends nothing while switched off', async () => {
    setProductEventsEnabled(false)
    let requests = 0
    server.events.on('request:start', ({ request }) => {
      if (new URL(request.url).pathname.startsWith('/app-api/analytics/')) {
        requests += 1
      }
    })
    await sortThenCreate()
    await settle()
    server.events.removeAllListeners()

    expect(requests).toBe(0)
    expect(events).toEqual([])
  })

  it('leaves the page exactly as it is when every submission fails', async () => {
    await sortThenCreate()
    await waitFor(() => expect(events).toHaveLength(5))
    await settle()
    const succeeded = { url: currentUrl(), announced: announcement(), page: document.querySelector('main')?.innerHTML }
    cleanup()
    histories.splice(0).forEach((history) => history.destroy())
    await announce('')
    groups = [collectionCard(), manualCard()]
    events = []

    eventStatus = 503
    await sortThenCreate()
    await waitFor(() => expect(events).toHaveLength(5))
    await settle()

    expect({ url: currentUrl(), announced: announcement(), page: document.querySelector('main')?.innerHTML }).toEqual(succeeded)
  })
})

describe('analytics panel', () => {
  it('tells an entitled user analytics are available, with a link to the dashboard and no lock', async () => {
    premium = true
    await renderApp('/cards')
    const panel = await screen.findByRole('region', { name: 'Analytics' })

    expect(within(panel).getByText("See how your collection's value changes from day to day.")).toBeTruthy()
    expect(within(panel).queryByText('Locked for this account')).toBeNull()
    expect(within(panel).getByRole('link', { name: 'Open analytics' }).getAttribute('href')).toBe('/analytics')
  })

  it('tells a free user analytics are locked, without a control or a link to the dashboard', async () => {
    await renderApp('/cards')
    const panel = await screen.findByRole('region', { name: 'Analytics' })

    expect(
      within(panel).getByText(
        'Analytics is not enabled for your account. Ask an administrator to turn it on.',
      ),
    ).toBeTruthy()
    expect(within(panel).getByText('Locked for this account')).toBeTruthy()
    expect(within(panel).queryAllByRole('link')).toEqual([])
    expect(within(panel).queryAllByRole('button')).toEqual([])
    expect(document.querySelector('a[href="/analytics"]')).toBeNull()
  })
})
