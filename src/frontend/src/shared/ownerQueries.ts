import { computed } from 'vue'

import { listCollectionCards, listDecks, type ApiOutcome, type CollectionSortOrder, type DeckList } from '@/api'

import { currentSession } from './session'

// The reads of the signed-in owner that more than one feature shows: the deck list and the
// collection list. They live here so the home page and the two lists share one cache entry each.
// The decks, collection, and playtest features re-export what they used to define.

/** The signed-in owner's id, or an empty key part while the session is unknown. */
export function useOwner() {
  return computed(() => {
    const session = currentSession.value
    return session?.ok === true && session.data.authenticated ? session.data.userId : ''
  })
}

/**
 * Deck reads are keyed by the signed-in owner, so one owner's decks never answer for another.
 * Every construction mutation answers the refreshed workspace, which is written into the cache.
 */
export const deckQueryKeys = {
  all: (owner: string) => ['decks', owner] as const,
  list: (owner: string) => ['decks', owner, 'list'] as const,
  workspace: (owner: string, id: string) => ['decks', owner, 'workspace', id] as const,
}

export function deckListQuery(owner: string) {
  return {
    queryKey: deckQueryKeys.list(owner),
    queryFn: ({ signal }: { signal: AbortSignal }): Promise<ApiOutcome<DeckList>> => listDecks({ signal }),
  }
}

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

export function collectionListQuery(owner: string, sort: CollectionSortOrder) {
  return {
    queryKey: collectionQueryKeys.list(owner, sort),
    queryFn: ({ signal }: { signal: AbortSignal }) => listCollectionCards(sort, { signal }),
  }
}
