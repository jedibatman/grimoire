import type { LocationQuery, LocationQueryRaw } from 'vue-router'

import type { CatalogCollectionValues, ReturnTo } from '@/shared/collectionUrlContext'

/** True when `query` holds exactly the normalized values, as single strings. */
export function sameQuery(query: LocationQuery, values: Readonly<Record<string, string | undefined>>): boolean {
  const kept = Object.entries(values).filter((entry): entry is [string, string] => entry[1] !== undefined)
  const keys = Object.keys(query)
  return keys.length === kept.length && kept.every(([key, value]) => query[key] === value)
}

/** A query without the given keys; every other parameter is kept as it is. */
export function withoutKeys(query: LocationQuery, keys: readonly string[]): LocationQueryRaw {
  return Object.fromEntries(Object.entries(query).filter(([key]) => !keys.includes(key)))
}

/**
 * The catalog list URL that re-identifies a print-less MTG group: its name as the search, the
 * group to return to, and the return and add contexts. Phoenix's ignored `set_code` and
 * `collector_number` are not carried.
 */
export function reidentifyQuery(
  card: { id: string; name: string },
  returnTo: ReturnTo | undefined,
  acquisitionContext: string | undefined,
): LocationQueryRaw {
  const query: LocationQueryRaw = { q: card.name, return_to_card_id: card.id }
  if (returnTo) {
    query['return_to'] = returnTo
  }
  if (acquisitionContext === 'single_card' || acquisitionContext === 'pack') {
    query['acquisition_context'] = acquisitionContext
  }
  return query
}

/** The edit form a re-identifying print action returns to, locked to the chosen print. */
export function reidentifiedEditQuery(printId: string, context: CatalogCollectionValues): LocationQueryRaw {
  const query: LocationQueryRaw = { catalog_print_id: printId }
  if (context.return_to) {
    query['return_to'] = context.return_to
  }
  if (context.acquisition_context) {
    query['acquisition_context'] = context.acquisition_context
  }
  return query
}

/**
 * Save and add another: back to the catalog list in the pack context, keeping every catalog
 * filter but not the search text, the page, or the add-print keys. The query is copied, not
 * parsed, so collection code never interprets the catalog's own parameters.
 */
export function packListQuery(query: LocationQuery): LocationQueryRaw {
  return { ...withoutKeys(query, ['q', 'page', 'add_print', 'catalog_print_id']), acquisition_context: 'pack' }
}
