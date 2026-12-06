import { useQueryClient } from '@tanstack/vue-query'

import { getCatalogFilterOptions, getCatalogPrint, getCollectionCard } from '@/api'
import { collectionQueryKeys, useOwner } from '@/shared/ownerQueries'

// The owner, the collection keys, and the collection list read are shared with the home page.
export { collectionListQuery, collectionQueryKeys, useOwner } from '@/shared/ownerQueries'

export function collectionItemQuery(owner: string, id: string) {
  return {
    queryKey: collectionQueryKeys.item(owner, id),
    queryFn: ({ signal }: { signal: AbortSignal }) => getCollectionCard(id, { signal }),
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
