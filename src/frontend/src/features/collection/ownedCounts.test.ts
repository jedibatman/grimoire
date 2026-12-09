import { QueryClient, QueryObserver } from '@tanstack/vue-query'
import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, describe, expect, it, vi } from 'vitest'

import { collectionQueryKeys } from '@/shared/ownerQueries'

import { ownedCountsBatchSize, ownedCountsQuery } from './ownedCounts'

const ownedCountsUrl = '/app-api/collection/owned-counts'
const owner = '3f0e6a8c-1b2d-4c5e-8f9a-0b1c2d3e4f5a'

/** The identifiers each owned-counts request named, in order. */
let requests: string[][] = []

/** A distinct upper-case identifier for each index, as a caller might hold it. */
function oracleId(index: number): string {
  return `6F1C1E4E-31A2-4D6C-9A49-${index.toString(16).padStart(12, '0').toUpperCase()}`
}

/** Answers like the server: one entry per distinct identifier, lower-case, `copies` from `count`. */
function answer(count: (id: string) => number) {
  return http.get(ownedCountsUrl, ({ request }) => {
    const ids = (new URL(request.url).searchParams.get('oracle_card_ids') ?? '').split(',')
    requests.push(ids)
    return HttpResponse.json({
      data: [...new Set(ids.map((id) => id.toLowerCase()))].map((id) => ({
        oracle_card_id: id,
        copies: count(id),
        prints: count(id) === 0 ? [] : [{ catalog_print_id: '0c5a3f9e-8a4d-4b1c-9f63-2f0a3d7e5b21', copies: count(id) }],
      })),
    })
  })
}

const server = setupServer(answer(() => 0))

beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => {
  server.resetHandlers()
  requests = []
})
afterAll(() => server.close())

function client() {
  return new QueryClient({ defaultOptions: { queries: { retry: false } } })
}

describe('owned counts loader', () => {
  it('sends 20 identifiers asked for in one macrotask as one request and answers each its own count', async () => {
    server.use(answer((id) => Number.parseInt(id.slice(-2), 16)))
    const queryClient = client()
    const ids = Array.from({ length: 20 }, (_, index) => oracleId(index + 1))

    const outcomes = await Promise.all(ids.map((id) => queryClient.fetchQuery(ownedCountsQuery(owner, id))))

    expect(requests).toHaveLength(1)
    expect(requests[0]).toEqual(ids)
    expect(outcomes.map((outcome) => (outcome.ok ? outcome.data.copies : null))).toEqual(ids.map((_, index) => index + 1))
    expect(queryClient.getQueryData(collectionQueryKeys.ownedCounts(owner, ids[4] as string))).toMatchObject({
      ok: true,
      data: { copies: 5 },
    })
  })

  it('sends 51 identifiers as two requests of at most 50, and each identifier once', async () => {
    const queryClient = client()
    const ids = Array.from({ length: 51 }, (_, index) => oracleId(index + 1))

    // Two observers of one key share its query, so the repeat costs nothing.
    await Promise.all([...ids, ids[0] as string].map((id) => queryClient.fetchQuery(ownedCountsQuery(owner, id))))

    expect(ownedCountsBatchSize).toBe(50)
    expect(requests.map((request) => request.length)).toEqual([50, 1])
    expect(requests.flat()).toEqual(ids)
  })

  it('sends identifiers asked for in a later macrotask in a request of their own', async () => {
    const queryClient = client()
    await queryClient.fetchQuery(ownedCountsQuery(owner, oracleId(1)))
    await queryClient.fetchQuery(ownedCountsQuery(owner, oracleId(2)))

    expect(requests).toEqual([[oracleId(1)], [oracleId(2)]])
  })

  it.each([
    ['a server error', () => HttpResponse.json({ title: 'Oops', status: 500 }, { status: 500, headers: { 'Content-Type': 'application/problem+json' } })],
    [
      'the collection-unavailable outcome',
      () =>
        HttpResponse.json(
          { title: 'Unavailable', status: 503, type: 'urn:grimoire:problem:collection-unavailable', collectionState: 'absent' },
          { status: 503, headers: { 'Content-Type': 'application/problem+json' } },
        ),
    ],
    ['a network failure', () => HttpResponse.error()],
    ['an answer missing an identifier', () => HttpResponse.json({ data: [] })],
  ])('leaves every count unknown after %s', async (_, respond) => {
    server.use(
      http.get(ownedCountsUrl, ({ request }) => {
        requests.push((new URL(request.url).searchParams.get('oracle_card_ids') ?? '').split(','))
        return respond()
      }),
    )
    const queryClient = client()

    const outcomes = await Promise.all([1, 2, 3].map((index) => queryClient.fetchQuery(ownedCountsQuery(owner, oracleId(index)))))

    expect(requests).toHaveLength(1)
    expect(outcomes.map((outcome) => outcome.ok)).toEqual([false, false, false])
  })

  it('refetches a shown count when a collection mutation invalidates the owner’s collection reads', async () => {
    let copies = 4
    server.use(answer(() => copies))
    const queryClient = client()
    const observer = new QueryObserver(queryClient, ownedCountsQuery(owner, oracleId(1)))
    const seen: (number | null)[] = []
    const unsubscribe = observer.subscribe((result) => {
      const outcome = result.data
      seen.push(outcome?.ok ? outcome.data.copies : null)
    })
    await expect.poll(() => seen.at(-1)).toBe(4)

    copies = 5
    await queryClient.invalidateQueries({ queryKey: collectionQueryKeys.all(owner) })

    await expect.poll(() => seen.at(-1)).toBe(5)
    expect(requests).toHaveLength(2)
    unsubscribe()
  })

  it('keeps a read count fresh for 30 seconds', async () => {
    vi.useFakeTimers({ toFake: ['Date'] })
    try {
      const queryClient = client()
      await queryClient.fetchQuery(ownedCountsQuery(owner, oracleId(1)))

      vi.advanceTimersByTime(29_999)
      await queryClient.fetchQuery(ownedCountsQuery(owner, oracleId(1)))
      expect(requests).toHaveLength(1)

      vi.advanceTimersByTime(2)
      await queryClient.fetchQuery(ownedCountsQuery(owner, oracleId(1)))
      expect(requests).toHaveLength(2)
    } finally {
      vi.useRealTimers()
    }
  })

  it('reads a failed count again the next time it is asked for, leaving it unknown until then', async () => {
    let fail = true
    server.use(
      http.get(ownedCountsUrl, ({ request }) => {
        const ids = (new URL(request.url).searchParams.get('oracle_card_ids') ?? '').split(',')
        requests.push(ids)
        if (fail) return HttpResponse.error()
        return HttpResponse.json({ data: ids.map((id) => ({ oracle_card_id: id.toLowerCase(), copies: 2, prints: [] })) })
      }),
    )
    const queryClient = client()

    const failed = await queryClient.fetchQuery(ownedCountsQuery(owner, oracleId(1)))
    expect(failed.ok).toBe(false)

    fail = false
    const read = await queryClient.fetchQuery(ownedCountsQuery(owner, oracleId(1)))

    expect(requests).toHaveLength(2)
    expect(read.ok ? read.data.copies : null).toBe(2)
  })
})
