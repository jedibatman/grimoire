import { useQuery, type Query } from '@tanstack/vue-query'
import { computed, toValue, type ComputedRef, type MaybeRefOrGetter } from 'vue'

import { getCollectionOwnedCounts, type ApiOutcome, type CollectionOwnedCountEntry } from '@/api'
import { collectionQueryKeys, useOwner } from '@/shared/ownerQueries'

/** The most Oracle cards one owned-counts request names; the server refuses more. */
export const ownedCountsBatchSize = 50

/** How long a read count stays fresh; any collection mutation refreshes it sooner. */
const ownedCountsStaleTime = 30_000

type OwnedCountOutcome = ApiOutcome<CollectionOwnedCountEntry>

interface Waiting {
  oracleCardId: string
  settle: (outcome: OwnedCountOutcome) => void
}

/** The Oracle cards asked for since the last flush, each with the query waiting on it. */
let waiting: Waiting[] = []

/** An answer that names no entry for a requested Oracle card: its count is unknown. */
const missingEntry: OwnedCountOutcome = {
  ok: false,
  problem: { kind: 'unexpected', status: 200, title: null, traceId: null },
}

/** Sends every Oracle card asked for in the last macrotask, in requests of at most 50 distinct ones. */
function flush(): void {
  const batch = waiting
  waiting = []
  const ids = [...new Set(batch.map(({ oracleCardId }) => oracleCardId.toLowerCase()))]
  for (let start = 0; start < ids.length; start += ownedCountsBatchSize) {
    const chunk = new Set(ids.slice(start, start + ownedCountsBatchSize))
    const asked = batch.filter(({ oracleCardId }) => chunk.has(oracleCardId.toLowerCase()))
    // The first spelling asked for each card is sent; the server answers lower-case either way.
    const sent = [...new Map(asked.map(({ oracleCardId }) => [oracleCardId.toLowerCase(), oracleCardId])).values()]
    void getCollectionOwnedCounts(sent).then((outcome) => {
      for (const { oracleCardId, settle } of asked) {
        if (!outcome.ok) {
          settle(outcome)
          continue
        }
        const entry = outcome.data.data.find((found) => found.oracle_card_id.toLowerCase() === oracleCardId.toLowerCase())
        settle(entry === undefined ? missingEntry : { ok: true, data: entry })
      }
    })
  }
}

/** One Oracle card's counts, answered by the next batched request. */
function loadOwnedCount(oracleCardId: string): Promise<OwnedCountOutcome> {
  return new Promise((settle) => {
    if (waiting.length === 0) {
      // Every card a page asks for while it renders joins one request.
      setTimeout(flush, 0)
    }
    waiting.push({ oracleCardId, settle })
  })
}

/**
 * One Oracle card's owned counts: the owner's copies of it and of each of its prints they hold.
 * Every query asked for in one macrotask is answered by one request per 50 cards. The key starts
 * with the owner's collection key, so every collection mutation's invalidation refreshes it. A
 * failed read stays unknown, and is read again the next time it is asked for.
 */
export function ownedCountsQuery(owner: string, oracleCardId: string) {
  return {
    queryKey: collectionQueryKeys.ownedCounts(owner, oracleCardId),
    queryFn: () => loadOwnedCount(oracleCardId),
    // A failed read is stale at once, so the next page or row that asks reads it again.
    staleTime: (query: Query<OwnedCountOutcome, Error, OwnedCountOutcome, ReturnType<typeof collectionQueryKeys.ownedCounts>>) => (query.state.data?.ok === false ? 0 : ownedCountsStaleTime),
  }
}

/**
 * The signed-in owner's counts for one Oracle card, or `null` while they are unknown: loading,
 * after a failed read, while the collection is unavailable, and when no one is signed in.
 */
export function useOwnedCounts(oracleCardId: MaybeRefOrGetter<string>): ComputedRef<CollectionOwnedCountEntry | null> {
  const owner = useOwner()
  const read = useQuery(() => ({
    ...ownedCountsQuery(owner.value, toValue(oracleCardId)),
    enabled: owner.value !== '' && toValue(oracleCardId) !== '',
  }))
  return computed(() => {
    const outcome = read.data.value
    return owner.value !== '' && outcome?.ok === true ? outcome.data : null
  })
}

/** The owner's copies of one print, from its Oracle card's counts. */
export function printCopies(entry: CollectionOwnedCountEntry, printId: string): number {
  const id = printId.toLowerCase()
  return entry.prints.find((print) => print.catalog_print_id.toLowerCase() === id)?.copies ?? 0
}
