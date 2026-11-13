import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it } from 'vitest'

import { classifyProblem, getCatalogCard, listCatalogCards } from './index'

const listUrl = '/app-api/bootstrap/catalog/cards'
const detailUrl = '/app-api/bootstrap/catalog/cards/:id'
const cardId = '6f1c1e4e-31a2-4d6c-9a49-6a2b1f0b7c11'
const traceId = '00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01'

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
  it('returns a typed success page and omits default query values', async () => {
    let requested = new URL('about:blank')
    server.use(
      http.get(listUrl, ({ request }) => {
        requested = new URL(request.url)
        return HttpResponse.json({
          data: [{ id: cardId, name: 'Lightning Bolt', faceNames: ['Lightning Bolt'], featuredPrint: null }],
          meta: { page: 1, pageSize: 20, hasMore: false, query: null },
        })
      }),
    )

    const outcome = await listCatalogCards({ q: '   ', page: 1 })

    expect(outcome).toEqual({
      ok: true,
      data: {
        data: [{ id: cardId, name: 'Lightning Bolt', faceNames: ['Lightning Bolt'], featuredPrint: null }],
        meta: { page: 1, pageSize: 20, hasMore: false, query: null },
      },
    })
    expect(requested.origin).toBe(window.location.origin)
    expect(requested.pathname).toBe(listUrl)
    expect(requested.search).toBe('')
  })

  it('sends trimmed search text and non-default pages', async () => {
    let search = ''
    server.use(
      http.get(listUrl, ({ request }) => {
        search = new URL(request.url).search
        return HttpResponse.json({ data: [], meta: { page: 3, pageSize: 20, hasMore: false, query: 'bolt' } })
      }),
    )

    await listCatalogCards({ q: '  bolt ', page: 3 })

    expect(new URLSearchParams(search).get('q')).toBe('bolt')
    expect(new URLSearchParams(search).get('page')).toBe('3')
  })

  it.each([
    ['absent'],
    ['incompatible'],
    ['not_ready'],
  ] as const)('classifies the %s catalog as unavailable and keeps the trace id', async (catalogState) => {
    server.use(
      http.get(listUrl, () =>
        problem(503, { type: 'urn:grimoire:problem:catalog-unavailable', catalogState }),
      ),
    )

    const outcome = await listCatalogCards()

    expect(outcome).toEqual({
      ok: false,
      problem: { kind: 'unavailable', catalogState, status: 503, title: 'Problem', traceId },
    })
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

    const outcome = await listCatalogCards({ q: 'x'.repeat(201) })

    expect(outcome.ok).toBe(false)
    expect(!outcome.ok && outcome.problem).toMatchObject({
      kind: 'validation',
      traceId,
      errors: { q: ['Search text must be 200 characters or fewer.'] },
    })
  })

  it('classifies unauthenticated and unknown-card problems', async () => {
    server.use(
      http.get(listUrl, () => problem(401, { type: 'urn:grimoire:problem:unauthenticated' })),
      http.get(detailUrl, () => problem(404, { type: 'urn:grimoire:problem:catalog-card-not-found' })),
    )

    const list = await listCatalogCards()
    const detail = await getCatalogCard(cardId)

    expect(!list.ok && list.problem.kind).toBe('unauthenticated')
    expect(!detail.ok && detail.problem).toMatchObject({ kind: 'not-found', status: 404, traceId })
  })

  it('requests a card by its stable identifier', async () => {
    let requestedId: unknown = null
    server.use(
      http.get(detailUrl, ({ params }) => {
        requestedId = params['id']
        return HttpResponse.json({ id: cardId, name: 'Fire // Ice', faceNames: ['Fire', 'Ice'], featuredPrint: null })
      }),
    )

    const outcome = await getCatalogCard(cardId)

    expect(requestedId).toBe(cardId)
    expect(outcome.ok && outcome.data.faceNames).toEqual(['Fire', 'Ice'])
  })

  it('classifies a redacted server error as unexpected', async () => {
    server.use(http.get(listUrl, () => problem(500, { type: 'https://tools.ietf.org/html/rfc9110#section-15.6.1' })))

    const outcome = await listCatalogCards()

    expect(!outcome.ok && outcome.problem).toEqual({
      kind: 'unexpected',
      status: 500,
      title: 'Problem',
      traceId,
    })
  })

  it('classifies a non-JSON error body as unexpected without exposing it', async () => {
    server.use(http.get(listUrl, () => new HttpResponse('<html>Bad Gateway</html>', { status: 502 })))

    const outcome = await listCatalogCards()

    expect(!outcome.ok && outcome.problem).toEqual({
      kind: 'unexpected',
      status: 502,
      title: null,
      traceId: null,
    })
  })

  it('returns a network outcome instead of rejecting on transport failure', async () => {
    server.use(http.get(listUrl, () => HttpResponse.error()))

    await expect(listCatalogCards()).resolves.toEqual({
      ok: false,
      problem: { kind: 'network', status: null, title: null, traceId: null },
    })
  })

  it('still rejects when the caller aborts, so the query layer can discard the request', async () => {
    server.use(http.get(listUrl, () => new Promise<Response>(() => {})))
    const controller = new AbortController()

    const pending = listCatalogCards({}, { signal: controller.signal })
    controller.abort()

    await expect(pending).rejects.toMatchObject({ name: 'AbortError' })
  })

  it('does not count a 200 HTML shell as success', async () => {
    server.use(
      http.get(detailUrl, () => HttpResponse.html('<!doctype html><div id="app"></div>', { status: 200 })),
    )

    const outcome = await getCatalogCard(cardId)

    expect(outcome.ok).toBe(false)
    expect(!outcome.ok && outcome.problem.kind).toBe('unexpected')
  })

  it('does not count a 200 non-JSON body that happens to parse as success', async () => {
    server.use(
      http.get(listUrl, () => new HttpResponse('null', { status: 200, headers: { 'Content-Type': 'text/html' } })),
    )

    const outcome = await listCatalogCards()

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
