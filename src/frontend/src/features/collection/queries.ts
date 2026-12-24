import { useQueryClient } from '@tanstack/vue-query'

import { getCatalogFilterOptions, getCatalogPrint, getCollectionCard, type ApiOutcome, type CollectionItemResponse } from '@/api'
import { collectionQueryKeys, useOwner } from '@/shared/ownerQueries'

// The owner, the collection keys, and the collection list read are shared with the home page.
export { collectionListQuery, collectionQueryKeys, useOwner } from '@/shared/ownerQueries'

export function collectionItemQuery(owner: string, id: string) {
  return {
    queryKey: collectionQueryKeys.item(owner, id),
    queryFn: ({ signal }: { signal: AbortSignal }) => getCollectionCard(id, { signal }),
  }
}

/**
 * Reads an entry from the server now, for a save that must not decide on an older count. The query
 * layer refetches when a tab becomes visible, not when a window beside another regains focus, and
 * it would show a failed refetch in place of the form. An answer goes into the item query, so
 * every view of it follows; a failure leaves the query as it was. It resolves `null` when the
 * owner's cached state was dropped meanwhile, as on a sign-out: the answer is then nobody's to use.
 */
export function useReadCollectionItem() {
  const queryClient = useQueryClient()
  return async (owner: string, id: string): Promise<ApiOutcome<CollectionItemResponse> | null> => {
    const { queryKey } = collectionItemQuery(owner, id)
    // A refetch already running could land an older answer on top of this one.
    await queryClient.cancelQueries({ queryKey })
    const outcome = await getCollectionCard(id)
    if (queryClient.getQueryState(queryKey) === undefined) {
      return null
    }
    if (outcome.ok) {
      queryClient.setQueryData(queryKey, outcome)
    }
    return outcome
  }
}

/** A catalog print read for the print-backed forms. Prints are global, so they are not owner-keyed. */
export function catalogPrintQuery(id: string) {
  return {
    queryKey: ['collection', 'catalog-print', id] as const,
    queryFn: ({ signal }: { signal: AbortSignal }) => getCatalogPrint(id, { signal }),
    staleTime: 5 * 60_000,
  }
}

/** The catalog's set options, for the opened-set selector. */
export function catalogSetOptionsQuery() {
  return {
    queryKey: ['collection', 'catalog-sets'] as const,
    queryFn: ({ signal }: { signal: AbortSignal }) => getCatalogFilterOptions({ signal }),
    staleTime: 5 * 60_000,
  }
}

/** Drops every collection read of the owner after a mutation, refetching the ones on screen. */
export function useInvalidateCollection() {
  const queryClient = useQueryClient()
  const owner = useOwner()
  return () => queryClient.invalidateQueries({ queryKey: collectionQueryKeys.all(owner.value) })
}
