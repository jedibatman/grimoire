import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import type { GlossaryDetailResponse, GlossaryListResponse, GlossaryMechanicDetail, GlossaryMechanicSummary } from '@/api'

import AppShell from './AppShell.vue'
import { createAppRouter } from './router'
import { loadRouteViews } from './routeViews'
import { homeReadHandlers, openAccountMenu } from './shellTesting'

// Every rule text and example below is a synthetic placeholder; names and rule numbers only.
const listUrl = '/app-api/rules/mtg/mechanics'
const detailUrl = '/app-api/rules/mtg/mechanics/:id'
const traceId = '00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01'
const exampleCardId = '00000000-0000-4000-8000-000000000001'
const plainCardId = '00000000-0000-4000-8000-000000000002'

const rulesMeta = { state: 'available', rules_version: 'synthetic-1', effective_date: '2026-01-01', parser_version: 'structural-v2' } as const

function mechanic(overrides: Partial<GlossaryMechanicSummary> = {}): GlossaryMechanicSummary {
  return {
    id: 'flying',
    name: 'Flying',
    kind: 'keyword_ability',
    rule_number: '702.9',
    engine_status: 'implemented',
    parser_recognition: 'lowerable',
    catalog_keywords: ['Flying'],
    coverage: { covered: 120, total: 2900 },
    match: null,
    ...overrides,
  }
}

const landwalk = mechanic({
  id: 'landwalk',
  name: 'Landwalk',
  rule_number: '702.14',
  engine_status: 'partial',
  parser_recognition: 'recognized',
  catalog_keywords: ['Landwalk', 'Islandwalk'],
  coverage: null,
})
const investigate = mechanic({
  id: 'investigate',
  name: 'Investigate',
  kind: 'keyword_action',
  rule_number: '701.16',
  engine_status: 'no_capability_needed',
  catalog_keywords: ['Investigate'],
  coverage: { covered: 3, total: 13 },
})

function listBody(data: GlossaryMechanicSummary[], overrides: Partial<GlossaryListResponse['meta']> = {}): GlossaryListResponse {
  return { data, meta: { total_entries: data.length, rules: rulesMeta, coverage: { state: 'available' }, ...overrides } }
}

function emptyRules(state: 'no_ruleset' | 'no_text' | 'unavailable'): GlossaryListResponse {
  return listBody([], { rules: { state, rules_version: null, effective_date: null, parser_version: null }, coverage: { state: 'unavailable' } })
}

function detailMechanic(overrides: Partial<GlossaryMechanicDetail> = {}): GlossaryMechanicDetail {
  return {
    ...landwalk,
    rules: [
      { number: '702.14', depth: 0, text: 'Landwalk', examples: [] },
      {
        number: '702.14a',
        depth: 1,
        text: 'Placeholder text for the first subrule.\nPlaceholder continuation line.',
        examples: ['Example: Placeholder example text one.', 'Example: Placeholder example text two.'],
      },
      { number: '702.14b', depth: 1, text: 'Placeholder text for the second subrule.', examples: [] },
    ],
    capabilities: [
      { id: 'cap.synthetic-present', present: true },
      { id: 'cap.synthetic-missing', present: false },
    ],
    examples: {
      catalog_state: 'available',
      total: 2900,
      cards: [
        { id: exampleCardId, name: 'Placeholder Walker', type_line: 'Creature', mana_cost: '{1}{U}', thumbnail_uri: 'https://cards.scryfall.io/small/front/0/0/placeholder.jpg' },
        { id: plainCardId, name: 'Imageless Walker', type_line: 'Creature', mana_cost: null, thumbnail_uri: null },
      ],
    },
    ...overrides,
  }
}

function detailBody(data: GlossaryMechanicDetail = detailMechanic(), coverage: 'available' | 'unavailable' = 'available'): GlossaryDetailResponse {
  return { data, meta: { rules: rulesMeta, coverage: { state: coverage } } }
}

function problem(status: number, body: Record<string, unknown>) {
  return HttpResponse.json(
    { title: 'Problem', status, traceId, ...body },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

function notFound(rulesState: string) {
  return problem(404, { type: 'urn:grimoire:problem:mechanic-not-found', rulesState })
}

/** Every glossary request's query string, in order. */
let listRequests: string[] = []
let detailRequests: string[] = []

const server = setupServer(
  http.get('/app-api/account/session', () =>
    HttpResponse.json({
      authenticated: true,
      userId: '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a',
      email: 'reader@example.test',
      recentAuthenticationExpiresAt: null,
      providers: [],
    }),
  ),
  http.post('/app-api/analytics/events', () => new HttpResponse(null, { status: 204 })),
  ...homeReadHandlers(),
)
const histories: RouterHistory[] = []

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['glossary', 'glossary-mechanic', 'home', 'log-in'])
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
afterEach(() => {
  cleanup()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  listRequests = []
  detailRequests = []
})
afterAll(() => server.close())

function serveList(respond: (params: URLSearchParams) => Response | Promise<Response> = () => HttpResponse.json(listBody([mechanic(), landwalk]))) {
  server.use(
    http.get(listUrl, ({ request }) => {
      const params = new URL(request.url).searchParams
      listRequests.push(decodeURIComponent(params.toString()))
      return respond(params)
    }),
  )
}

function serveDetail(respond: (id: string) => Response | Promise<Response> = () => HttpResponse.json(detailBody())) {
  server.use(
    http.get(detailUrl, ({ params }) => {
      const id = String(params['id'])
      detailRequests.push(id)
      return respond(id)
    }),
  )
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

function currentUrl() {
  return decodeURIComponent(`${window.location.pathname}${window.location.search}`)
}

function status() {
  return screen.getByTestId('glossary-status').textContent?.trim() ?? ''
}

function held(): { promise: Promise<void>; release: () => void } {
  let release = () => {}
  const promise = new Promise<void>((resolve) => {
    release = resolve
  })
  return { promise, release }
}

function resultItems() {
  return document.querySelectorAll('.mechanic-results > li')
}

describe('glossary navigation', () => {
  it('shows a Glossary link first in the account menu, before Engine Coverage, and opens the list', async () => {
    serveList()
    await renderApp('/')
    const menu = await openAccountMenu()
    const link = within(menu).getByRole('link', { name: 'Glossary' })
    const names = within(menu)
      .getAllByRole('link')
      .map((item) => item.textContent?.trim())
    expect(names.indexOf('Glossary')).toBe(0)
    expect(names.indexOf('Engine Coverage')).toBe(1)
    expect(link.getAttribute('href')).toBe('/glossary')

    await fireEvent.click(link)
    expect(await screen.findByRole('heading', { level: 1, name: 'Glossary' })).toBeTruthy()
    await screen.findByRole('link', { name: 'Flying' })
    await waitFor(() => expect(document.title).toBe('Glossary · Grimoire'))
  })

  it('shows no Glossary link to an anonymous visitor and sends them to sign in', async () => {
    server.use(http.get('/app-api/account/session', () => HttpResponse.json({ authenticated: false, providers: [] })))
    const router = await renderApp('/')
    // Shown only once the session status says no one is signed in; the header's Sign In shows before that.
    await screen.findByRole('link', { name: 'Access Your Account' })
    // A signed-out visitor has no navigation and no account menu to open.
    expect(screen.queryByRole('navigation')).toBeNull()
    expect(screen.queryByRole('button', { name: 'Account' })).toBeNull()
    expect(screen.queryByRole('link', { name: 'Glossary' })).toBeNull()

    await router.push('/glossary')
    await waitFor(() => expect(window.location.pathname).toBe('/users/log-in'))
    expect(listRequests).toEqual([])
  })
})

describe('glossary list', () => {
  it('lists each mechanic with its kind, rule number, engine status, and coverage, and announces the count', async () => {
    serveList(() => HttpResponse.json(listBody([mechanic(), landwalk, investigate])))
    await renderApp('/glossary')
    await screen.findByRole('link', { name: 'Flying' })

    const items = [...resultItems()]
    expect(items).toHaveLength(3)
    const [flying, walk, action] = items as [HTMLElement, HTMLElement, HTMLElement]
    expect(within(flying).getByRole('link', { name: 'Flying' }).getAttribute('href')).toBe('/glossary/flying')
    expect(within(flying).getByText('Keyword ability')).toBeTruthy()
    expect(within(flying).getByText('702.9')).toBeTruthy()
    expect(within(flying).getByText('Implemented')).toBeTruthy()
    expect(within(flying).getByText('120 of 2,900 cards')).toBeTruthy()
    expect(within(walk).getByText('Partly implemented')).toBeTruthy()
    expect(within(walk).getByText('Coverage unknown')).toBeTruthy()
    expect(within(action).getByText('Keyword action')).toBeTruthy()
    expect(within(action).getByText('No engine support needed')).toBeTruthy()
    expect(within(flying).queryByText('Match')).toBeNull()

    const region = screen.getByRole('status')
    expect(region.getAttribute('aria-live')).toBe('polite')
    expect(status()).toBe('3 mechanics.')
    expect(screen.getByText('Rules edition synthetic-1, effective 2026-01-01')).toBeTruthy()
    expect(listRequests).toEqual([''])
  })

  it('shows Coverage unknown for every result when coverage is unavailable', async () => {
    serveList(() => HttpResponse.json(listBody([mechanic()], { coverage: { state: 'unavailable' } })))
    await renderApp('/glossary')
    await screen.findByRole('link', { name: 'Flying' })
    expect(within(resultItems()[0] as HTMLElement).getByText('Coverage unknown')).toBeTruthy()
  })

  it('debounces typing into one replaced URL change and one request, and shows what matched', async () => {
    serveList((params) =>
      HttpResponse.json(params.get('q') === 'fly' ? listBody([mechanic({ match: 'name' })]) : listBody([mechanic(), landwalk])),
    )
    await renderApp('/glossary')
    await screen.findByRole('link', { name: 'Flying' })
    const historyLength = window.history.length

    const input = screen.getByRole('searchbox', { name: 'Search mechanics' })
    await fireEvent.update(input, 'f')
    await fireEvent.update(input, 'fl')
    await fireEvent.update(input, 'fly')
    expect(currentUrl()).toBe('/glossary')

    await waitFor(() => expect(currentUrl()).toBe('/glossary?q=fly'))
    await waitFor(() => expect(status()).toBe('1 mechanic matches this search.'))
    expect(window.history.length).toBe(historyLength)
    expect(listRequests).toEqual(['', 'q=fly'])
    expect(screen.getByText('Matched the name')).toBeTruthy()
  })

  it('waits 300 milliseconds before writing the URL', async () => {
    serveList()
    await renderApp('/glossary')
    await screen.findByRole('link', { name: 'Flying' })
    const started = performance.now()
    await fireEvent.update(screen.getByRole('searchbox', { name: 'Search mechanics' }), 'walk')
    await waitFor(() => expect(currentUrl()).toBe('/glossary?q=walk'))
    expect(performance.now() - started).toBeGreaterThanOrEqual(290)
  })

  it('offers the kind as a native radio group and the status as a select, both in the URL and sent as engine_status', async () => {
    serveList((params) => HttpResponse.json(listBody(params.get('kind') === 'keyword_action' ? [investigate] : [mechanic(), landwalk])))
    await renderApp('/glossary')
    await screen.findByRole('link', { name: 'Flying' })
    const historyLength = window.history.length

    const kind = screen.getByRole('group', { name: 'Kind' })
    const radios = within(kind).getAllByRole('radio')
    expect(radios.map((radio) => (radio as HTMLInputElement).name)).toEqual(['kind', 'kind', 'kind'])
    expect(within(kind).getByRole('radio', { name: 'All' })).toHaveProperty('checked', true)

    await fireEvent.click(within(kind).getByRole('radio', { name: 'Keyword actions' }))
    await waitFor(() => expect(currentUrl()).toBe('/glossary?kind=keyword_action'))
    await screen.findByRole('link', { name: 'Investigate' })

    const select = screen.getByRole('combobox', { name: 'Engine status' })
    expect(within(select).getAllByRole('option').map((option) => option.textContent?.trim())).toEqual([
      'Any engine status',
      'Implemented',
      'Partly implemented',
      'No engine support needed',
      'Not implemented',
    ])
    await fireEvent.update(select, 'no_capability_needed')
    await waitFor(() => expect(currentUrl()).toBe('/glossary?kind=keyword_action&status=no_capability_needed'))
    await waitFor(() => expect(listRequests).toContain('kind=keyword_action&engine_status=no_capability_needed'))
    expect(listRequests.every((query) => !query.includes('status=') || query.includes('engine_status='))).toBe(true)
    expect(window.history.length).toBe(historyLength)
  })

  it('restores the search, kind, and status from a shared URL', async () => {
    serveList(() => HttpResponse.json(listBody([investigate])))
    await renderApp('/glossary?q=invest&kind=keyword_action&status=no_capability_needed')
    await screen.findByRole('link', { name: 'Investigate' })
    expect(screen.getByRole('searchbox', { name: 'Search mechanics' })).toHaveProperty('value', 'invest')
    expect(screen.getByRole('radio', { name: 'Keyword actions' })).toHaveProperty('checked', true)
    expect(screen.getByRole('combobox', { name: 'Engine status' })).toHaveProperty('value', 'no_capability_needed')
    expect(listRequests).toEqual(['q=invest&kind=keyword_action&engine_status=no_capability_needed'])
  })

  it('drops an unknown kind or status from the URL and never sends it', async () => {
    serveList()
    await renderApp('/glossary?kind=ability_word&status=supported&q=fly')
    await waitFor(() => expect(currentUrl()).toBe('/glossary?q=fly'))
    await screen.findByRole('link', { name: 'Flying' })
    expect(listRequests).toEqual(['q=fly'])
  })

  it('shows a validation message and sends no request while the search text is over 100 characters', async () => {
    serveList()
    await renderApp(`/glossary?q=${'a'.repeat(101)}`)
    expect(await screen.findByRole('heading', { level: 2, name: 'Search Text Too Long' })).toBeTruthy()
    expect(status()).toBe('The search text is too long.')
    const input = screen.getByRole('searchbox', { name: 'Search mechanics' })
    expect(input.getAttribute('aria-invalid')).toBe('true')
    expect(input.getAttribute('maxlength')).toBe('100')
    expect(input.getAttribute('aria-describedby')).toContain('glossary-search-error')
    expect(listRequests).toEqual([])

    await fireEvent.click(screen.getByRole('link', { name: 'Clear Search' }))
    await screen.findByRole('link', { name: 'Flying' })
    expect(listRequests).toEqual([''])
  })

  it('says when the counts are being prepared while the list loads', async () => {
    const gate = held()
    serveList(async () => {
      await gate.promise
      return HttpResponse.json(listBody([mechanic()]))
    })
    await renderApp('/glossary')
    await waitFor(() => expect(status()).toContain('coverage counts are prepared'))
    gate.release()
    await screen.findByRole('link', { name: 'Flying' })
    expect(status()).toBe('1 mechanic.')
  })

  for (const [state, heading, command] of [
    ['no_ruleset', 'No Rules Loaded', 'pnpm rules:ingest --file <name>'],
    ['no_text', 'Rules Text Not Loaded', 'pnpm rules:ingest --file <name>'],
    ['unavailable', 'Rules Not Set Up', 'migrate'],
  ] as const) {
    it(`replaces the results with the ${state} message and keeps the heading and controls`, async () => {
      serveList(() => HttpResponse.json(emptyRules(state)))
      await renderApp('/glossary?q=fly')
      const panel = await screen.findByTestId('glossary-problem')
      expect(within(panel).getByRole('heading', { level: 2, name: heading })).toBeTruthy()
      expect(panel.textContent).toContain(command)
      if (state !== 'unavailable') {
        expect(panel.textContent).toContain('hand-downloaded')
      }
      expect(screen.getByRole('heading', { level: 1, name: 'Glossary' })).toBeTruthy()
      expect(screen.getByRole('searchbox', { name: 'Search mechanics' })).toBeTruthy()
      expect(screen.getByRole('group', { name: 'Kind' })).toBeTruthy()
      expect(screen.getByRole('combobox', { name: 'Engine status' })).toBeTruthy()
      expect(resultItems()).toHaveLength(0)
      expect(status()).toBe(`${heading}.`)
    })
  }

  it('shows the empty-search state with a way to clear the search', async () => {
    serveList((params) => HttpResponse.json(listBody(params.get('q') ? [] : [mechanic()])))
    await renderApp('/glossary?q=zzz')
    expect(await screen.findByRole('heading', { level: 2, name: 'No Mechanics Found' })).toBeTruthy()
    expect(status()).toBe('No mechanics match this search.')
    await fireEvent.click(screen.getByRole('link', { name: 'Clear Search' }))
    await screen.findByRole('link', { name: 'Flying' })
    expect(currentUrl()).toBe('/glossary')
  })

  it('shows an unexpected error with a keyboard-operable retry that replaces it on success', async () => {
    let fail = true
    serveList(() => (fail ? problem(500, { type: 'about:blank' }) : HttpResponse.json(listBody([mechanic()]))))
    await renderApp('/glossary')
    expect(await screen.findByRole('heading', { level: 2, name: 'Glossary Could Not Be Shown' })).toBeTruthy()
    expect(status()).toBe('The glossary could not be shown.')
    const retry = screen.getByRole('button', { name: 'Retry' })
    expect(retry.tagName).toBe('BUTTON')
    fail = false
    retry.focus()
    await fireEvent.click(retry)
    await screen.findByRole('link', { name: 'Flying' })
    expect(screen.queryByRole('heading', { name: 'Glossary Could Not Be Shown' })).toBeNull()
  })

  it('hides a previous failure while the next search loads', async () => {
    const gate = held()
    serveList(async (params) => {
      if (params.get('kind') === null) {
        return problem(500, { type: 'about:blank' })
      }
      await gate.promise
      return HttpResponse.json(listBody([investigate]))
    })
    await renderApp('/glossary')
    expect(await screen.findByRole('heading', { level: 2, name: 'Glossary Could Not Be Shown' })).toBeTruthy()

    await fireEvent.click(screen.getByRole('radio', { name: 'Keyword actions' }))
    await waitFor(() => expect(status()).toBe('Loading the glossary…'))
    expect(screen.queryByRole('heading', { name: 'Glossary Could Not Be Shown' })).toBeNull()
    expect(screen.queryByTestId('glossary-problem')).toBeNull()
    gate.release()
    await screen.findByRole('link', { name: 'Investigate' })
  })

  it('offers Clear Search, not a link back to itself, when the server refuses the search', async () => {
    serveList((params) =>
      params.get('q') === 'bad' ? problem(400, { type: 'urn:grimoire:problem:validation', errors: { q: ['Placeholder refusal.'] } }) : HttpResponse.json(listBody([mechanic()])),
    )
    await renderApp('/glossary?q=bad')
    const panel = await screen.findByTestId('glossary-problem')
    expect(within(panel).getByRole('heading', { level: 2, name: 'Search Not Accepted' })).toBeTruthy()
    expect(within(panel).getByText('Placeholder refusal.')).toBeTruthy()
    expect(within(panel).queryByRole('link', { name: 'Back To The Glossary' })).toBeNull()
    await fireEvent.click(within(panel).getByRole('link', { name: 'Clear Search' }))
    await screen.findByRole('link', { name: 'Flying' })
    expect(currentUrl()).toBe('/glossary')
  })

  it('carries the list search into the detail and back', async () => {
    serveList()
    serveDetail()
    const router = await renderApp('/glossary?q=walk&kind=keyword_ability')
    const link = await screen.findByRole('link', { name: 'Landwalk' })
    expect(link.getAttribute('href')).toBe('/glossary/landwalk?q=walk&kind=keyword_ability')
    await fireEvent.click(link)
    await screen.findByRole('heading', { level: 1, name: 'Landwalk' })
    expect(screen.getByRole('link', { name: 'Back To The Glossary' }).getAttribute('href')).toBe('/glossary?q=walk&kind=keyword_ability')
    await router.back()
    await waitFor(() => expect(currentUrl()).toBe('/glossary?q=walk&kind=keyword_ability'))
  })
})

describe('glossary detail', () => {
  it('shows the mechanic: one level-one heading, facts, engine support, coverage, rules, and example cards', async () => {
    serveDetail()
    await renderApp('/glossary/landwalk')
    expect(await screen.findByRole('heading', { level: 1, name: 'Landwalk' })).toBeTruthy()
    expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1)
    expect(screen.getAllByRole('heading', { level: 2 }).map((heading) => heading.textContent?.trim())).toEqual([
      'Engine Support',
      'Coverage',
      'Rules',
      'Example Cards',
    ])
    expect(screen.getByText('Keyword ability')).toBeTruthy()
    expect(screen.getByText('Rules edition synthetic-1, effective 2026-01-01')).toBeTruthy()
    expect(screen.getByText('Partly implemented')).toBeTruthy()
    expect(screen.getByTestId('engine-status-explanation').textContent?.trim()).toBe(
      'The rules engine has some of the capabilities this mechanic needs, but not all of them.',
    )
    expect(screen.getByText('The card parser recognizes this keyword but cannot yet turn it into rules engine instructions.')).toBeTruthy()
    const capabilities = screen.getByText('cap.synthetic-present').closest('ul') as HTMLElement
    expect([...capabilities.querySelectorAll('li')].map((item) => item.textContent?.replace(/\s+/gu, ' ').trim())).toEqual([
      'cap.synthetic-present: Present',
      'cap.synthetic-missing: Missing',
    ])
    expect(screen.getByText('Coverage unknown')).toBeTruthy()
    await waitFor(() => expect(document.title).toBe('Landwalk · Glossary · Grimoire'))
    expect(detailRequests).toEqual(['landwalk'])
  })

  it('lists the rules in order, keeps continuation lines, and labels each example once without its prefix', async () => {
    serveDetail()
    await renderApp('/glossary/landwalk')
    await screen.findByRole('heading', { level: 1, name: 'Landwalk' })
    const rules = document.querySelector('.rule-list') as HTMLElement
    expect([...rules.querySelectorAll('.rule-number')].map((number) => number.textContent)).toEqual(['702.14', '702.14a', '702.14b'])
    const first = rules.querySelectorAll('.rule-text')[1] as HTMLElement
    expect(first.textContent).toBe('Placeholder text for the first subrule.\nPlaceholder continuation line.')
    expect(within(rules).getAllByText('Example')).toHaveLength(2)
    expect([...rules.querySelectorAll('.example-text')].map((text) => text.textContent?.trim())).toEqual([
      'Placeholder example text one.',
      'Placeholder example text two.',
    ])
    expect(rules.textContent).not.toContain('Example:')
  })

  it('links each example card to its catalog detail, and the browse link to the keyword-filtered catalog', async () => {
    serveDetail()
    await renderApp('/glossary/landwalk')
    const walker = await screen.findByRole('link', { name: 'Placeholder Walker' })
    expect(walker.getAttribute('href')).toBe(`/catalog/mtg/cards/${exampleCardId}`)
    expect(screen.getByRole('img', { name: 'Placeholder Walker' }).getAttribute('src')).toBe(
      'https://cards.scryfall.io/small/front/0/0/placeholder.jpg',
    )
    expect(screen.getByRole('link', { name: 'Imageless Walker' }).getAttribute('href')).toBe(`/catalog/mtg/cards/${plainCardId}`)
    expect(screen.getByText('No image')).toBeTruthy()
    const browse = screen.getByRole('link', { name: 'Browse all 2,900 cards in the catalog' })
    expect(decodeURIComponent(browse.getAttribute('href') ?? '')).toBe('/catalog/mtg/cards?keywords[]=Landwalk&keywords[]=Islandwalk')
  })

  it('labels no_capability_needed and says it marks no card as supported', async () => {
    serveDetail(() => HttpResponse.json(detailBody(detailMechanic({ ...investigate, capabilities: [] }))))
    await renderApp('/glossary/investigate')
    await screen.findByRole('heading', { level: 1, name: 'Investigate' })
    expect(screen.getByText('No engine support needed')).toBeTruthy()
    expect(screen.getByTestId('engine-status-explanation').textContent).toContain('does not mark any card as supported')
    expect(screen.getByText('No engine capability is tied to this mechanic.')).toBeTruthy()
    expect(screen.getByText('3 of 13 cards')).toBeTruthy()
  })

  it('renders markup-like rule text, examples, and names literally and adds no element', async () => {
    const markup = 'Placeholder <b>bold</b> & <img src="x" onerror="alert(1)"> text.'
    serveDetail(() =>
      HttpResponse.json(
        detailBody(
          detailMechanic({
            name: 'Placeholder <i>Name</i> & Co',
            rules: [{ number: '702.99a', depth: 1, text: markup, examples: [`Example: ${markup}`] }],
            examples: { catalog_state: 'available', total: 1, cards: [{ id: plainCardId, name: '<em>Card</em> & Co', type_line: null, mana_cost: null, thumbnail_uri: null }] },
          }),
        ),
      ),
    )
    await renderApp('/glossary/landwalk')
    expect(await screen.findByRole('heading', { level: 1, name: 'Placeholder <i>Name</i> & Co' })).toBeTruthy()
    const rules = document.querySelector('.rule-list') as HTMLElement
    expect(rules.querySelector('.rule-text')?.textContent).toBe(markup)
    expect(rules.querySelector('.example-text')?.textContent?.trim()).toBe(markup)
    expect(rules.querySelectorAll('b, img, i, em')).toHaveLength(0)
    expect(screen.getByRole('link', { name: '<em>Card</em> & Co' })).toBeTruthy()
    expect(document.querySelectorAll('main b, main i, main em, main img[src="x"]')).toHaveLength(0)
  })

  it('shows the catalog state in place of the example cards when the catalog is unavailable', async () => {
    serveDetail(() =>
      HttpResponse.json(detailBody(detailMechanic({ examples: { catalog_state: 'not_ready', total: null, cards: [] } }), 'unavailable')),
    )
    await renderApp('/glossary/landwalk')
    const state = await screen.findByTestId('glossary-catalog-state')
    expect(state.textContent).toContain('pnpm catalog:bootstrap')
    expect(screen.queryByRole('link', { name: /Browse all/u })).toBeNull()
    expect(screen.getByText('Coverage unknown')).toBeTruthy()

    cleanup()
    serveDetail(() => HttpResponse.json(detailBody(detailMechanic({ examples: { catalog_state: 'incompatible', total: null, cards: [] } }))))
    await renderApp('/glossary/landwalk')
    expect((await screen.findByTestId('glossary-catalog-state')).textContent).toContain('migrate')
  })

  for (const [state, heading, command] of [
    ['no_ruleset', 'No Rules Loaded', 'pnpm rules:ingest --file <name>'],
    ['no_text', 'Rules Text Not Loaded', 'pnpm rules:ingest --file <name>'],
    ['unavailable', 'Rules Not Set Up', 'migrate'],
  ] as const) {
    it(`shows the ${state} message for a 404 that carries it`, async () => {
      serveDetail(() => notFound(state))
      await renderApp('/glossary/flying')
      const panel = await screen.findByTestId('glossary-problem')
      expect(within(panel).getByRole('heading', { level: 2, name: heading })).toBeTruthy()
      expect(panel.textContent).toContain(command)
      expect(screen.getByRole('heading', { level: 1, name: 'Glossary' })).toBeTruthy()
      expect(document.querySelector('.rule-list')).toBeNull()
      expect(status()).toBe(`${heading}.`)
    })
  }

  it('shows the not-found state for an unknown identifier while rules are available', async () => {
    serveDetail(() => notFound('available'))
    await renderApp('/glossary/not-a-mechanic?q=walk&status=partial')
    const panel = await screen.findByTestId('glossary-problem')
    expect(within(panel).getByRole('heading', { level: 2, name: 'Mechanic Not Found' })).toBeTruthy()
    // Both ways back keep the list's search.
    for (const link of screen.getAllByRole('link', { name: 'Back To The Glossary' })) {
      expect(link.getAttribute('href')).toBe('/glossary?q=walk&status=partial')
    }
    expect(within(panel).getByRole('link', { name: 'Back To The Glossary' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Retry' })).toBeNull()
  })

  it('shows an unexpected error with a retry, and the loading state while the read waits', async () => {
    let fail = true
    const gate = held()
    serveDetail(async () => {
      await gate.promise
      return fail ? problem(500, { type: 'about:blank' }) : HttpResponse.json(detailBody())
    })
    await renderApp('/glossary/landwalk')
    await waitFor(() => expect(status()).toContain('coverage counts are prepared'))
    gate.release()
    expect(await screen.findByRole('heading', { level: 2, name: 'Glossary Could Not Be Shown' })).toBeTruthy()
    fail = false
    await fireEvent.click(screen.getByRole('button', { name: 'Retry' }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Landwalk' })).toBeTruthy()
  })
})
