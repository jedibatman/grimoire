import type { LocationQueryRaw, RouteLocationRaw } from 'vue-router'

import type { CollectionCardSummary } from '@/api'
import { onUserStateDropped } from '@/shared/session'

/**
 * The place an owner left in the collection list, so the card page and the edit form can lead
 * back to it. It lives only in memory. The way back carries nothing but the visit's key, in
 * history state, so a history entry left over from an earlier return matches no later visit.
 */
interface ListVisit {
  key: string
  owner: string
  query: LocationQueryRaw
  card: CollectionCardSummary
}

let visit: ListVisit | null = null
let visits = 0

onUserStateDropped(() => {
  visit = null
})

/** Remembers the list as it is now, and the card whose link was followed from it. */
export function rememberListVisit(owner: string, query: LocationQueryRaw, card: CollectionCardSummary): void {
  visits += 1
  // The time keeps a reload, which starts the counter again, from repeating a key.
  visit = { key: `${String(Date.now())}-${String(visits)}`, owner, query, card }
}

/** Keeps the remembered card's details current, for a save that combines it with another entry. */
export function rememberSavedCard(owner: string, saved: CollectionCardSummary): void {
  if (visit?.owner === owner && visit.card.id === saved.id) {
    visit = { ...visit, card: saved }
  }
}

/** The way back from a card's page or form: the list it was opened from, else the plain list. */
export function listReturn(owner: string, cardId: string): RouteLocationRaw {
  return visit?.owner === owner && visit.card.id === cardId
    ? { name: 'collection', query: visit.query, state: { collectionReturn: visit.key } }
    : { name: 'collection' }
}

/**
 * The card to return to, when `mark` (the history state's `collectionReturn`) is this visit's
 * key. The visit is forgotten either way, so opening the list ends it.
 */
export function takeListReturn(owner: string, mark: unknown): CollectionCardSummary | null {
  const taken = visit
  visit = null
  return taken !== null && taken.owner === owner && taken.key === mark ? taken.card : null
}

/** What makes two entries the same one, apart from their id. */
const identityFields = [
  'game',
  'name',
  'set_code',
  'collector_number',
  'catalog_print_id',
  'finish',
  'condition',
  'notes',
] as const satisfies readonly (keyof CollectionCardSummary)[]

/** The card's row: by its id, else the entry it was combined with, which has the same details. */
export function findReturnedRow(
  cards: readonly CollectionCardSummary[],
  card: CollectionCardSummary,
): CollectionCardSummary | null {
  return (
    cards.find((row) => row.id === card.id) ??
    cards.find((row) => identityFields.every((field) => row[field] === card[field])) ??
    null
  )
}
