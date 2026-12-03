import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'

import {
  classifyProblem,
  getCatalogCard,
  getCatalogCardRulesSupport,
  getCatalogFilterOptions,
  getCatalogPrint,
  getCatalogRulesSupportFormat,
  getCatalogRulesSupportFormats,
  listCatalogCardPrints,
  listCatalogRulesSupportFormatCards,
  printFlavorName,
  searchCatalogCards,
} from './index'

const listUrl = '/app-api/catalog/mtg/cards'
const detailUrl = '/app-api/catalog/mtg/cards/:id'
const printsUrl = '/app-api/catalog/mtg/cards/:id/prints'
const printUrl = '/app-api/catalog/mtg/prints/:id'
const filterOptionsUrl = '/app-api/catalog/mtg/filter-options'
const cardId = '6f1c1e4e-31a2-4d6c-9a49-6a2b1f0b7c11'
const traceId = '00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01'

const emptyMeta = {
  page: 1,
  page_size: 20,
  total_entries: 0,
  total_pages: 0,
  has_more: false,
  next_page: null,
  mode: 'browse',
}

const server = setupServer()

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => server.resetHandlers())
afterAll(() => server.close())

function problem(status: number, body: Record<string, unknown>) {
  return HttpResponse.json(
    { title: 'Problem', status, traceId, ...body },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

describe('catalog adapter', () => {
  it('returns a typed search page and omits default query values', async () => {
    let requested = new URL('about:blank')
    server.use(
      http.get(listUrl, ({ request }) => {
        requested = new URL(request.url)
        return HttpResponse.json({ data: [], meta: emptyMeta })
      }),
    )

    const outcome = await searchCatalogCards({ q: '   ', page: 1, sets: [' '], rarities: [] })

    expect(outcome).toEqual({ ok: true, data: { data: [], meta: emptyMeta } })
    expect(requested.origin).toBe(window.location.origin)
    expect(requested.pathname).toBe(listUrl)
    expect(requested.search).toBe('')
  })

  it('sends trimmed search text, non-default pages, and bracketed filter lists', async () => {
    let params = new URLSearchParams()
    server.use(
      http.get(listUrl, ({ request }) => {
        params = new URL(request.url).searchParams
        return HttpResponse.json({ data: [], meta: { ...emptyMeta, page: 3, mode: 'search' } })
      }),
    )

    await searchCatalogCards({
      q: '  bolt ',
      page: 3,
      sets: ['LEA', 'M10'],
      rarities: ['rare'],
      colors: ['R', ' '],
      types: ['instant'],
      keywords: ['Flying', ' '],
    })

    expect(params.get('q')).toBe('bolt')
    expect(params.get('page')).toBe('3')
    expect(params.getAll('sets[]')).toEqual(['LEA', 'M10'])
    expect(params.getAll('rarities[]')).toEqual(['rare'])
    expect(params.getAll('colors[]')).toEqual(['R'])
    expect(params.getAll('types[]')).toEqual(['instant'])
    expect(params.getAll('keywords[]')).toEqual(['Flying'])
    expect(params.has('sets')).toBe(false)
  })

  it.each([['absent'], ['incompatible'], ['not_ready']] as const)(
    'classifies the %s catalog as unavailable and keeps the trace id and reason',
    async (catalogState) => {
      server.use(
        http.get(listUrl, () =>
          problem(503, {
            type: 'urn:grimoire:problem:catalog-unavailable',
            catalogState,
            catalogReason: 'catalog_shape_incompatible',
          }),
        ),
      )

      const outcome = await searchCatalogCards()

      expect(outcome).toEqual({
        ok: false,
        problem: {
          kind: 'unavailable',
          catalogState,
          catalogReason: 'catalog_shape_incompatible',
          status: 503,
          title: 'Problem',
          traceId,
        },
      })
    },
  )

  it('reports a missing catalog reason as null', async () => {
    server.use(
      http.get(listUrl, () =>
        problem(503, { type: 'urn:grimoire:problem:catalog-unavailable', catalogState: 'incompatible' }),
      ),
    )

    const outcome = await searchCatalogCards()

    expect(!outcome.ok && outcome.problem).toMatchObject({ kind: 'unavailable', catalogReason: null })
  })

  it('classifies validation problems with their field errors', async () => {
    server.use(
      http.get(listUrl, () =>
        problem(400, {
          type: 'urn:grimoire:problem:validation',
          errors: { q: ['Search text must be 200 characters or fewer.'], page: 'not-an-array' },
        }),
      ),
    )

    const outcome = await searchCatalogCards({ q: 'x'.repeat(201) })

    expect(!outcome.ok && outcome.problem).toMatchObject({
      kind: 'validation',
      traceId,
      errors: { q: ['Search text must be 200 characters or fewer.'] },
    })
  })

  it('classifies unauthenticated, unknown-card, and unknown-print problems', async () => {
    server.use(
      http.get(listUrl, () => problem(401, { type: 'urn:grimoire:problem:unauthenticated' })),
      http.get(detailUrl, () => problem(404, { type: 'urn:grimoire:problem:catalog-card-not-found' })),
      http.get(printUrl, () => problem(404, { type: 'urn:grimoire:problem:catalog-print-not-found' })),
    )

    const list = await searchCatalogCards()
    const detail = await getCatalogCard(cardId)
    const print = await getCatalogPrint(cardId)

    expect(!list.ok && list.problem.kind).toBe('unauthenticated')
    expect(!detail.ok && detail.problem).toMatchObject({ kind: 'not-found', status: 404, traceId })
    expect(!print.ok && print.problem).toMatchObject({ kind: 'not-found', status: 404, traceId })
  })

  it('unwraps the data envelope of the card, prints, print, and filter-option reads', async () => {
    const requested: string[] = []
    server.use(
      http.get(detailUrl, ({ params }) => {
        requested.push(`card ${String(params['id'])}`)
        return HttpResponse.json({ data: { id: cardId, name: 'Fire // Ice' } })
      }),
      http.get(printsUrl, ({ params }) => {
        requested.push(`prints ${String(params['id'])}`)
        return HttpResponse.json({ data: { print_families: [], special_prints: [] } })
      }),
      http.get(printUrl, ({ params }) => {
        requested.push(`print ${String(params['id'])}`)
        return HttpResponse.json({ data: { id: 'p1', payload: { flavor_name: 'Ice Ice' } } })
      }),
      http.get(filterOptionsUrl, () => {
        requested.push('filter-options')
        return HttpResponse.json({ data: { sets: [], rarities: ['rare'], types: ['instant'] } })
      }),
    )

    const card = await getCatalogCard(cardId)
    const prints = await listCatalogCardPrints(cardId)
    const print = await getCatalogPrint('p1')
    const options = await getCatalogFilterOptions()

    expect(requested).toEqual([`card ${cardId}`, `prints ${cardId}`, 'print p1', 'filter-options'])
    expect(card.ok && card.data.name).toBe('Fire // Ice')
    expect(prints.ok && prints.data).toEqual({ print_families: [], special_prints: [] })
    expect(print.ok && print.data.id).toBe('p1')
    expect(options.ok && options.data.rarities).toEqual(['rare'])
  })

  it('does not count a JSON body without the data envelope as success', async () => {
    server.use(http.get(detailUrl, () => HttpResponse.json({ id: cardId })))

    const outcome = await getCatalogCard(cardId)

    expect(!outcome.ok && outcome.problem.kind).toBe('unexpected')
  })

  it('reads only a non-blank string flavor name from a print payload', () => {
    const payload = (value: unknown) => ({ payload: value as Record<string, never> })
    expect(printFlavorName(payload({ flavor_name: 'Godzilla' }))).toBe('Godzilla')
    expect(printFlavorName(payload({ flavor_name: '  ' }))).toBeNull()
    expect(printFlavorName(payload({ flavor_name: 4 }))).toBeNull()
    expect(printFlavorName(payload(['flavor_name']))).toBeNull()
    expect(printFlavorName(payload(null))).toBeNull()
  })

  it('classifies a redacted server error as unexpected', async () => {
    server.use(http.get(listUrl, () => problem(500, { type: 'https://tools.ietf.org/html/rfc9110#section-15.6.1' })))

    const outcome = await searchCatalogCards()

    expect(!outcome.ok && outcome.problem).toEqual({
      kind: 'unexpected',
      status: 500,
      title: 'Problem',
      traceId,
    })
  })

  it('classifies a non-JSON error body as unexpected without exposing it', async () => {
    server.use(http.get(listUrl, () => new HttpResponse('<html>Bad Gateway</html>', { status: 502 })))

    const outcome = await searchCatalogCards()

    expect(!outcome.ok && outcome.problem).toEqual({
      kind: 'unexpected',
      status: 502,
      title: null,
      traceId: null,
    })
  })

  it('returns a network outcome instead of rejecting on transport failure', async () => {
    server.use(http.get(listUrl, () => HttpResponse.error()))

    await expect(searchCatalogCards()).resolves.toEqual({
      ok: false,
      problem: { kind: 'network', status: null, title: null, traceId: null },
    })
  })

  it('still rejects when the caller aborts, so the query layer can discard the request', async () => {
    server.use(http.get(listUrl, () => new Promise<Response>(() => {})))
    const controller = new AbortController()

    const pending = searchCatalogCards({}, { signal: controller.signal })
    controller.abort()

    await expect(pending).rejects.toMatchObject({ name: 'AbortError' })
  })

  it('does not count a 200 HTML shell as success', async () => {
    server.use(
      http.get(detailUrl, () => HttpResponse.html('<!doctype html><div id="app"></div>', { status: 200 })),
    )

    const outcome = await getCatalogCard(cardId)

    expect(!outcome.ok && outcome.problem.kind).toBe('unexpected')
  })

  it('does not count a 200 non-JSON body that happens to parse as success', async () => {
    server.use(
      http.get(listUrl, () => new HttpResponse('null', { status: 200, headers: { 'Content-Type': 'text/html' } })),
    )

    const outcome = await searchCatalogCards()

    expect(!outcome.ok && outcome.problem).toEqual({ kind: 'unexpected', status: 200, title: null, traceId: null })
  })

  it('falls back to the HTTP status when a problem has no known type', () => {
    expect(classifyProblem(404, {}).kind).toBe('not-found')
    expect(classifyProblem(400, null).kind).toBe('validation')
    expect(classifyProblem(401, 'text').kind).toBe('unauthenticated')
    expect(classifyProblem(503, { catalogState: 'absent' }).kind).toBe('unavailable')
    expect(classifyProblem(503, { catalogState: 'something-else' }).kind).toBe('unexpected')
    expect(
      classifyProblem(503, { type: 'urn:grimoire:problem:catalog-unavailable', catalogState: 'bogus' }).kind,
    ).toBe('unexpected')
  })
})

describe('rules support adapter', () => {
  const supportUrl = '/app-api/catalog/mtg/cards/:id/rules-support'
  const formatsUrl = '/app-api/catalog/mtg/rules-support/formats'
  const formatUrl = '/app-api/catalog/mtg/rules-support/formats/:format'
  const cardsUrl = '/app-api/catalog/mtg/rules-support/formats/:format/cards'
  const provenance = { parser_version: 'oracle-parser-2', grammar_digest: 'abc', catalog_data_as_of: null, catalog_data_as_of_display: null }
  const listMeta = { page: 1, page_size: 20, total_entries: 0, total_pages: 0, has_more: false, next_page: null, provenance }

  it('unwraps the card, overview, and format reads and keeps the card list with its meta', async () => {
    const requested: string[] = []
    server.use(
      http.get(supportUrl, ({ params }) => {
        requested.push(`card ${String(params['id'])}`)
        return HttpResponse.json({ data: { name: 'Lightning Bolt' } })
      }),
      http.get(formatsUrl, () => {
        requested.push('formats')
        return HttpResponse.json({ data: { provenance, formats: [] } })
      }),
      http.get(formatUrl, ({ params }) => {
        requested.push(`format ${String(params['format'])}`)
        return HttpResponse.json({ data: { provenance } })
      }),
      http.get(cardsUrl, ({ params }) => {
        requested.push(`cards ${String(params['format'])}`)
        return HttpResponse.json({ data: [], meta: listMeta })
      }),
    )

    expect(await getCatalogCardRulesSupport(cardId)).toEqual({ ok: true, data: { name: 'Lightning Bolt' } })
    expect(await getCatalogRulesSupportFormats()).toEqual({ ok: true, data: { provenance, formats: [] } })
    expect(await getCatalogRulesSupportFormat('commander')).toEqual({ ok: true, data: { provenance } })
    expect(await listCatalogRulesSupportFormatCards('commander')).toEqual({ ok: true, data: { data: [], meta: listMeta } })
    expect(requested).toEqual([`card ${cardId}`, 'formats', 'format commander', 'cards commander'])
  })

  it('omits the card list defaults and sends status, blocker, and page as given', async () => {
    const searches: string[] = []
    server.use(
      http.get(cardsUrl, ({ request }) => {
        searches.push(new URL(request.url).search)
        return HttpResponse.json({ data: [], meta: listMeta })
      }),
    )

    await listCatalogRulesSupportFormatCards('modern', { status: 'not_supported', blocker: '', page: 1 })
    await listCatalogRulesSupportFormatCards('modern', { blocker: 'characteristic:subtype:Vehicle', page: 3 })
    await listCatalogRulesSupportFormatCards('modern', { status: 'covered' })
    // A value the server refuses still goes out, so its validation problem says why.
    await listCatalogRulesSupportFormatCards('modern', { status: 'bogus' })

    expect(searches.map((search) => decodeURIComponent(search))).toEqual([
      '',
      '?blocker=characteristic:subtype:Vehicle&page=3',
      '?status=covered',
      '?status=bogus',
    ])
  })

  it('classifies rules-support-unavailable with its reason, format-not-found, and the filter validation problem', async () => {
    server.use(
      http.get(formatsUrl, () => problem(503, { type: 'urn:grimoire:problem:rules-support-unavailable', reason: 'snapshot_failed' })),
      http.get(formatUrl, () => problem(404, { type: 'urn:grimoire:problem:catalog-format-not-found' })),
      http.get(cardsUrl, () => problem(400, { type: 'urn:grimoire:problem:validation', errors: { status: ['Unknown status.'] } })),
      http.get(supportUrl, () =>
        problem(503, { type: 'urn:grimoire:problem:catalog-unavailable', catalogState: 'not_ready', catalogReason: 'catalog_not_imported' }),
      ),
    )

    const overview = await getCatalogRulesSupportFormats()
    const single = await getCatalogRulesSupportFormat('unknown')
    const cards = await listCatalogRulesSupportFormatCards('commander', { status: 'bogus' })
    const card = await getCatalogCardRulesSupport(cardId)

    expect(!overview.ok && overview.problem).toEqual({
      kind: 'rules-support-unavailable',
      reason: 'snapshot_failed',
      status: 503,
      title: 'Problem',
      traceId,
    })
    expect(!single.ok && single.problem).toEqual({ kind: 'catalog-format-not-found', status: 404, title: 'Problem', traceId })
    expect(!cards.ok && cards.problem).toMatchObject({ kind: 'validation', errors: { status: ['Unknown status.'] } })
    expect(!card.ok && card.problem).toMatchObject({ kind: 'unavailable', catalogState: 'not_ready' })
  })
})
