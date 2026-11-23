import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'

import {
  createCollectionCard,
  deleteCollectionCard,
  getCollectionCard,
  listCollectionCards,
  updateCollectionCard,
} from './collection'

const cardsUrl = '/app-api/collection/cards'
const cardUrl = '/app-api/collection/cards/:id'
const id = '71000000-0000-4000-8000-000000000001'
const traceId = '00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01'

const summary = {
  id,
  catalog_print_id: null,
  game: 'pokemon',
  name: 'Pikachu',
  set_code: null,
  collector_number: null,
  copy_count: 1,
  quantity: 1,
  finish: 'nonfoil',
  condition: 'near_mint',
  notes: null,
  unit_price_usd: null,
  unit_price_usd_display: null,
  estimated_value_usd: null,
  estimated_value_usd_display: null,
  valuation_status: null,
} as const
const meta = {
  sort: 'name_identity',
  stats: {
    total_value_usd: null,
    total_value_usd_display: null,
    total_copies: 1,
    unique_cards: 1,
    priced_groups: 0,
    missing_finish_groups: 0,
    missing_price_groups: 0,
  },
  pricing: { status: 'missing', refreshed_at: null, refreshed_at_display: null },
} as const

const server = setupServer(
  http.get('/app-api/account/antiforgery', () =>
    HttpResponse.json({ token: 'token-1', headerName: 'X-XSRF-TOKEN', formFieldName: '__RequestVerificationToken' }),
  ),
)

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => server.resetHandlers())
afterAll(() => server.close())

function problem(status: number, body: Record<string, unknown>) {
  return HttpResponse.json(
    { title: 'Problem', status, traceId, ...body },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  )
}

describe('collection adapter', () => {
  it('lists by name without a sort parameter, and sends only the value sort', async () => {
    const searches: string[] = []
    server.use(
      http.get(cardsUrl, ({ request }) => {
        searches.push(new URL(request.url).search)
        return HttpResponse.json({ data: [summary], meta })
      }),
    )

    expect(await listCollectionCards()).toEqual({ ok: true, data: { data: [summary], meta } })
    await listCollectionCards('value_desc')
    expect(searches).toEqual(['', '?sort=value_desc'])
  })

  it('reads a group with its print and treats a malformed success as unexpected', async () => {
    let body: Record<string, unknown> = { data: summary, print: null }
    server.use(http.get(cardUrl, () => HttpResponse.json(body)))

    expect(await getCollectionCard(id)).toEqual({ ok: true, data: { data: summary, print: null } })
    body = { data: summary }
    expect(await getCollectionCard(id)).toMatchObject({ ok: false, problem: { kind: 'unexpected' } })
  })

  it('creates and updates with the card member and the antiforgery header', async () => {
    const seen: { method: string; token: string | null; body: unknown }[] = []
    const answer = async ({ request }: { request: Request }) => {
      seen.push({ method: request.method, token: request.headers.get('X-XSRF-TOKEN'), body: await request.json() })
      return HttpResponse.json(summary, { status: request.method === 'POST' ? 201 : 200 })
    }
    server.use(http.post(cardsUrl, answer), http.patch(cardUrl, answer))

    expect(await createCollectionCard({ game: 'pokemon', name: 'Pikachu', quantity: 1, finish: 'nonfoil' })).toEqual({
      ok: true,
      data: summary,
    })
    await updateCollectionCard(id, { quantity: 2 })
    expect(seen).toEqual([
      { method: 'POST', token: 'token-1', body: { card: { game: 'pokemon', name: 'Pikachu', quantity: 1, finish: 'nonfoil' } } },
      { method: 'PATCH', token: 'token-1', body: { card: { quantity: 2 } } },
    ])
  })

  it('deletes with no body, and classifies the collection problems', async () => {
    server.use(http.delete(cardUrl, () => new HttpResponse(null, { status: 204 })))
    expect(await deleteCollectionCard(id)).toMatchObject({ ok: true })

    server.use(http.delete(cardUrl, () => problem(409, { type: 'urn:grimoire:problem:collection-conflict' })))
    expect(await deleteCollectionCard(id)).toMatchObject({ ok: false, problem: { kind: 'collection-conflict' } })

    server.use(
      http.get(cardsUrl, () =>
        problem(503, { type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'incompatible' }),
      ),
    )
    expect(await listCollectionCards()).toMatchObject({
      ok: false,
      problem: { kind: 'collection-unavailable', collectionState: 'incompatible' },
    })

    server.use(
      http.patch(cardUrl, () =>
        problem(400, { type: 'urn:grimoire:problem:validation', errors: { quantity: ['must be greater than 0'] } }),
      ),
    )
    expect(await updateCollectionCard(id, { quantity: 0 })).toMatchObject({
      ok: false,
      problem: { kind: 'validation', errors: { quantity: ['must be greater than 0'] } },
    })
  })
})
