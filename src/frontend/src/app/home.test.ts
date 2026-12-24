import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import { currentSession } from '@/shared/session'
import { installTheme, themeStorageKey } from '@/shared/theme'

import AppShell from './AppShell.vue'
import { collectionCard, listResponse } from './collectionFixtures'
import { createAppRouter } from './router'
import { loadRouteViews } from './routeViews'
import { findSignedIn, openAccountMenu, pressSignOut } from './shellTesting'

const sessionUrl = '/app-api/account/session'
const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'

const cardsUrl = '/app-api/collection/cards'
const decksUrl = '/app-api/decks'

let signedIn = true
const requests: string[] = []

/** Seven decks, in the order the deck list read serves them. */
const sevenDecks = ['Atraxa Counters', 'Izzet Tempo', 'Mono Green', 'Esper Control', 'Rakdos Sacrifice', 'Selesnya Tokens', 'Boros Equipment'].map(
  (name, index) => ({
    id: `7a1d2c3b-4e5f-4a6b-8c7d-00000000000${String(index + 1)}`,
    name,
    format: index === 1 ? 'pauper_commander' : 'commander',
    insertedAt: '2026-11-01T12:00:00Z',
    updatedAt: `2026-11-2${String(index)}T12:00:00Z`,
  }),
)

const emptyStats = {
  total_value_usd: null,
  total_value_usd_display: null,
  total_copies: 0,
  unique_cards: 0,
  different_cards: 0,
  priced_groups: 0,
  missing_finish_groups: 0,
  missing_price_groups: 0,
}

function problem(status: number, extensions: Record<string, unknown> = {}) {
  return HttpResponse.json(
    { type: 'https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1', title: 'Problem', status, traceId: 'trace-1', ...extensions },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

/** What the two reads answer; a test replaces either. */
let answerCards: () => Response | Promise<Response> = () => HttpResponse.json(listResponse([collectionCard()]))
let answerDecks: () => Response | Promise<Response> = () => HttpResponse.json({ decks: sevenDecks })

function held(): { promise: Promise<void>; release: () => void } {
  let release = () => {}
  const promise = new Promise<void>((resolve) => {
    release = resolve
  })
  return { promise, release }
}

/** How many times a path was read. */
function reads(path: string): number {
  return requests.filter((request) => request === `GET ${path}`).length
}

const server = setupServer(
  http.get(sessionUrl, () =>
    signedIn
      ? HttpResponse.json({
          authenticated: true,
          userId,
          email: 'reader@example.test',
          recentAuthenticationExpiresAt: null,
          providers: [],
        })
      : HttpResponse.json({ authenticated: false, providers: [] }),
  ),
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
  // The collection list sends product events; Home sends none, which its own case checks.
  http.post('/app-api/analytics/events', () => new HttpResponse(null, { status: 204 })),
  http.get(cardsUrl, () => answerCards()),
  http.get(decksUrl, () => answerDecks()),
)
server.events.on('request:start', ({ request }) => {
  requests.push(`${request.method} ${new URL(request.url).pathname}${new URL(request.url).search}`)
})
const histories: RouterHistory[] = []
let uninstallTheme: (() => void) | null = null

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['home', 'decks', 'collection', 'log-in'])
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
beforeEach(() => {
  vi.stubGlobal(
    'matchMedia',
    vi.fn(() => ({ matches: false, addEventListener() {}, removeEventListener() {} })),
  )
})
afterEach(() => {
  cleanup()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  uninstallTheme?.()
  uninstallTheme = null
  localStorage.clear()
  requests.splice(0)
  signedIn = true
  answerCards = () => HttpResponse.json(listResponse([collectionCard()]))
  answerDecks = () => HttpResponse.json({ decks: sevenDecks })
  vi.unstubAllGlobals()
})
afterAll(() => server.close())

let queryClient: QueryClient

async function renderApp(path: string) {
  window.history.replaceState(null, '', path)
  const history = createWebHistory('/')
  histories.push(history)
  queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const router = createAppRouter(history, queryClient)
  uninstallTheme = installTheme()
  render(AppShell, { global: { plugins: [router, [VueQueryPlugin, { queryClient }]] } })
  await router.isReady()
  return router
}

function homeStatus(): string {
  return document.querySelector('.home-status')?.textContent?.trim() ?? ''
}

/** The filled buttons in the page: every `.button` that is not a secondary one. */
function filledButtons(): string[] {
  return [...screen.getByRole('main').querySelectorAll('.button:not(.button-secondary)')].map((button) => button.textContent?.trim() ?? '')
}

function section(name: string): HTMLElement {
  return screen.getByRole('heading', { level: 2, name }).closest('section') as HTMLElement
}

/** The start page with both reads settled. */
async function renderHome() {
  const router = await renderApp('/')
  await screen.findByRole('heading', { level: 1, name: 'Home' })
  await waitFor(() => expect(homeStatus()).toBe(''))
  return router
}

describe('home page, signed out', () => {
  it('shows a signed-out visitor the introduction with sign-in and the API docs, and reads nothing', async () => {
    signedIn = false
    await renderApp('/')

    const main = screen.getByRole('main')
    expect(await within(main).findByRole('heading', { level: 1, name: 'Build from the cards you own.' })).toBeTruthy()
    expect((await within(main).findByRole('link', { name: 'Access Your Account' })).getAttribute('href')).toBe('/users/log-in')
    expect(within(main).getByRole('link', { name: 'Explore The API Docs' }).getAttribute('href')).toBe('/api/docs')
    expect(within(main).queryByRole('link', { name: 'Add Cards' })).toBeNull()
    expect(document.body.textContent).not.toMatch(/probe|bootstrap/i)
    expect(document.title).toBe('Home · Grimoire')
    // A signed-out visitor has no navigation: the header holds the brand, the theme control, and Sign In.
    expect(screen.queryByRole('navigation', { name: 'Primary Navigation' })).toBeNull()
    expect(screen.queryByRole('navigation', { name: 'Account' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Account' })).toBeNull()
    const header = document.querySelector('header.site-header') as HTMLElement
    expect(within(header).getAllByRole('link').map((link) => link.textContent.trim())).toEqual(['Grimoire', 'Sign In'])
    expect(within(header).getByRole('group', { name: 'Theme' })).toBeTruthy()

    // The session is known and nothing is in flight: a read would have started by now.
    expect(queryClient.isFetching()).toBe(0)
    expect(queryClient.getQueryCache().findAll({ queryKey: ['collection'] })).toEqual([])
    expect(queryClient.getQueryCache().findAll({ queryKey: ['decks'] })).toEqual([])
    expect(reads(cardsUrl)).toBe(0)
    expect(reads(decksUrl)).toBe(0)
  })

  it('shows the introduction with only the API docs until the session is known, and reads nothing', async () => {
    const gate = held()
    server.use(
      http.get(sessionUrl, async () => {
        await gate.promise
        return HttpResponse.json({ authenticated: false, providers: [] })
      }),
    )
    window.history.replaceState(null, '', '/')
    const history = createWebHistory('/')
    histories.push(history)
    queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } })
    const router = createAppRouter(history, queryClient)
    render(AppShell, { global: { plugins: [router, [VueQueryPlugin, { queryClient }]] } })

    const main = await screen.findByRole('main')
    expect(await within(main).findByRole('heading', { level: 1, name: 'Build from the cards you own.' })).toBeTruthy()
    expect(within(main).getByRole('link', { name: 'Explore The API Docs' })).toBeTruthy()
    expect(within(main).queryByRole('link', { name: 'Access Your Account' })).toBeNull()
    expect(within(main).queryByRole('link', { name: 'Add Cards' })).toBeNull()
    expect(document.title).toBe('Home · Grimoire')
    expect(reads(cardsUrl)).toBe(0)
    expect(reads(decksUrl)).toBe(0)

    gate.release()
    expect(await within(main).findByRole('link', { name: 'Access Your Account' })).toBeTruthy()
  })

  it('shows the introduction with only the API docs when the session check fails', async () => {
    server.use(http.get(sessionUrl, () => problem(500)))
    await renderApp('/')

    const main = screen.getByRole('main')
    expect(await within(main).findByRole('heading', { level: 1, name: 'Build from the cards you own.' })).toBeTruthy()
    // The introduction also shows before the check answers: wait for the failure itself.
    await waitFor(() => expect(currentSession.value?.ok).toBe(false))
    expect(within(main).getByRole('link', { name: 'Explore The API Docs' })).toBeTruthy()
    expect(within(main).queryByRole('link', { name: 'Access Your Account' })).toBeNull()
    expect(within(main).queryByRole('heading', { level: 1, name: 'Home' })).toBeNull()
    expect(reads(cardsUrl)).toBe(0)
    expect(reads(decksUrl)).toBe(0)
  })

  it('returns home from an unknown page', async () => {
    await renderApp('/no-such-page')

    expect(screen.getByRole('heading', { level: 1, name: 'Page Not Found' })).toBeTruthy()
    expect(screen.getByRole('link', { name: 'Return Home' }).getAttribute('href')).toBe('/')
  })
})

describe('home page, signed in', () => {
  it('shows the start page: the two actions, the three totals, and the first five decks', async () => {
    await renderHome()

    const main = screen.getByRole('main')
    const title = within(main).getByRole('heading', { level: 1, name: 'Home' })
    expect(title.id).toBe('home-title')
    expect(title.getAttribute('tabindex')).toBe('-1')
    expect(within(main).getByText('Your collection and decks at a glance.')).toBeTruthy()
    expect(within(main).queryByRole('heading', { name: 'Build from the cards you own.' })).toBeNull()
    expect(document.title).toBe('Home · Grimoire')

    const addCards = within(main).getByRole('link', { name: 'Add Cards' })
    expect(addCards.getAttribute('href')).toBe('/catalog/mtg/cards?acquisition_context=single_card')
    expect(filledButtons()).toEqual(['Add Cards'])
    const newDeck = within(main).getByRole('link', { name: 'New Deck' })
    expect(newDeck.getAttribute('href')).toBe('/decks/new')
    expect(newDeck.classList.contains('button-secondary')).toBe(true)

    const collection = section('Collection')
    expect([...collection.querySelectorAll('dt')].map((label) => label.textContent?.trim())).toEqual([
      'Total Copies',
      'Different Cards',
      'Collection Value',
    ])
    expect([...collection.querySelectorAll('dd')].map((value) => value.textContent?.trim())).toEqual(['5', '2', '$2.50'])
    expect(within(collection).getByRole('link', { name: 'Open Collection' }).getAttribute('href')).toBe('/cards')

    const decks = section('Your Decks')
    const rows = within(decks).getAllByRole('listitem')
    expect(rows.map((row) => within(row).getByRole('link').textContent?.trim())).toEqual(sevenDecks.slice(0, 5).map((deck) => deck.name))
    expect(rows.map((row) => within(row).getByRole('link').getAttribute('href'))).toEqual(
      sevenDecks.slice(0, 5).map((deck) => `/decks/${deck.id}`),
    )
    expect(within(rows[0] as HTMLElement).getByText('Commander · Updated Nov 20, 2026')).toBeTruthy()
    expect(within(rows[1] as HTMLElement).getByText('Pauper commander · Updated Nov 21, 2026')).toBeTruthy()
    expect(within(decks).queryByText('Selesnya Tokens')).toBeNull()
    expect(within(decks).getByRole('link', { name: 'All Decks' }).getAttribute('href')).toBe('/decks')

    // Two reads and nothing else: no product event, no other endpoint.
    expect(requests.filter((request) => !request.includes('/app-api/account/')).sort()).toEqual([`GET ${cardsUrl}`, `GET ${decksUrl}`].sort())
  })

  it('shows a dash for a collection with no priced cards, whatever value the server formats', async () => {
    answerCards = () =>
      HttpResponse.json(
        listResponse([collectionCard()], {
          stats: { ...emptyStats, total_copies: 4, unique_cards: 2, different_cards: 1, total_value_usd: '0.00', total_value_usd_display: '$0.00', priced_groups: 0 },
        }),
      )
    await renderHome()

    expect([...section('Collection').querySelectorAll('dd')].map((value) => value.textContent?.trim())).toEqual(['4', '1', '—'])
  })

  it('shows the formatted value for a collection with a priced card', async () => {
    answerCards = () =>
      HttpResponse.json(
        listResponse([collectionCard()], {
          stats: { ...emptyStats, total_copies: 4, unique_cards: 2, different_cards: 1, total_value_usd: '12.00', total_value_usd_display: '$12.00', priced_groups: 1 },
        }),
      )
    await renderHome()

    expect([...section('Collection').querySelectorAll('dd')].map((value) => value.textContent?.trim())).toEqual(['4', '1', '$12.00'])
  })

  it('separates thousands in the copy and card totals', async () => {
    answerCards = () =>
      HttpResponse.json(
        listResponse([collectionCard()], {
          stats: { ...emptyStats, total_copies: 11_718, unique_cards: 5_552, different_cards: 3_958, total_value_usd: '12.00', total_value_usd_display: '$12.00', priced_groups: 1 },
        }),
      )
    await renderHome()

    expect([...section('Collection').querySelectorAll('dd')].map((value) => value.textContent?.trim())).toEqual(['11,718', '3,958', '$12.00'])
  })

  it('shows a dash when the server sends no formatted value', async () => {
    answerCards = () =>
      HttpResponse.json(listResponse([collectionCard()], { stats: { ...emptyStats, total_copies: 4, unique_cards: 2, different_cards: 1, priced_groups: 1 } }))
    await renderHome()

    expect([...section('Collection').querySelectorAll('dd')].map((value) => value.textContent?.trim())).toEqual(['4', '1', '—'])
  })

  it('does not read again when the window regains focus', async () => {
    await renderHome()
    expect(reads(cardsUrl)).toBe(1)
    expect(reads(decksUrl)).toBe(1)

    const sessionReads = reads(sessionUrl)
    window.dispatchEvent(new Event('focus'))
    window.dispatchEvent(new Event('visibilitychange'))

    // The shell rechecks the session on focus: once that has answered, the focus was handled, and
    // a read by Home would have gone out with it.
    await waitFor(() => expect(reads(sessionUrl)).toBe(sessionReads + 1))
    await waitFor(() => expect(queryClient.isFetching()).toBe(0))
    expect(reads(cardsUrl)).toBe(1)
    expect(reads(decksUrl)).toBe(1)
  })
})

describe('home page states', () => {
  it('says it is loading while a read is pending, shows only the headings, and says nothing once both settle', async () => {
    const cards = held()
    const decks = held()
    answerCards = async () => {
      await cards.promise
      return HttpResponse.json(listResponse([collectionCard()]))
    }
    answerDecks = async () => {
      await decks.promise
      return HttpResponse.json({ decks: sevenDecks })
    }
    await renderApp('/')
    await screen.findByRole('heading', { level: 1, name: 'Home' })

    await waitFor(() => expect(homeStatus()).toBe('Loading your collection and decks…'))
    const status = document.querySelector('.home-status') as HTMLElement
    expect(status.getAttribute('role')).toBe('status')
    expect(section('Collection').children).toHaveLength(1)
    expect(section('Your Decks').children).toHaveLength(1)
    expect(screen.getByRole('link', { name: 'Add Cards' })).toBeTruthy()
    expect(screen.getByRole('link', { name: 'New Deck' })).toBeTruthy()
    expect(filledButtons()).toEqual(['Add Cards'])

    // One read back: its section shows, and the line still says loading for the other.
    decks.release()
    await within(section('Your Decks')).findByRole('link', { name: 'Atraxa Counters' })
    expect(homeStatus()).toBe('Loading your collection and decks…')
    expect(section('Collection').children).toHaveLength(1)

    cards.release()
    await waitFor(() => expect(homeStatus()).toBe(''))
    expect(section('Collection').querySelectorAll('dt')).toHaveLength(3)
  })

  it('shows No Cards Yet with a link to import, and no totals, for an empty collection', async () => {
    answerCards = () => HttpResponse.json(listResponse([], { stats: emptyStats }))
    await renderHome()

    const collection = section('Collection')
    expect(within(collection).getByRole('heading', { level: 3, name: 'No Cards Yet' })).toBeTruthy()
    expect(
      within(collection).getByText(
        'Your collection is empty. Add cards from the catalog, or import a ManaBox export or a Grimoire backup.',
      ),
    ).toBeTruthy()
    expect(within(collection).getByRole('link', { name: 'Import Cards' }).getAttribute('href')).toBe('/cards/import-export')
    expect(collection.querySelectorAll('dt')).toHaveLength(0)
    expect(within(collection).queryByText('Total Copies')).toBeNull()
    expect(filledButtons()).toEqual(['Add Cards'])
    expect(screen.getByRole('link', { name: 'New Deck' })).toBeTruthy()
  })

  it('shows No Decks Yet for an owner with no decks', async () => {
    answerDecks = () => HttpResponse.json({ decks: [] })
    await renderHome()

    const decks = section('Your Decks')
    expect(within(decks).getByRole('heading', { level: 3, name: 'No Decks Yet' })).toBeTruthy()
    expect(within(decks).getByText('Create a deck to start building from the catalog, or paste a deck list when you create it.')).toBeTruthy()
    expect(within(decks).queryAllByRole('listitem')).toHaveLength(0)
    expect(filledButtons()).toEqual(['Add Cards'])
    expect(homeStatus()).toBe('')
  })

  it('keeps the decks and both actions when the collection read fails, and Retry reads only the collection', async () => {
    const retry = held()
    let cardCalls = 0
    answerCards = async () => {
      cardCalls += 1
      if (cardCalls === 1) {
        return problem(500)
      }
      await retry.promise
      return HttpResponse.json(listResponse([collectionCard()]))
    }
    await renderApp('/')

    const collection = (await screen.findByRole('heading', { level: 3, name: 'Collection Totals Not Loaded' })).closest('section') as HTMLElement
    expect(collection).toBe(section('Collection'))
    expect(within(collection).getByText('This is usually temporary.')).toBeTruthy()
    expect(within(collection).getByRole('link', { name: 'Open Collection' }).getAttribute('href')).toBe('/cards')
    expect(collection.querySelectorAll('dt')).toHaveLength(0)
    await within(section('Your Decks')).findByRole('link', { name: 'Atraxa Counters' })
    expect(screen.getByRole('link', { name: 'Add Cards' })).toBeTruthy()
    expect(screen.getByRole('link', { name: 'New Deck' })).toBeTruthy()
    expect(filledButtons()).toEqual(['Add Cards'])
    await waitFor(() => expect(homeStatus()).toBe('Your collection totals could not be shown.'))

    const button = within(collection).getByRole('button', { name: 'Retry' })
    expect(button.classList.contains('button-secondary')).toBe(true)
    button.focus()
    await fireEvent.click(button)
    await waitFor(() => expect(homeStatus()).toBe('Checking your collection totals again…'))
    expect(reads(cardsUrl)).toBe(2)
    expect(reads(decksUrl)).toBe(1)

    retry.release()
    await waitFor(() => expect(section('Collection').querySelectorAll('dt')).toHaveLength(3))
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { level: 2, name: 'Collection' })))
    expect(homeStatus()).toBe('')
    expect(reads(decksUrl)).toBe(1)
  })

  it('keeps the totals and both actions when the deck read fails, and Retry reads only the decks', async () => {
    const retry = held()
    let deckCalls = 0
    answerDecks = async () => {
      deckCalls += 1
      if (deckCalls === 1) {
        return problem(503)
      }
      await retry.promise
      return HttpResponse.json({ decks: sevenDecks })
    }
    await renderApp('/')

    const decks = (await screen.findByRole('heading', { level: 3, name: 'Decks Not Loaded' })).closest('section') as HTMLElement
    expect(decks).toBe(section('Your Decks'))
    expect(within(decks).getByText('This is usually temporary.')).toBeTruthy()
    expect(within(decks).getByRole('link', { name: 'All Decks' }).getAttribute('href')).toBe('/decks')
    await waitFor(() => expect(section('Collection').querySelectorAll('dt')).toHaveLength(3))
    expect(screen.getByRole('link', { name: 'Add Cards' })).toBeTruthy()
    expect(screen.getByRole('link', { name: 'New Deck' })).toBeTruthy()
    expect(filledButtons()).toEqual(['Add Cards'])
    await waitFor(() => expect(homeStatus()).toBe('Your decks could not be shown.'))

    const button = within(decks).getByRole('button', { name: 'Retry' })
    button.focus()
    await fireEvent.click(button)
    await waitFor(() => expect(homeStatus()).toBe('Checking your decks again…'))
    expect(reads(decksUrl)).toBe(2)
    expect(reads(cardsUrl)).toBe(1)

    retry.release()
    await within(section('Your Decks')).findByRole('link', { name: 'Atraxa Counters' })
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { level: 2, name: 'Your Decks' })))
    expect(homeStatus()).toBe('')
    expect(reads(cardsUrl)).toBe(1)
  })

  it('names both sections when both reads fail, and leaves focus alone when Retry did not hold it', async () => {
    let fail = true
    answerCards = () => (fail ? problem(500) : HttpResponse.json(listResponse([collectionCard()])))
    answerDecks = () => problem(500)
    await renderApp('/')

    await screen.findByRole('heading', { level: 3, name: 'Collection Totals Not Loaded' })
    await screen.findByRole('heading', { level: 3, name: 'Decks Not Loaded' })
    await waitFor(() => expect(homeStatus()).toBe('Your collection totals and decks could not be shown.'))
    expect(filledButtons()).toEqual(['Add Cards'])

    fail = false
    const elsewhere = screen.getByRole('link', { name: 'New Deck' })
    elsewhere.focus()
    await fireEvent.click(within(section('Collection')).getByRole('button', { name: 'Retry' }))
    await waitFor(() => expect(section('Collection').querySelectorAll('dt')).toHaveLength(3))
    await waitFor(() => expect(homeStatus()).toBe('Your decks could not be shown.'))
    expect(document.activeElement).toBe(elsewhere)
  })
})

describe('home page problems', () => {
  it('keeps focus on Retry, which is never disabled, when the second read fails too', async () => {
    const retry = held()
    let cardCalls = 0
    answerCards = async () => {
      cardCalls += 1
      if (cardCalls > 1) {
        await retry.promise
      }
      return problem(500)
    }
    await renderApp('/')
    await screen.findByRole('heading', { level: 3, name: 'Collection Totals Not Loaded' })

    const button = within(section('Collection')).getByRole('button', { name: 'Retry' })
    button.focus()
    await fireEvent.click(button)
    await waitFor(() => expect(homeStatus()).toBe('Checking your collection totals again…'))
    expect(button.hasAttribute('disabled')).toBe(false)
    expect(button.getAttribute('aria-disabled')).toBe('true')
    expect(document.activeElement).toBe(button)
    // A press while the read is in flight starts no second read: the count is read once that
    // read has answered, when a second one would have been sent.
    await fireEvent.click(button)

    retry.release()
    await waitFor(() => expect(homeStatus()).toBe('Your collection totals could not be shown.'))
    await waitFor(() => expect(queryClient.isFetching()).toBe(0))
    expect(reads(cardsUrl)).toBe(2)
    const after = within(section('Collection')).getByRole('button', { name: 'Retry' })
    expect(after).toBe(button)
    expect(document.activeElement).toBe(button)
    expect(button.hasAttribute('disabled')).toBe(false)
    expect(button.hasAttribute('aria-disabled')).toBe(false)
  })

  it.each([
    ['the collection is not set up', () => problem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'absent' })],
    ['the session has ended', () => problem(401, { type: 'urn:grimoire:problem:unauthenticated' })],
  ])('offers only the link to the collection page when %s', async (_name, answer) => {
    answerCards = answer
    await renderApp('/')

    await screen.findByRole('heading', { level: 3, name: 'Collection Totals Not Loaded' })
    const collection = section('Collection')
    expect(within(collection).queryByText('This is usually temporary.')).toBeNull()
    expect(within(collection).queryByRole('button', { name: 'Retry' })).toBeNull()
    expect(within(collection).getByText('The collection page says what to do next.')).toBeTruthy()
    expect(within(collection).getByRole('link', { name: 'Open Collection' }).getAttribute('href')).toBe('/cards')
    await waitFor(() => expect(homeStatus()).toBe('Your collection totals could not be shown.'))
    await within(section('Your Decks')).findByRole('link', { name: 'Atraxa Counters' })
    expect(filledButtons()).toEqual(['Add Cards'])
  })

  it.each([
    ['decks are not set up', () => problem(503, { type: 'urn:grimoire:problem:decks-unavailable', decksState: 'absent' })],
    ['the session has ended', () => problem(401, { type: 'urn:grimoire:problem:unauthenticated' })],
  ])('offers only the link to the deck list when %s', async (_name, answer) => {
    answerDecks = answer
    await renderApp('/')

    await screen.findByRole('heading', { level: 3, name: 'Decks Not Loaded' })
    const decks = section('Your Decks')
    expect(within(decks).queryByText('This is usually temporary.')).toBeNull()
    expect(within(decks).queryByRole('button', { name: 'Retry' })).toBeNull()
    expect(within(decks).getByText('The deck list says what to do next.')).toBeTruthy()
    expect(within(decks).getByRole('link', { name: 'All Decks' }).getAttribute('href')).toBe('/decks')
    await waitFor(() => expect(homeStatus()).toBe('Your decks could not be shown.'))
    await waitFor(() => expect(section('Collection').querySelectorAll('dt')).toHaveLength(3))
    expect(filledButtons()).toEqual(['Add Cards'])
  })
})

describe('home page, a retry that cannot be retried again', () => {
  const unauthenticated = () => problem(401, { type: 'urn:grimoire:problem:unauthenticated' })

  it.each([
    ['the session has ended', unauthenticated],
    ['the collection is not set up', () => problem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'absent' })],
  ])('moves focus to the Collection heading when Retry leaves because %s', async (_name, second) => {
    let calls = 0
    answerCards = () => {
      calls += 1
      return calls === 1 ? problem(500) : second()
    }
    await renderApp('/')
    await screen.findByRole('heading', { level: 3, name: 'Collection Totals Not Loaded' })

    const button = within(section('Collection')).getByRole('button', { name: 'Retry' })
    button.focus()
    await fireEvent.click(button)

    await waitFor(() => expect(within(section('Collection')).queryByRole('button', { name: 'Retry' })).toBeNull())
    expect(within(section('Collection')).getByRole('heading', { level: 3, name: 'Collection Totals Not Loaded' })).toBeTruthy()
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { level: 2, name: 'Collection' })))
    expect(document.activeElement).not.toBe(document.body)
  })

  it.each([
    ['the session has ended', unauthenticated],
    ['decks are not set up', () => problem(503, { type: 'urn:grimoire:problem:decks-unavailable', decksState: 'absent' })],
  ])('moves focus to the Your Decks heading when Retry leaves because %s', async (_name, second) => {
    let calls = 0
    answerDecks = () => {
      calls += 1
      return calls === 1 ? problem(500) : second()
    }
    await renderApp('/')
    await screen.findByRole('heading', { level: 3, name: 'Decks Not Loaded' })

    const button = within(section('Your Decks')).getByRole('button', { name: 'Retry' })
    button.focus()
    await fireEvent.click(button)

    await waitFor(() => expect(within(section('Your Decks')).queryByRole('button', { name: 'Retry' })).toBeNull())
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { level: 2, name: 'Your Decks' })))
    expect(document.activeElement).not.toBe(document.body)
  })

  it('keeps Retry when sign-in itself is unavailable, which a second read can mend', async () => {
    answerCards = () => problem(503, { type: 'urn:grimoire:problem:identity-unavailable' })
    answerDecks = () => problem(503, { type: 'urn:grimoire:problem:identity-unavailable' })
    await renderApp('/')

    await screen.findByRole('heading', { level: 3, name: 'Collection Totals Not Loaded' })
    await screen.findByRole('heading', { level: 3, name: 'Decks Not Loaded' })
    for (const name of ['Collection', 'Your Decks']) {
      expect(within(section(name)).getByRole('button', { name: 'Retry' })).toBeTruthy()
      expect(within(section(name)).getByText('This is usually temporary.')).toBeTruthy()
    }
  })
})

/** Follows a primary link, as the owner does. */
async function followPrimary(name: string): Promise<void> {
  await fireEvent.click(within(screen.getByRole('navigation', { name: 'Primary Navigation' })).getByRole('link', { name }))
}

describe('home page and the lists share their reads', () => {
  it('shows the deck list at once from the answer Home read, while the list reads again', async () => {
    await renderHome()
    const again = held()
    answerDecks = async () => {
      await again.promise
      return HttpResponse.json({ decks: sevenDecks })
    }

    await followPrimary('Decks')
    await screen.findByRole('heading', { level: 1, name: 'Decks' })

    // The second read is out and unanswered; the rows are there, and nothing says loading.
    await waitFor(() => expect(reads(decksUrl)).toBe(2))
    expect(screen.getByRole('link', { name: 'Selesnya Tokens' })).toBeTruthy()
    expect(screen.getAllByRole('listitem').filter((row) => row.classList.contains('deck-row'))).toHaveLength(7)
    expect(document.querySelector('.decks-status')?.textContent?.trim()).toBe('Showing 7 decks, most recently updated first.')

    again.release()
    await waitFor(() => expect(queryClient.isFetching()).toBe(0))
    expect(screen.getByRole('link', { name: 'Selesnya Tokens' })).toBeTruthy()
    expect(queryClient.getQueryCache().findAll({ queryKey: ['decks'] }).map((query) => query.queryKey)).toEqual([['decks', userId, 'list']])
  })

  it('shows the collection list at once from the answer Home read, while the list reads again', async () => {
    await renderHome()
    const again = held()
    answerCards = async () => {
      await again.promise
      return HttpResponse.json(listResponse([collectionCard()]))
    }

    await followPrimary('Collection')
    await screen.findByRole('heading', { level: 1, name: 'Collection' })

    await waitFor(() => expect(reads(cardsUrl)).toBe(2))
    expect(screen.getByRole('region', { name: 'Collection summary' })).toBeTruthy()
    expect(document.querySelector('.collection-status')?.textContent?.trim()).toBe('Showing 1 entry, by name.')

    again.release()
    await waitFor(() => expect(queryClient.isFetching({ queryKey: ['collection'] })).toBe(0))
    expect(screen.getByRole('region', { name: 'Collection summary' })).toBeTruthy()
    expect(
      queryClient
        .getQueryCache()
        .findAll({ queryKey: ['collection', userId, 'list'] })
        .map((query) => query.queryKey),
    ).toEqual([['collection', userId, 'list', 'name_identity']])
  })

  it('shows the totals and the decks at once from the answers the lists read, while Home reads again', async () => {
    await renderApp('/decks')
    await screen.findByRole('link', { name: 'Selesnya Tokens' })
    await followPrimary('Collection')
    await screen.findByRole('region', { name: 'Collection summary' })
    await waitFor(() => expect(queryClient.isFetching()).toBe(0))

    const cards = held()
    const decks = held()
    answerCards = async () => {
      await cards.promise
      return HttpResponse.json(listResponse([collectionCard()]))
    }
    answerDecks = async () => {
      await decks.promise
      return HttpResponse.json({ decks: sevenDecks })
    }
    const cardReads = reads(cardsUrl)
    const deckReads = reads(decksUrl)

    await fireEvent.click(within(document.querySelector('header.site-header') as HTMLElement).getByRole('link', { name: 'Grimoire' }))
    await screen.findByRole('heading', { level: 1, name: 'Home' })

    // Both second reads are out and unanswered; the tiles and rows are there, and the line is empty.
    await waitFor(() => expect(reads(cardsUrl)).toBe(cardReads + 1))
    await waitFor(() => expect(reads(decksUrl)).toBe(deckReads + 1))
    expect([...section('Collection').querySelectorAll('dd')].map((value) => value.textContent?.trim())).toEqual(['5', '2', '$2.50'])
    expect(within(section('Your Decks')).getAllByRole('listitem')).toHaveLength(5)
    expect(homeStatus()).toBe('')

    cards.release()
    decks.release()
    await waitFor(() => expect(queryClient.isFetching()).toBe(0))
    expect(section('Collection').querySelectorAll('dt')).toHaveLength(3)
    expect(homeStatus()).toBe('')
  })

  it('uses the lists\' keys, one cache entry each', async () => {
    await renderHome()

    expect(
      queryClient
        .getQueryCache()
        .findAll()
        .map((query) => JSON.stringify(query.queryKey))
        .filter((key) => !key.includes('account'))
        .sort(),
    ).toEqual([JSON.stringify(['collection', userId, 'list', 'name_identity']), JSON.stringify(['decks', userId, 'list'])])
  })
})

describe('theme control', () => {
  it('is a labelled radio group in the account menu that stores only the theme key, and never on the server', async () => {
    await renderApp('/')
    await screen.findByRole('heading', { level: 1, name: 'Home' })

    const header = screen.getByRole('banner')
    // Signed in, the control is in the account menu, which is in the header.
    expect(within(header).queryByRole('group', { name: 'Theme' })).toBeNull()
    const menu = await openAccountMenu()
    expect(header.contains(menu)).toBe(true)
    const group = within(menu).getByRole('group', { name: 'Theme' })
    const system = within(group).getByRole('radio', { name: 'System' }) as HTMLInputElement
    const dark = within(group).getByRole('radio', { name: 'Dark' }) as HTMLInputElement
    expect(system.checked).toBe(true)
    expect(document.documentElement.getAttribute('data-theme')).toBe('light')

    const before = requests.length
    await fireEvent.click(dark)
    expect(dark.checked).toBe(true)
    expect(document.documentElement.getAttribute('data-theme')).toBe('dark')
    expect(document.documentElement.getAttribute('data-theme-preference')).toBe('dark')
    expect(localStorage.getItem(themeStorageKey)).toBe('dark')
    expect(Object.keys(localStorage)).toEqual([themeStorageKey])

    await fireEvent.click(system)
    expect(localStorage.length).toBe(0)
    expect(document.documentElement.getAttribute('data-theme')).toBe('light')
    expect(requests.slice(before)).toEqual([])
  })

  it('keeps the choice across sign-out', async () => {
    server.use(
      http.delete(sessionUrl, () => {
        signedIn = false
        return new HttpResponse(null, { status: 204 })
      }),
      http.get('/app-api/account/antiforgery', () =>
        HttpResponse.json({ token: 't', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
      ),
    )
    localStorage.setItem(themeStorageKey, 'dark')
    await renderApp('/')
    await screen.findByRole('heading', { level: 1, name: 'Home' })
    await findSignedIn()
    expect((within(await openAccountMenu()).getByRole('radio', { name: 'Dark' }) as HTMLInputElement).checked).toBe(true)

    await pressSignOut()

    await waitFor(() => expect(screen.queryByRole('button', { name: 'Account' })).toBeNull())
    // Signed out, the control is back in the header.
    expect((within(screen.getByRole('banner')).getByRole('radio', { name: 'Dark' }) as HTMLInputElement).checked).toBe(true)
    expect(localStorage.getItem(themeStorageKey)).toBe('dark')
    expect(document.documentElement.getAttribute('data-theme')).toBe('dark')
  })
})
