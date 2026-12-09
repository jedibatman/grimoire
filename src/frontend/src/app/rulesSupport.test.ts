import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/vue'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'
import { createWebHistory, type RouterHistory } from 'vue-router'

import type { CatalogCardRulesSupport, CatalogGroupedPrints, CatalogIndividualPrint, CatalogOracleCardDetail } from '@/api'

import AppShell from './AppShell.vue'
import { card, face, grouped, individualPrint, print } from './catalogFixtures'
import { ownedCountsHandler } from './collectionFixtures'
import { createAppRouter } from './router'
import { loadRouteViews, loadShellSlots } from './routeViews'
import { homeReadHandlers, openAccountMenu } from './shellTesting'
import {
  cardList,
  cardSupport,
  faceReason,
  format,
  formatCounts,
  formats,
  formatSummary,
  listedCard,
  notSupportedSupport,
  provenance,
} from './rulesSupportFixtures'

const cardUrl = '/app-api/catalog/mtg/cards/:id'
const printsUrl = '/app-api/catalog/mtg/cards/:id/prints'
const printUrl = '/app-api/catalog/mtg/prints/:id'
const supportUrl = '/app-api/catalog/mtg/cards/:id/rules-support'
const formatsUrl = '/app-api/catalog/mtg/rules-support/formats'
const formatUrl = '/app-api/catalog/mtg/rules-support/formats/:format'
const cardsUrl = '/app-api/catalog/mtg/rules-support/formats/:format/cards'
const traceId = '00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01'

const boltId = '6f1c1e4e-31a2-4d6c-9a49-6a2b1f0b7c11'
const heraldId = '60000000-0000-4000-8000-000000000002'
const atraxaId = '7e6b9b59-cd68-4e3c-827b-38833c92d6eb'

const boltPrint = print({ id: 'print-lea' })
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
const cards: Record<string, CatalogOracleCardDetail> = {
  [boltId]: card({ featured_print_id: 'print-lea' }),
  [heraldId]: card({
    id: heraldId,
    name: 'Horizon Herald',
    face_names: ['Horizon Herald'],
    featured_print_id: 'print-herald',
    is_released: false,
    release_status: 'preview',
    card_faces: [face({ name: 'Horizon Herald', type_line: 'Creature — Human Scout' })],
  }),
}
const printGroups: Record<string, CatalogGroupedPrints> = { [boltId]: grouped([{ base: boltPrint }]), [heraldId]: grouped([{ base: heraldPrint }]) }
const printRecords: Record<string, CatalogIndividualPrint> = { 'print-lea': individualPrint(boltPrint), 'print-herald': individualPrint(heraldPrint) }

/** Every rules support request, as path and query, in order. */
let supportRequests: string[] = []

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
  http.get(cardUrl, ({ params }) => {
    const found = cards[String(params['id'])]
    return found ? HttpResponse.json({ data: found }) : problem(404, { type: 'urn:grimoire:problem:catalog-card-not-found' })
  }),
  http.get(printsUrl, ({ params }) => HttpResponse.json({ data: printGroups[String(params['id'])] })),
  http.get(printUrl, ({ params }) => HttpResponse.json({ data: printRecords[String(params['id'])] })),
  ...homeReadHandlers(),
  // The collection's extras read the owner's counts on a signed-in catalog page.
  ownedCountsHandler(),
)
const histories: RouterHistory[] = []

// Every lazy module these tests render, loaded while Vitest collects this file, outside every test
// and hook time budget (see loadRouteViews).
await loadRouteViews(['catalog-card', 'home', 'rules-support', 'rules-support-format'])
await loadShellSlots()
beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
  window.scrollTo = () => {}
})
afterEach(() => {
  cleanup()
  histories.splice(0).forEach((history) => history.destroy())
  server.resetHandlers()
  supportRequests = []
})
afterAll(() => server.close())

function problem(status: number, body: Record<string, unknown>) {
  return HttpResponse.json(
    { title: 'Problem', status, traceId, ...body },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

function unavailable(reason: string) {
  return problem(503, { type: 'urn:grimoire:problem:rules-support-unavailable', reason })
}

function catalogUnavailable(catalogState: string) {
  return problem(503, { type: 'urn:grimoire:problem:catalog-unavailable', catalogState })
}

function record(request: Request): void {
  const url = new URL(request.url)
  supportRequests.push(decodeURIComponent(`${url.pathname}${url.search}`))
}

/** Answers the card rules support read with `respond`. */
function serveCardSupport(respond: () => Response | Promise<Response>) {
  server.use(
    http.get(supportUrl, ({ request }) => {
      record(request)
      return respond()
    }),
  )
}

function serveSupport(support: CatalogCardRulesSupport) {
  serveCardSupport(() => HttpResponse.json({ data: support }))
}

/** Answers the overview, the format read, and the card list. */
function serveFormats(
  respond: {
    overview?: () => Response | Promise<Response>
    format?: () => Response | Promise<Response>
    cards?: (url: URL) => Response | Promise<Response>
  } = {},
) {
  server.use(
    http.get(formatsUrl, ({ request }) => {
      record(request)
      return respond.overview ? respond.overview() : HttpResponse.json({ data: formats() })
    }),
    http.get(formatUrl, ({ request }) => {
      record(request)
      return respond.format ? respond.format() : HttpResponse.json({ data: format() })
    }),
    http.get(cardsUrl, ({ request }) => {
      record(request)
      return respond.cards ? respond.cards(new URL(request.url)) : HttpResponse.json(cardList())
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
  return decodeURIComponent(`${window.location.pathname}${window.location.search}${window.location.hash}`)
}

function catalogStatus() {
  return document.querySelector('.catalog-status')?.textContent?.trim() ?? ''
}

async function region() {
  return screen.findByRole('region', { name: 'Engine Coverage' })
}

/** True when `first` comes before `second` in the document. */
function precedes(first: Element, second: Element): boolean {
  return (first.compareDocumentPosition(second) & Node.DOCUMENT_POSITION_FOLLOWING) !== 0
}

function held(): { promise: Promise<void>; release: () => void } {
  let release = () => {}
  const promise = new Promise<void>((resolve) => {
    release = resolve
  })
  return { promise, release }
}

describe('rules support navigation', () => {
  it('shows an Engine Coverage link in the account menu, after Glossary and before API Docs, and opens the overview', async () => {
    serveFormats()
    await renderApp('/')

    const menu = await openAccountMenu()
    const link = within(menu).getByRole('link', { name: 'Engine Coverage' })
    const names = within(menu)
      .getAllByRole('link')
      .map((item) => item.textContent?.trim())
    expect(names.indexOf('Engine Coverage')).toBe(names.indexOf('Glossary') + 1)
    expect(names.indexOf('Engine Coverage')).toBe(names.indexOf('API Docs') - 1)
    expect(link.getAttribute('href')).toBe('/catalog/mtg/rules-support')

    await fireEvent.click(link)
    expect(await screen.findByRole('heading', { level: 1, name: 'Engine Coverage' })).toBeTruthy()
    await waitFor(() => expect(document.title).toBe('Engine Coverage · Grimoire'))
  })

  it('shows no Engine Coverage link to an anonymous visitor', async () => {
    server.use(http.get('/app-api/account/session', () => HttpResponse.json({ authenticated: false, providers: [] })))
    await renderApp('/')
    // Shown only once the session status says no one is signed in; the header's Sign In shows before that.
    await screen.findByRole('link', { name: 'Access Your Account' })
    // A signed-out visitor has no navigation and no account menu to open.
    expect(screen.queryByRole('navigation')).toBeNull()
    expect(screen.queryByRole('button', { name: 'Account' })).toBeNull()
    expect(screen.queryByRole('link', { name: 'Engine Coverage' })).toBeNull()
  })
})

describe('rules support on the card detail', () => {
  it('reads a covered card: the badge links to the region, which says covered and lists no blockers', async () => {
    serveSupport(cardSupport())
    await renderApp(`/catalog/mtg/cards/${boltId}`)

    const badge = await screen.findByRole('link', { name: 'Engine: Covered' })
    expect(badge.getAttribute('href')).toBe('#rules-support')
    const section = await region()
    expect(section.id).toBe('rules-support')
    expect(section.getAttribute('tabindex')).toBe('-1')
    expect(within(section).getByText('This card is covered: the rules engine can play it in a playtest.')).toBeTruthy()
    expect(within(section).getByText('Covered')).toBeTruthy()
    expect(within(section).getByText('oracle-parser-2')).toBeTruthy()
    expect(within(section).queryByRole('heading', { name: 'Blockers' })).toBeNull()
    expect(supportRequests).toEqual([`/app-api/catalog/mtg/cards/${boltId}/rules-support`])
  })

  it('reads a verified card: covered and also confirmed by a hand-written check', async () => {
    serveSupport(cardSupport({ tier: 'verified' }))
    await renderApp(`/catalog/mtg/cards/${boltId}`)

    expect(await screen.findByRole('link', { name: 'Engine: Verified' })).toBeTruthy()
    const section = await region()
    expect(
      within(section).getByText(
        'This card is covered: the rules engine can play it in a playtest, and a hand-written check also confirms it.',
      ),
    ).toBeTruthy()
  })

  it('reads why a card is not supported: the capability by name, the unmapped span quoted, each with its stable id', async () => {
    serveSupport(notSupportedSupport())
    await renderApp(`/catalog/mtg/cards/${boltId}`)

    expect(await screen.findByRole('link', { name: 'Engine: Not Supported' })).toBeTruthy()
    const section = await region()
    expect(within(section).getByText('Partial: the parser read some of the text')).toBeTruthy()
    expect(within(section).getByText("The parser does not fully understand this card's text")).toBeTruthy()
    // The region's groups are headed divs, not nested region landmarks.
    expect(within(section).queryAllByRole('region')).toEqual([])
    const blockers = within(section).getByRole('heading', { level: 3, name: 'Blockers' }).parentElement as HTMLElement
    expect(within(blockers).getAllByRole('listitem').map((item) => item.textContent?.replace(/\s+/gu, ' ').trim())).toEqual([
      'Trample (Rule 702.19)',
      'Text the parser does not understand yet',
    ])

    const capability = document.getElementById('rules-support-face-0-reason-0')
    const span = document.getElementById('rules-support-face-0-reason-1')
    expect(capability?.textContent).toContain('Recognized, but the engine cannot run it yet')
    expect(capability?.textContent).toContain('Trample')
    expect(capability?.querySelector('q')?.textContent).toBe('Trample')
    expect(span?.textContent).toContain('Text the parser does not understand yet')
    expect(span?.querySelector('q')?.textContent).toBe('When this enters, draw a card.')
    expect(section.contains(capability)).toBe(true)
  })

  it('lists reasons under each face name on a multi-face card', async () => {
    serveSupport(
      cardSupport({
        tier: 'not_supported',
        outcome: 'failed',
        faces: [
          { index: 0, name: 'Fire', reasons: [faceReason({ code: 'unsupported_layout', label: 'The parser does not handle this card layout yet' })] },
          { index: 1, name: 'Ice', reasons: [faceReason({ code: 'unsupported_layout', label: 'The parser does not handle this card layout yet' })] },
        ],
      }),
    )
    await renderApp(`/catalog/mtg/cards/${boltId}`)

    const section = await region()
    expect(await within(section).findByRole('heading', { level: 3, name: 'Fire' })).toBeTruthy()
    expect(within(section).getByRole('heading', { level: 3, name: 'Ice' }).id).toBe('rules-support-title-face-1')
    expect(section.querySelectorAll('[id^="rules-support-face-"]')).toHaveLength(2)
    expect(document.getElementById('rules-support-face-1-reason-0')?.textContent).toContain('layout')
  })

  it('gives a stale card and a not-assessed card a fixed explanation and no reasons', async () => {
    serveSupport(cardSupport({ tier: 'not_supported', assessment: 'stale', outcome: null, faces: [] }))
    await renderApp(`/catalog/mtg/cards/${boltId}`)
    let section = await region()
    await within(section).findByText(/its text changed after the rules support manifest was generated/u)
    expect(within(section).queryByRole('heading', { level: 3 })).toBeNull()
    expect(within(section).queryByText(/Parser outcome/u)).toBeNull()
    cleanup()

    serveSupport(
      cardSupport({ tier: 'not_supported', assessment: 'not_assessed', not_assessed_reason: 'not_in_seed', outcome: null, faces: [] }),
    )
    await renderApp(`/catalog/mtg/cards/${boltId}`)
    section = await region()
    await within(section).findByText(/no entry for it yet/u)
    expect(within(section).queryByRole('heading', { level: 3 })).toBeNull()
  })

  it('moves focus to the region without a route change when the badge is activated', async () => {
    serveSupport(cardSupport())
    const router = await renderApp(`/catalog/mtg/cards/${boltId}`)
    const badge = await screen.findByRole('link', { name: 'Engine: Covered' })
    const before = router.currentRoute.value.fullPath

    const event = new MouseEvent('click', { bubbles: true, cancelable: true, button: 0 })
    badge.dispatchEvent(event)

    expect(event.defaultPrevented).toBe(true)
    expect(document.activeElement).toBe(await region())
    expect(router.currentRoute.value.fullPath).toBe(before)
    expect(currentUrl()).toBe(`/catalog/mtg/cards/${boltId}`)
  })

  it('shows the region loading with aria-busy and no badge until support answers', async () => {
    const gate = held()
    serveCardSupport(async () => {
      await gate.promise
      return HttpResponse.json({ data: cardSupport() })
    })
    await renderApp(`/catalog/mtg/cards/${boltId}`)

    const section = await region()
    expect(section.getAttribute('aria-busy')).toBe('true')
    await waitFor(() => expect(within(section).getByRole('status').textContent?.trim()).toBe('Loading engine coverage…'))
    expect(screen.queryByRole('link', { name: /^Engine:/u })).toBeNull()
    // The rest of the page does not wait for rules support.
    expect(screen.getByRole('region', { name: 'Legality' })).toBeTruthy()

    gate.release()
    expect(await screen.findByRole('link', { name: 'Engine: Covered' })).toBeTruthy()
    await waitFor(() => expect(section.getAttribute('aria-busy')).toBe('false'))
  })

  it('renders the detail in full with no badge when support is unavailable, and the region explains why', async () => {
    serveCardSupport(() => unavailable('manifest_missing'))
    await renderApp(`/catalog/mtg/cards/${boltId}`)

    const section = await region()
    await within(section).findByText('Engine Coverage Not Found')
    expect(within(section).getByText(/Catalog:SeedDirectory/u)).toBeTruthy()
    expect(within(section).queryByRole('button')).toBeNull()
    expect(screen.queryByRole('link', { name: /^Engine:/u })).toBeNull()
    expect(screen.getByRole('heading', { level: 1, name: 'Lightning Bolt' })).toBeTruthy()
    expect(screen.getByRole('region', { name: 'Legality' })).toBeTruthy()
    expect(screen.getByRole('region', { name: 'Prints' })).toBeTruthy()
    expect(catalogStatus()).toBe('Showing Lightning Bolt.')
  })

  it('announces a failure, the retry, and a failed retry in the region status', async () => {
    const gate = held()
    let calls = 0
    serveCardSupport(async () => {
      calls += 1
      if (calls === 2) {
        await gate.promise
      }
      return problem(500, { type: 'about:blank' })
    })
    await renderApp(`/catalog/mtg/cards/${boltId}`)

    const section = await region()
    const status = within(section).getByRole('status')
    await waitFor(() => expect(status.textContent?.trim()).toBe('Engine Coverage Not Loaded'))
    expect(within(section).getByText('Engine coverage for this card could not be loaded. The rest of the page is unaffected.')).toBeTruthy()
    await fireEvent.click(within(section).getByRole('button', { name: 'Retry' }))
    await waitFor(() => expect(status.textContent?.trim()).toBe('Checking engine coverage again…'))
    gate.release()
    await waitFor(() => expect(status.textContent?.trim()).toBe('Engine Coverage Not Loaded'))
    expect(within(section).getByRole('status')).toBe(status)
    expect(calls).toBe(2)
  })

  it('mounts the region status empty and fills it afterwards when support failed before the region mounted', async () => {
    const supportAnswered = held()
    server.use(
      http.get(cardUrl, async () => {
        // The card answers only after rules support has already failed.
        await supportAnswered.promise
        await new Promise((resolve) => setTimeout(resolve, 20))
        return HttpResponse.json({ data: cards[boltId] })
      }),
    )
    serveCardSupport(() => {
      supportAnswered.release()
      return unavailable('manifest_missing')
    })
    // Record the status element's text at the moment it enters the document.
    let textAtMount: string | null = null
    const observer = new MutationObserver(() => {
      const status = document.querySelector('#rules-support [role="status"]')
      if (status && textAtMount === null) {
        textAtMount = status.textContent?.trim() ?? ''
      }
    })
    observer.observe(document.body, { childList: true, subtree: true })
    try {
      await renderApp(`/catalog/mtg/cards/${boltId}`)
      const section = await region()
      await waitFor(() => expect(within(section).getByRole('status').textContent?.trim()).toBe('Engine Coverage Not Found'))
    } finally {
      observer.disconnect()
    }
    expect(textAtMount).toBe('')
  })

  it('announces why support is unavailable in the region status', async () => {
    serveCardSupport(() => unavailable('snapshot_failed'))
    await renderApp(`/catalog/mtg/cards/${boltId}`)

    const section = await region()
    await waitFor(() => expect(within(section).getByRole('status').textContent?.trim()).toBe('Counts Not Prepared'))
  })

  it('starts the rules support read beside the card instead of after it, with one request for badge and region', async () => {
    const supportAsked = held()
    server.use(
      http.get(cardUrl, async () => {
        // The card answers only once rules support has been asked for.
        await supportAsked.promise
        return HttpResponse.json({ data: cards[boltId] })
      }),
    )
    serveCardSupport(() => {
      supportAsked.release()
      return HttpResponse.json({ data: cardSupport() })
    })
    await renderApp(`/catalog/mtg/cards/${boltId}`)

    expect(await screen.findByRole('link', { name: 'Engine: Covered' })).toBeTruthy()
    await region()
    expect(supportRequests).toEqual([`/app-api/catalog/mtg/cards/${boltId}/rules-support`])
  })

  it('shows an error with a retry in the region only, and the retry loads support', async () => {
    let calls = 0
    serveCardSupport(() => {
      calls += 1
      return calls === 1 ? problem(500, { type: 'about:blank' }) : HttpResponse.json({ data: cardSupport() })
    })
    await renderApp(`/catalog/mtg/cards/${boltId}`)

    const section = await region()
    await within(section).findByText('Engine Coverage Not Loaded')
    expect(screen.getByRole('region', { name: 'Prints' })).toBeTruthy()
    const retry = within(section).getByRole('button', { name: 'Retry' })
    retry.focus()
    await fireEvent.click(retry)

    expect(await screen.findByRole('link', { name: 'Engine: Covered' })).toBeTruthy()
    await waitFor(() => expect(document.activeElement).toBe(section))
    expect(calls).toBe(2)
  })

  it('places the region after the detail grid and before Prints', async () => {
    serveSupport(cardSupport())
    await renderApp(`/catalog/mtg/cards/${boltId}`)

    const section = await region()
    const legality = screen.getByRole('region', { name: 'Legality' })
    const prints = screen.getByRole('region', { name: 'Prints' })
    expect(precedes(legality, section)).toBe(true)
    expect(legality.parentElement?.contains(section)).toBe(false)
    expect(precedes(section, prints)).toBe(true)
  })

  it('places the region after Release Pending on a card with no released gameplay print', async () => {
    serveSupport(cardSupport({ oracle_card_id: heraldId, name: 'Horizon Herald', tier: 'not_supported', assessment: 'not_assessed', not_assessed_reason: 'not_in_seed', outcome: null, faces: [] }))
    await renderApp(`/catalog/mtg/cards/${heraldId}`)

    const section = await region()
    const pending = screen.getByRole('region', { name: 'Release Pending' })
    expect(screen.queryByRole('region', { name: 'Legality' })).toBeNull()
    expect(precedes(pending, section)).toBe(true)
    expect(pending.nextElementSibling).toBe(section)
    expect(await screen.findByRole('link', { name: 'Engine: Not Supported' })).toBeTruthy()
  })

  it('shows the badge on the print detail, read by the print’s Oracle card', async () => {
    serveSupport(cardSupport({ tier: 'verified' }))
    await renderApp('/catalog/mtg/prints/print-lea')

    expect(await screen.findByRole('link', { name: 'Engine: Verified' })).toBeTruthy()
    expect(supportRequests).toEqual([`/app-api/catalog/mtg/cards/${boltId}/rules-support`])
  })
})

describe('rules support overview', () => {
  it('shows the provenance and each format with its percentage, counts, and blocker links', async () => {
    serveFormats({
      overview: () =>
        HttpResponse.json({
          data: formats([
            formatSummary(),
            formatSummary({ ...formatCounts({ key: 'standard', label: 'Standard', legal_cards: 0, covered_cards: 0, verified_cards: 0, not_supported_cards: 0, not_assessed_cards: 0 }), top_capability_blockers: [], top_other_blockers: [] }),
          ]),
        }),
    })
    await renderApp('/catalog/mtg/rules-support')

    const commander = await screen.findByRole('article', { name: 'Commander' })
    expect(screen.getByText('Parser oracle-parser-2 · Catalog data as of Nov 20, 2026')).toBeTruthy()
    expect(screen.getAllByRole('article').map((article) => within(article).getByRole('heading', { level: 2 }).textContent?.trim())).toEqual([
      'Commander',
      'Standard',
    ])
    expect(within(commander).getByRole('link', { name: 'Commander' }).getAttribute('href')).toBe('/catalog/mtg/rules-support/commander')
    expect(within(commander).getByText(/14\.4%/u)).toBeTruthy()
    expect(within(commander).getByText(/11 verified/u)).toBeTruthy()
    expect(commander.querySelector('.share-bar')?.getAttribute('aria-hidden')).toBe('true')

    const countLinks = within(commander.querySelector('dl') as HTMLElement).getAllByRole('link')
    expect(countLinks.map((link) => [link.getAttribute('aria-label'), decodeURIComponent(link.getAttribute('href') ?? '')])).toEqual([
      ['14 covered Commander cards', '/catalog/mtg/rules-support/commander?status=covered'],
      ['11 verified Commander cards', '/catalog/mtg/rules-support/commander?status=verified'],
      ['42 not supported Commander cards', '/catalog/mtg/rules-support/commander'],
      ['0 stale Commander cards', '/catalog/mtg/rules-support/commander?status=stale'],
      ['41 not assessed Commander cards', '/catalog/mtg/rules-support/commander?status=not_assessed'],
    ])
    // Legal is a count, not a link.
    expect(within(commander).getByText('97')).toBeTruthy()

    expect(within(commander).getByRole('heading', { level: 3, name: 'Top missing capabilities' })).toBeTruthy()
    expect(decodeURIComponent(within(commander).getByRole('link', { name: 'Lifelink' }).getAttribute('href') ?? '')).toBe(
      '/catalog/mtg/rules-support/commander?blocker=capability:cap.lifelink',
    )
    expect(within(commander).getByRole('heading', { level: 3, name: 'Other top blockers' })).toBeTruthy()
    expect(within(commander).getByRole('link', { name: 'Text the parser does not understand yet' })).toBeTruthy()

    const standard = screen.getByRole('article', { name: 'Standard' })
    expect(within(standard).getByText('—')).toBeTruthy()
    expect(within(standard).getByText('No missing capabilities.')).toBeTruthy()
    expect(catalogStatus()).toBe('Showing engine coverage for 2 formats.')
  })

  it('says the counts may take a moment while loading', async () => {
    const gate = held()
    serveFormats({
      overview: async () => {
        await gate.promise
        return HttpResponse.json({ data: formats() })
      },
    })
    await renderApp('/catalog/mtg/rules-support')

    await waitFor(() => expect(catalogStatus()).toBe('Loading engine coverage… The counts may take a moment to prepare.'))
    gate.release()
    expect(await screen.findByRole('article', { name: 'Commander' })).toBeTruthy()
  })

  it.each([
    ['absent', 'Catalog Not Set Up'],
    ['incompatible', 'Catalog Not Readable'],
    ['not_ready', 'Catalog Not Imported Yet'],
  ])('shows the catalog %s state', async (catalogState, heading) => {
    serveFormats({ overview: () => catalogUnavailable(catalogState) })
    await renderApp('/catalog/mtg/rules-support')

    expect(await screen.findByRole('heading', { level: 2, name: heading })).toBeTruthy()
  })

  it.each([
    ['manifest_version_mismatch', 'Engine Coverage Out Of Date', /Rebuild the image/u],
    ['manifest_missing', 'Engine Coverage Not Found', /Catalog:SeedDirectory/u],
    ['manifest_malformed', 'Engine Coverage Not Readable', /Catalog:SeedDirectory/u],
  ])('explains %s without a retry', async (reason, heading, body) => {
    serveFormats({ overview: () => unavailable(reason) })
    await renderApp('/catalog/mtg/rules-support')

    const title = await screen.findByRole('heading', { level: 2, name: heading })
    const panel = title.closest('section') as HTMLElement
    expect(within(panel).getByText(body)).toBeTruthy()
    expect(within(panel).queryByRole('button')).toBeNull()
  })

  it('explains a failed snapshot build, makes no request on focus or reconnect, and retries on request', async () => {
    let calls = 0
    serveFormats({
      overview: () => {
        calls += 1
        return calls === 1 ? unavailable('snapshot_failed') : HttpResponse.json({ data: formats() })
      },
    })
    await renderApp('/catalog/mtg/rules-support')

    expect(await screen.findByRole('heading', { level: 2, name: 'Counts Not Prepared' })).toBeTruthy()
    expect(screen.getByText(/could not prepare the engine coverage counts/u)).toBeTruthy()
    window.dispatchEvent(new Event('focus'))
    window.dispatchEvent(new Event('visibilitychange'))
    window.dispatchEvent(new Event('offline'))
    window.dispatchEvent(new Event('online'))
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(calls).toBe(1)

    const retry = screen.getByRole('button', { name: 'Try Again' })
    retry.focus()
    await fireEvent.keyDown(retry, { key: 'Enter' })
    await fireEvent.click(retry)
    expect(await screen.findByRole('article', { name: 'Commander' })).toBeTruthy()
    expect(calls).toBe(2)
  })

  it('shows an unexpected error with a retry', async () => {
    let calls = 0
    const gate = held()
    serveFormats({
      overview: async () => {
        calls += 1
        if (calls === 1) {
          return problem(500, { type: 'about:blank' })
        }
        await gate.promise
        return HttpResponse.json({ data: formats() })
      },
    })
    await renderApp('/catalog/mtg/rules-support')

    expect(await screen.findByRole('heading', { level: 2, name: 'Engine Coverage Request Failed' })).toBeTruthy()
    expect(screen.getByText('Engine coverage could not be loaded. This is usually temporary.')).toBeTruthy()
    expect(catalogStatus()).toBe('Engine coverage could not be shown.')
    await fireEvent.click(screen.getByRole('button', { name: 'Retry' }))
    await waitFor(() => expect(catalogStatus()).toBe('Checking engine coverage again…'))
    gate.release()
    expect(await screen.findByRole('article', { name: 'Commander' })).toBeTruthy()
  })
})

describe('rules support format page', () => {
  const commanderPath = '/catalog/mtg/rules-support/commander'
  const formatRequest = '/app-api/catalog/mtg/rules-support/formats/commander'
  const cardsRequest = `${formatRequest}/cards`

  it('shows the counts, both blocker groups with rule numbers, status links, and the card list', async () => {
    serveFormats({
      cards: () =>
        HttpResponse.json(
          cardList([listedCard(), listedCard({ oracle_card_id: boltId, name: 'Lightning Bolt', tier: 'verified', blockers: [] })], {
            total_entries: 42,
            total_pages: 3,
            has_more: true,
            next_page: 2,
          }),
        ),
    })
    await renderApp(commanderPath)

    expect(await screen.findByRole('heading', { level: 1, name: 'Commander Engine Coverage' })).toBeTruthy()
    await waitFor(() => expect(document.title).toBe('Commander Engine Coverage · Grimoire'))
    const counts = screen.getByRole('region', { name: 'Counts' })
    expect(within(counts).getByText(/14\.4%/u)).toBeTruthy()

    const capabilities = screen.getByRole('region', { name: 'Missing Capabilities' })
    expect(within(capabilities).getAllByRole('listitem').map((item) => item.textContent?.replace(/\s+/gu, ' ').trim())).toEqual([
      'Lifelink 2 cards · Rule 702.15',
      'Deathtouch 1 card · Rule 702.2',
    ])
    const others = screen.getByRole('region', { name: 'Other Blockers' })
    expect(within(others).getAllByRole('listitem')).toHaveLength(2)
    expect(within(others).getByRole('link', { name: /effect\.some-very-long-production-identifier/u })).toBeTruthy()

    const statuses = screen.getByRole('navigation', { name: 'Card status' })
    const links = within(statuses).getAllByRole('link')
    expect(links.map((link) => [link.textContent?.replace(/\s+/gu, ' ').trim(), link.getAttribute('aria-current')])).toEqual([
      ['Not supported (42)', 'page'],
      ['Covered (14)', null],
      ['Verified (11)', null],
      ['Stale (0)', null],
      ['Not assessed (41)', null],
    ])

    const list = screen.getByRole('region', { name: 'Not Supported Cards' })
    expect(await within(list).findByRole('link', { name: "Atraxa, Praetors' Voice" })).toBeTruthy()
    expect(within(list).getByRole('link', { name: "Atraxa, Praetors' Voice" }).getAttribute('href')).toBe(`/catalog/mtg/cards/${atraxaId}`)
    expect(within(list).getByText('Verified')).toBeTruthy()
    expect(within(list).getByText('Deathtouch · Lifelink')).toBeTruthy()
    expect(within(list).getByText(/42 cards · Page 1 of 3/u)).toBeTruthy()
    const pages = within(list).getByRole('navigation', { name: 'Card list pages' })
    expect(within(pages).getByRole('link', { name: 'Next Page' }).getAttribute('href')).toBe(`${commanderPath}?page=2`)
    expect(supportRequests).toEqual([formatRequest, cardsRequest])
  })

  it('replaces a non-canonical address and requests only the canonical filter', async () => {
    serveFormats()
    await renderApp(`${commanderPath}?status=not_supported&page=1&blocker=&extra=1`)

    await screen.findByRole('link', { name: "Atraxa, Praetors' Voice" })
    await waitFor(() => expect(currentUrl()).toBe(commanderPath))
    expect(supportRequests.filter((request) => request.startsWith(cardsRequest))).toEqual([cardsRequest])
  })

  it('drops the blocker and the page when the Covered status link is chosen with a blocker filter active', async () => {
    serveFormats()
    await renderApp(`${commanderPath}?blocker=capability:cap.lifelink&page=2`)

    const chips = await screen.findByRole('group', { name: 'Active filter' })
    expect(within(chips).getByText(/Blocker: Lifelink/u)).toBeTruthy()
    const statuses = screen.getByRole('navigation', { name: 'Card status' })
    expect(decodeURIComponent(within(statuses).getByRole('link', { name: /Not supported/u }).getAttribute('href') ?? '')).toBe(
      `${commanderPath}?blocker=capability:cap.lifelink`,
    )
    await fireEvent.click(within(statuses).getByRole('link', { name: /Covered/u }))

    await waitFor(() => expect(currentUrl()).toBe(`${commanderPath}?status=covered`))
    expect(await screen.findByRole('region', { name: 'Covered Cards' })).toBeTruthy()
    expect(within(screen.getByRole('navigation', { name: 'Card status' })).getByRole('link', { name: /Covered/u }).getAttribute('aria-current')).toBe(
      'page',
    )
    expect(screen.queryByRole('group', { name: 'Active filter' })).toBeNull()
    await waitFor(() =>
      expect(supportRequests.filter((request) => request.startsWith(cardsRequest))).toEqual([
        `${cardsRequest}?blocker=capability:cap.lifelink&page=2`,
        `${cardsRequest}?status=covered`,
      ]),
    )
  })

  it('drops the page when a blocker is chosen or removed, and moves focus to the list heading', async () => {
    serveFormats()
    await renderApp(`${commanderPath}?page=2`)

    const capabilities = await screen.findByRole('region', { name: 'Missing Capabilities' })
    await fireEvent.click(within(capabilities).getByRole('link', { name: 'Deathtouch' }))
    await waitFor(() => expect(currentUrl()).toBe(`${commanderPath}?blocker=capability:cap.deathtouch`))
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('heading', { level: 2, name: 'Not Supported Cards' })))
    expect(within(capabilities).getByRole('link', { name: 'Deathtouch' }).getAttribute('aria-current')).toBe('page')

    await fireEvent.click(within(screen.getByRole('group', { name: 'Active filter' })).getByRole('link', { name: 'Remove blocker filter' }))
    await waitFor(() => expect(currentUrl()).toBe(commanderPath))
  })

  it('pages with its own pagination and moves focus to the list heading', async () => {
    const gate = held()
    serveFormats({
      cards: async (url) => {
        if (url.searchParams.get('page') === '2') {
          await gate.promise
        }
        return HttpResponse.json(
          cardList([listedCard({ name: url.searchParams.get('page') === '2' ? 'Page Two Card' : "Atraxa, Praetors' Voice" })], {
            page: Number(url.searchParams.get('page') ?? '1'),
            total_entries: 21,
            total_pages: 2,
            has_more: url.searchParams.get('page') !== '2',
          }),
        )
      },
    })
    await renderApp(commanderPath)

    const firstPage = (await screen.findByRole('link', { name: "Atraxa, Praetors' Voice" })).closest('ol') as HTMLElement
    expect(firstPage.getAttribute('aria-busy')).toBeNull()
    await fireEvent.click(screen.getByRole('link', { name: 'Next Page' }))
    await waitFor(() => expect(currentUrl()).toBe(`${commanderPath}?page=2`))
    // The previous page stays, dimmed and busy, until the next one answers.
    await waitFor(() => expect(firstPage.getAttribute('aria-busy')).toBe('true'))
    gate.release()
    expect(await screen.findByRole('link', { name: 'Page Two Card' })).toBeTruthy()
    expect(document.activeElement).toBe(screen.getByRole('heading', { level: 2, name: 'Not Supported Cards' }))
    expect(screen.getByRole('link', { name: 'Previous Page' }).getAttribute('href')).toBe(commanderPath)
    expect(screen.getByRole('link', { name: 'Page Two Card' }).closest('ol')?.getAttribute('aria-busy')).toBeNull()
  })

  it('does not move focus on a later change after the current blocker is chosen again', async () => {
    serveFormats()
    await renderApp(`${commanderPath}?blocker=capability:cap.deathtouch`)

    const capabilities = await screen.findByRole('region', { name: 'Missing Capabilities' })
    await screen.findByRole('link', { name: "Atraxa, Praetors' Voice" })
    // The address already shows this blocker, so nothing navigates and nothing is armed.
    await fireEvent.click(within(capabilities).getByRole('link', { name: 'Deathtouch' }))
    expect(currentUrl()).toBe(`${commanderPath}?blocker=capability:cap.deathtouch`)

    const covered = within(screen.getByRole('navigation', { name: 'Card status' })).getByRole('link', { name: /Covered/u })
    covered.focus()
    await fireEvent.click(covered)
    await waitFor(() => expect(currentUrl()).toBe(`${commanderPath}?status=covered`))
    expect(await screen.findByRole('region', { name: 'Covered Cards' })).toBeTruthy()
    await new Promise((resolve) => setTimeout(resolve, 20))
    expect(document.activeElement).toBe(covered)
  })

  it('opens a format’s blocked cards from the navigation, and a refresh reproduces the filter', async () => {
    serveFormats()
    await renderApp('/')

    await fireEvent.click(within(await openAccountMenu()).getByRole('link', { name: 'Engine Coverage' }))
    const commander = await screen.findByRole('article', { name: 'Commander' })
    await fireEvent.click(within(commander).getByRole('link', { name: 'Lifelink' }))
    await waitFor(() => expect(currentUrl()).toBe(`${commanderPath}?blocker=capability:cap.lifelink`))
    expect(await screen.findByRole('link', { name: "Atraxa, Praetors' Voice" })).toBeTruthy()

    const before = supportRequests.filter((request) => request.startsWith(cardsRequest))
    cleanup()
    supportRequests = []
    await renderApp(`${commanderPath}?blocker=capability:cap.lifelink`)
    expect(await screen.findByRole('link', { name: "Atraxa, Praetors' Voice" })).toBeTruthy()
    expect(within(screen.getByRole('group', { name: 'Active filter' })).getByText(/Blocker: Lifelink/u)).toBeTruthy()
    expect(supportRequests.filter((request) => request.startsWith(cardsRequest))).toEqual(before)
    expect(before).toEqual([`${cardsRequest}?blocker=capability:cap.lifelink`])
  })

  it('shows its own empty copy', async () => {
    serveFormats({ cards: () => HttpResponse.json(cardList([])) })
    await renderApp(`${commanderPath}?status=stale`)

    expect(await screen.findByText('No Commander cards have this status.')).toBeTruthy()
    expect(catalogStatus()).toBe('No cards found.')
  })

  it('renders the format-not-found state with a link to the overview', async () => {
    serveFormats({
      format: () => problem(404, { type: 'urn:grimoire:problem:catalog-format-not-found' }),
      cards: () => problem(404, { type: 'urn:grimoire:problem:catalog-format-not-found' }),
    })
    await renderApp('/catalog/mtg/rules-support/unknown')

    const title = await screen.findByRole('heading', { level: 2, name: 'Format Not Found' })
    const panel = title.closest('section') as HTMLElement
    expect(within(panel).getByRole('link', { name: 'All Formats' }).getAttribute('href')).toBe('/catalog/mtg/rules-support')
    expect(within(panel).getByText('Engine coverage has no format with this name. The link may be wrong or out of date.')).toBeTruthy()
    expect(screen.getByRole('heading', { level: 1, name: 'Format Engine Coverage' })).toBeTruthy()
  })

  it('renders the invalid-filter state with a link that clears the filter', async () => {
    serveFormats({
      cards: (url) =>
        url.searchParams.has('blocker')
          ? problem(400, { type: 'urn:grimoire:problem:validation', errors: { blocker: ['Not allowed with this status.'] } })
          : HttpResponse.json(cardList()),
    })
    await renderApp(`${commanderPath}?status=covered&blocker=capability:cap.lifelink`)

    // Inside the card list section, under its h2, the panel's heading is an h3.
    expect(await screen.findByRole('heading', { level: 3, name: 'Filter Not Accepted' })).toBeTruthy()
    // The counts still show; only the list is refused.
    expect(screen.getByRole('region', { name: 'Counts' })).toBeTruthy()
    await fireEvent.click(screen.getByRole('link', { name: 'Clear The Filter' }))
    await waitFor(() => expect(currentUrl()).toBe(commanderPath))
    expect(await screen.findByRole('link', { name: "Atraxa, Praetors' Voice" })).toBeTruthy()
  })

  it('says the counts may take a moment while loading, and shows catalog and rules support states', async () => {
    const gate = held()
    serveFormats({
      format: async () => {
        await gate.promise
        return catalogUnavailable('not_ready')
      },
      cards: () => catalogUnavailable('not_ready'),
    })
    await renderApp(commanderPath)
    await waitFor(() => expect(catalogStatus()).toBe('Loading engine coverage… The counts may take a moment to prepare.'))
    gate.release()
    expect(await screen.findByRole('heading', { level: 2, name: 'Catalog Not Imported Yet' })).toBeTruthy()
    cleanup()

    let calls = 0
    let retryGate: ReturnType<typeof held> | null = null
    serveFormats({
      format: async () => {
        calls += 1
        if (calls === 1) {
          return unavailable('snapshot_failed')
        }
        await retryGate?.promise
        return HttpResponse.json({ data: format() })
      },
      cards: () => (calls === 1 ? unavailable('snapshot_failed') : HttpResponse.json(cardList())),
    })
    await renderApp(commanderPath)
    expect(await screen.findByRole('heading', { level: 2, name: 'Counts Not Prepared' })).toBeTruthy()
    window.dispatchEvent(new Event('focus'))
    window.dispatchEvent(new Event('online'))
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(calls).toBe(1)
    expect(catalogStatus()).toBe('Engine coverage could not be shown.')
    retryGate = held()
    await fireEvent.click(screen.getByRole('button', { name: 'Try Again' }))
    await waitFor(() => expect(catalogStatus()).toBe('Checking engine coverage again…'))
    retryGate.release()
    expect(await screen.findByRole('link', { name: "Atraxa, Praetors' Voice" })).toBeTruthy()
    expect(screen.getByText(`Parser ${provenance().parser_version} · Catalog data as of Nov 20, 2026`)).toBeTruthy()
  })
})

// The feature's visible name is Engine Coverage. Its code name, addresses, and ids keep "rules
// support"; no heading, link, or status line may show the old name or the old badge prefix.
describe('the old name', () => {
  const oldName = /rules support|^Rules:/iu

  /** The text of every heading, link, and status line, with the account menu open. */
  async function visibleNames(): Promise<string[]> {
    await openAccountMenu()
    return [...document.querySelectorAll('h1, h2, h3, h4, [role="heading"], a, [role="status"], .catalog-status')].map(
      (element) => element.textContent?.replace(/\s+/gu, ' ').trim() ?? '',
    )
  }

  async function expectNoOldName(): Promise<void> {
    const names = await visibleNames()
    expect(names).toContain('Engine Coverage')
    expect(names.filter((name) => oldName.test(name))).toEqual([])
    expect(oldName.test(document.title)).toBe(false)
  }

  it('is on no heading, link, or status line of the overview, loaded or unavailable', async () => {
    serveFormats()
    await renderApp('/catalog/mtg/rules-support')
    await screen.findByRole('article', { name: 'Commander' })
    await expectNoOldName()
    cleanup()

    serveFormats({ overview: () => unavailable('manifest_version_mismatch') })
    await renderApp('/catalog/mtg/rules-support')
    await screen.findByRole('heading', { level: 2, name: 'Engine Coverage Out Of Date' })
    expect(catalogStatus()).toBe('Engine coverage could not be shown.')
    await expectNoOldName()
  })

  it('is on no heading, link, or status line while the overview and a format page are loading', async () => {
    // Never answered: the pages stay in their loading state for the whole case.
    const pending = () => new Promise<Response>(() => undefined)
    serveFormats({ overview: pending })
    await renderApp('/catalog/mtg/rules-support')
    await waitFor(() => expect(catalogStatus()).toMatch(/^Loading engine coverage…/u))
    await expectNoOldName()
    cleanup()

    serveFormats({ format: pending, cards: pending })
    await renderApp('/catalog/mtg/rules-support/commander')
    await waitFor(() => expect(catalogStatus()).toMatch(/^Loading engine coverage…/u))
    await expectNoOldName()
  })

  it('is on no heading, link, or status line of a format page, loaded or unavailable', async () => {
    serveFormats()
    await renderApp('/catalog/mtg/rules-support/commander')
    await screen.findByRole('heading', { level: 1, name: 'Commander Engine Coverage' })
    await screen.findByRole('link', { name: "Atraxa, Praetors' Voice" })
    await expectNoOldName()
    cleanup()

    serveFormats({ format: () => unavailable('manifest_missing'), cards: () => unavailable('manifest_missing') })
    await renderApp('/catalog/mtg/rules-support/commander')
    await screen.findByRole('heading', { level: 2, name: 'Engine Coverage Not Found' })
    expect(screen.getByRole('heading', { level: 1, name: 'Format Engine Coverage' })).toBeTruthy()
    expect(catalogStatus()).toBe('Engine coverage could not be shown.')
    await expectNoOldName()
  })

  it('is on no heading, link, or status line of a card detail and its region, loaded or unavailable', async () => {
    serveSupport(cardSupport({ tier: 'not_supported' }))
    await renderApp(`/catalog/mtg/cards/${boltId}`)
    await screen.findByRole('link', { name: 'Engine: Not Supported' })
    await region()
    await expectNoOldName()
    cleanup()

    serveCardSupport(() => unavailable('manifest_malformed'))
    await renderApp(`/catalog/mtg/cards/${boltId}`)
    await within(await region()).findByText('Engine Coverage Not Readable')
    await expectNoOldName()
    cleanup()

    // An answer that is no known problem: the region's own heading.
    serveCardSupport(() => problem(500, { type: 'about:blank' }))
    await renderApp(`/catalog/mtg/cards/${boltId}`)
    await within(await region()).findByText('Engine Coverage Not Loaded')
    await expectNoOldName()
  })
})
