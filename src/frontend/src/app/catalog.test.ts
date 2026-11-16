import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import AppShell from './AppShell.vue'
import { createAppRouter } from './router'

const listUrl = '/app-api/bootstrap/catalog/cards'
const detailUrl = '/app-api/bootstrap/catalog/cards/:id'
const traceId = '00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01'

const bolt = {
  id: '6f1c1e4e-31a2-4d6c-9a49-6a2b1f0b7c11',
  name: 'Lightning Bolt',
  faceNames: ['Lightning Bolt'],
  featuredPrint: {
    id: '0c5a3f9e-8a4d-4b1c-9f63-2f0a3d7e5b21',
    setCode: 'lea',
    setName: 'Limited Edition Alpha',
    collectorNumber: '161',
    releasedAt: '1993-08-05',
    imageUri: 'https://cards.scryfall.io/normal/front/bolt.jpg',
  },
}
const fireIce = {
  id: '9b2d7c41-5e3f-4a8b-b1c6-7d8e9f0a1b2c',
  name: 'Fire // Ice',
  faceNames: ['Fire', 'Ice'],
  featuredPrint: null,
}

type ListRequest = { q: string | null; page: string | null }

const sessionUrl = '/app-api/account/session'
const userId = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'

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
)
const histories: RouterHistory[] = []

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
  vi.restoreAllMocks()
})
afterAll(() => server.close())

function page(data: unknown[], meta: { page?: number; hasMore?: boolean; query?: string | null } = {}) {
  return { data, meta: { page: 1, pageSize: 20, hasMore: false, query: null, ...meta } }
}

function problem(status: number, body: Record<string, unknown>) {
  return HttpResponse.json(
    { title: 'Problem', status, traceId, ...body },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

/** Serves a list response and records every list request's query state. */
function serveList(respond: (request: ListRequest) => Response | Promise<Response>) {
  const requests: ListRequest[] = []
  server.use(
    http.get(listUrl, ({ request }) => {
      const params = new URL(request.url).searchParams
      const entry = { q: params.get('q'), page: params.get('page') }
      requests.push(entry)
      return respond(entry)
    }),
  )
  return requests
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
  return `${window.location.pathname}${window.location.search}`
}

describe('catalog list route', () => {
  it('renders available results with stable-id links, query state, and pagination', async () => {
    const requests = serveList(() => HttpResponse.json(page([bolt, fireIce], { page: 2, hasMore: true, query: 'bolt' })))

    await renderApp('/catalog?q=bolt&page=2')

    const results = await screen.findByRole('list')
    expect(screen.getByRole('heading', { level: 1, name: 'Catalog' })).toBeTruthy()
    expect(screen.getByRole('heading', { level: 2, name: /Results/ }).textContent).toContain('Page 2')
    expect(screen.getByRole('status').textContent).toContain('Showing 2 cards for “bolt” on page 2.')
    expect(within(results).getByRole('link', { name: 'Lightning Bolt' }).getAttribute('href')).toBe(
      `/catalog/cards/${bolt.id}`,
    )
    expect(within(results).getByText('Fire // Ice', { selector: 'p' })).toBeTruthy()
    expect(within(results).getByText(/Limited Edition Alpha \(LEA\)/)).toBeTruthy()

    const pages = screen.getByRole('navigation', { name: 'Catalog pages' })
    expect(within(pages).getByRole('link', { name: 'Previous Page' }).getAttribute('href')).toBe('/catalog?q=bolt')
    expect(within(pages).getByRole('link', { name: 'Next Page' }).getAttribute('href')).toBe(
      '/catalog?q=bolt&page=3',
    )
    expect((screen.getByLabelText('Search card names') as HTMLInputElement).value).toBe('bolt')
    expect(requests).toEqual([{ q: 'bolt', page: '2' }])
    expect(screen.getByText(/This is a bootstrap probe/)).toBeTruthy()
    expect(document.body.textContent).not.toMatch(/migration (is )?complete/i)
    expect(document.title).toBe('Catalog · Grimoire')
  })

  it('reconstructs the same query state when the URL is refreshed', async () => {
    const requests = serveList(() => HttpResponse.json(page([bolt], { page: 3, query: 'bolt' })))

    await renderApp('/catalog?q=bolt&page=3')
    await screen.findByRole('link', { name: 'Lightning Bolt' })
    cleanup()

    await renderApp('/catalog?q=bolt&page=3')
    await screen.findByRole('link', { name: 'Lightning Bolt' })

    expect(requests).toEqual([
      { q: 'bolt', page: '3' },
      { q: 'bolt', page: '3' },
    ])
    expect((screen.getByLabelText('Search card names') as HTMLInputElement).value).toBe('bolt')
    expect(currentUrl()).toBe('/catalog?q=bolt&page=3')
  })

  it('writes search and paging to the URL and omits defaults', async () => {
    const requests = serveList(({ q }) =>
      HttpResponse.json(page(q ? [bolt] : [bolt, fireIce], { hasMore: true, query: q })),
    )

    await renderApp('/catalog')
    await screen.findByRole('link', { name: 'Fire // Ice' })

    await fireEvent.update(screen.getByLabelText('Search card names'), '  bolt  ')
    await fireEvent.click(screen.getByRole('button', { name: 'Search' }))
    await waitFor(() => expect(currentUrl()).toBe('/catalog?q=bolt'))
    await fireEvent.click(await screen.findByRole('link', { name: 'Next Page' }))
    expect(screen.queryByRole('link', { name: 'Fire // Ice' })).toBeNull()
    await waitFor(() => expect(currentUrl()).toBe('/catalog?q=bolt&page=2'))
    await screen.findByRole('link', { name: 'Previous Page' })
    // Pagination moves focus to the named results region.
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('region', { name: 'Catalog results' })))

    // A search that resets the page keeps focus in the search field.
    const search = screen.getByLabelText('Search card names')
    search.focus()
    await fireEvent.update(search, '   ')
    await fireEvent.click(screen.getByRole('button', { name: 'Search' }))
    await waitFor(() => expect(currentUrl()).toBe('/catalog'))
    await screen.findByRole('link', { name: 'Fire // Ice' })
    expect(document.activeElement).toBe(search)

    await waitFor(() => expect(requests).toHaveLength(4))
    expect(requests).toEqual([
      { q: null, page: null },
      { q: 'bolt', page: null },
      { q: 'bolt', page: '2' },
      { q: null, page: null },
    ])
  })

  it('does not arm the paging focus move for a modifier click that leaves the page', async () => {
    serveList(({ page: requested }) =>
      HttpResponse.json(page([bolt], { page: Number(requested ?? '1'), hasMore: true, query: 'bolt' })),
    )

    await renderApp('/catalog?q=bolt&page=2')
    const previous = await screen.findByRole('link', { name: 'Previous Page' })

    // A ctrl/cmd/shift click opens a new tab or window, so the router must not navigate here.
    for (const modifier of [{ ctrlKey: true }, { metaKey: true }, { shiftKey: true }]) {
      await fireEvent.click(previous, modifier)
    }
    expect(currentUrl()).toBe('/catalog?q=bolt&page=2')

    // A later search that resets the page keeps focus in the search field.
    const search = screen.getByLabelText('Search card names')
    search.focus()
    await fireEvent.click(screen.getByRole('button', { name: 'Search' }))
    await waitFor(() => expect(currentUrl()).toBe('/catalog?q=bolt'))
    await screen.findByRole('link', { name: 'Lightning Bolt' })
    expect(document.activeElement).toBe(search)
  })

  it('canonicalizes default and malformed query values without an extra request', async () => {
    const requests = serveList(() => HttpResponse.json(page([bolt])))

    await renderApp('/catalog?q=%20%20&page=1')
    await waitFor(() => expect(currentUrl()).toBe('/catalog'))
    await screen.findByRole('link', { name: 'Lightning Bolt' })

    cleanup()
    await renderApp('/catalog?page=zero')
    await waitFor(() => expect(currentUrl()).toBe('/catalog'))

    expect(requests).toEqual([
      { q: null, page: null },
      { q: null, page: null },
    ])
  })

  it('announces loading until the response arrives', async () => {
    let release: () => void = () => {}
    const gate = new Promise<void>((resolve) => {
      release = resolve
    })
    serveList(async () => {
      await gate
      return HttpResponse.json(page([bolt]))
    })

    await renderApp('/catalog')

    expect((await screen.findByRole('status')).textContent).toContain('Loading catalog…')
    expect(screen.getByRole('status').getAttribute('aria-live')).toBe('polite')
    release()
    await screen.findByRole('link', { name: 'Lightning Bolt' })
    expect(screen.getByRole('status').textContent).not.toContain('Loading')
  })

  it('renders an empty result as empty, not as unavailable', async () => {
    serveList(() => HttpResponse.json(page([], { query: 'zzz' })))

    await renderApp('/catalog?q=zzz')

    expect(await screen.findByRole('heading', { level: 2, name: 'No Cards Found' })).toBeTruthy()
    expect(screen.getByText(/No catalog card names match “zzz”/)).toBeTruthy()
    expect(screen.queryByRole('navigation', { name: 'Catalog pages' })).toBeNull()
  })

  it.each([
    ['absent', 'No Legacy Catalog Found', /Set ConnectionStrings:LegacyCatalog to a read-only connection.*inspect-legacy/],
    ['incompatible', 'Legacy Catalog Not Verified', /not verified for reads.*verification may be stale.*Run the inspect-legacy step/],
    ['not_ready', 'Catalog Import Not Complete', /no completed card import is recorded/],
  ])('explains the %s catalog state with a local action', async (catalogState, heading, body) => {
    serveList(() => problem(503, { type: 'urn:grimoire:problem:catalog-unavailable', catalogState }))

    await renderApp('/catalog')

    expect(await screen.findByRole('heading', { level: 2, name: heading })).toBeTruthy()
    expect(screen.getByText(body)).toBeTruthy()
    expect(screen.getByText(traceId)).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Check Again' })).toBeTruthy()
    expect(screen.queryByRole('heading', { name: /Results|No Cards Found/ })).toBeNull()
    expect(document.body.textContent).not.toMatch(/migration (is )?complete/i)
  })

  it('renders validation problems with the server message', async () => {
    const longQuery = 'x'.repeat(201)
    serveList(() =>
      problem(400, {
        type: 'urn:grimoire:problem:validation',
        errors: { q: ['Search text must be 200 characters or fewer.'] },
      }),
    )

    await renderApp(`/catalog?q=${longQuery}`)

    expect(await screen.findByRole('heading', { level: 2, name: 'Search Not Accepted' })).toBeTruthy()
    expect(screen.getByText('Search text must be 200 characters or fewer.')).toBeTruthy()
    expect(screen.getByRole('link', { name: 'Return To Catalog' }).getAttribute('href')).toBe('/catalog')
  })

  it('asks the user to sign in again when the catalog API answers 401', async () => {
    serveList(() => problem(401, { type: 'urn:grimoire:problem:unauthenticated' }))

    await renderApp('/catalog?q=bolt')

    expect(await screen.findByRole('heading', { level: 2, name: 'Sign In Required' })).toBeTruthy()
    expect(document.body.textContent).not.toMatch(/BootstrapPrincipal|bootstrap principal/i)
    expect(screen.queryByRole('button', { name: /Retry|Try Again/ })).toBeNull()
    const signIn = new URL(screen.getByRole('link', { name: 'Sign In' }).getAttribute('href') ?? '', window.location.origin)
    expect(signIn.pathname).toBe('/users/log-in')
    expect(signIn.searchParams.get('returnUrl')).toBe('/catalog?q=bolt')
    expect(signIn.searchParams.get('reason')).toBe('session-expired')
  })

  it('sends an anonymous browser to sign-in with a safe return path, without a catalog request', async () => {
    const requests = serveList(() => HttpResponse.json(page([bolt])))
    server.use(http.get(sessionUrl, () => HttpResponse.json({ authenticated: false, providers: [] })))

    await renderApp('/catalog?q=bolt')

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign In Or Create Your Account' })).toBeTruthy()
    const url = new URL(window.location.href)
    expect(url.pathname).toBe('/users/log-in')
    expect(url.searchParams.get('returnUrl')).toBe('/catalog?q=bolt')
    expect(url.searchParams.get('reason')).toBe('sign-in-required')
    expect(requests).toEqual([])
    expect(await screen.findByText('Sign in to open that page.')).toBeTruthy()
  })

  it('shows identity unavailable instead of redirecting, and retries in place', async () => {
    let gateOpen = false
    const requests = serveList(() => HttpResponse.json(page([bolt])))
    server.use(
      http.get(sessionUrl, () =>
        gateOpen
          ? HttpResponse.json({ authenticated: true, userId, email: null, recentAuthenticationExpiresAt: null, providers: [] })
          : problem(503, { type: 'urn:grimoire:problem:identity-unavailable' }),
      ),
    )

    await renderApp('/catalog')

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign-In Is Unavailable' })).toBeTruthy()
    expect(currentUrl()).toBe('/catalog')
    expect(requests).toEqual([])

    gateOpen = true
    await fireEvent.click(screen.getByRole('button', { name: 'Try Again' }))

    expect(await screen.findByRole('link', { name: 'Lightning Bolt' })).toBeTruthy()
    expect(currentUrl()).toBe('/catalog')
    expect(requests).toHaveLength(1)
  })

  it('replaces an unexpected error with results after a keyboard-operable retry', async () => {
    let fail = true
    serveList(() => (fail ? problem(500, { type: 'https://tools.ietf.org/html/rfc9110#section-15.6.1' }) : HttpResponse.json(page([bolt]))))

    await renderApp('/catalog')

    const retry = await screen.findByRole('button', { name: 'Retry' })
    expect(screen.getByRole('heading', { level: 2, name: 'Catalog Request Failed' })).toBeTruthy()
    expect(retry.getAttribute('type')).toBe('button')
    retry.focus()
    expect(document.activeElement).toBe(retry)

    fail = false
    await fireEvent.click(retry)

    await screen.findByRole('link', { name: 'Lightning Bolt' })
    expect(screen.queryByRole('heading', { name: 'Catalog Request Failed' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull()
    // The focused Retry button is gone; focus lands on the results, not the page body.
    expect(document.activeElement).toBe(screen.getByRole('region', { name: 'Catalog results' }))
  })

  it('keeps focus in the results region after Start Over replaces the empty state', async () => {
    serveList(({ q }) =>
      q === 'zzz' ? HttpResponse.json(page([], { query: 'zzz' })) : HttpResponse.json(page([bolt])),
    )

    await renderApp('/catalog?q=zzz')

    const startOver = await screen.findByRole('link', { name: 'Start Over' })
    startOver.focus()
    await fireEvent.click(startOver)

    await screen.findByRole('link', { name: 'Lightning Bolt' })
    expect(document.activeElement).toBe(screen.getByRole('region', { name: 'Catalog results' }))
  })

  it('treats a bare 404 on the list as an unexpected failure, not a missing card', async () => {
    serveList(() => problem(404, {}))

    await renderApp('/catalog')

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
      return next === 'ok' ? HttpResponse.json(page([bolt])) : HttpResponse.error()
    })

    await renderApp('/catalog')

    expect(await screen.findByRole('heading', { level: 2, name: 'Target Server Unreachable' })).toBeTruthy()
    const retry = screen.getByRole('button', { name: 'Retry' })
    retry.focus()

    await fireEvent.click(retry)
    await waitFor(() => expect(retry.textContent).toContain('Checking…'))
    expect(retry.isConnected).toBe(true)
    expect(document.activeElement).toBe(retry)
    expect(screen.getByRole('status').textContent).toContain('Checking the catalog again…')

    release()
    await waitFor(() => expect(retry.textContent).toContain('Retry'))
    expect(retry.isConnected).toBe(true)
    expect(document.activeElement).toBe(retry)
    expect(screen.getByRole('heading', { level: 2, name: 'Target Server Unreachable' })).toBeTruthy()

    await fireEvent.click(retry)
    await screen.findByRole('link', { name: 'Lightning Bolt' })
    expect(screen.queryByRole('heading', { name: 'Target Server Unreachable' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull()
  })

  it('renders an HTML shell returned for an API call as an error, not results', async () => {
    serveList(() => HttpResponse.html('<!doctype html><div id="app"></div>'))

    await renderApp('/catalog')

    expect(await screen.findByRole('heading', { level: 2, name: 'Catalog Request Failed' })).toBeTruthy()
    expect(screen.queryByRole('heading', { name: /Results|No Cards Found/ })).toBeNull()
  })
})

describe('catalog detail route', () => {
  it('loads a card by its stable id on direct load', async () => {
    let requestedId: unknown = null
    server.use(
      http.get(detailUrl, ({ params }) => {
        requestedId = params['id']
        return HttpResponse.json({
          ...bolt,
          featuredPrint: { ...bolt.featuredPrint, scryfallUri: 'https://scryfall.com/card/lea/161' },
        })
      }),
    )

    await renderApp(`/catalog/cards/${bolt.id}`)

    expect(await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })).toBeTruthy()
    expect(requestedId).toBe(bolt.id)
    expect(screen.getByRole('status').textContent?.trim()).toBe('Showing Lightning Bolt.')
    const faces = screen.getByRole('region', { name: 'Faces' })
    expect(within(faces).getByRole('listitem').textContent).toContain('Lightning Bolt')
    expect(screen.getByRole('heading', { level: 2, name: 'Featured Print' })).toBeTruthy()
    expect(screen.getByText(/Limited Edition Alpha \(LEA\)/)).toBeTruthy()
    expect(screen.getByText('161')).toBeTruthy()
    expect(screen.getByText('1993-08-05').getAttribute('datetime')).toBe('1993-08-05')
    expect(screen.getByRole('link', { name: 'View On Scryfall' }).getAttribute('href')).toBe(
      'https://scryfall.com/card/lea/161',
    )
    expect(screen.getByRole('img', { name: 'Lightning Bolt, Limited Edition Alpha printing' })).toBeTruthy()
    expect(document.title).toBe('Lightning Bolt · Grimoire')
  })

  it('renders all face names and a missing featured print honestly', async () => {
    server.use(http.get(detailUrl, () => HttpResponse.json(fireIce)))

    await renderApp(`/catalog/cards/${fireIce.id}`)

    await screen.findByRole('heading', { level: 1, name: 'Fire // Ice' })
    const faces = screen.getByRole('region', { name: 'Faces' })
    expect(within(faces).getAllByRole('listitem').map((item) => item.textContent?.trim())).toEqual(['Fire', 'Ice'])
    expect(screen.getByText('No featured print is recorded for this card.')).toBeTruthy()
  })

  it('does not link unsafe reference URLs', async () => {
    server.use(
      http.get(detailUrl, () =>
        HttpResponse.json({ ...bolt, featuredPrint: { ...bolt.featuredPrint, scryfallUri: 'javascript:alert(1)' } }),
      ),
    )

    await renderApp(`/catalog/cards/${bolt.id}`)

    await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })
    expect(screen.queryByRole('link', { name: 'View On Scryfall' })).toBeNull()
  })

  it('renders not-found for an unknown card id', async () => {
    server.use(http.get(detailUrl, () => problem(404, { type: 'urn:grimoire:problem:catalog-card-not-found' })))

    await renderApp(`/catalog/cards/${bolt.id}`)

    expect(await screen.findByRole('heading', { level: 2, name: 'Card Not Found' })).toBeTruthy()
    expect(screen.getByRole('heading', { level: 1, name: 'Card Detail' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull()
  })

  it('moves focus to the card heading after a successful detail retry', async () => {
    let fail = true
    server.use(
      http.get(detailUrl, () =>
        fail ? problem(500, {}) : HttpResponse.json(bolt),
      ),
    )

    await renderApp(`/catalog/cards/${bolt.id}`)

    const retry = await screen.findByRole('button', { name: 'Retry' })
    retry.focus()
    fail = false
    await fireEvent.click(retry)

    await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })
    expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1, name: 'Lightning Bolt' }))
  })

  it('renders catalog unavailability on the detail route', async () => {
    server.use(
      http.get(detailUrl, () =>
        problem(503, { type: 'urn:grimoire:problem:catalog-unavailable', catalogState: 'not_ready' }),
      ),
    )

    await renderApp(`/catalog/cards/${bolt.id}`)

    expect(await screen.findByRole('heading', { level: 2, name: 'Catalog Import Not Complete' })).toBeTruthy()
  })

  it('navigates from a result to its detail, focuses the page heading, and returns to the same list', async () => {
    const requests = serveList(() => HttpResponse.json(page([bolt], { page: 2, query: 'bolt' })))
    server.use(http.get(detailUrl, () => HttpResponse.json(bolt)))

    await renderApp('/catalog?q=bolt&page=2')
    await fireEvent.click(await screen.findByRole('link', { name: 'Lightning Bolt' }))

    const heading = await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })
    expect(currentUrl()).toBe(`/catalog/cards/${bolt.id}`)
    await waitFor(() => expect(document.activeElement).toBe(heading))

    const back = screen.getByRole('link', { name: 'Back To Catalog' })
    expect(back.getAttribute('href')).toBe('/catalog?q=bolt&page=2')
    await fireEvent.click(back)
    await waitFor(() => expect(currentUrl()).toBe('/catalog?q=bolt&page=2'))
    await waitFor(() =>
      expect(document.activeElement).toBe(screen.getByRole('heading', { level: 1, name: 'Catalog' })),
    )
    expect(requests.every((request) => request.q === 'bolt' && request.page === '2')).toBe(true)
  })

  it('links back to the unfiltered catalog on a direct detail load', async () => {
    server.use(http.get(detailUrl, () => HttpResponse.json(bolt)))

    await renderApp(`/catalog/cards/${bolt.id}`)

    await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })
    expect(screen.getByRole('link', { name: 'Back To Catalog' }).getAttribute('href')).toBe('/catalog')
  })
})

describe('browser storage', () => {
  it('stores no identity material in Web Storage or the URL across catalog flows', async () => {
    const setItem = vi.spyOn(Storage.prototype, 'setItem')
    serveList(() => HttpResponse.json(page([bolt], { query: 'bolt' })))
    server.use(http.get(detailUrl, () => HttpResponse.json(bolt)))

    await renderApp('/')
    await fireEvent.click(await screen.findByRole('link', { name: 'Open The Catalog Bootstrap Probe' }))
    await fireEvent.update(await screen.findByLabelText('Search card names'), 'bolt')
    await fireEvent.click(screen.getByRole('button', { name: 'Search' }))
    await waitFor(() => expect(currentUrl()).toBe('/catalog?q=bolt'))
    await fireEvent.click(await screen.findByRole('link', { name: 'Lightning Bolt' }))
    await screen.findByRole('heading', { level: 1, name: 'Lightning Bolt' })

    expect(setItem).not.toHaveBeenCalled()
    expect(localStorage.length).toBe(0)
    expect(sessionStorage.length).toBe(0)
    expect(document.cookie).toBe('')
    expect(window.location.hash).toBe('')
    expect(window.location.search).toBe('')
  })
})
