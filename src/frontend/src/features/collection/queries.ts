import { useQueryClient } from '@tanstack/vue-query'
import { computed } from 'vue'

import { getCatalogFilterOptions, getCatalogPrint, getCollectionCard, listCollectionCards, type CollectionSortOrder } from '@/api'
import { currentSession } from '@/shared/session'

/**
 * Collection reads are keyed by the signed-in owner, so one owner's groups never answer for
 * another. They refetch when the window regains focus and after the owner's own mutations; there
 * are no push updates.
 */
export const collectionQueryKeys = {
  all: (owner: string) => ['collection', owner] as const,
  list: (owner: string, sort: CollectionSortOrder) => ['collection', owner, 'list', sort] as const,
  item: (owner: string, id: string) => ['collection', owner, 'item', id] as const,
}

/** The signed-in owner's id, or an empty key part while the session is unknown. */
export function useOwner() {
  return computed(() => {
    const session = currentSession.value
    return session?.ok === true && session.data.authenticated ? session.data.userId : ''
  })
}

export function collectionListQuery(owner: string, sort: CollectionSortOrder) {
  return {
    queryKey: collectionQueryKeys.list(owner, sort),
    queryFn: ({ signal }: { signal: AbortSignal }) => listCollectionCards(sort, { signal }),
  }
}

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
